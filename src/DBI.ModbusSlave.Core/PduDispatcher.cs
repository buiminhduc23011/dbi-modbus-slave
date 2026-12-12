using System.Buffers.Binary;

namespace DBI.ModbusSlave.Core;

public static class PduDispatcher
{
    public static byte[] Dispatch(SlaveDevice device, ReadOnlySpan<byte> pdu) =>
        Dispatch(device, pdu, FaultRule.Select(device, pdu, Random.Shared));

    internal static byte[] Dispatch(SlaveDevice device, ReadOnlySpan<byte> pdu, FaultRule? fault)
    {
        var reply = DispatchCore(device, pdu, fault);
        if (reply[0] < 0x80 && reply[0] is not (8 or 11)) device.RecordCompletedEvent();
        return reply;
    }

    private static byte[] DispatchCore(SlaveDevice device, ReadOnlySpan<byte> pdu, FaultRule? fault)
    {
        if (pdu.IsEmpty) return [0x80, 1];
        byte function = pdu[0];
        try
        {
            if (fault is not null && string.Equals(fault.Action, "exception", StringComparison.OrdinalIgnoreCase))
                return Error(function, fault.ExceptionCode);
            switch (function)
            {
                case 7: return pdu.Length == 1 ? [7, 0] : Error(function, 3);
                case 8:
                    if (pdu.Length != 5) return Error(function, 3);
                    return Word(pdu[1..]) == 0 ? pdu.ToArray() : Error(function, 1);
                case 11:
                    ushort events = device.EventCount;
                    return pdu.Length == 1 ? [11, 0, 0, (byte)(events >> 8), (byte)events] : Error(function, 3);
                case 17: return pdu.Length == 1 ? [17, 2, device.UnitId, 255] : Error(function, 3);
                case 22:
                    if (pdu.Length != 7) return Error(function, 3);
                    return device.MaskWrite(Word(pdu[1..]), Word(pdu[3..]), Word(pdu[5..]))
                        ? pdu.ToArray() : Error(function, 2);
                case 23: return ReadWrite(device, pdu);
                case 43: return Identify(device, pdu);
            }
            bool multi = function is 15 or 16;
            if (function is not (1 or 2 or 3 or 4 or 5 or 6 or 15 or 16)) return Error(function, 1);
            if (multi ? pdu.Length < 6 : pdu.Length != 5) return Error(function, 3);
            int start = Word(pdu[1..]);
            ushort field = Word(pdu[3..]);
            int count = function is 5 or 6 ? 1 : field;
            int max = function switch { 1 or 2 => 2000, 3 or 4 => 125, 15 => 1968, 16 => 123, _ => 1 };
            if (count < 1 || count > max || function == 5 && field is not (0 or 0xff00))
                return Error(function, 3);
            var area = function switch
            {
                1 or 5 or 15 => ModbusArea.Coils,
                2 => ModbusArea.DiscreteInputs,
                4 => ModbusArea.InputRegisters,
                _ => ModbusArea.HoldingRegisters
            };
            bool bits = SlaveDevice.IsBit(area);
            int bytes = bits ? (count + 7) / 8 : count * 2;
            if (multi && (pdu[5] != bytes || pdu.Length != 6 + bytes)) return Error(function, 3);
            if (function <= 4)
            {
                if (!device.TryRead(area, start, count, out var values)) return Error(function, 2);
                var response = new byte[2 + bytes];
                response[0] = function;
                response[1] = (byte)bytes;
                for (int i = 0; i < count; i++)
                {
                    if (bits) response[2 + i / 8] |= (byte)(values[i] << (i % 8));
                    else BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(2 + 2 * i), values[i]);
                }
                return response;
            }
            var write = new ushort[count];
            if (!multi) write[0] = function == 5 ? (ushort)(field >> 15) : field;
            else for (int i = 0; i < count; i++)
                write[i] = bits ? (ushort)((pdu[6 + i / 8] >> (i % 8)) & 1) : Word(pdu[(6 + 2 * i)..]);
            return device.TryWrite(area, start, write) ? pdu[..5].ToArray() : Error(function, 2);
        }
        catch (Exception)
        {
            return Error(function, 4);
        }
    }

    private static byte[] ReadWrite(SlaveDevice device, ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length < 10) return Error(23, 3);
        int readCount = Word(pdu[3..]), writeCount = Word(pdu[7..]);
        if (readCount is < 1 or > 125 || writeCount is < 1 or > 121 ||
            pdu[9] != 2 * writeCount || pdu.Length != 10 + pdu[9]) return Error(23, 3);
        var values = new ushort[writeCount];
        for (int i = 0; i < writeCount; i++) values[i] = Word(pdu[(10 + 2 * i)..]);
        if (!device.WriteThenRead(Word(pdu[5..]), values, Word(pdu[1..]), readCount, out var result))
            return Error(23, 2);
        var reply = new byte[2 + 2 * readCount];
        reply[0] = 23;
        reply[1] = (byte)(2 * readCount);
        for (int i = 0; i < readCount; i++) BinaryPrimitives.WriteUInt16BigEndian(reply.AsSpan(2 + 2 * i), result[i]);
        return reply;
    }

    private static byte[] Identify(SlaveDevice device, ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length < 2 || pdu[1] != 14) return Error(43, 1);
        if (pdu.Length != 4 || pdu[2] is < 1 or > 4) return Error(43, 3);
        byte level = pdu[2], start = pdu[3];
        (byte Id, string Value)[] objects = [(0, "DBI"), (1, "DBI-ModbusSlave"),
            (2, typeof(SlaveDevice).Assembly.GetName().Version!.ToString(3)), (3, "https://dbivn.com/"),
            (4, "DBI Modbus Slave"), (5, device.Name), (6, device.Name), (128, device.Description)];
        int limit = level switch { 1 => 2, 2 => 6, _ => 255 };
        if (!objects.Any(o => o.Id == start && o.Id <= limit)) return Error(43, 2);
        List<byte> reply = [43, 14, level, 0x83, 0, 0, 0];
        foreach (var (id, value) in objects)
        {
            if (id < start || id > limit) continue;
            var bytes = System.Text.Encoding.ASCII.GetBytes(value[..Math.Min(244, value.Length)]);
            if (reply.Count + 2 + bytes.Length > 253)
            {
                reply[4] = 255;
                reply[5] = id;
                break;
            }
            reply[6]++;
            reply.Add(id);
            reply.Add((byte)bytes.Length);
            reply.AddRange(bytes);
            if (level == 4) break;
        }
        return reply.ToArray();
    }

    internal static ushort Word(ReadOnlySpan<byte> source) => BinaryPrimitives.ReadUInt16BigEndian(source);
    internal static byte[] Error(byte function, byte code) => [(byte)(function | 0x80), code];
}
