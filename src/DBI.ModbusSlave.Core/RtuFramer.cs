namespace DBI.ModbusSlave.Core;

public enum RtuFrameStatus { NeedMore, Ready, Invalid }

/// <summary>Extracts complete RTU frames from a streaming byte buffer.</summary>
public static class RtuFramer
{
    public const int MaxFrameLength = 256;

    /// <summary>
    /// Determines whether a complete RTU frame starts at the beginning of <paramref name="buffer"/>.
    /// Known function codes use their fixed/variable length; unknown codes are found by scanning for a valid CRC.
    /// </summary>
    public static RtuFrameStatus TryReadFrame(ReadOnlySpan<byte> buffer, out int frameLength)
    {
        frameLength = 0;
        if (buffer.Length < 2) return RtuFrameStatus.NeedMore;
        byte function = buffer[1];
        int total = function switch
        {
            1 or 2 or 3 or 4 or 5 or 6 or 8 => 8,
            7 or 11 or 17 => 4,
            43 => 7,
            15 or 16 => -1,
            22 => 10,
            23 => -1,
            _ => 0
        };
        if (function is 15 or 16)
        {
            if (buffer.Length < 7) return RtuFrameStatus.NeedMore;
            total = 9 + buffer[6];
        }
        else if (function == 23)
        {
            // unit + fc + read start/qty + write start/qty + byte count + data + crc
            if (buffer.Length < 11) return RtuFrameStatus.NeedMore;
            total = 13 + buffer[10];
        }
        if (total == 0)
        {
            int limit = Math.Min(buffer.Length, MaxFrameLength);
            for (int length = 4; length <= limit; length++)
            {
                if (SerialFrame.Crc16(buffer[..length]) != 0) continue;
                frameLength = length;
                return RtuFrameStatus.Ready;
            }
            return buffer.Length >= MaxFrameLength ? RtuFrameStatus.Invalid : RtuFrameStatus.NeedMore;
        }
        if (total > MaxFrameLength) return RtuFrameStatus.Invalid;
        if (buffer.Length < total) return RtuFrameStatus.NeedMore;
        if (SerialFrame.Crc16(buffer[..total]) != 0) return RtuFrameStatus.Invalid;
        frameLength = total;
        return RtuFrameStatus.Ready;
    }
}
