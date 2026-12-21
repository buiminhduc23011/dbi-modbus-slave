using System.Text;
using DBI.ModbusSlave.Core;

namespace DBI.ModbusSlave.App;

internal static class Samples
{
    private const string DemoName = "DBI.ModbusSlave.App.demo-energy-meter.json";

    /// <summary>Showcase profile with simulation and fault rules.</summary>
    public static DeviceProfile LoadDemo()
    {
        DeviceProfile? profile = LoadEmbedded(DemoName);
        return profile ?? CreateBlank("Demo Energy Meter");
    }

    private static DeviceProfile? LoadEmbedded(string name)
    {
        using Stream? stream = typeof(Samples).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ProfileJson.Load(reader.ReadToEnd());
    }

    public static DeviceProfile CreateBlank(string name) => new()
    {
        Name = name,
        Description = "New DBI Modbus Slave profile.",
        Transport = new TransportProfile(),
        Devices =
        [
            new ProfileDevice
            {
                UnitId = 1,
                Name = "Device 1",
                Areas = new Dictionary<string, ProfileArea>
                {
                    ["coils"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 32, Access = AccessMode.ReadWrite }] },
                    ["discreteInputs"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 32, Access = AccessMode.ReadOnly }] },
                    ["holdingRegisters"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 100, Access = AccessMode.ReadWrite }] },
                    ["inputRegisters"] = new() { Blocks = [new ProfileBlock { Start = 0, Length = 100, Access = AccessMode.ReadOnly }] }
                }
            }
        ]
    };
}
