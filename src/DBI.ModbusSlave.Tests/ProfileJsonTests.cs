using System.Text.Json.Nodes;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.Tests;

public class ProfileJsonTests
{
    private static string Sample() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-energy-meter.json"));
    [Fact]
    public void SampleRoundTrips()
    {
        var profile = ProfileJson.Load(Sample());
        var output = ProfileJson.Save(profile);
        var reloaded = ProfileJson.Load(output);
        Assert.Equal(2, reloaded.Devices.Count);
        Assert.Equal(5m, reloaded.Devices[0].Simulation[0].Amplitude);
        Assert.Equal(3000, reloaded.Devices[0].Faults[1].DelayMs);
        Assert.Equal(123456, reloaded.Devices[0].Values[3].Initial.GetInt32());
        Assert.Equal(JsonNode.Parse(output)!.ToJsonString(), JsonNode.Parse(ProfileJson.Save(reloaded))!.ToJsonString());
    }
    [Theory]
    [InlineData("duplicate")]
    [InlineData("overlap")]
    [InlineData("scale")]
    [InlineData("length")]
    [InlineData("area")]
    public void InvalidProfilesHavePaths(string problem)
    {
        var root = JsonNode.Parse(Sample())!;
        var devices = root["devices"]!.AsArray();
        switch (problem)
        {
            case "duplicate": devices[1]!["unitId"] = 1; break;
            case "overlap": devices[0]!["areas"]!["coils"]!["blocks"]!.AsArray().Add(JsonNode.Parse("{\"start\":1,\"length\":3}")); break;
            case "scale": devices[0]!["values"]![0]!["scale"] = 0; break;
            case "length": devices[0]!["areas"]!["coils"]!["blocks"]![0]!["length"] = 0; break;
            case "area": devices[0]!["areas"]!["unknown"] = JsonNode.Parse("{\"blocks\":[]}"); break;
        }
        var error = Assert.Throws<ProfileValidationException>(() => ProfileJson.Load(root.ToJsonString()));
        Assert.StartsWith("$.devices", error.Path);
    }

