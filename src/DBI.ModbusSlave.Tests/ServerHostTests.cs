using System.Net;
using System.Net.Sockets;
using DBI.ModbusSlave.Core;
using static DBI.ModbusSlave.Core.ModbusArea;

namespace DBI.ModbusSlave.Tests;

public class ServerHostTests
{
    private static SlaveDevice Device(byte unit = 1) => new(unit, $"Device {unit}", [
        new AreaBlock(Coils, 0, 100, 1),
        new AreaBlock(DiscreteInputs, 0, 100),
        new AreaBlock(HoldingRegisters, 0, 100, 0x1234),
        new AreaBlock(InputRegisters, 0, 100, 0x5678)]);

    private static ServerOptions TcpOptions(TransportKind transport = TransportKind.Tcp,
        int maxClients = 8, int idleTimeoutMs = 0) => new()
    {
        BindAddress = "127.0.0.1",
        Port = 0,
        MaxClients = maxClients,
        IdleTimeoutMs = idleTimeoutMs,
        Transport = transport
    };

    private static async Task<TcpClient> ConnectAsync(ModbusServerHost host)
    {
        var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(IPAddress.Loopback, host.ListeningPort);
        client.ReceiveTimeout = 2000;
        return client;
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset));
            if (read <= 0) throw new IOException("Connection closed while reading.");
            offset += read;
        }
        return buffer;
    }

    private static void AssertNoData(NetworkStream stream)
    {
        try { Assert.Equal(-1, stream.ReadByte()); }
        catch (IOException) { /* ReceiveTimeout elapsed: no response was sent. */ }
    }

    [Theory]
    [InlineData(true, "1234000000050003021234")]
    [InlineData(false, "12340000000300830B")]
    public async Task TcpUnitZeroUsesUnicastRouting(bool configured, string expected)
    {
        await using var host = new ModbusServerHost([Device(configured ? (byte)0 : (byte)1)], TcpOptions());
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(0x1234, 0, [3, 0, 0, 0, 1]));
        var reply = await ReadExactAsync(stream, expected.Length / 2).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(expected, Convert.ToHexString(reply));
    }

    [Theory]
    [InlineData(0x08, "Diagnostics")]
    [InlineData(0x0B, "Get Comm Event Counter")]
    [InlineData(0x11, "Report Server ID")]
    [InlineData(0x16, "Mask Write Register")]
    [InlineData(0x17, "Read/Write Multiple Registers")]
    [InlineData(0x2B, "Read Device Identification")]
    public void TrafficNamesUseWireFunctionCode(byte function, string name) =>
        Assert.Equal(name, ModbusFunctions.Name(function));

    [Theory]
    [InlineData("drop", 7)]
    [InlineData("silent", 0)]
    public async Task SuppressedWriteKeepsConnection(string action, ushort expectedValue)
    {
        var device = new SlaveDevice(1, "meter", [new(HoldingRegisters, 0, 8)],
            faults: [new(6, 0, 0, 4, action)]);
        await using var host = new ModbusServerHost([device], TcpOptions());
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(1, 1, [6, 0, 0, 0, 7]));
        await stream.WriteAsync(Mbap.Encode(2, 1, [3, 0, 0, 0, 1]));
        byte[] reply = await ReadExactAsync(stream, 11).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(Mbap.Encode(2, 1, [3, 2, 0, (byte)expectedValue]), reply);
        Assert.Equal(1, host.GetStatistics().Drops);
        Assert.Equal(1, host.Router.Counters[Counter.NoResponse]);
    }

    [Theory]
    [InlineData("delay", 1)]
    [InlineData("duplicate", 2)]
    [InlineData("disconnect", 1)]
    [InlineData("corrupt", 1)]
    public async Task ResponseFaultsUseActualFrames(string action, int copies)
    {
        var device = new SlaveDevice(1, "meter", [new(HoldingRegisters, 0, 8)],
            faults: [new(3, 1, 2, 4, action, DelayMs: 100)]);
        await using var host = new ModbusServerHost([device], TcpOptions(TransportKind.RtuOverTcp));
        var traffic = new System.Collections.Concurrent.ConcurrentQueue<TrafficRecord>();
        host.Traffic += (_, record) => traffic.Enqueue(record);
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await stream.WriteAsync(SerialFrame.Encode(1, [3, 0, 0, 0, 2], false));
        byte[] expected = SerialFrame.Encode(1, [3, 4, 0, 0, 0, 0], false);
        for (int i = 0; i < copies; i++)
        {
            var frame = await ReadExactAsync(stream, expected.Length).WaitAsync(TimeSpan.FromSeconds(2));
            if (action == "corrupt") Assert.NotEqual(0, SerialFrame.Crc16(frame));
            else Assert.Equal(expected, frame);
        }
        if (action == "delay") Assert.True(timer.ElapsedMilliseconds >= 95);
        if (action == "disconnect")
            Assert.Equal(0, await stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        await host.StopAsync();
        Assert.Single(traffic, t => !t.IsTransmit);
        Assert.Equal(copies, traffic.Count(t => t.IsTransmit));
        Assert.Equal(0, host.GetStatistics().Exceptions);
    }

    [Fact]
    public async Task UdpDelayAllowsAnotherRequestAndCancelsOnStop()
    {
        var device = new SlaveDevice(1, "meter", [new(HoldingRegisters, 0, 8)],
            faults: [new(3, 0, 0, 4, "delay", DelayMs: 10000)]);
        await using var host = new ModbusServerHost([device], TcpOptions(TransportKind.Udp));
        Assert.True(host.Start().Success);
        using var client = new UdpClient();
        client.Connect(IPAddress.Loopback, host.ListeningPort);
        await client.SendAsync(Mbap.Encode(1, 1, [3, 0, 0, 0, 1]));
        await client.SendAsync(Mbap.Encode(2, 1, [3, 0, 1, 0, 1]));
        var response = await client.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(Mbap.Encode(2, 1, [3, 2, 0, 0]), response.Buffer);
        await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, host.GetStatistics().Requests);
        Assert.Equal(1, host.GetStatistics().Responses);
    }

    [Fact]
    public async Task PerUnitStatisticsTrackRequestsAndExceptions()
    {
        await using var host = new ModbusServerHost([Device(1), Device(2)], TcpOptions());
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(1, 1, [3, 0, 0, 0, 1]));
        await ReadExactAsync(stream, 11).WaitAsync(TimeSpan.FromSeconds(2));
        await stream.WriteAsync(Mbap.Encode(2, 2, [3, 0, 200, 0, 1]));
        await ReadExactAsync(stream, 9).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(new UnitStatistics(1, 0), host.GetUnitStatistics(1));
        Assert.Equal(new UnitStatistics(1, 1), host.GetUnitStatistics(2));
        Assert.Equal(new UnitStatistics(0, 0), host.GetUnitStatistics(9));

        host.ResetStatistics();
        Assert.Equal(new UnitStatistics(0, 0), host.GetUnitStatistics(2));
    }

    [Fact]
    public void SeedControlsProbabilityIncludingEndpoints()
    {
        static string Sequence(decimal probability)
        {
            var device = new SlaveDevice(1, "meter", [new(HoldingRegisters, 0, 1)],
                faults: [new(3, 0, 0, 4, "exception", probability)]);
            var router = new DeviceRouter([device], faultSeed: 42);
            return string.Concat(Enumerable.Range(0, 32).Select(i =>
                router.Route(1, [3, 0, 0, 0, 1])![0] == 3 ? "R" : "E"));
        }
        Assert.Equal(new string('R', 32), Sequence(0));
        Assert.Equal(new string('E', 32), Sequence(1));
        string first = Sequence(0.5m);
        Assert.Contains("R", first);
        Assert.Contains("E", first);
        Assert.Equal(first, Sequence(0.5m));
    }

    [Fact]
    public async Task TcpRoundTripPreservesTransactionAndCounts()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        Assert.True(host.Start().Success);
        Assert.Equal(ServerState.Running, host.State);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        await stream.WriteAsync(Mbap.Encode(0x1234, 1, [3, 0, 0, 0, 2]));
        byte[] response = await ReadExactAsync(stream, 13);
        Assert.Equal("12340000000701030412341234", Convert.ToHexString(response));

        ServerStatistics stats = host.GetStatistics();
        Assert.Equal(1, stats.Requests);
        Assert.Equal(1, stats.Responses);
        Assert.Equal(0, stats.Drops);
        Assert.Equal(1, stats.Clients);
        Assert.True(stats.RequestsPerSecond >= 1);
        Assert.Equal(12, stats.BytesIn);
        Assert.Equal(13, stats.BytesOut);
    }

    [Fact]
    public async Task PartialWritesAndPipelinedRequestsAreHandled()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        byte[] write = Mbap.Encode(1, 1, [6, 0, 0, 0, 0xAA]);
        await stream.WriteAsync(write.AsMemory(0, 3));
        await Task.Delay(20);
        await stream.WriteAsync(write.AsMemory(3));

        byte[] first = await ReadExactAsync(stream, write.Length);
        Assert.Equal(Convert.ToHexString(write), Convert.ToHexString(first));

        byte[] firstRead = Mbap.Encode(2, 1, [3, 0, 0, 0, 1]);
        byte[] secondRead = Mbap.Encode(3, 1, [4, 0, 0, 0, 1]);
        byte[] pipeline = [.. firstRead, .. secondRead];
        await stream.WriteAsync(pipeline);
        var a = await ReadExactAsync(stream, 11);
        var b = await ReadExactAsync(stream, 11);
        Assert.Equal("00020000000501030200AA", Convert.ToHexString(a));
        Assert.Equal("0003000000050104025678", Convert.ToHexString(b));
    }

    private sealed class IPv6TheoryAttribute : TheoryAttribute
    {
        public IPv6TheoryAttribute()
        {
            try
            {
                using var probe = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
                probe.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
            }
            catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException)
            {
                Skip = "IPv6 loopback unavailable: " + ex.Message;
            }
        }
    }

    [IPv6Theory]
    [InlineData(TransportKind.Tcp)]
    [InlineData(TransportKind.Udp)]
    public async Task IPv6LoopbackReturnsMbapReply(TransportKind kind)
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(kind) with { BindAddress = "::1" });
        Assert.True(host.Start().Success);
        var endpoint = new IPEndPoint(IPAddress.IPv6Loopback, host.ListeningPort);
        byte[] request = Mbap.Encode(42, 1, [3, 0, 0, 0, 1]);
        byte[] reply;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        if (kind == TransportKind.Tcp)
        {
            using var client = new TcpClient(AddressFamily.InterNetworkV6);
            await client.ConnectAsync(endpoint, timeout.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(request, timeout.Token);
            reply = new byte[11];
            await stream.ReadExactlyAsync(reply, timeout.Token);
        }
        else
        {
            using var client = new UdpClient(AddressFamily.InterNetworkV6);
            await client.SendAsync(request, endpoint, timeout.Token);
            reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
        }
        Assert.Equal(Mbap.Encode(42, 1, [3, 2, 0x12, 0x34]), reply);
    }

    [Fact]
    public async Task UnknownUnitIsSilentAndConnectionStaysUsable()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        client.ReceiveTimeout = 300;
        await stream.WriteAsync(Mbap.Encode(7, 9, [3, 0, 0, 0, 1]));
        AssertNoData(stream);
        client.ReceiveTimeout = 2000;

        await stream.WriteAsync(Mbap.Encode(8, 1, [3, 0, 0, 0, 1]));
        byte[] response = await ReadExactAsync(stream, 11);
        Assert.Equal("0008000000050103021234", Convert.ToHexString(response));
        Assert.True(host.GetStatistics().Drops >= 1);
    }

    [Fact]
    public async Task ExceptionsAreCountedPerFunction()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        await stream.WriteAsync(Mbap.Encode(1, 1, [3, 0, 0x64, 0, 1]));
        byte[] response = await ReadExactAsync(stream, 9);
        Assert.Equal("000100000003018302", Convert.ToHexString(response));

        ServerStatistics stats = host.GetStatistics();
        Assert.Equal(1, stats.Exceptions);
        FunctionStatistic function = Assert.Single(host.GetFunctionStatistics());
        Assert.Equal(3, function.Function);
        Assert.Equal(1, function.Exceptions);
    }

    [Fact]
    public async Task MaxClientsRejectsExtraConnections()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(maxClients: 1));
        host.Start();
        using var first = await ConnectAsync(host);
        using var second = await ConnectAsync(host);
        second.ReceiveTimeout = 1000;
        Assert.True(first.Connected);
        try
        {
            using var stream = second.GetStream();
            Assert.Equal(-1, stream.ReadByte());
        }
        catch (IOException)
        {
            // Rejected clients may observe a reset instead of an orderly close.
        }
        await Task.Delay(100);
        Assert.Equal(1, host.ConnectedClients);
        Assert.True(host.GetStatistics().Drops >= 1);
    }

    [Fact]
    public async Task IdleTimeoutClosesClient()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(idleTimeoutMs: 100));
        host.Start();
        using var client = await ConnectAsync(host);
        client.ReceiveTimeout = 2000;
        try
        {
            using var stream = client.GetStream();
            Assert.Equal(-1, stream.ReadByte());
        }
        catch (IOException)
        {
            // A reset is an acceptable way to close an idle connection.
        }
        await Task.Delay(100);
        Assert.Equal(0, host.ConnectedClients);
    }

    [Fact]
    public async Task RtuOverTcpFramesAcrossPartialReads()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(TransportKind.RtuOverTcp));
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        byte[] request = SerialFrame.Encode(1, [3, 0, 0, 0, 1], ascii: false);
        await stream.WriteAsync(request.AsMemory(0, 2));
        await Task.Delay(20);
        await stream.WriteAsync(request.AsMemory(2));
        byte[] response = await ReadExactAsync(stream, 7);
        Assert.Equal(0, SerialFrame.Crc16(response));
        Assert.Equal("03021234", Convert.ToHexString(response.AsSpan(1, 4)));
    }

    [Fact]
    public async Task RtuOverTcpSupportsBroadcastWrite()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(TransportKind.RtuOverTcp));
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();

        byte[] broadcast = SerialFrame.Encode(0, [6, 0, 0, 0, 0xAA], ascii: false);
        await stream.WriteAsync(broadcast);
        await Task.Delay(100);

        byte[] read = SerialFrame.Encode(1, [3, 0, 0, 0, 1], ascii: false);
        await stream.WriteAsync(read);
        byte[] response = await ReadExactAsync(stream, 7);
        Assert.Equal("030200AA", Convert.ToHexString(response.AsSpan(1, 4)));
    }

    [Fact]
    public async Task UdpRoundTripRespondsToSender()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions(TransportKind.Udp));
        host.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        byte[] request = Mbap.Encode(0xCAFE, 1, [4, 0, 0, 0, 1]);
        await udp.SendAsync(request, new IPEndPoint(IPAddress.Loopback, host.ListeningPort));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        UdpReceiveResult received = await udp.ReceiveAsync(timeout.Token);
        Assert.Equal("CAFE000000050104025678", Convert.ToHexString(received.Buffer));
    }

    [Fact]
    public async Task InvalidMbapClosesConnectionAndCountsDrop()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        host.Start();
        using var client = await ConnectAsync(host);
        client.ReceiveTimeout = 1000;
        var stream = client.GetStream();
        byte[] invalid = [0, 1, 0, 0, 0, 1, 1];
        await stream.WriteAsync(invalid);
        try
        {
            Assert.Equal(-1, stream.ReadByte());
        }
        catch (IOException)
        {
            // Reset is acceptable.
        }
        await Task.Delay(100);
        Assert.True(host.GetStatistics().Drops >= 1);
    }

    [Fact]
    public async Task PortConflictProducesFaultedStateAndRecoversAfterStop()
    {
        await using var first = new ModbusServerHost([Device()], new ServerOptions { BindAddress = "127.0.0.1", Port = 0 });
        first.Start();
        int port = first.ListeningPort;

        await using var second = new ModbusServerHost([Device()], new ServerOptions { BindAddress = "127.0.0.1", Port = port });
        StartResult result = second.Start();
        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal(ServerState.Faulted, second.State);

        await second.StopAsync();
        Assert.Equal(ServerState.Stopped, second.State);
    }

    [Fact]
    public async Task TrafficEventsReportOneRequestAndOneResponse()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        var records = new List<TrafficRecord>();
        host.Traffic += (_, record) => { lock (records) records.Add(record); };
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(5, 1, [3, 0, 0, 0, 1]));
        await ReadExactAsync(stream, 11);
        int count = 0;
        for (int i = 0; i < 20; i++)
        {
            lock (records) count = records.Count;
            if (count >= 2) break;
            await Task.Delay(20);
        }
        TrafficRecord[] snapshot;
        lock (records) snapshot = [.. records];
        Assert.Equal(2, snapshot.Length);
        Assert.False(snapshot[0].IsTransmit);
        Assert.Equal("OK", snapshot[0].Result);
        Assert.True(snapshot[1].IsTransmit);
        Assert.Equal("OK", snapshot[1].Result);
        Assert.Equal("0005000000050103021234", snapshot[1].Hex);
    }

    [Fact]
    public async Task UnitMapRoutesMappedIds()
    {
        var options = TcpOptions();
        options = options with
        {
            UnitPolicy = UnitPolicy.Map,
            UnitMap = new Dictionary<byte, byte> { [42] = 1 }
        };
        await using var host = new ModbusServerHost([Device()], options);
        host.Start();
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(9, 42, [3, 0, 0, 0, 1]));
        byte[] response = await ReadExactAsync(stream, 11);
        Assert.Equal("0009000000052A03021234", Convert.ToHexString(response));
    }

    [Fact]
    public async Task StopDisconnectsClientsAndReturnsToStopped()
    {
        var host = new ModbusServerHost([Device()], TcpOptions());
        host.Start();
        using var client = await ConnectAsync(host);
        Assert.Equal(1, host.ConnectedClients);
        await host.StopAsync();
        Assert.Equal(ServerState.Stopped, host.State);
        Assert.Equal(0, host.ConnectedClients);
        await host.DisposeAsync();
    }

    [Fact]
    public async Task ListenOnlyRecordsRequestsWithoutAnswering()
    {
        var traffic = new System.Collections.Concurrent.ConcurrentQueue<TrafficRecord>();
        await using var host = new ModbusServerHost([Device()], new ServerOptions
        {
            BindAddress = "127.0.0.1", Port = 0, ListenOnly = true
        });
        host.Traffic += (_, record) => traffic.Enqueue(record);
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(1, 1, [3, 0, 0, 0, 1]));
        AssertNoData(stream);
        await Task.Delay(100);
        Assert.Contains(traffic, record => !record.IsTransmit && record.Result == "Listen only");
        ServerStatistics stats = host.GetStatistics();
        Assert.Equal(1, stats.Requests);
        Assert.Equal(0, stats.Responses);
    }

    [Fact]
    public async Task ResetStatisticsClearsHostAndRouterCounters()
    {
        await using var host = new ModbusServerHost([Device()], TcpOptions());
        Assert.True(host.Start().Success);
        using var client = await ConnectAsync(host);
        var stream = client.GetStream();
        await stream.WriteAsync(Mbap.Encode(1, 1, [3, 0, 0, 0, 1]));
        _ = await ReadExactAsync(stream, 11);
        Assert.True(host.GetStatistics().Requests > 0);
        host.ResetStatistics();
        ServerStatistics stats = host.GetStatistics();
        Assert.Equal(0, stats.Requests);
        Assert.Equal(0, stats.Responses);
        Assert.Equal(0, host.Router.Counters[Counter.BusMessages]);
    }
}
