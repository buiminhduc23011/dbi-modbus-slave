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
    public TransportProfile? SerialSettings { get; init; }
    public Func<TransportProfile, ISerialLine>? OpenSerial { get; init; }
    public int? FaultSeed { get; init; }
    public int ResponseDelayMs { get; init; }
    public bool ListenOnly { get; init; }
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

/// <summary>Per-unit counters shown in each slave data window.</summary>
public sealed record UnitStatistics(long Requests, long Exceptions);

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
        7 => "Read Exception Status",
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
    private readonly long[] unitRequests = new long[256];
    private readonly long[] unitExceptions = new long[256];

    private DeviceRouter router;
    private ServerOptions options;
    private ServerState state = ServerState.Stopped;
    private string? lastError;
    private CancellationTokenSource? cts;
    private TcpListener? tcpListener;
    private UdpClient? udpClient;
    private ISerialLine? serialLine;
    private Task? acceptTask;
    private Task? simulationTask;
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
            map: this.options.UnitMap, exceptionOnMiss: this.options.ExceptionOnMiss, faultSeed: this.options.FaultSeed);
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
            map: options.UnitMap, exceptionOnMiss: options.ExceptionOnMiss, faultSeed: options.FaultSeed);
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
                var token = cts.Token;
                if (options.Transport is TransportKind.Rtu or TransportKind.Ascii)
                {
                    var settings = options.SerialSettings ?? new TransportProfile();
                    var line = options.OpenSerial!(settings);
                    serialLine = line;
                    acceptTask = Task.Run(() => RunSerialAsync(line, settings, token));
                }
                else if (options.Transport is TransportKind.Udp or TransportKind.RtuOverUdp)
                {
                    udpClient = new UdpClient(new IPEndPoint(address, options.Port));
                    Volatile.Write(ref listeningPort, ((IPEndPoint)udpClient.Client.LocalEndPoint!).Port);
                    acceptTask = RunUdpLoopAsync(udpClient, token);
                }
                else
                {
                    tcpListener = new TcpListener(address, options.Port);
                    tcpListener.Start(64);
                    Volatile.Write(ref listeningPort, ((IPEndPoint)tcpListener.LocalEndpoint).Port);
                    acceptTask = AcceptLoopAsync(tcpListener, token);
                }
                state = ServerState.Running;
                simulationTask = RunSimulationAsync(cts.Token);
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

    private async Task RunSimulationAsync(CancellationToken token)
    {
        var current = Router;
        var engine = new SimulationEngine(current.Devices);
        var clock = Stopwatch.StartNew();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            if (Router != current)
            {
                current = Router;
                engine = new SimulationEngine(current.Devices);
                clock.Restart();
            }
            if (engine.HasRules) engine.Advance(clock.ElapsedMilliseconds);
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? source;
        Task? accept, simulation;
        lock (lifecycle)
        {
            if (state is ServerState.Stopped or ServerState.Stopping) return;
            state = ServerState.Stopping;
            source = cts;
            simulation = simulationTask;
            simulationTask = null;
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
        if (simulation is not null)
            try { await simulation.ConfigureAwait(false); } catch (OperationCanceledException) { }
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

    /// <summary>Requests and exception replies served for one unit (slave window counters).</summary>
    public UnitStatistics GetUnitStatistics(byte unit) =>
        new(Interlocked.Read(ref unitRequests[unit]), Interlocked.Read(ref unitExceptions[unit]));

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

    public void ResetStatistics()
    {
        Interlocked.Exchange(ref requests, 0);
        Interlocked.Exchange(ref responses, 0);
        Interlocked.Exchange(ref exceptions, 0);
        Interlocked.Exchange(ref drops, 0);
        Interlocked.Exchange(ref bytesIn, 0);
        Interlocked.Exchange(ref bytesOut, 0);
        Interlocked.Exchange(ref latencyMicros, 0);
        for (int i = 0; i < functionRequests.Length; i++)
        {
            Interlocked.Exchange(ref functionRequests[i], 0);
            Interlocked.Exchange(ref functionExceptions[i], 0);
            Interlocked.Exchange(ref unitRequests[i], 0);
            Interlocked.Exchange(ref unitExceptions[i], 0);
        }
        requestTicks.Clear();
        Router.Counters.Reset();
    }

    private static void ValidateOptions(ServerOptions value)
    {
        if (value.Transport is (TransportKind.Rtu or TransportKind.Ascii) && value.OpenSerial is null)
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
        serialLine?.Dispose();
        serialLine = null;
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
            if (await RespondAsync(frame, mbap.Unit, pdu, mbap.Transaction, endpoint,
                    data => stream.WriteAsync(data.AsMemory(), ct), ct).ConfigureAwait(false)) break;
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
                if (await RespondAsync(frame, frame[0], frame[1..^2], null, endpoint,
                        data => stream.WriteAsync(data.AsMemory(), ct), ct).ConfigureAwait(false)) return;
            }
        }
    }

    private async Task<bool> RespondAsync(byte[] frame, byte unit, byte[] pdu, ushort? transaction,
        string endpoint, Func<byte[], ValueTask> send, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        var (function, start, quantity) = DescribeRequest(pdu);
        RecordRequest(frame.Length, unit, function, start, quantity, endpoint);
        if (options.ListenOnly)
        {
            RecordTraffic(false, endpoint, unit, function, start, quantity, "Listen only", frame, ElapsedMs(started));
            return false;
        }
        byte[]? reply = Router.Route(unit, pdu, !transaction.HasValue, out var fault);
        string? action = fault?.Action.ToLowerInvariant();
        bool broadcast = !transaction.HasValue && unit == 0;
        RecordTraffic(false, endpoint, unit, function, start, quantity,
            broadcast ? "Broadcast" : action ?? (reply is null ? "No response" : "OK"), frame, ElapsedMs(started));
        if (reply is null)
        {
            if (!broadcast) Interlocked.Increment(ref drops);
            return false;
        }
        if (options.ResponseDelayMs > 0) await Task.Delay(options.ResponseDelayMs, ct).ConfigureAwait(false);
        if (action == "delay") await Task.Delay(fault!.DelayMs, ct).ConfigureAwait(false);
        byte[] response = transaction.HasValue ? Mbap.Encode(transaction.Value, unit, reply)
            : SerialFrame.Encode(unit, reply, ascii: options.Transport == TransportKind.Ascii);
        if (action == "corrupt") response[^1] ^= 1;
        int copies = action == "duplicate" ? 2 : 1;
        for (int i = 0; i < copies; i++)
        {
            await send(response).ConfigureAwait(false);
            Interlocked.Add(ref bytesOut, response.Length);
            RecordResponse(response.Length, reply, unit, function, start, quantity, response, endpoint, started);
        }
        return action == "disconnect";
    }

    private async Task RunSerialAsync(ISerialLine line, TransportProfile settings, CancellationToken ct)
    {
        bool ascii = options.Transport == TransportKind.Ascii;
        var receiver = new SerialReceiver(settings, ascii);
        var echoes = new Queue<byte[]>();
        TimeSpan observed = default, echoDeadline = default;
        async ValueTask Send(byte[] bytes)
        {
            if (settings.RtsToggle) line.SetRts(true);
            try { await line.WriteAndDrainAsync(bytes, ct).ConfigureAwait(false); }
            finally
            {
                if (settings.RtsToggle)
                    try { line.SetRts(false); } catch (Exception) when (ct.IsCancellationRequested) { }
            }
            if (settings.RemoveEcho)
            {
                echoes.Enqueue(bytes);
                echoDeadline = observed + TimeSpan.FromMilliseconds(25 + 12000.0 * bytes.Length / settings.BaudRate);
            }
        }
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var sample = await line.ReadAsync(ct).ConfigureAwait(false);
                observed = sample.Timestamp;
                if (observed > echoDeadline) echoes.Clear();
                foreach (var (frame, valid) in receiver.Receive(sample))
                {
                    if (echoes.TryPeek(out var echo) && valid && frame.AsSpan().SequenceEqual(echo))
                    {
                        echoes.Dequeue();
                        continue;
                    }
                    echoes.Clear();
                    byte[]? body = valid ? SerialFrame.Decode(frame, ascii) : null;
                    if (body is null)
                    {
                        Router.RecordInvalidFrame();
                        Interlocked.Increment(ref drops);
                        RecordTraffic(false, settings.SerialPort, 0, 0, -1, -1, "Invalid serial frame", frame, 0);
                        continue;
                    }
                    await RespondAsync(frame, body[0], body[1..], null, settings.SerialPort, Send, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            lock (lifecycle)
            {
                if (ct.IsCancellationRequested) return;
                cts?.Cancel();
                CleanupListener();
                lastError = ex.Message;
                state = ServerState.Faulted;
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task RunUdpLoopAsync(UdpClient client, CancellationToken ct)
    {
        var pending = new List<Task>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (pending.Count >= options.MaxClients)
                    await Task.WhenAny(pending).ConfigureAwait(false);
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    if (!pending[i].IsCompleted) continue;
                    await pending[i].ConfigureAwait(false);
                    pending.RemoveAt(i);
                }
                var received = await client.ReceiveAsync(ct).ConfigureAwait(false);
                pending.Add(RespondToDatagramAsync(client, received, ct));
            }
        }
        finally { await Task.WhenAll(pending).ConfigureAwait(false); }
    }

    private async Task RespondToDatagramAsync(UdpClient client, UdpReceiveResult received, CancellationToken ct)
    {
        byte[] frame = received.Buffer;
        string endpoint = received.RemoteEndPoint.ToString();
        async ValueTask Send(byte[] data) =>
            _ = await client.SendAsync(data, received.RemoteEndPoint, ct).ConfigureAwait(false);
        try
        {
            if (options.Transport == TransportKind.RtuOverUdp)
            {
                if (frame.Length is >= 4 and <= RtuFramer.MaxFrameLength && SerialFrame.Crc16(frame) == 0)
                {
                    await RespondAsync(frame, frame[0], frame[1..^2], null, endpoint, Send, ct).ConfigureAwait(false);
                    return;
                }
            }
            else if (frame.Length >= 8 && Mbap.TryParse(frame.AsSpan(0, 7), out var mbap)
                && frame.Length == 7 + mbap.PduLength)
            {
                await RespondAsync(frame, mbap.Unit, frame[7..], mbap.Transaction, endpoint, Send, ct).ConfigureAwait(false);
                return;
            }
            RecordTraffic(false, endpoint, 0, 0, -1, -1, "Invalid frame", frame, 0);
            Interlocked.Increment(ref drops);
        }
        catch (SocketException) { Interlocked.Increment(ref drops); }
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

    private void RecordRequest(int length, byte unit, byte function, int start, int quantity, string endpoint)
    {
        Interlocked.Increment(ref requests);
        Interlocked.Add(ref bytesIn, length);
        requestTicks.Enqueue(Environment.TickCount64);
        Interlocked.Increment(ref functionRequests[function]);
        Interlocked.Increment(ref unitRequests[unit]);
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
            Interlocked.Increment(ref unitExceptions[unit]);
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
