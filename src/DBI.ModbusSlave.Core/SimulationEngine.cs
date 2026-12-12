namespace DBI.ModbusSlave.Core;

/// <summary>Advances simulation rules against elapsed monotonic milliseconds since host start.</summary>
public sealed class SimulationEngine
{
    private readonly Cell[] cells;

    public SimulationEngine(IEnumerable<SlaveDevice> devices)
    {
        cells = devices.SelectMany(d => d.Simulation.Where(r => r.Behavior != "manual")
            .Select(rule => new Cell(d, rule))).ToArray();
    }

    public bool HasRules => cells.Length > 0;

    public void Advance(long elapsedMs)
    {
        foreach (var cell in cells) cell.Advance(elapsedMs);
    }

    private sealed class Cell
    {
        private readonly SlaveDevice device;
        private readonly SimulationRule rule;
        private readonly ValueDefinition definition;
        private readonly Random random;
        private readonly decimal initial;
        private decimal previous;
        private long tick;

        internal Cell(SlaveDevice device, SimulationRule rule)
        {
            this.device = device;
            this.rule = rule;
            random = rule.Seed.HasValue ? new Random(rule.Seed.Value) : Random.Shared;
            definition = device.Values.FirstOrDefault(v => v.Area == rule.Area && v.Address == rule.Address)
                ?? new(rule.Area, rule.Address, SlaveDevice.IsBit(rule.Area) ? DataType.Bool : DataType.UInt16, "");
            initial = definition.Initial;
            if (device.TryRead(rule.Area, rule.Address, definition.Width, out var words, local: true))
            {
                try { initial = ValueCodec.Decode(definition, words); }
                catch (OverflowException) { /* Master may have written a non-finite IEEE value. */ }
            }
            previous = initial;
        }

        internal void Advance(long elapsedMs)
        {
            long due = elapsedMs / rule.IntervalMs;
            if (due <= tick) return;
            // Skip stale samples after a stall. Keep waveform phase anchored to host start.
            tick = due;
            if (!device.Enabled) return;
            try
            {
                decimal value = NextValue();
                var words = ValueCodec.Encode(definition, value);
                if (device.TryWrite(rule.Area, rule.Address, words, local: true)) previous = value;
            }
            catch (Exception ex) when (ex is OverflowException or ArgumentException)
            {
                // An out-of-range engineering sample leaves the last representable value in place.
            }
        }

        private decimal NextValue()
        {
            decimal min = rule.Min ?? (rule.Max.HasValue ? Math.Min(0, rule.Max.Value) : 0);
            decimal max = rule.Max ?? Math.Max(min, definition.Type == DataType.Bool ? 1 : 65535);
            decimal step = Math.Abs(rule.Step ?? 1);
            decimal amplitude = rule.Amplitude ?? 1, offset = rule.Offset ?? 0;
            int period = rule.PeriodMs ?? 1000;
            double phase = (tick * rule.IntervalMs % period) / (double)period;
            switch (rule.Behavior)
            {
                case "constant": return rule.From ?? rule.Offset ?? initial;
                case "increment":
                case "decrement":
                    decimal next = previous + (rule.Behavior == "increment" ? step : -step);
                    if (rule.Loop && next > max) return min;
                    if (rule.Loop && next < min) return max;
                    return Math.Clamp(next, min, max);
                case "random":
                    return definition.Type == DataType.Bool ? random.Next(2) : min + (decimal)random.NextDouble() * (max - min);
                case "ramp":
                    decimal from = rule.From ?? min, to = rule.To ?? max;
                    if (tick == 1 || previous == to && rule.Loop) return from;
                    return from <= to ? Math.Min(to, previous + step) : Math.Max(to, previous - step);
                case "sine": return offset + amplitude * (decimal)Math.Sin(2 * Math.PI * phase);
                case "square": return offset + (phase < 0.5 ? amplitude : -amplitude);
                case "triangle": return offset + amplitude * (decimal)(1 - 4 * Math.Abs(phase - 0.5));
                case "toggle": return previous == 0 ? 1 : 0;
                case "pattern":
                    IReadOnlyList<decimal> pattern = rule.Pattern is { Count: > 0 } ? rule.Pattern : DefaultPattern;
                    long index = rule.Loop ? (tick - 1) % pattern.Count : Math.Min(tick - 1, pattern.Count - 1);
                    return pattern[(int)index];
                default: return previous;
            }
        }

        private static readonly decimal[] DefaultPattern = [0, 1];
    }
}
