using System.Text.Json;

namespace KeeForgeWin.App;

/// <summary>Per-user files: the recent vault list and encrypted backups. Never passwords or keys.</summary>
public static class AppData
{
    public static string Dir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeeForge-Win");
    public static string Backups => Path.Combine(Dir, "Backups");
    private static string RecentFile => Path.Combine(Dir, "recent.json");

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
