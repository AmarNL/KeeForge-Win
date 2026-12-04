using System.Text.Json;

namespace KeeForgeX.App;

/// <summary>Per-user files: the recent vault list and encrypted backups. Never passwords or keys.</summary>
public static class AppData
{
    public static string Dir { get; set; } = Locate(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    public static string Backups => Path.Combine(Dir, "Backups");
    private static string RecentFile => Path.Combine(Dir, "recent.json");

    internal static string Locate(string root)
    {
        // The app was called KeeForge-Win before 0.3.0; keep its recent list and backups.
        var (dir, old) = (Path.Combine(root, "KeeForge-X"), Path.Combine(root, "KeeForge-Win"));
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return dir;
    }

    public static List<string> Recent()
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentFile)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public static void AddRecent(string path)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(RecentFile, JsonSerializer.Serialize(Recent().Where(p => p != path).Prepend(path).Take(8)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
