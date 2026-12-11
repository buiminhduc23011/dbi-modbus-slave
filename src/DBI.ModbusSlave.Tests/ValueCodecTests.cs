using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class ValueCodecTests
{
    [Fact]
    public void RoundTripsAllTypesAndOrdersWithScaling()
    {
        foreach (DataType type in Enum.GetValues<DataType>())
        foreach (WordOrder order in Enum.GetValues<WordOrder>())
        {
            decimal raw = type == DataType.Bool ? 1 : type is DataType.Int16 or DataType.Int32 or DataType.Int64 ? -123 : 123;
            var definition = new ValueDefinition(ModbusArea.HoldingRegisters, 0, type, "value", order, 2, 3);
            decimal expected = raw * 2 + 3;
            Assert.Equal(expected, ValueCodec.Decode(definition, ValueCodec.Encode(definition, expected)));
        }
    }

    [Theory]
    [InlineData(WordOrder.ABCD, "0001E240")]
    [InlineData(WordOrder.BADC, "010040E2")]
    [InlineData(WordOrder.CDAB, "E2400001")]
    [InlineData(WordOrder.DCBA, "40E20100")]
    public void WordOrderVectors(WordOrder order, string expected)
    {
        var definition = new ValueDefinition(ModbusArea.HoldingRegisters, 0, DataType.UInt32, "value", order);
        ushort[] words = ValueCodec.Encode(definition, 123456);
        Assert.Equal(expected, string.Concat(words.Select(w => w.ToString("X4"))));
        Assert.Equal(123456m, ValueCodec.Decode(definition, words));
    }

    [Fact]
    public void KnownValuesAndFormats()
    {
        var value = new ValueDefinition(ModbusArea.HoldingRegisters, 0, DataType.Float32, "value");
        Assert.Equal(new ushort[] { 0x4366, 0x8000 }, ValueCodec.Encode(value, 230.5m));
        Assert.Equal(230.5m, ValueCodec.Decode(value, [0x4366, 0x8000]));
        Assert.Equal(-1m, ValueCodec.Decode(value with { Type = DataType.Int16 }, [0xffff]));
        Assert.Equal("-1", ValueCodec.FormatSigned(0xffff));
        Assert.Equal("65535", ValueCodec.FormatUnsigned(0xffff));
        Assert.Equal("00FF", ValueCodec.FormatHex(0xff));
        Assert.Equal("0000000011111111", ValueCodec.FormatBinary(0xff));
        Assert.Equal("AB", ValueCodec.FormatAscii(0x4142));
        Assert.Throws<ArgumentException>(() => ValueCodec.Decode(value, [0]));
    }
}
