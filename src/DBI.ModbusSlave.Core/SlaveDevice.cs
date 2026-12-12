namespace DBI.ModbusSlave.Core;

public enum ModbusArea { Coils, DiscreteInputs, HoldingRegisters, InputRegisters }
public enum AccessMode { ReadWrite, ReadOnly, WriteOnly }
public enum DataType { Int16, UInt16, Int32, UInt32, Int64, UInt64, Float32, Float64, Bool }
public enum WordOrder { ABCD, DCBA, BADC, CDAB }

public sealed record AreaBlock(ModbusArea Area, int Start, int Length, ushort InitialValue = 0,
    AccessMode Access = AccessMode.ReadWrite, string? FillPattern = null);

public sealed record ValueDefinition(ModbusArea Area, int Address, DataType Type, string Name,
    WordOrder WordOrder = WordOrder.ABCD, decimal Scale = 1, decimal Offset = 0, string Unit = "",
    string Format = "", AccessMode Access = AccessMode.ReadWrite, decimal Initial = 0, string Description = "")
{
    public int Width => Type switch
    {
        DataType.Int64 or DataType.UInt64 or DataType.Float64 => 4,
        DataType.Int32 or DataType.UInt32 or DataType.Float32 => 2,
        _ => 1
    };
}

public sealed record SimulationRule(ModbusArea Area, int Address, string Behavior, int IntervalMs,
    decimal? Min = null, decimal? Max = null, decimal? Amplitude = null, decimal? Offset = null,
    int? PeriodMs = null, decimal? From = null, decimal? To = null, decimal? Step = null,
    bool Loop = true, int? Seed = null, IReadOnlyList<decimal>? Pattern = null);
public sealed record FaultRule(byte FunctionCode, int AddressStart, int AddressEnd, byte ExceptionCode, string Action = "exception",
    decimal Probability = 1, int DelayMs = 0)
{
    internal static FaultRule? Select(SlaveDevice device, ReadOnlySpan<byte> pdu, Random random)
    {
        if (pdu.Length < 3) return null;
        int address = PduDispatcher.Word(pdu[1..]);
        int count = pdu[0] is 1 or 2 or 3 or 4 or 15 or 16 or 23 && pdu.Length >= 5
            ? PduDispatcher.Word(pdu[3..]) : 1;
        foreach (var rule in device.Faults)
        {
            if (rule.FunctionCode != pdu[0] || rule.Probability <= 0) continue;
            bool overlaps = count > 0 && address <= rule.AddressEnd && address + count > rule.AddressStart;
            if (pdu[0] == 23 && pdu.Length >= 9)
            {
                int write = PduDispatcher.Word(pdu[5..]), quantity = PduDispatcher.Word(pdu[7..]);
                overlaps |= quantity > 0 && write <= rule.AddressEnd && write + quantity > rule.AddressStart;
            }
            if (!overlaps) continue;
            if (rule.Probability >= 1) return rule;
            lock (random)
                if (random.NextDouble() < (double)rule.Probability) return rule;
        }
        return null;
    }
}
public sealed record DataChange(ModbusArea Area, int Start, int Count);

public sealed class SlaveDevice
{
    private readonly object sync = new();
    private int eventCount;
    internal ushort EventCount => unchecked((ushort)Volatile.Read(ref eventCount));
    internal void RecordCompletedEvent() => Interlocked.Increment(ref eventCount);
    private readonly Dictionary<ModbusArea, Segment[]> segments;
    private sealed record Segment(AreaBlock Block, ushort[] Data, AccessMode[] Access);
    public byte UnitId { get; }
    public string Name { get; }
    public string Description { get; }
    public bool Enabled { get => enabled; set => enabled = value; }
    private volatile bool enabled;
    public IReadOnlyList<AreaBlock> Areas { get; }
    public IReadOnlyList<ValueDefinition> Values { get; }
    public IReadOnlyList<SimulationRule> Simulation { get; }
    public IReadOnlyList<FaultRule> Faults { get; }
    public string? UnitWarning => UnitId > 247 ? "Unit IDs above 247 are reserved on serial networks." : null;
    public event Action<DataChange>? Changed;

