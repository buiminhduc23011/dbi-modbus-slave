using System.Buffers.Binary;

namespace DBI.ModbusSlave.Core;

public static class ValueCodec
{
    public static ushort[] Encode(ValueDefinition definition, decimal engineeringValue)
    {
        decimal raw = (engineeringValue - definition.Offset) / definition.Scale;
        ulong bits = definition.Type switch
        {
            DataType.Float32 => BitConverter.SingleToUInt32Bits((float)raw),
            DataType.Float64 => BitConverter.DoubleToUInt64Bits((double)raw),
            DataType.Int16 => unchecked((ushort)(short)raw),
            DataType.Int32 => unchecked((uint)(int)raw),
            DataType.Int64 => unchecked((ulong)(long)raw),
            DataType.UInt16 => (ushort)raw,
            DataType.UInt32 => (uint)raw,
            DataType.UInt64 => (ulong)raw,
            DataType.Bool when raw is 0 or 1 => (ushort)raw,
            _ => throw new ArgumentException("Invalid typed initial value.")
        };
        var words = new ushort[definition.Width];
        for (int i = words.Length - 1; i >= 0; i--)
        {
            words[i] = (ushort)bits;
            bits >>= 16;
        }
        Reorder(words, definition.WordOrder);
        return words;
    }

    private static void Reorder(ushort[] words, WordOrder order)
    {
        if (order is WordOrder.DCBA or WordOrder.CDAB) Array.Reverse(words);
        if (order is WordOrder.DCBA or WordOrder.BADC)
            for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReverseEndianness(words[i]);
    }
}
