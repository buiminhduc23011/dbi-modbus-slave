using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace DBI.ModbusSlave.Core;

public enum TransportKind { Tcp, Udp, RtuOverTcp, RtuOverUdp, Rtu, Ascii }

public enum ServerState { Stopped, Starting, Running, Stopping, Faulted }

public sealed record ServerOptions
{
    public TransportKind Transport { get; init; } = TransportKind.Tcp;
    public string BindAddress { get; init; } = "0.0.0.0";
    public int Port { get; init; } = 502;
    public int MaxClients { get; init; } = 32;
    public int IdleTimeoutMs { get; init; }
    public bool KeepAlive { get; init; } = true;
    public UnitPolicy UnitPolicy { get; init; } = UnitPolicy.Strict;
    public byte DefaultUnit { get; init; } = 1;
    public bool ExceptionOnMiss { get; init; }
    public int ResponseDelayMs { get; init; }
    public IReadOnlyDictionary<byte, byte>? UnitMap { get; init; }

    public static TransportKind ParseTransport(string? value)
    {
        string normalized = (value ?? "tcp").Replace("-", "").Replace("_", "").Trim().ToLowerInvariant();
        return normalized switch
        {
            "tcp" => TransportKind.Tcp,
            "udp" => TransportKind.Udp,
            "rtuovertcp" => TransportKind.RtuOverTcp,
            "rtuoverudp" => TransportKind.RtuOverUdp,
            "rtu" => TransportKind.Rtu,
            "ascii" => TransportKind.Ascii,
            _ => throw new ArgumentException($"Unknown transport type '{value}'.")
        };
    }

    public static string DisplayName(TransportKind kind) => kind switch
    {
        TransportKind.Tcp => "TCP",
        TransportKind.Udp => "UDP",
        TransportKind.RtuOverTcp => "RTU over TCP",
        TransportKind.RtuOverUdp => "RTU over UDP",
        TransportKind.Rtu => "RTU (serial)",
        _ => "ASCII (serial)"
    };
}

public sealed record StartResult(bool Success, string? Error)
{
    public static StartResult Ok { get; } = new(true, null);
    public static StartResult Failed(string error) => new(false, error);
}

public sealed record ServerStatistics(long Requests, long Responses, long Exceptions, long Drops,
    long BytesIn, long BytesOut, int Clients, double RequestsPerSecond, double AverageLatencyMs);

public sealed record FunctionStatistic(byte Function, string Name, long Requests, long Exceptions);

public sealed record TrafficRecord(DateTimeOffset Timestamp, bool IsTransmit, string Endpoint, byte Unit,
    byte Function, int StartAddress, int Quantity, string Result, byte[] Frame, double LatencyMs)
{
    public string Direction => IsTransmit ? "Tx" : "Rx";
    public string Hex => Convert.ToHexString(Frame);
    public string FunctionText => $"0x{Function:X2} {ModbusFunctions.Name(Function)}".TrimEnd();
}

public static class ModbusFunctions
{
    public static string Name(byte function) => function switch
    {
        1 => "Read Coils",
        2 => "Read Discrete Inputs",
        3 => "Read Holding Registers",
        4 => "Read Input Registers",
        5 => "Write Single Coil",
        6 => "Write Single Register",
        8 => "Diagnostics",
        11 => "Get Comm Event Counter",
        15 => "Write Multiple Coils",
        16 => "Write Multiple Registers",
        17 => "Report Server ID",
        22 => "Mask Write Register",
        23 => "Read/Write Multiple Registers",
        43 => "Read Device Identification",
        _ => ""
    };
}