    public SlaveDevice(int unitId, string name, IEnumerable<AreaBlock> areas, bool enabled = true,
        string description = "", IEnumerable<ValueDefinition>? values = null,
        IEnumerable<SimulationRule>? simulation = null, IEnumerable<FaultRule>? faults = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)unitId, 255u);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        UnitId = (byte)unitId;
        Name = name;
        Description = description;
        Enabled = enabled;
        Areas = Array.AsReadOnly(areas.ToArray());
        Values = Array.AsReadOnly(values?.ToArray() ?? []);
        Simulation = Array.AsReadOnly(simulation?.ToArray() ?? []);
        Faults = Array.AsReadOnly(faults?.ToArray() ?? []);
        if (Simulation.Any(rule => rule.IntervalMs < 50))
            throw new ArgumentException("Simulation interval must be at least 50 ms.");
        segments = Areas.GroupBy(b => b.Area).ToDictionary(g => g.Key, g =>
        {
            int end = 0;
            return g.OrderBy(b => b.Start).Select(b =>
            {
                if (b.Start < end || b.Length is < 1 or > 65536 || b.Start > 65536 - b.Length)
                    throw new ArgumentException($"Invalid or overlapping block at {b.Area}[{b.Start}].");
                end = b.Start + b.Length;
                ushort fill = b.FillPattern is null ? b.InitialValue : Convert.ToUInt16(b.FillPattern, 16);
                if (IsBit(b.Area) && fill > 1) throw new ArgumentException("Bit values must be zero or one.");
                return new Segment(b, Enumerable.Repeat(fill, b.Length).ToArray(),
                    Enumerable.Repeat(b.Access, b.Length).ToArray());
            }).ToArray();
        });
        foreach (var group in Values.GroupBy(v => v.Area))
        {
            int end = 0;
            foreach (var value in group.OrderBy(v => v.Address))
            {
                var segment = Find(value.Area, value.Address, value.Width);
                if (segment is null || value.Address < end || value.Scale == 0 ||
                    IsBit(value.Area) && value.Type != DataType.Bool)
                    throw new ArgumentException($"Invalid value at {value.Area}[{value.Address}].");
                end = value.Address + value.Width;
                int index = value.Address - segment.Block.Start;
                ValueCodec.Encode(value, value.Initial).CopyTo(segment.Data, index);
                Array.Fill(segment.Access, value.Access, index, value.Width);
            }
        }
    }

    public static bool IsBit(ModbusArea area) => area is ModbusArea.Coils or ModbusArea.DiscreteInputs;

    private Segment? Find(ModbusArea area, int start, int count) =>
        count is > 0 and <= 65536 && start >= 0 && start <= 65536 - count &&
        segments.TryGetValue(area, out var blocks)
            ? Array.Find(blocks, s => start >= s.Block.Start && start + count <= s.Block.Start + s.Block.Length)
            : null;

    public bool TryRead(ModbusArea area, int start, int count, out ushort[] data, bool local = false)
    {
        data = [];
        var segment = Find(area, start, count);
        if (segment is null) return false;
        int offset = start - segment.Block.Start;
        if (!local && (segment.Block.Access == AccessMode.WriteOnly ||
            Array.IndexOf(segment.Access, AccessMode.WriteOnly, offset, count) >= 0)) return false;
        lock (sync) data = segment.Data.AsSpan(offset, count).ToArray();
        return true;
    }

    public bool TryWrite(ModbusArea area, int start, ReadOnlySpan<ushort> data, bool local = false)
    {
        var segment = Find(area, start, data.Length);
        if (segment is null) return false;
        int offset = start - segment.Block.Start;
        if (!local && (area is ModbusArea.DiscreteInputs or ModbusArea.InputRegisters ||
            segment.Block.Access == AccessMode.ReadOnly ||
            Array.IndexOf(segment.Access, AccessMode.ReadOnly, offset, data.Length) >= 0)) return false;
        if (IsBit(area))
            foreach (ushort bit in data)
                if (bit > 1) return false;
        lock (sync) data.CopyTo(segment.Data.AsSpan(offset));
        Changed?.Invoke(new(area, start, data.Length));
        return true;
    }

    internal bool MaskWrite(int address, ushort andMask, ushort orMask)
    {
        lock (sync)
        {
            if (!TryRead(ModbusArea.HoldingRegisters, address, 1, out var words, local: true)) return false;
            return TryWrite(ModbusArea.HoldingRegisters, address, [(ushort)((words[0] & andMask) | (orMask & ~andMask))]);
        }
    }

    internal bool WriteThenRead(int writeStart, ushort[] values, int readStart, int count, out ushort[] result)
    {
        lock (sync)
        {
            if (!TryRead(ModbusArea.HoldingRegisters, readStart, count, out result) ||
                !TryWrite(ModbusArea.HoldingRegisters, writeStart, values)) return false;
            return TryRead(ModbusArea.HoldingRegisters, readStart, count, out result);
        }
    }

    public ushort[][] Snapshot()
    {
        lock (sync) return Areas.Select(b => Find(b.Area, b.Start, b.Length)!.Data.ToArray()).ToArray();
    }
}
