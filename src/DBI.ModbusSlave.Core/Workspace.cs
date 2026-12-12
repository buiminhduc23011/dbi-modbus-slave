using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DBI.ModbusSlave.Core;

public sealed class WorkspaceFormatException(string message) : Exception(message);

public sealed class WorkspaceDocument
{
    public int SchemaVersion { get; set; } = 1;
    public DeviceProfile Profile { get; set; } = new();
    public List<WorkspaceDeviceData> Devices { get; set; } = [];
    public WorkspaceSelection? Selection { get; set; }
    public List<WorkspaceWindow> Windows { get; set; } = [];
}

/// <summary>Persisted MDI data-window descriptor.</summary>
public sealed class WorkspaceWindow
{
    public int UnitId { get; set; }
    public ModbusArea Area { get; set; }
    public int Start { get; set; }
    public int Quantity { get; set; }
    public string Format { get; set; } = "Auto";
}

public sealed class WorkspaceDeviceData
{
    public int UnitId { get; set; }
    public List<WorkspaceAreaData> Areas { get; set; } = [];
}

public sealed class WorkspaceAreaData
{
    public ModbusArea Area { get; set; }
    public List<WorkspaceBlockData> Blocks { get; set; } = [];
}

public sealed class WorkspaceBlockData
{
    public int Start { get; set; }
    public List<ushort> Values { get; set; } = [];
}

public sealed class WorkspaceSelection
{
    public int UnitId { get; set; }
    public ModbusArea Area { get; set; }
}

/// <summary>Atomic workspace persistence with a single .bak fallback.</summary>
public static class WorkspaceFile
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    public static WorkspaceDocument Capture(DeviceProfile profile, IEnumerable<SlaveDevice> devices,
        int activeUnit, ModbusArea activeArea, IEnumerable<WorkspaceWindow>? windows = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var document = new WorkspaceDocument
        {
            Profile = profile,
            Selection = new WorkspaceSelection { UnitId = activeUnit, Area = activeArea },
            Windows = windows?.ToList() ?? []
        };
        foreach (var device in devices.OrderBy(item => item.UnitId))
        {
            var data = new WorkspaceDeviceData { UnitId = device.UnitId };
            foreach (var block in device.Areas)
            {
                if (!device.TryRead(block.Area, block.Start, block.Length, out ushort[] values, local: true)) continue;
                var area = data.Areas.FirstOrDefault(item => item.Area == block.Area);
                if (area is null)
                {
                    area = new WorkspaceAreaData { Area = block.Area };
                    data.Areas.Add(area);
                }
                area.Blocks.Add(new WorkspaceBlockData { Start = block.Start, Values = [.. values] });
            }
            document.Devices.Add(data);
        }
        return document;
    }

    public static void ApplyData(WorkspaceDocument document, IEnumerable<SlaveDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(document);
        var byUnit = devices.ToDictionary(item => item.UnitId);
        foreach (var data in document.Devices ?? [])
        {
            if (!byUnit.TryGetValue((byte)data.UnitId, out var device))
                throw new WorkspaceFormatException($"Workspace device unit {data.UnitId} is not present in the profile.");
            foreach (var area in data.Areas ?? [])
            {
                foreach (var block in area.Blocks ?? [])
                {
                    if (block.Values is null || block.Values.Count == 0)
                        throw new WorkspaceFormatException($"Workspace unit {data.UnitId} {area.Area}[{block.Start}] has no values.");
                    if (!device.TryWrite(area.Area, block.Start, [.. block.Values], local: true))
                        throw new WorkspaceFormatException(
                            $"Workspace unit {data.UnitId} {area.Area}[{block.Start}] does not fit the profile blocks.");
                }
            }
        }
    }

    public static void Save(string path, WorkspaceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string json = JsonSerializer.Serialize(document, Options);
        string temp = full + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        if (File.Exists(full))
        {
            try
            {
                File.Replace(temp, full, full + ".bak", ignoreMetadataErrors: true);
            }
            catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
            {
                File.Copy(full, full + ".bak", overwrite: true);
                File.Move(temp, full, overwrite: true);
            }
        }
        else
        {
            File.Move(temp, full, overwrite: true);
        }
    }

    public static WorkspaceDocument Load(string path)
    {
        try
        {
            return LoadCore(path);
        }
        catch (Exception primary) when (primary is IOException or UnauthorizedAccessException or JsonException or WorkspaceFormatException or ProfileValidationException)
        {
            string backup = path + ".bak";
            if (File.Exists(backup))
            {
                try { return LoadCore(backup); }
                catch (Exception secondary) when (secondary is IOException or UnauthorizedAccessException or JsonException or WorkspaceFormatException or ProfileValidationException) { }
            }
            throw new WorkspaceFormatException($"Workspace '{path}' is corrupted or unreadable: {primary.Message}");
        }
    }

    private static WorkspaceDocument LoadCore(string path)
    {
        WorkspaceDocument document;
        try
        {
            document = JsonSerializer.Deserialize<WorkspaceDocument>(File.ReadAllText(path, Encoding.UTF8), Options)
                ?? throw new WorkspaceFormatException("Workspace must be a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new WorkspaceFormatException("Invalid workspace JSON: " + ex.Message);
        }
        if (document.SchemaVersion != 1)
            throw new WorkspaceFormatException($"Unsupported workspace schema version {document.SchemaVersion}.");
        if (document.Profile is null)
            throw new WorkspaceFormatException("Workspace profile is missing.");
        ProfileJson.Validate(document.Profile);
        if (document.Devices is null)
            throw new WorkspaceFormatException("Workspace device data is missing.");
        foreach (var data in document.Devices)
        {
            if (data is null || data.UnitId is < 0 or > 255)
                throw new WorkspaceFormatException("Workspace device data has an invalid unit ID.");
            if (data.Areas is null || data.Areas.Any(area => area is null || area.Blocks is null || area.Blocks.Any(block => block is null || block.Values is null)))
                throw new WorkspaceFormatException($"Workspace unit {data.UnitId} has incomplete area data.");
        }
        foreach (var window in document.Windows ?? [])
        {
            if (window is null || window.UnitId is < 0 or > 255 || window.Start < 0 ||
                window.Start > 65535 || window.Quantity < 1 || window.Quantity > 65536)
                throw new WorkspaceFormatException("Workspace contains an invalid data window.");
        }
        return document;
    }
}
