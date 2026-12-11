using System.Text.Json;

namespace DBI.ModbusSlave.App;

internal static class RecentFiles
{
    private const int Limit = 10;
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DBI", "Modbus Slave", "recent.json");

    public static IReadOnlyList<string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var files = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? [];
            return files.Where(File.Exists).Take(Limit).ToArray();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void Add(string path)
    {
        var files = Load().Where(item => !string.Equals(item, path, StringComparison.OrdinalIgnoreCase)).ToList();
        files.Insert(0, path);
        Save(files.Take(Limit));
    }

    public static void Clear() => Save([]);

    private static void Save(IEnumerable<string> files)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(files.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Recent files are a convenience; a read-only profile folder must not break the app.
        }
    }
}
