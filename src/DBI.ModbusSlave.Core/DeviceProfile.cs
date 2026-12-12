using System.Globalization;
using System.Net;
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
    /// <summary>Start the server when the profile or workspace is opened.</summary>
    public bool AutoStart { get; set; } = true;
    /// <summary>Record traffic but never answer a request (monitor mode).</summary>
    public bool ListenOnly { get; set; }
    public string SerialPort { get; set; } = "COM1";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public string Parity { get; set; } = "none";
    public int StopBits { get; set; } = 1;
    public bool RtsToggle { get; set; }
    public bool RemoveEcho { get; set; }
    public int AsciiCharTimeoutMs { get; set; } = 1000;
    /// <summary>Optional map from requested unit ID to served unit ID, used by the map policy. Keys are decimal unit IDs.</summary>
    public Dictionary<string, int> UnitMap { get; set; } = [];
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
    public List<decimal>? Pattern { get; set; }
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
    public static readonly IReadOnlySet<string> SimulationBehaviors = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "manual", "constant", "increment", "decrement", "random", "ramp", "sine", "square", "triangle", "toggle", "pattern"
    };

    public static readonly IReadOnlySet<string> FaultActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "exception", "delay", "drop", "corrupt", "duplicate", "silent", "disconnect"
    };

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
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.SchemaVersion != 1) throw new ProfileValidationException("$.schemaVersion", "Expected schema version 1.");
        ValidateTransport(profile.Transport ?? throw new ProfileValidationException("$.transport", "Transport must be an object."));
        if (profile.Devices is null) throw new ProfileValidationException("$.devices", "Devices must be an array.");
        var units = new HashSet<int>();
        for (int i = 0; i < profile.Devices.Count; i++)
        {
            ProfileDevice device = profile.Devices[i] ?? throw new ProfileValidationException($"$.devices[{i}]", "Device must be an object.");
            string path = $"$.devices[{i}]";
            if (device.UnitId is < 0 or > 255 || !units.Add(device.UnitId))
                throw new ProfileValidationException(path + ".unitId", "Unit ID must be unique and between 0 and 255.");
            if (string.IsNullOrWhiteSpace(device.Name))
                throw new ProfileValidationException(path + ".name", "Device name is required.");
            var coverage = ValidateAreas(device, path);
            ValidateValues(device, path, coverage);
            ValidateSimulation(device, path, coverage);
            ValidateFaults(device, path);
        }
    }

    private static void ValidateTransport(TransportProfile transport)
    {
        if (!Enum.TryParse<TransportKind>(NormalizeTransport(transport.Type), true, out var kind) || !Enum.IsDefined(kind))
            throw new ProfileValidationException("$.transport.type", $"Unknown transport type '{transport.Type}'.");
        if (transport.Port is < 0 or > 65535)
            throw new ProfileValidationException("$.transport.port", "Port must be between 0 and 65535.");
        if (transport.MaxClients is < 1 or > 256)
            throw new ProfileValidationException("$.transport.maxClients", "Max clients must be between 1 and 256.");
        if (transport.IdleTimeoutMs < 0)
            throw new ProfileValidationException("$.transport.idleTimeoutMs", "Idle timeout must not be negative.");
        if (kind is TransportKind.Rtu or TransportKind.Ascii)
        {
            if (string.IsNullOrWhiteSpace(transport.SerialPort)) throw new ProfileValidationException("$.transport.serialPort", "Port name required.");
            if (transport.BaudRate is < 300 or > 921600) throw new ProfileValidationException("$.transport.baudRate", "Expected 300..921600.");
            if (transport.DataBits is not (7 or 8) || kind == TransportKind.Rtu && transport.DataBits != 8)
                throw new ProfileValidationException("$.transport.dataBits", "RTU requires 8 data bits. ASCII supports 7 or 8.");
            if (transport.Parity?.ToLowerInvariant() is not ("none" or "odd" or "even"))
                throw new ProfileValidationException("$.transport.parity", "Expected none, even or odd.");
            if (transport.StopBits is not (1 or 2)) throw new ProfileValidationException("$.transport.stopBits", "Expected 1 or 2.");
            if (transport.AsciiCharTimeoutMs < 1) throw new ProfileValidationException("$.transport.asciiCharTimeoutMs", "Timeout must be positive.");
        }
        string policy = (transport.UnitIdPolicy ?? "").Replace("-", "").Trim();
        if (!policy.Equals("strict", StringComparison.OrdinalIgnoreCase)
            && !policy.Equals("ignoreUnitId", StringComparison.OrdinalIgnoreCase)
            && !policy.Equals("ignore", StringComparison.OrdinalIgnoreCase)
            && !policy.Equals("map", StringComparison.OrdinalIgnoreCase))
            throw new ProfileValidationException("$.transport.unitIdPolicy", "Unit ID policy must be strict, ignoreUnitId or map.");
        if (policy.Equals("map", StringComparison.OrdinalIgnoreCase))
        {
            if (transport.UnitMap is null)
                throw new ProfileValidationException("$.transport.unitMap", "Unit map must be an object.");
            foreach (var (key, value) in transport.UnitMap)
            {
                if (!byte.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) || value is < 0 or > 255)
                    throw new ProfileValidationException("$.transport.unitMap", $"Invalid unit map entry '{key}'.");
            }
        }
        if (kind is TransportKind.Tcp or TransportKind.Udp or TransportKind.RtuOverTcp or TransportKind.RtuOverUdp)
        {
            string bind = (transport.BindAddress ?? "").Trim();
            if (bind.Length > 0 && bind is not ("*" or "localhost") && !IPAddress.TryParse(bind, out _))
                throw new ProfileValidationException("$.transport.bindAddress", "Bind address must be a valid IP address.");
        }
    }

    private static string NormalizeTransport(string? value) =>
        (value ?? "").Replace("-", "").Replace("_", "").Trim();

    private static Dictionary<ModbusArea, List<(int Start, int End)>> ValidateAreas(ProfileDevice device, string path)
    {
        if (device.Areas is null) throw new ProfileValidationException(path + ".areas", "Areas must be an object.");
        var coverage = new Dictionary<ModbusArea, List<(int Start, int End)>>();
        foreach (var (name, area) in device.Areas)
        {
            string areaPath = path + ".areas." + name;
            if (!Enum.TryParse<ModbusArea>(name, true, out var areaId) || !Enum.IsDefined(areaId))
                throw new ProfileValidationException(areaPath, "Unknown area.");
            if (coverage.ContainsKey(areaId))
                throw new ProfileValidationException(areaPath, "Duplicate area definition.");
            if (area is null) throw new ProfileValidationException(areaPath, "Area must be an object.");
            if (area.Blocks is null) throw new ProfileValidationException(areaPath + ".blocks", "Blocks must be an array.");
            bool bits = SlaveDevice.IsBit(areaId);
            var ranges = new List<(int Start, int End)>();
            for (int j = 0; j < area.Blocks.Count; j++)
            {
                ProfileBlock block = area.Blocks[j] ?? throw new ProfileValidationException($"{areaPath}.blocks[{j}]", "Block must be an object.");
                string blockPath = $"{areaPath}.blocks[{j}]";
                if (block.Start < 0 || block.Length < 1 || block.Length > 65536 || block.Start > 65536 - block.Length)
                    throw new ProfileValidationException(blockPath, "Block is outside the address space or has invalid length.");
                if (!Enum.IsDefined(block.Access))
                    throw new ProfileValidationException(blockPath + ".access", "Unknown access mode.");
                ValidateBlockInitial(block.Initial, bits, blockPath + ".initial");
                ValidateFillPattern(block.FillPattern, bits, blockPath + ".fillPattern");
                int end = block.Start + block.Length;
                if (ranges.Any(r => block.Start < r.End && end > r.Start))
                    throw new ProfileValidationException(blockPath, "Blocks overlap.");
                ranges.Add((block.Start, end));
            }
            coverage[areaId] = ranges;
        }
        return coverage;
    }

    private static void ValidateBlockInitial(JsonElement value, bool bits, string path)
    {
        if (bits)
        {
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal number) && number is 0 or 1) return;
            throw new ProfileValidationException(path, "Bit areas require an initial value of false, true, 0 or 1.");
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal register) ||
            register < 0 || register > 65535 || register != decimal.Truncate(register))
            throw new ProfileValidationException(path, "Register areas require an integer initial value between 0 and 65535.");
    }

    private static void ValidateFillPattern(string? pattern, bool bits, string path)
    {
        if (pattern is null) return;
        if (pattern.Length is 0 or > 4 || !ushort.TryParse(pattern, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort value))
            throw new ProfileValidationException(path, "Fill pattern must be 1 to 4 hexadecimal digits.");
        if (bits && value > 1) throw new ProfileValidationException(path, "Bit fill pattern must be 0 or 1.");
    }

    private static void ValidateValues(ProfileDevice device, string path,
        Dictionary<ModbusArea, List<(int Start, int End)>> coverage)
    {
        if (device.Values is null) throw new ProfileValidationException(path + ".values", "Values must be an array.");
        // Value definitions are unordered: track occupied ranges per area instead of a running end.
        var ranges = new Dictionary<ModbusArea, List<(int Start, int End)>>();
        for (int j = 0; j < device.Values.Count; j++)
        {
            ProfileValue value = device.Values[j] ?? throw new ProfileValidationException($"{path}.values[{j}]", "Value must be an object.");
            string valuePath = $"{path}.values[{j}]";
            bool bits = SlaveDevice.IsBit(value.Area);
            if (!Enum.IsDefined(value.Area)) throw new ProfileValidationException(valuePath + ".area", "Unknown area.");
            if (!Enum.IsDefined(value.Type)) throw new ProfileValidationException(valuePath + ".type", "Unknown data type.");
            if (!Enum.IsDefined(value.WordOrder)) throw new ProfileValidationException(valuePath + ".wordOrder", "Unknown word order.");
            if (!Enum.IsDefined(value.Access)) throw new ProfileValidationException(valuePath + ".access", "Unknown access mode.");
            if (string.IsNullOrWhiteSpace(value.Name)) throw new ProfileValidationException(valuePath + ".name", "Value name is required.");
            if (bits != (value.Type == DataType.Bool))
                throw new ProfileValidationException(valuePath + ".type", bits ? "Bit areas require the bool type." : "Register areas cannot use the bool type.");
            if (value.Scale == 0) throw new ProfileValidationException(valuePath + ".scale", "Scale must not be zero.");
            int width = value.Type switch
            {
                DataType.Int64 or DataType.UInt64 or DataType.Float64 => 4,
                DataType.Int32 or DataType.UInt32 or DataType.Float32 => 2,
                _ => 1
            };
            if (value.Address < 0 || value.Address > 65536 - width || !Covers(coverage, value.Area, value.Address, width))
                throw new ProfileValidationException(valuePath + ".address", "Value must fit inside one declared block.");
            if (!ranges.TryGetValue(value.Area, out var occupied)) ranges[value.Area] = occupied = [];
            int valueEnd = value.Address + width;
            if (occupied.Any(range => value.Address < range.End && valueEnd > range.Start))
                throw new ProfileValidationException(valuePath + ".address", "Values overlap.");
            occupied.Add((value.Address, valueEnd));
            decimal initial = ReadEngineeringInitial(value.Initial, value.Type, valuePath + ".initial");
            var definition = new ValueDefinition(value.Area, value.Address, value.Type, value.Name, value.WordOrder,
                value.Scale, value.Offset, value.Unit, value.Format, value.Access, initial, value.Description);
            try { ValueCodec.Encode(definition, initial); }
            catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidCastException)
            {
                throw new ProfileValidationException(valuePath + ".initial", "Initial value cannot be encoded: " + ex.Message);
            }
        }
    }

    private static void ValidateSimulation(ProfileDevice device, string path,
        Dictionary<ModbusArea, List<(int Start, int End)>> coverage)
    {
        if (device.Simulation is null) throw new ProfileValidationException(path + ".simulation", "Simulation must be an array.");
        for (int j = 0; j < device.Simulation.Count; j++)
        {
            ProfileSimulation rule = device.Simulation[j] ?? throw new ProfileValidationException($"{path}.simulation[{j}]", "Simulation rule must be an object.");
            string rulePath = $"{path}.simulation[{j}]";
            if (!SimulationBehaviors.Contains(rule.Behavior ?? ""))
                throw new ProfileValidationException(rulePath + ".behavior", $"Unknown simulation behavior '{rule.Behavior}'.");
            if (rule.IntervalMs < 50)
                throw new ProfileValidationException(rulePath + ".intervalMs", "Interval must be at least 50 ms.");
            if (rule.Target is null) throw new ProfileValidationException(rulePath + ".target", "Target must be an object.");
            if (!Enum.IsDefined(rule.Target.Area))
                throw new ProfileValidationException(rulePath + ".target.area", "Unknown area.");
            if (!Covers(coverage, rule.Target.Area, rule.Target.Address, 1))
                throw new ProfileValidationException(rulePath + ".target.address", "Target must be inside a declared block.");
            if (rule.Amplitude < 0) throw new ProfileValidationException(rulePath + ".amplitude", "Amplitude must not be negative.");
            if (rule.PeriodMs is < 50) throw new ProfileValidationException(rulePath + ".periodMs", "Period must be at least 50 ms.");
            if (rule.Min.HasValue && rule.Max.HasValue && rule.Min > rule.Max)
                throw new ProfileValidationException(rulePath + ".min", "Minimum must not exceed maximum.");
            if (rule.Step == 0) throw new ProfileValidationException(rulePath + ".step", "Step must not be zero.");
        }
    }

    private static void ValidateFaults(ProfileDevice device, string path)
    {
        if (device.Faults is null) throw new ProfileValidationException(path + ".faults", "Faults must be an array.");
        for (int j = 0; j < device.Faults.Count; j++)
        {
            ProfileFault fault = device.Faults[j] ?? throw new ProfileValidationException($"{path}.faults[{j}]", "Fault rule must be an object.");
            string faultPath = $"{path}.faults[{j}]";
            if (fault.FunctionCode is 0 or > 127)
                throw new ProfileValidationException(faultPath + ".functionCode", "Function code must be between 1 and 127.");
            if (fault.AddressStart is < 0 or > 65535 || fault.AddressEnd is < 0 or > 65535 || fault.AddressEnd < fault.AddressStart)
                throw new ProfileValidationException(faultPath + ".addressStart", "Fault address range is invalid.");
            if (fault.Probability is < 0 or > 1)
                throw new ProfileValidationException(faultPath + ".probability", "Probability must be between 0 and 1.");
            if (!FaultActions.Contains(fault.Action ?? ""))
                throw new ProfileValidationException(faultPath + ".action", $"Unknown fault action '{fault.Action}'.");
            if (fault.ExceptionCode is < 1 or > 7)
                throw new ProfileValidationException(faultPath + ".exceptionCode", "Exception code must be between 1 and 7.");
            if (fault.DelayMs is < 0)
                throw new ProfileValidationException(faultPath + ".delayMs", "Delay must not be negative.");
        }
    }

    private static bool Covers(Dictionary<ModbusArea, List<(int Start, int End)>> coverage,
        ModbusArea area, int start, int count) =>
        count > 0 && coverage.TryGetValue(area, out var ranges) &&
        ranges.Any(r => start >= r.Start && start + count <= r.End);

    internal static decimal ReadEngineeringInitial(JsonElement value, DataType type, string path)
    {
        if (type == DataType.Bool)
        {
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return value.GetBoolean() ? 1 : 0;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal bit) && bit is 0 or 1)
                return bit;
            throw new ProfileValidationException(path, "Bool initial value must be false, true, 0 or 1.");
        }
        if (value.ValueKind == JsonValueKind.Number && type is DataType.Float32 or DataType.Float64)
        {
            double candidate = value.GetDouble();
            if (!double.IsFinite(candidate) || type == DataType.Float32 && !float.IsFinite((float)candidate))
                throw new ProfileValidationException(path, $"Initial value must be finite for {type}.");
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal number))
            throw new ProfileValidationException(path, "Initial value must be a number.");
        return number;
    }

    internal static ushort ReadBlockInitial(JsonElement value, bool bits, string path)
    {
        if (bits)
        {
            if (value.ValueKind == JsonValueKind.True) return 1;
            if (value.ValueKind == JsonValueKind.False) return 0;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal bit) && bit is 0 or 1)
                return (ushort)bit;
            throw new ProfileValidationException(path, "Bit initial value must be false, true, 0 or 1.");
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out decimal register))
            throw new ProfileValidationException(path, "Initial value must be a number.");
        return (ushort)register;
    }
}
