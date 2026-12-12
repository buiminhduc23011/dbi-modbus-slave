using System.Threading.Channels;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class SerialHostTests
{
    private sealed class FakeLine : ISerialLine
    {
        private readonly Channel<SerialSample> input = Channel.CreateUnbounded<SerialSample>();
        internal Channel<byte[]> Output { get; } = Channel.CreateUnbounded<byte[]>();
        internal List<bool> RtsChanges { get; } = [];
        internal bool Closed;
        internal void Feed(double ms, byte[] bytes) => input.Writer.TryWrite(new(TimeSpan.FromMilliseconds(ms), bytes));
        public ValueTask<SerialSample> ReadAsync(CancellationToken token) => input.Reader.ReadAsync(token);
        public ValueTask WriteAndDrainAsync(byte[] bytes, CancellationToken token) => Output.Writer.WriteAsync(bytes, token);
        public void SetRts(bool enabled) => RtsChanges.Add(enabled);
        public void Dispose() => Closed = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialFramesBroadcastBadChecksumUnknownUnitAndEcho(bool ascii)
    {
        var line = new FakeLine();
        var settings = new TransportProfile { BaudRate = 9600, RtsToggle = true, RemoveEcho = true };
        var device = new SlaveDevice(1, "meter", [new(ModbusArea.HoldingRegisters, 0, 8)]);
        await using var host = new ModbusServerHost([device], new() {
            Transport = ascii ? TransportKind.Ascii : TransportKind.Rtu,
            SerialSettings = settings, OpenSerial = _ => line });
        var traffic = new System.Collections.Concurrent.ConcurrentQueue<TrafficRecord>();
        host.Traffic += (_, record) => traffic.Enqueue(record);
        Assert.True(host.Start().Success);

        void FeedFrame(int time, byte[] frame)
        {
            line.Feed(time, frame[..3]);
            line.Feed(time + 0.25, frame[3..]);
            line.Feed(time + 5, []);
        }
        byte[] write = SerialFrame.Encode(0, [6, 0, 0, 0, 9], ascii);
        FeedFrame(0, write);
        FeedFrame(10, SerialFrame.Encode(9, [6, 0, 0, 0, 7], ascii));
        byte[] bad = SerialFrame.Encode(1, [6, 0, 0, 0, 3], ascii);
        if (ascii) bad[^3] = bad[^3] == '0' ? (byte)'1' : (byte)'0';
        else bad[^1] ^= 1;
        FeedFrame(20, bad);
        // A gap inside RTU exceeds t1.5 but falls below t3.5. ASCII times out after 1 s.
        byte[] split = SerialFrame.Encode(1, [6, 0, 0, 0, 4], ascii);
        line.Feed(30, split[..3]);
        line.Feed(ascii ? 1032 : 32, split[3..]);
        line.Feed(1040, []);

        byte[] read = SerialFrame.Encode(1, [3, 0, 0, 0, 1], ascii);
        FeedFrame(1050, read);
        byte[] reply = await line.Output.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(SerialFrame.Encode(1, [3, 2, 0, 9], ascii), reply);
        FeedFrame(1060, reply);
        FeedFrame(1070, read);
        Assert.Equal(reply, await line.Output.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        await host.StopAsync();
        Assert.True(line.Closed);
        Assert.Equal([true, false, true, false], line.RtsChanges);
        Assert.Equal(2, traffic.Count(t => t.IsTransmit));
        Assert.Single(traffic, t => t.Result == "Broadcast" && !t.IsTransmit);
        Assert.Equal(2, host.Router.Counters[Counter.CommunicationErrors]);
        Assert.Equal(6, traffic.Count(t => !t.IsTransmit));
    }
}