/// <summary>
/// Owns the Modbus network listener, routing and live statistics. Supports TCP, UDP,
/// RTU-over-TCP and RTU-over-UDP. Serial RTU/ASCII adapters live outside Core.
/// </summary>
public sealed class ModbusServerHost : IAsyncDisposable
{
    private readonly object lifecycle = new();
    private readonly object clientGate = new();
    private readonly HashSet<TcpClient> clients = [];
    private readonly ConcurrentDictionary<long, Task> clientTasks = new();
    private readonly ConcurrentQueue<long> requestTicks = new();
    private readonly long[] functionRequests = new long[256];
    private readonly long[] functionExceptions = new long[256];

    private DeviceRouter router;
    private ServerOptions options;
    private ServerState state = ServerState.Stopped;
    private string? lastError;
    private CancellationTokenSource? cts;
    private TcpListener? tcpListener;
    private UdpClient? udpClient;
    private Task? acceptTask;
    private long nextClientId;
    private int connectedClients;
    private int listeningPort;
    private long requests;
    private long responses;
    private long exceptions;
    private long drops;
    private long bytesIn;
    private long bytesOut;
    private long latencyMicros;

    public ModbusServerHost(IEnumerable<SlaveDevice> devices, ServerOptions? options = null)
    {
        this.options = options ?? new ServerOptions();
        router = new DeviceRouter(devices, this.options.UnitPolicy, this.options.DefaultUnit,
            map: this.options.UnitMap, exceptionOnMiss: this.options.ExceptionOnMiss);
    }

    public ServerOptions Options => options;
    public DeviceRouter Router => Volatile.Read(ref router);
    public ServerState State { get { lock (lifecycle) return state; } }
    public string? LastError { get { lock (lifecycle) return lastError; } }
    public int ListeningPort => Volatile.Read(ref listeningPort);
    public int ConnectedClients => Volatile.Read(ref connectedClients);

    public event EventHandler? StateChanged;
    public event EventHandler<TrafficRecord>? Traffic;

    public void ReplaceDevices(IEnumerable<SlaveDevice> devices)
    {
        var replacement = new DeviceRouter(devices, options.UnitPolicy, options.DefaultUnit,
            map: options.UnitMap, exceptionOnMiss: options.ExceptionOnMiss);
        Interlocked.Exchange(ref router, replacement);
    }

