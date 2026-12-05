using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeeForgeX.App;

/// <summary>A database in the list. Holds where things are, never passwords or keys.</summary>
public sealed class Database
{
    public string Path { get; set; } = "";
    public string? Name { get; set; }
    public string? KeyFile { get; set; }
    public bool QuickLaunch { get; set; }
    public bool ReadOnly { get; set; }
    public DateTime? Opened { get; set; }

    [JsonIgnore] public string Title => Name ?? System.IO.Path.GetFileNameWithoutExtension(Path);
    [JsonIgnore] public string Place => $"{System.IO.Path.GetFileName(Path)} · On This Computer";
}

public enum SortBy { Title, Created, Modified }

public sealed class Settings
{
    public SortBy Sort { get; set; }
    public bool Descending { get; set; }
    public bool UsageStats { get; set; } = true;
    /// <summary>Seconds; 0 is never.</summary>
    public int AutoLock { get; set; } = 300;
    public int ClearClipboard { get; set; } = 30;
    public bool LockOnSleep { get; set; } = true;
    public bool HideFromCapture { get; set; } = true;
    public string Theme { get; set; } = "System";
}

/// <summary>Per-user files: the database list, the settings and encrypted backups.</summary>
public static class AppData
{
    private sealed class State
    {
        public List<Database> Databases { get; set; } = [];
        public Settings Settings { get; set; } = new();
    }

    private static State? _state;

    public static string Dir { get; set { field = value; _state = null; } } = Locate(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    public static string Backups => Path.Combine(Dir, "Backups");
    private static string StateFile => Path.Combine(Dir, "databases.json");

    public static List<Database> Databases => Current.Databases;
    public static Settings Settings => Current.Settings;

    internal static string Locate(string root)
    {
        // The app was called KeeForge-Win before 0.3.0; keep its list and backups.
        var (dir, old) = (Path.Combine(root, "KeeForge-X"), Path.Combine(root, "KeeForge-Win"));
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return dir;
    }

    private static State Current => _state ??= Read<State>(StateFile)
        // Up to 0.3.0 the list held only paths.
        ?? new State { Databases = (Read<List<string>>(Path.Combine(Dir, "recent.json")) ?? []).Select(p => new Database { Path = p }).ToList() };

    private static T? Read<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static Database Add(string path)
    {
        path = Path.GetFullPath(path);
        var known = Databases.FirstOrDefault(d => string.Equals(d.Path, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        if (known != null) return known;
        Databases.Add(known = new Database { Path = path });
        Save();
        return known;
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // A half-written file would lose the list.
            File.WriteAllText(StateFile + ".tmp", JsonSerializer.Serialize(Current));
            File.Move(StateFile + ".tmp", StateFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
