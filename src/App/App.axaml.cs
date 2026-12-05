using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>Keeps track of the open windows, and locks or covers them when the user is away.</summary>
public sealed class App : Application
{
    private static readonly List<Window> Open = [];
    private static SecretClipboard? _clipboard;
    private static DateTime _lastInput = DateTime.UtcNow, _lastTick = DateTime.UtcNow;
    private static int _picking;

    public static IEnumerable<DatabaseWindow> Databases => Open.OfType<DatabaseWindow>();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => Opened(w));
        Window.WindowClosedEvent.AddClassHandler<Window>((w, _) => Open.Remove(w));
        WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>((_, _) => Dispatcher.UIThread.Post(Cover, DispatcherPriority.Background));
        // Tunnelling class handlers also see input in dialogs.
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>((_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel);
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel);
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick()).Start();
        ApplyTheme();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var path = desktop.Args?.FirstOrDefault(File.Exists);
            var first = path != null ? AppData.Add(path) : AppData.Databases.FirstOrDefault(d => d.QuickLaunch && File.Exists(d.Path));
            desktop.MainWindow = first != null ? new DatabaseWindow(first) : new DatabasesWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }

    // --- Windows ---

    public static void ShowDatabases() => Show<DatabasesWindow>(_ => true, () => new DatabasesWindow());
    public static void ShowSettings() => Show<SettingsWindow>(_ => true, () => new SettingsWindow());
    public static void Show(Database d) => Show<DatabaseWindow>(w => w.Database == d, () => new DatabaseWindow(d));

    private static void Show<T>(Func<T, bool> match, Func<T> make) where T : Window
    {
        if (Open.OfType<T>().FirstOrDefault(match) is not { } w) { make().Show(); return; }
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private static void Opened(Window w)
    {
        Open.Add(w);
        HideFromCapture(w);
        if (OperatingSystem.IsWindows() && w is DatabaseWindow)
        {
            if (w.TryGetPlatformHandle()?.Handle is { } h) WTSRegisterSessionNotification(h, 0);
            Win32Properties.AddWndProcHookCallback(w, (nint _, uint message, nint what, nint _, ref bool _) =>
            {
                const uint sessionChange = 0x02B1;
                if (message == sessionChange && what == 7 && AppData.Settings.LockOnSleep) Dispatcher.UIThread.Post(() => _ = LockAll("The screen was locked."));
                return 0;
            });
        }
    }

    public static void Refresh() { foreach (var w in Open.OfType<DatabasesWindow>()) w.Refresh(); }

    // --- Security ---

    private static void Tick()
    {
        var (now, gap) = (DateTime.UtcNow, DateTime.UtcNow - _lastTick);
        _lastTick = now;
        var s = AppData.Settings;
        // The timer only stops for this long while the computer sleeps.
        if (s.LockOnSleep && gap > TimeSpan.FromSeconds(30)) _ = LockAll("The computer was asleep.");
        else if (s.AutoLock > 0 && now - _lastInput > TimeSpan.FromSeconds(s.AutoLock)) _ = LockAll("Locked after a period of inactivity.");
    }

    public static async Task LockAll(string? reason = null)
    {
        foreach (var w in Databases.ToList()) await w.Lock(reason);
    }

    public static async Task Copy(TopLevel from, string text) => await (_clipboard ??= new SecretClipboard(from.Clipboard!)).Copy(text);
    public static async Task ClearClipboard() { if (_clipboard != null) await _clipboard.Clear(); }

    /// <summary>Blurs every window while another app is in front.</summary>
    private static void Cover()
    {
        var away = _picking == 0 && !Open.Any(w => w.IsActive);
        foreach (var w in Open) if (w.Content is Visual v) v.Effect = away ? new BlurEffect { Radius = 28 } : null;
    }

    /// <summary>A system file dialog belongs to this app, so nothing is blurred behind it.</summary>
    public static IDisposable Picking()
    {
        _picking++;
        return new Done();
    }

    private sealed class Done : IDisposable { public void Dispose() { _picking--; Dispatcher.UIThread.Post(Cover, DispatcherPriority.Background); } }

    public static void HideFromCapture() => Open.ForEach(HideFromCapture);

    private static void HideFromCapture(Window w)
    {
        if (OperatingSystem.IsWindows() && w.TryGetPlatformHandle()?.Handle is { } h) SetWindowDisplayAffinity(h, AppData.Settings.HideFromCapture ? 0x11u : 0u);
    }

    public static void ApplyTheme() => Current!.RequestedThemeVariant = AppData.Settings.Theme switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    [DllImport("wtsapi32.dll")] private static extern bool WTSRegisterSessionNotification(nint window, int flags);

    // --- Errors the user can act on ---

    public static bool IsExpected(Exception e) => e is VaultException or IOException or UnauthorizedAccessException;

    public static async Task Try(Visual from, Func<Task> run)
    {
        try { await run(); }
        catch (Exception e) when (IsExpected(e) && TopLevel.GetTopLevel(from) is Window w) { await Dialogs.Tell(w, "That Didn't Work", e.Message); }
    }
}

public static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
