using System.Buffers.Binary;
using System.Text;

namespace DBI.ModbusSlave.Core;

public readonly record struct Mbap(ushort Transaction, byte Unit, int PduLength)
{
    public static bool TryParse(ReadOnlySpan<byte> header, out Mbap result)
    {
        result = default;
        if (header.Length != 7 || PduDispatcher.Word(header[2..]) != 0) return false;
        int length = PduDispatcher.Word(header[4..]);
        if (length is < 2 or > 254) return false;
        result = new(PduDispatcher.Word(header), header[6], length - 1);
        return true;
    }

    public static byte[] Encode(ushort transaction, byte unit, ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length is < 1 or > 253) throw new ArgumentOutOfRangeException(nameof(pdu));
        var frame = new byte[7 + pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(frame, transaction);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(pdu.Length + 1));
        frame[6] = unit;
        pdu.CopyTo(frame.AsSpan(7));
        return frame;
    }
}

public static class SerialFrame
{
    public static ushort Crc16(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xffff;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (ushort)((crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xa001));
        }
        return crc;
    }

    public static byte Lrc(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte b in bytes) sum += b;
        return unchecked((byte)-sum);
    }

    public static byte[] Encode(byte unit, ReadOnlySpan<byte> pdu, bool ascii)
    {
        if (pdu.Length is < 1 or > 253) throw new ArgumentOutOfRangeException(nameof(pdu));
        byte[] frame = new byte[pdu.Length + (ascii ? 2 : 3)];
        frame[0] = unit;
        pdu.CopyTo(frame.AsSpan(1));
        if (ascii)
        {
            frame[^1] = Lrc(frame.AsSpan(..^1));
            return Encoding.ASCII.GetBytes(":" + Convert.ToHexString(frame) + "\r\n");
        }
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(frame.Length - 2), Crc16(frame.AsSpan(..^2)));
        return frame;
    }

    public static byte[]? Process(DeviceRouter router, ReadOnlySpan<byte> frame, bool ascii)
    {
        var body = Decode(frame, ascii);
        if (body is null) { router.RecordInvalidFrame(); return null; }
        return Respond(router, body, ascii);
    }

    internal static byte[]? Decode(ReadOnlySpan<byte> frame, bool ascii)
    {
        if (ascii)
        {
            if (frame.Length is >= 9 and <= 513 && frame[0] == ':' && frame[^2..].SequenceEqual("\r\n"u8))
            {
                try
                {
                    byte[] decoded = Convert.FromHexString(Encoding.ASCII.GetString(frame[1..^2]));
                    if (Lrc(decoded) == 0) return decoded[..^1];
                }
                catch (FormatException) { /* Invalid hexadecimal frame. */ }
            }
        }
        else if (frame.Length is >= 4 and <= 256 && Crc16(frame) == 0)
            return frame[..^2].ToArray();
        return null;
    }

    private static byte[]? Respond(DeviceRouter router, ReadOnlySpan<byte> body, bool ascii)
    {
        var response = router.Route(body[0], body[1..], serial: true);
        return response is null ? null : Encode(body[0], response, ascii);
    }
}
