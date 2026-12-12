namespace DBI.ModbusSlave.Core;

/// <summary>A batch of contiguous bytes, or an idle observation, on a monotonic clock.</summary>
public readonly record struct SerialSample(TimeSpan Timestamp, byte[] Bytes);

public interface ISerialLine : IDisposable
{
    ValueTask<SerialSample> ReadAsync(CancellationToken token);
    ValueTask WriteAndDrainAsync(byte[] bytes, CancellationToken token);
    void SetRts(bool enabled);
}

/// <summary>Collects serial frames using timestamped idle observations and inter-character gaps.</summary>
internal sealed class SerialReceiver(TransportProfile settings, bool ascii)
{
    private readonly List<byte> bytes = [];
    private TimeSpan last;
    private bool invalid;
    private double CharacterMs => 1000.0 * (1 + settings.DataBits + settings.StopBits +
        (settings.Parity.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0 : 1)) / settings.BaudRate;
    private double Gap15 => settings.BaudRate > 19200 ? 0.75 : 1.5 * CharacterMs;
    private double Gap35 => settings.BaudRate > 19200 ? 1.75 : 3.5 * CharacterMs;

    internal IEnumerable<(byte[] Frame, bool Valid)> Receive(SerialSample sample)
    {
        double gap = (sample.Timestamp - last).TotalMilliseconds;
        if (bytes.Count > 0)
        {
            if (gap >= (ascii ? settings.AsciiCharTimeoutMs : Gap35))
            {
                yield return (bytes.ToArray(), !ascii && !invalid);
                bytes.Clear();
                invalid = false;
            }
            else if (!ascii && sample.Bytes.Length > 0 && gap > Gap15) invalid = true;
        }
        if (sample.Bytes.Length == 0) yield break;
        last = sample.Timestamp;
        foreach (byte b in sample.Bytes)
        {
            if (ascii && b == ':') { bytes.Clear(); invalid = false; }
            else if (ascii && bytes.Count == 0) continue;
            if (bytes.Count < (ascii ? 513 : 256)) bytes.Add(b);
            else invalid = true;
            if (ascii && b == 10)
            {
                yield return (bytes.ToArray(), !invalid);
                bytes.Clear();
                invalid = false;
            }
        }
    }
}
