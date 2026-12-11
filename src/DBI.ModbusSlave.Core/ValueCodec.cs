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

    /// <summary>Decodes a register sequence into a scaled engineering value.</summary>
    /// <remarks>Floating-point values are converted to decimal; non-finite and out-of-range values throw.</remarks>
    public static decimal Decode(ValueDefinition definition, ReadOnlySpan<ushort> registers)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (registers.Length != definition.Width) throw new ArgumentException("Register count does not match the value type.", nameof(registers));
        if (definition.Scale == 0) throw new ArgumentException("Scale must not be zero.", nameof(definition));
        ushort[] words = registers.ToArray();
        Reorder(words, definition.WordOrder);
        ulong bits = 0;
        foreach (ushort word in words) bits = (bits << 16) | word;
        decimal raw = definition.Type switch
        {
            DataType.Int16 => unchecked((short)bits),
            DataType.UInt16 => (ushort)bits,
            DataType.Int32 => unchecked((int)bits),
            DataType.UInt32 => (uint)bits,
            DataType.Int64 => unchecked((long)bits),
            DataType.UInt64 => bits,
            DataType.Float32 => (decimal)BitConverter.UInt32BitsToSingle((uint)bits),
            DataType.Float64 => (decimal)BitConverter.UInt64BitsToDouble(bits),
            DataType.Bool when bits <= 1 => bits,
            _ => throw new ArgumentException("Invalid typed register value.", nameof(registers))
        };
        return raw * definition.Scale + definition.Offset;
    }

    public static string FormatSigned(ushort value) => unchecked((short)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string FormatUnsigned(ushort value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string FormatHex(ushort value) => value.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
    public static string FormatBinary(ushort value) => Convert.ToString(value, 2).PadLeft(16, '0');
    public static string FormatAscii(ushort value) => new([(char)(value >> 8), (char)(value & 0xff)]);
    public static string FormatValue(ValueDefinition definition, ReadOnlySpan<ushort> registers) =>
        Decode(definition, registers).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static void Reorder(ushort[] words, WordOrder order)
    {
        if (order is WordOrder.DCBA or WordOrder.CDAB) Array.Reverse(words);
        if (order is WordOrder.DCBA or WordOrder.BADC)
            for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReverseEndianness(words[i]);
    }
}
