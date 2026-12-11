using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class RegisterMapCsvTests
{
    private static string Sample() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-energy-meter.json"));

    [Fact]
    public void SampleValuesRoundTrip()
    {
        var profile = ProfileJson.Load(Sample());
        ProfileDevice device = profile.Devices[0];
        string csv = RegisterMapCsv.Export(device);
        IReadOnlyList<ProfileValue> imported = RegisterMapCsv.Parse(csv);
        Assert.Equal(device.Values.Count, imported.Count);
        foreach (var original in device.Values)
        {
            var copy = Assert.Single(imported, item => item.Area == original.Area && item.Address == original.Address);
            Assert.Equal(original.Name, copy.Name);
            Assert.Equal(original.Type, copy.Type);
            Assert.Equal(original.WordOrder, copy.WordOrder);
            Assert.Equal(original.Access, copy.Access);
            Assert.Equal(original.Scale, copy.Scale);
            Assert.Equal(original.Offset, copy.Offset);
            Assert.Equal(original.Unit, copy.Unit);
            Assert.Equal(original.Format, copy.Format);
            Assert.Equal(original.Description, copy.Description);
            Assert.Equal(ProfileJson.ReadEngineeringInitial(original.Initial, original.Type, "$"),
                ProfileJson.ReadEngineeringInitial(copy.Initial, copy.Type, "$"));
        }
        var merged = ProfileJson.Load(ProfileJson.Save(profile));
        merged.Devices[0].Values = [.. imported];
        ProfileJson.Validate(merged);
    }

    [Fact]
    public void ExportEscapesCommasQuotesAndNewlines()
    {
        var device = new ProfileDevice
        {
            UnitId = 1,
            Name = "Escapes",
            Areas = new Dictionary<string, ProfileArea>
            {
                ["holdingRegisters"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 10 }] }
            },
            Values =
            [
                new ProfileValue
                {
                    Area = ModbusArea.HoldingRegisters, Address = 0, Name = "Name, \"quoted\"",
                    Type = DataType.Float32, Unit = "V", Description = "Line 1\nLine 2"
                }
            ]
        };
        string csv = RegisterMapCsv.Export(device);
        Assert.Contains("\"Name, \"\"quoted\"\"\"", csv);
        Assert.Contains("\"Line 1\nLine 2\"", csv);
        ProfileValue parsed = Assert.Single(RegisterMapCsv.Parse(csv));
        Assert.Equal("Name, \"quoted\"", parsed.Name);
        Assert.Equal("Line 1\nLine 2", parsed.Description);
    }

    [Theory]
    [InlineData("wrong-header", 1, "header", "area,address,name")]
    [InlineData("bad-area", 2, "area", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nregisters,0,V,uint16,ABCD,readWrite,0,1,0,V,,x")]
    [InlineData("bad-address", 2, "address", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,x,V,uint16,ABCD,readWrite,0,1,0,V,,x")]
    [InlineData("bool-in-register", 2, "type", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,0,V,bool,ABCD,readWrite,0,1,0,V,,x")]
    [InlineData("register-in-bit", 2, "type", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\ncoils,0,C,int16,ABCD,readWrite,1,1,0,,,x")]
    [InlineData("bad-initial", 2, "initial", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,0,V,uint16,ABCD,readWrite,abc,1,0,V,,x")]
    [InlineData("zero-scale", 2, "scale", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,0,V,uint16,ABCD,readWrite,0,0,0,V,,x")]
    [InlineData("bad-row", 2, "row", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,0,V,uint16")]
    [InlineData("unterminated", 2, "row", "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description\r\nholdingRegisters,0,\"V,uint16,ABCD,readWrite,0,1,0,V,,x")]
    public void ErrorsCarryLineAndColumn(string problem, int line, string column, string csv)
    {
        var error = Assert.Throws<CsvFormatException>(() => RegisterMapCsv.Parse(csv));
        Assert.True(error.Line == line, $"{problem}: expected line {line}, got {error.Line}.");
        Assert.True(error.Column == column, $"{problem}: expected column {column}, got {error.Column}.");
        Assert.Contains($"Line {line}, column {column}", error.Message);
    }

    [Fact]
    public void BlankLinesAndMissingOptionalNumbersUseDefaults()
    {
        string csv = RegisterMapCsv.Header + "\r\n\r\nholdingRegisters,2,Plain,uint16,,,7,,,,,\r\n";
        ProfileValue value = Assert.Single(RegisterMapCsv.Parse(csv));
        Assert.Equal(WordOrder.ABCD, value.WordOrder);
        Assert.Equal(AccessMode.ReadWrite, value.Access);
        Assert.Equal(1m, value.Scale);
        Assert.Equal(0m, value.Offset);
        Assert.Equal(7m, ProfileJson.ReadEngineeringInitial(value.Initial, value.Type, "$"));
    }
}
