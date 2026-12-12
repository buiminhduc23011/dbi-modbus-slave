using System.Diagnostics;
using System.IO.Ports;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Serial;

internal sealed class SerialPortLine : ISerialLine
{
    private readonly SerialPort port;
    private readonly Stopwatch clock = Stopwatch.StartNew();

    internal static ServerOptions CreateOptions(TransportProfile transport)
    {
        var map = new Dictionary<byte, byte>();
        foreach (var (key, value) in transport.UnitMap ?? [])
            if (byte.TryParse(key, out byte source) && value is >= 0 and <= 255)
                map[source] = (byte)value;
        string policy = (transport.UnitIdPolicy ?? "strict").Replace("-", "").ToLowerInvariant();
        return new ServerOptions
        {
            Transport = ServerOptions.ParseTransport(transport.Type),
            SerialSettings = transport,
            OpenSerial = settings => new DBI.ModbusSlave.Serial.SerialPortLine(settings),
            BindAddress = transport.BindAddress ?? "0.0.0.0",
            Port = transport.Port,
            MaxClients = transport.MaxClients,
            IdleTimeoutMs = transport.IdleTimeoutMs,
            KeepAlive = transport.KeepAlive,
            ListenOnly = transport.ListenOnly,
            UnitPolicy = policy switch
            {
                "ignoreunitid" or "ignore" => UnitPolicy.IgnoreUnitId,
                "map" => UnitPolicy.Map,
                _ => UnitPolicy.Strict
            },
            UnitMap = map.Count > 0 ? map : null
        };
    }

    public SerialPortLine(TransportProfile settings)
    {
        port = new SerialPort(settings.SerialPort, settings.BaudRate, Enum.Parse<Parity>(settings.Parity, true),
            settings.DataBits, settings.StopBits == 2 ? StopBits.Two : StopBits.One);
        try { port.Open(); }
        catch { port.Dispose(); throw; }
    }

    public ValueTask<SerialSample> ReadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int available = port.BytesToRead;
        if (available == 0)
        {
            // Poll only on the serial worker. Report idle observations to the Core RTU timer.
            Thread.Sleep(1);
            available = port.BytesToRead;
        }
        var timestamp = clock.Elapsed;
        if (available == 0) return ValueTask.FromResult(new SerialSample(timestamp, []));
        var bytes = new byte[Math.Min(1024, available)];
        int read = port.Read(bytes, 0, bytes.Length);
        return ValueTask.FromResult(new SerialSample(timestamp, read == bytes.Length ? bytes : bytes[..read]));
    }

    public async ValueTask WriteAndDrainAsync(byte[] bytes, CancellationToken token)
    {
        await port.BaseStream.WriteAsync(bytes, token).ConfigureAwait(false);
        await port.BaseStream.FlushAsync(token).ConfigureAwait(false);
    }

    public void SetRts(bool enabled) => port.RtsEnable = enabled;
    public void Dispose() => port.Dispose();
}