    public StartResult Start()
    {
        lock (lifecycle)
        {
            if (state is ServerState.Running or ServerState.Starting) return StartResult.Ok;
            if (state is ServerState.Stopping) return StartResult.Failed("The server is still stopping; try again.");
            state = ServerState.Starting;
            lastError = null;
            try
            {
                ValidateOptions(options);
                IPAddress address = ResolveBindAddress(options.BindAddress);
                cts = new CancellationTokenSource();
                if (options.Transport is TransportKind.Udp or TransportKind.RtuOverUdp)
                {
                    udpClient = new UdpClient(new IPEndPoint(address, options.Port));
                    Volatile.Write(ref listeningPort, ((IPEndPoint)udpClient.Client.LocalEndPoint!).Port);
                    acceptTask = Task.Run(() => RunUdpLoopAsync(udpClient, cts.Token));
                }
                else
                {
                    tcpListener = new TcpListener(address, options.Port);
                    tcpListener.Start(64);
                    Volatile.Write(ref listeningPort, ((IPEndPoint)tcpListener.LocalEndpoint).Port);
                    acceptTask = Task.Run(() => AcceptLoopAsync(tcpListener, cts.Token));
                }
                state = ServerState.Running;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                CleanupListener();
                try { cts?.Cancel(); } catch (ObjectDisposedException) { }
                cts?.Dispose();
                cts = null;
                acceptTask = null;
                Volatile.Write(ref listeningPort, 0);
                state = ServerState.Faulted;
                StateChanged?.Invoke(this, EventArgs.Empty);
                return StartResult.Failed(ex.Message);
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
            return StartResult.Ok;
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? source;
        Task? accept;
        lock (lifecycle)
        {
            if (state is ServerState.Stopped or ServerState.Stopping) return;
            state = ServerState.Stopping;
            source = cts;
            accept = acceptTask;
            cts = null;
            acceptTask = null;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
        try { source?.Cancel(); } catch (ObjectDisposedException) { }
        CleanupListener();
        TcpClient[] open;
        lock (clientGate)
        {
            open = [.. clients];
            clients.Clear();
        }
        foreach (var client in open)
            try { client.Close(); } catch (ObjectDisposedException) { }
        if (accept is not null)
            try { await accept.ConfigureAwait(false); } catch { /* listener shutdown */ }
        Task[] running = [.. clientTasks.Values];
        if (running.Length > 0)
            try { await Task.WhenAll(running).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { /* timed out */ }
        foreach (var entry in clientTasks)
            if (entry.Value.IsCompleted) clientTasks.TryRemove(entry.Key, out _);
        source?.Dispose();
        lock (lifecycle)
        {
            if (state == ServerState.Stopping)
            {
                state = ServerState.Stopped;
                Volatile.Write(ref listeningPort, 0);
            }
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public ServerStatistics GetStatistics()
    {
        PruneRequestTicks();
        long completed = Interlocked.Read(ref responses);
        double average = completed == 0 ? 0 : Interlocked.Read(ref latencyMicros) / 1000.0 / completed;
        return new(
            Interlocked.Read(ref requests), completed, Interlocked.Read(ref exceptions),
            Interlocked.Read(ref drops), Interlocked.Read(ref bytesIn), Interlocked.Read(ref bytesOut),
            ConnectedClients, requestTicks.Count, average);
    }

    public IReadOnlyList<FunctionStatistic> GetFunctionStatistics()
    {
        var result = new List<FunctionStatistic>();
        for (int i = 0; i < functionRequests.Length; i++)
        {
            long count = Interlocked.Read(ref functionRequests[i]);
            if (count == 0) continue;
            result.Add(new FunctionStatistic((byte)i, ModbusFunctions.Name((byte)i), count,
                Interlocked.Read(ref functionExceptions[i])));
        }
        return result;
    }

    private static void ValidateOptions(ServerOptions value)
    {
        if (value.Transport is TransportKind.Rtu or TransportKind.Ascii)
            throw new NotSupportedException("Serial RTU/ASCII transports are not available in the network server.");
        if (value.Port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(value.Port), "Port must be between 0 and 65535.");
        if (value.MaxClients is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(value.MaxClients), "Max clients must be between 1 and 256.");
        if (value.IdleTimeoutMs < 0) throw new ArgumentOutOfRangeException(nameof(value.IdleTimeoutMs), "Idle timeout must not be negative.");
        if (value.ResponseDelayMs < 0) throw new ArgumentOutOfRangeException(nameof(value.ResponseDelayMs), "Response delay must not be negative.");
    }

    private static IPAddress ResolveBindAddress(string value)
    {
        string text = value.Trim();
        if (text is "" or "*" or "0.0.0.0") return IPAddress.Any;
        if (text.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
        if (IPAddress.TryParse(text, out var address)) return address;
        throw new ArgumentException($"Bind address '{value}' is not a valid IP address.");
    }

    private void CleanupListener()
    {
        try { tcpListener?.Stop(); } catch (ObjectDisposedException) { }
        try { udpClient?.Dispose(); } catch (ObjectDisposedException) { }
        tcpListener = null;
        udpClient = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            string endpoint = "unknown";
            try { endpoint = client.Client.RemoteEndPoint?.ToString() ?? endpoint; } catch (SocketException) { }
            if (Volatile.Read(ref connectedClients) >= options.MaxClients)
            {
                Interlocked.Increment(ref drops);
                client.Dispose();
                continue;
            }
            long id = Interlocked.Increment(ref nextClientId);
            foreach (var entry in clientTasks)
                if (entry.Value.IsCompleted) clientTasks.TryRemove(entry.Key, out _);
            lock (clientGate) clients.Add(client);
            Interlocked.Increment(ref connectedClients);
            var task = Task.Run(() => HandleTcpClientAsync(id, client, endpoint, ct), CancellationToken.None);
            clientTasks[id] = task;
        }
    }

    private async Task HandleTcpClientAsync(long id, TcpClient client, string endpoint, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                if (options.KeepAlive)
                    client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                using NetworkStream stream = client.GetStream();
                if (options.Transport is TransportKind.RtuOverTcp)
                    await RunRtuStreamLoopAsync(stream, endpoint, ct).ConfigureAwait(false);
                else
                    await RunMbapStreamLoopAsync(stream, endpoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (clientGate) clients.Remove(client);
                Interlocked.Decrement(ref connectedClients);
                clientTasks.TryRemove(id, out _);
            }
        }
    }

    private async Task RunMbapStreamLoopAsync(NetworkStream stream, string endpoint, CancellationToken ct)
    {
        byte[] header = new byte[7];
        while (!ct.IsCancellationRequested)
        {
            if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false)) break;
            if (!Mbap.TryParse(header, out Mbap mbap))
            {
                RecordTraffic(false, endpoint, 0, 0, -1, -1, "Invalid MBAP", [.. header], 0);
                Interlocked.Increment(ref drops);
                break;
            }
            byte[] pdu = new byte[mbap.PduLength];
            if (!await ReadExactAsync(stream, pdu, ct).ConfigureAwait(false)) break;
            byte[] frame = new byte[7 + pdu.Length];
            header.CopyTo(frame, 0);
            pdu.CopyTo(frame, 7);
            long started = Stopwatch.GetTimestamp();
            (byte function, int start, int quantity) = DescribeRequest(pdu);
            RecordRequest(frame.Length, function, start, quantity, endpoint);
            if (options.ResponseDelayMs > 0) await Task.Delay(options.ResponseDelayMs, ct).ConfigureAwait(false);
            byte[]? reply = Router.Route(mbap.Unit, pdu);
            if (reply is null)
            {
                RecordTraffic(false, endpoint, mbap.Unit, function, start, quantity,
                    "No response", frame, ElapsedMs(started));
                Interlocked.Increment(ref drops);
                continue;
            }
            RecordTraffic(false, endpoint, mbap.Unit, function, start, quantity,
                "OK", frame, ElapsedMs(started));
            byte[] response = Mbap.Encode(mbap.Transaction, mbap.Unit, reply);
            RecordResponse(response.Length, reply, mbap.Unit, function, start, quantity, response, endpoint, started);
            await stream.WriteAsync(response, ct).ConfigureAwait(false);
            Interlocked.Add(ref bytesOut, response.Length);
        }
    }

    private async Task RunRtuStreamLoopAsync(NetworkStream stream, string endpoint, CancellationToken ct)
    {
        byte[] buffer = new byte[RtuFramer.MaxFrameLength * 2];
        int length = 0;
        byte[] chunk = new byte[512];
        while (!ct.IsCancellationRequested)
        {
            int read = await ReadAsync(stream, chunk, ct).ConfigureAwait(false);
            if (read <= 0) break;
            if (length + read > buffer.Length)
            {
                length = 0;
                Interlocked.Increment(ref drops);
            }
            read = Math.Min(read, buffer.Length - length);
            chunk.AsSpan(0, read).CopyTo(buffer.AsSpan(length));
            length += read;
            while (length > 0)
            {
                RtuFrameStatus status = RtuFramer.TryReadFrame(buffer.AsSpan(0, length), out int frameLength);
                if (status == RtuFrameStatus.NeedMore) break;
                if (status == RtuFrameStatus.Invalid)
                {
                    Interlocked.Increment(ref drops);
                    buffer.AsSpan(1, length - 1).CopyTo(buffer);
                    length--;
                    continue;
                }
                byte[] frame = buffer.AsSpan(0, frameLength).ToArray();
                buffer.AsSpan(frameLength, length - frameLength).CopyTo(buffer);
                length -= frameLength;
                await ProcessRtuFrameAsync(stream, frame, endpoint, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ProcessRtuFrameAsync(NetworkStream stream, byte[] frame, string endpoint, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        byte unit = frame[0];
        byte[] pdu = frame[1..^2];
        (byte function, int start, int quantity) = DescribeRequest(pdu);
        RecordRequest(frame.Length, function, start, quantity, endpoint);
        if (options.ResponseDelayMs > 0) await Task.Delay(options.ResponseDelayMs, ct).ConfigureAwait(false);
        byte[]? reply = Router.Route(unit, pdu, serial: true);
        if (reply is null)
        {
            bool broadcast = unit == 0;
            RecordTraffic(false, endpoint, unit, function, start, quantity,
                broadcast ? "Broadcast" : "No response", frame, ElapsedMs(started));
            if (!broadcast) Interlocked.Increment(ref drops);
            return;
        }
        RecordTraffic(false, endpoint, unit, function, start, quantity, "OK", frame, ElapsedMs(started));
        byte[] response = SerialFrame.Encode(unit, reply, ascii: false);
        RecordResponse(response.Length, reply, unit, function, start, quantity, response, endpoint, started);
        await stream.WriteAsync(response, ct).ConfigureAwait(false);
        Interlocked.Add(ref bytesOut, response.Length);
    }

    private async Task RunUdpLoopAsync(UdpClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try { received = await client.ReceiveAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }
            byte[] datagram = received.Buffer;
            string endpoint = received.RemoteEndPoint.ToString();
            long started = Stopwatch.GetTimestamp();
            byte[]? response = null;
            byte unit;
            (byte function, int start, int quantity) descriptor;
            if (options.Transport is TransportKind.RtuOverUdp)
            {
                if (datagram.Length is < 4 or > RtuFramer.MaxFrameLength || SerialFrame.Crc16(datagram) != 0)
                {
                    RecordTraffic(false, endpoint, 0, 0, -1, -1, "Invalid frame", datagram, 0);
                    Interlocked.Increment(ref drops);
                    continue;
                }
                unit = datagram[0];
                descriptor = DescribeRequest(datagram.AsSpan(1, datagram.Length - 3));
                RecordRequest(datagram.Length, descriptor.function, descriptor.start, descriptor.quantity, endpoint);
                if (options.ResponseDelayMs > 0) await Task.Delay(options.ResponseDelayMs, ct).ConfigureAwait(false);
                byte[]? reply = Router.Route(unit, datagram.AsSpan(1, datagram.Length - 3), serial: true);
                if (reply is null)
                {
                    RecordTraffic(false, endpoint, unit, descriptor.function, descriptor.start, descriptor.quantity,
                        unit == 0 ? "Broadcast" : "No response", datagram, ElapsedMs(started));
                    if (unit != 0) Interlocked.Increment(ref drops);
                    continue;
                }
                RecordTraffic(false, endpoint, unit, descriptor.function, descriptor.start, descriptor.quantity,
                    "OK", datagram, ElapsedMs(started));
                response = SerialFrame.Encode(unit, reply, ascii: false);
                RecordResponse(response.Length, reply, unit, descriptor.function, descriptor.start, descriptor.quantity, response, endpoint, started);
            }
            else
            {
                if (datagram.Length < 8 || !Mbap.TryParse(datagram.AsSpan(0, 7), out Mbap mbap)
                    || datagram.Length != 7 + mbap.PduLength)
                {
                    RecordTraffic(false, endpoint, 0, 0, -1, -1, "Invalid frame", datagram, 0);
                    Interlocked.Increment(ref drops);
                    continue;
                }
                unit = mbap.Unit;
                descriptor = DescribeRequest(datagram.AsSpan(7));
                RecordRequest(datagram.Length, descriptor.function, descriptor.start, descriptor.quantity, endpoint);
                if (options.ResponseDelayMs > 0) await Task.Delay(options.ResponseDelayMs, ct).ConfigureAwait(false);
                byte[]? reply = Router.Route(unit, datagram.AsSpan(7));
                if (reply is null)
                {
                    RecordTraffic(false, endpoint, unit, descriptor.function, descriptor.start, descriptor.quantity,
                        "No response", datagram, ElapsedMs(started));
                    Interlocked.Increment(ref drops);
                    continue;
                }
                RecordTraffic(false, endpoint, unit, descriptor.function, descriptor.start, descriptor.quantity,
                    "OK", datagram, ElapsedMs(started));
                response = Mbap.Encode(mbap.Transaction, unit, reply);
                RecordResponse(response.Length, reply, unit, descriptor.function, descriptor.start, descriptor.quantity, response, endpoint, started);
            }
            try { await client.SendAsync(response, received.RemoteEndPoint, ct).ConfigureAwait(false); }
            catch (SocketException) { Interlocked.Increment(ref drops); }
        }
    }

    private static (byte Function, int Start, int Quantity) DescribeRequest(ReadOnlySpan<byte> pdu)
    {
        if (pdu.IsEmpty) return (0, -1, -1);
        byte function = pdu[0];
        if (pdu.Length < 5) return (function, -1, -1);
        int start = BinaryPrimitives.ReadUInt16BigEndian(pdu[1..]);
        int quantity = function is 5 or 6 ? 1 : BinaryPrimitives.ReadUInt16BigEndian(pdu[3..]);
        return (function, start, quantity);
    }

    private void RecordRequest(int length, byte function, int start, int quantity, string endpoint)
    {
        Interlocked.Increment(ref requests);
        Interlocked.Add(ref bytesIn, length);
        requestTicks.Enqueue(Environment.TickCount64);
        Interlocked.Increment(ref functionRequests[function]);
    }

    private void RecordResponse(int length, byte[] pdu, byte unit, byte function, int start, int quantity,
        byte[] frame, string endpoint, long started)
    {
        Interlocked.Increment(ref responses);
        double latency = ElapsedMs(started);
        Interlocked.Add(ref latencyMicros, (long)(latency * 1000));
        bool isError = pdu.Length > 0 && (pdu[0] & 0x80) != 0;
        string result = "OK";
        if (isError)
        {
            Interlocked.Increment(ref exceptions);
            Interlocked.Increment(ref functionExceptions[function]);
            result = pdu.Length > 1 ? $"Exception 0x{pdu[1]:X2}" : "Exception";
        }
        RecordTraffic(true, endpoint, unit, function, start, quantity, result, frame, latency);
    }

    private void RecordTrafficResult(bool transmit, string endpoint, byte unit, byte function, int start,
        int quantity, string result, byte[] frame, long started) =>
        RecordTraffic(transmit, endpoint, unit, function, start, quantity, result, frame, ElapsedMs(started));

    private void RecordTraffic(bool transmit, string endpoint, byte unit, byte function, int start,
        int quantity, string result, byte[] frame, double latency) =>
        Traffic?.Invoke(this, new TrafficRecord(DateTimeOffset.UtcNow, transmit, endpoint, unit,
            function, start, quantity, result, frame, latency));

    private static double ElapsedMs(long started) =>
        (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;

    private async ValueTask<bool> ReadExactAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await ReadAsync(stream, buffer[offset..], ct).ConfigureAwait(false);
            if (read <= 0) return false;
            offset += read;
        }
        return true;
    }

    private async ValueTask<int> ReadAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        if (options.IdleTimeoutMs <= 0)
            return await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.IdleTimeoutMs);
        return await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
    }

    private void PruneRequestTicks()
    {
        long cutoff = Environment.TickCount64 - 1000;
        while (requestTicks.TryPeek(out long tick) && tick < cutoff)
            requestTicks.TryDequeue(out _);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        cts?.Dispose();
    }
}
