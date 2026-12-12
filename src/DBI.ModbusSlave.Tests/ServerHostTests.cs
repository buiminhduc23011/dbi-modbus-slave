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
}
