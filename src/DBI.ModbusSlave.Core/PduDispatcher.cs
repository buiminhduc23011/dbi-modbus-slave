using System.Buffers.Binary;

namespace DBI.ModbusSlave.Core;

public static class PduDispatcher
{
    public static byte[] Dispatch(SlaveDevice device, ReadOnlySpan<byte> pdu) =>
        Dispatch(device, pdu, FaultRule.Select(device, pdu, Random.Shared));

    internal static byte[] Dispatch(SlaveDevice device, ReadOnlySpan<byte> pdu, FaultRule? fault)
    {
        if (pdu.IsEmpty) return [0x80, 1];
        byte function = pdu[0];
        try
        {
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
            if (fault is not null && string.Equals(fault.Action, "exception", StringComparison.OrdinalIgnoreCase))
                return Error(function, fault.ExceptionCode);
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

    internal static ushort Word(ReadOnlySpan<byte> source) => BinaryPrimitives.ReadUInt16BigEndian(source);
    internal static byte[] Error(byte function, byte code) => [(byte)(function | 0x80), code];
}
