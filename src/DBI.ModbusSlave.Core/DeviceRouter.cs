namespace DBI.ModbusSlave.Core;

public enum UnitPolicy { Strict, IgnoreUnitId, Map }
public enum Counter { BusMessages, CommunicationErrors, Exceptions, ServerMessages, NoResponse, Nak, Busy, Overrun }
public sealed class Counters
{
    private readonly long[] counts = new long[Enum.GetValues<Counter>().Length];
    public long this[Counter counter] => Interlocked.Read(ref counts[(int)counter]);
    internal void Increment(Counter counter) => Interlocked.Increment(ref counts[(int)counter]);
    public void Reset()
    {
        for (int i = 0; i < counts.Length; i++) Interlocked.Exchange(ref counts[i], 0);
    }
}

public sealed class DeviceRouter
{
    private readonly Random random;
    private Dictionary<byte, SlaveDevice> devices = [];
    private readonly Dictionary<byte, byte> map;
    public Counters Counters { get; } = new();
    public UnitPolicy Policy { get; }
    public byte DefaultUnit { get; }
    public bool ExceptionOnMiss { get; }

    public DeviceRouter(IEnumerable<SlaveDevice> devices, UnitPolicy policy = UnitPolicy.Strict,
        byte defaultUnit = 1, IReadOnlyDictionary<byte, byte>? map = null, bool exceptionOnMiss = false, int? faultSeed = null)
    {
        random = faultSeed.HasValue ? new Random(faultSeed.Value) : Random.Shared;
        ReplaceDevices(devices);
        Policy = policy;
        DefaultUnit = defaultUnit;
        this.map = map is null ? [] : new(map);
        ExceptionOnMiss = exceptionOnMiss;
    }

    internal IEnumerable<SlaveDevice> Devices => Volatile.Read(ref devices).Values;

    public void ReplaceDevices(IEnumerable<SlaveDevice> updated) =>
        Volatile.Write(ref devices, updated.ToDictionary(d => d.UnitId));

    public void RecordInvalidFrame()
    {
        Counters.Increment(Counter.BusMessages);
        Counters.Increment(Counter.CommunicationErrors);
        Counters.Increment(Counter.NoResponse);
    }

    public byte[]? Route(byte unit, ReadOnlySpan<byte> pdu, bool serial = false) =>
        Route(unit, pdu, serial, out _);

    internal byte[]? Route(byte unit, ReadOnlySpan<byte> pdu, bool serial, out FaultRule? fault)
    {
        fault = null;
        var snapshot = Volatile.Read(ref devices);
        Counters.Increment(Counter.BusMessages);
        if (serial && unit == 0)
        {
            if (!pdu.IsEmpty && pdu[0] is 5 or 6 or 15 or 16)
                foreach (var target in snapshot.Values.Where(d => d.Enabled))
                {
                    Counters.Increment(Counter.ServerMessages);
                    PduDispatcher.Dispatch(target, pdu);
                }
            Counters.Increment(Counter.NoResponse);
            return null;
        }
        int targetId = serial ? unit : Policy switch
        {
            UnitPolicy.IgnoreUnitId => DefaultUnit,
            UnitPolicy.Map => map.TryGetValue(unit, out byte mapped) ? mapped : -1,
            _ => unit
        };
        byte[] reply;
        if (targetId >= 0 && snapshot.TryGetValue((byte)targetId, out var device) && device.Enabled)
        {
            Counters.Increment(Counter.ServerMessages);
            fault = FaultRule.Select(device, pdu, random);
            if (fault?.Action.Equals("silent", StringComparison.OrdinalIgnoreCase) == true)
            {
                Counters.Increment(Counter.NoResponse);
                return null;
            }
            reply = PduDispatcher.Dispatch(device, pdu, fault);
            if (fault?.Action.Equals("drop", StringComparison.OrdinalIgnoreCase) == true)
            {
                Counters.Increment(Counter.NoResponse);
                return null;
            }
        }
        else if (!serial && (unit == 0 || ExceptionOnMiss))
            reply = PduDispatcher.Error(pdu.IsEmpty ? (byte)0 : pdu[0], 0x0b);
        else
        {
            Counters.Increment(Counter.NoResponse);
            return null;
        }
        if ((reply[0] & 0x80) != 0)
        {
            Counters.Increment(Counter.Exceptions);
            if (reply[1] == 6) Counters.Increment(Counter.Busy);
            if (reply[1] == 7) Counters.Increment(Counter.Nak);
        }
        return reply;
    }
}
