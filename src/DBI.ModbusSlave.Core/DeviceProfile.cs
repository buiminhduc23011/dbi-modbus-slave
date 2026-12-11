using System.Text.Json;
using System.Text.Json.Serialization;

namespace DBI.ModbusSlave.Core;

public sealed class DeviceProfile
{
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public TransportProfile Transport { get; set; } = new();
    public List<ProfileDevice> Devices { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class TransportProfile
{
    public string Type { get; set; } = "tcp";
    public string BindAddress { get; set; } = "0.0.0.0";
    public int Port { get; set; } = 502;
    public int MaxClients { get; set; } = 32;
    public string UnitIdPolicy { get; set; } = "strict";
    public bool KeepAlive { get; set; } = true;
    public int IdleTimeoutMs { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class ProfileDevice
{
    public int UnitId { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string Description { get; set; } = "";
    public Dictionary<string, ProfileArea> Areas { get; set; } = [];
    public List<ProfileValue> Values { get; set; } = [];
    public List<ProfileSimulation> Simulation { get; set; } = [];
    public List<ProfileFault> Faults { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileArea
{
    public List<ProfileBlock> Blocks { get; set; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileBlock
{
    public int Start { get; set; }
    public int Length { get; set; }
    public JsonElement Initial { get; set; } = JsonSerializer.SerializeToElement(0);
    public AccessMode Access { get; set; } = AccessMode.ReadWrite;
    public string? FillPattern { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileValue
{
    public ModbusArea Area { get; set; }
    public int Address { get; set; }
    public string Name { get; set; } = "";
    public DataType Type { get; set; }
    public WordOrder WordOrder { get; set; }
    public AccessMode Access { get; set; } = AccessMode.ReadWrite;
    public JsonElement Initial { get; set; } = JsonSerializer.SerializeToElement(0);
    public decimal Scale { get; set; } = 1;
    public decimal Offset { get; set; }
    public string Unit { get; set; } = "";
    public string Format { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileTarget
{
    public ModbusArea Area { get; set; }
    public int Address { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileSimulation
{
    public ProfileTarget Target { get; set; } = new();
    public string Behavior { get; set; } = "manual";
    public int IntervalMs { get; set; } = 1000;
    public decimal? Amplitude { get; set; }
    public decimal? Offset { get; set; }
    public int? PeriodMs { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public int? Seed { get; set; }
    public decimal? From { get; set; }
    public decimal? To { get; set; }
    public decimal? Step { get; set; }
    public bool? Loop { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
public sealed class ProfileFault
{
    public byte FunctionCode { get; set; }
    public int AddressStart { get; set; }
    public int AddressEnd { get; set; }
    public decimal Probability { get; set; } = 1;
    public string Action { get; set; } = "exception";
    public byte? ExceptionCode { get; set; }
    public int? DelayMs { get; set; }
    public string Description { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class ProfileValidationException(string path, string message) : Exception($"{path}: {message}")
{
    public string Path { get; } = path;
}

public static class ProfileJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();
    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
    public static DeviceProfile Load(string json)
    {
        DeviceProfile profile;
        try { profile = JsonSerializer.Deserialize<DeviceProfile>(json, Options) ?? throw new ProfileValidationException("$", "Profile must be an object."); }
        catch (JsonException ex) { throw new ProfileValidationException(ex.Path ?? "$", ex.Message); }
        Validate(profile);
        return profile;
    }
    public static string Save(DeviceProfile profile)
    {
        Validate(profile);
        return JsonSerializer.Serialize(profile, Options);
    }
    public static void Validate(DeviceProfile profile)
    {
        if (profile.SchemaVersion != 1) throw new ProfileValidationException("$.schemaVersion", "Expected schema version 1.");
        var units = new HashSet<int>();
        for (int i = 0; i < profile.Devices.Count; i++)
        {
            ProfileDevice device = profile.Devices[i];
            string path = $"$.devices[{i}]";
            if (device.UnitId is < 0 or > 255 || !units.Add(device.UnitId)) throw new ProfileValidationException(path + ".unitId", "Unit ID must be unique and between 0 and 255.");
            foreach (var (name, area) in device.Areas)
            {
                string areaPath = path + ".areas." + name;
                if (!Enum.TryParse<ModbusArea>(name, true, out var areaId) || !Enum.IsDefined(areaId)) throw new ProfileValidationException(areaPath, "Unknown area.");
                var ranges = new List<(int Start, int End)>();
                for (int j = 0; j < area.Blocks.Count; j++)
                {
                    var block = area.Blocks[j];
                    string blockPath = $"{areaPath}.blocks[{j}]";
                    if (block.Start < 0 || block.Length < 1 || block.Length > 65536 || block.Start > 65536 - block.Length) throw new ProfileValidationException(blockPath, "Block is outside the address space or has invalid length.");
                    int end = block.Start + block.Length;
                    if (ranges.Any(r => block.Start < r.End && end > r.Start)) throw new ProfileValidationException(blockPath, "Blocks overlap.");
                    ranges.Add((block.Start, end));
                }
            }
            for (int j = 0; j < device.Values.Count; j++)
                if (device.Values[j].Scale == 0) throw new ProfileValidationException($"{path}.values[{j}].scale", "Scale must not be zero.");
            for (int j = 0; j < device.Simulation.Count; j++)
                if (device.Simulation[j].IntervalMs < 50) throw new ProfileValidationException($"{path}.simulation[{j}].intervalMs", "Interval must be at least 50 ms.");
        }
    }
}
