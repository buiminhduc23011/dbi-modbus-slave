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
}