    [Theory]
    [InlineData("null-devices", "$.devices")]
    [InlineData("null-areas", "$.devices[0].areas")]
    [InlineData("device-name", "$.devices[0].name")]
    [InlineData("value-outside", "$.devices[0].values[0].address")]
    [InlineData("value-overlap", "$.devices[0].values[1].address")]
    [InlineData("bool-in-register", "$.devices[0].values[0].type")]
    [InlineData("register-in-bit", "$.devices[0].values[4].type")]
    [InlineData("float-initial-overflow", "$.devices[0].values[0].initial")]
    [InlineData("value-initial-overflow", "$.devices[1].values[0].initial")]
    [InlineData("block-initial-range", "$.devices[0].areas.holdingRegisters.blocks[0].initial")]
    [InlineData("bit-initial-range", "$.devices[0].areas.coils.blocks[0].initial")]
    [InlineData("fill-pattern", "$.devices[0].areas.holdingRegisters.blocks[0].fillPattern")]
    [InlineData("simulation-behavior", "$.devices[0].simulation[0].behavior")]
    [InlineData("simulation-target", "$.devices[0].simulation[0].target.address")]
    [InlineData("fault-probability", "$.devices[0].faults[0].probability")]
    [InlineData("fault-range", "$.devices[0].faults[0].addressStart")]
    [InlineData("fault-action", "$.devices[0].faults[0].action")]
    [InlineData("transport-port", "$.transport.port")]
    [InlineData("transport-bind", "$.transport.bindAddress")]
    [InlineData("transport-policy", "$.transport.unitIdPolicy")]
    [InlineData("transport-map", "$.transport.unitMap")]
    [InlineData("schema", "$.schemaVersion")]
    [InlineData("duplicate-area", "$.devices[0].areas.HoldingRegisters")]
    public void NullsRangesAndTargetsAreRejectedWithJsonPaths(string problem, string expectedPath)
    {
        var root = JsonNode.Parse(Sample())!;
        var device = root["devices"]![0]!;
        switch (problem)
        {
            case "null-devices": root["devices"] = null; break;
            case "null-areas": device["areas"] = null; break;
            case "device-name": device["name"] = "  "; break;
            case "value-outside": device["values"]![0]!["address"] = 200; break;
            case "value-overlap": device["values"]![1]!["address"] = 0; break;
            case "bool-in-register": device["values"]![0]!["type"] = "bool"; break;
            case "register-in-bit": device["values"]![4]!["type"] = "int16"; break;
            case "float-initial-overflow": device["values"]![0]!["initial"] = 1e300; break;
            case "value-initial-overflow": root["devices"]![1]!["values"]![0]!["initial"] = 40000; break;
            case "block-initial-range": device["areas"]!["holdingRegisters"]!["blocks"]![0]!["initial"] = 70000; break;
            case "bit-initial-range": device["areas"]!["coils"]!["blocks"]![0]!["initial"] = 2; break;
            case "fill-pattern": device["areas"]!["holdingRegisters"]!["blocks"]![0]!["fillPattern"] = "XYZ"; break;
            case "simulation-behavior": device["simulation"]![0]!["behavior"] = "wobble"; break;
            case "simulation-target": device["simulation"]![0]!["target"]!["address"] = 500; break;
            case "fault-probability": device["faults"]![0]!["probability"] = 1.5; break;
            case "fault-range": device["faults"]![0]!["addressEnd"] = 1; break;
            case "fault-action": device["faults"]![0]!["action"] = "explode"; break;
            case "transport-port": root["transport"]!["port"] = 70000; break;
            case "transport-bind": root["transport"]!["bindAddress"] = "999.1.1.1"; break;
            case "transport-policy": root["transport"]!["unitIdPolicy"] = "roundrobin"; break;
            case "transport-map":
                root["transport"]!["unitIdPolicy"] = "map";
                root["transport"]!["unitMap"] = JsonNode.Parse("{\"x\":1}");
                break;
            case "schema": root["schemaVersion"] = 2; break;
            case "duplicate-area": device["areas"]!["HoldingRegisters"] = JsonNode.Parse("{\"blocks\":[]}"); break;
        }
        var error = Assert.Throws<ProfileValidationException>(() => ProfileJson.Load(root.ToJsonString()));
        Assert.Equal(expectedPath, error.Path);
    }

    [Fact]
    public void FactoryBuildsRuntimeDevicesAndValues()
    {
        var profile = ProfileJson.Load(Sample());
        IReadOnlyList<SlaveDevice> devices = ProfileFactory.CreateDevices(profile);
        Assert.Equal(2, devices.Count);
        SlaveDevice meter = devices[0];
        Assert.Equal(1, meter.UnitId);
        Assert.True(meter.TryRead(ModbusArea.HoldingRegisters, 0, 2, out ushort[] voltage, local: true));
        var definition = new ValueDefinition(ModbusArea.HoldingRegisters, 0, DataType.Float32, "Voltage L1");
        Assert.Equal(230.5m, ValueCodec.Decode(definition, voltage));
        Assert.Equal("sine", meter.Simulation[0].Behavior);
        Assert.Equal((byte)2, meter.Faults[0].ExceptionCode);
        Assert.Equal((byte)4, meter.Faults[1].ExceptionCode);
        Assert.True(devices[1].TryRead(ModbusArea.InputRegisters, 0, 1, out ushort[] process, local: true));
        Assert.Equal(98, unchecked((short)process[0]));
    }

    [Fact]
    public void SavingInvalidProfileFailsValidation()
    {
        var profile = ProfileJson.Load(Sample());
        profile.Devices[0].Values[0].Scale = 0;
        Assert.Throws<ProfileValidationException>(() => ProfileJson.Save(profile));
    }
}
