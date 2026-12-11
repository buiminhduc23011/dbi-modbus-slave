using System.Text.Json;

namespace DBI.ModbusSlave.App;

internal static class RecentFiles
{
    private const int Limit = 10;

    private static string FilePath(string scope) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DBI", "Modbus Slave", scope + ".json");

    public static IReadOnlyList<string> Load(string scope = "recent")
    {
        try
        {
            string path = FilePath(scope);
            if (!File.Exists(path)) return [];
            var files = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [];
            return files.Where(File.Exists).Take(Limit).ToArray();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void Add(string path, string scope = "recent")
    {
        var files = Load(scope).Where(item => !string.Equals(item, path, StringComparison.OrdinalIgnoreCase)).ToList();
        files.Insert(0, path);
        Save(files.Take(Limit), scope);
    }

    public static void Clear(string scope = "recent") => Save([], scope);

    private static void Save(IEnumerable<string> files, string scope)
    {
        try
        {
            string path = FilePath(scope);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(files.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Recent files are a convenience; a read-only profile folder must not break the app.
        }
    }
}
