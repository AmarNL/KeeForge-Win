using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeeForgeX.App;
using KeeForgeX.Core;

namespace KeeForgeX.Tests;

/// <summary>Drives the real windows without a display. Set KFW_SHOTS to a folder to keep screenshots.</summary>
public sealed class AppTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kfwui").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<KeeForgeX.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static void Shot(TopLevel w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("KFW_SHOTS") is not { } dir) return;
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static async Task Until(Func<bool> ready)
    {
        for (var i = 0; i < 600 && !ready(); i++) await Task.Delay(50);
        Assert.True(ready());
        Dispatcher.UIThread.RunJobs();
    }

    private static T Get<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Button Named(Visual w, string text) => w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text || (string?)ToolTip.GetTip(b) == text);
    private static void Press(Window w, PhysicalKey key, RawInputModifiers keys) { w.KeyPressQwerty(key, keys); Dispatcher.UIThread.RunJobs(); }
    private static VaultEntry? Find(string path, string title) => Vault.Open(path, "demo", null).Root.AllEntries.FirstOrDefault(e => e.Title == title);

    private static async Task InApp(Func<Task> body)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(AppTests));
        // Returning a value picks the overload that waits for the async body.
        Assert.True(await session.Dispatch(async () => { await body(); return true; }, CancellationToken.None));
    }

    private string Demo()
    {
        AppData.Dir = _dir;
        var path = Path.Combine(_dir, "Personal.kdbx");
        File.Copy(Path.Combine(VaultTests.Fixtures, "demo.kdbx"), path);
        return path;
    }

    private static async Task<DatabaseWindow> Unlocked(string path)
    {
        var w = new DatabaseWindow(AppData.Add(path));
        w.Show();
        Get<TextBox>(w, "MasterBox").Text = "demo";
        await w.Unlock();
        Assert.False(w.Locked);
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    [Fact]
    public void Keeps_data_from_before_the_rename()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "KeeForge-Win", "Backups"));
        Assert.Equal(Path.Combine(_dir, "KeeForge-X"), AppData.Locate(_dir));
        Assert.True(Directory.Exists(Path.Combine(_dir, "KeeForge-X", "Backups")));
        File.WriteAllText(Path.Combine(_dir, "recent.json"), """["/old/a.kdbx"]""");
        AppData.Dir = _dir;
        Assert.Equal("/old/a.kdbx", Assert.Single(AppData.Databases).Path);
    }

    [Fact]
    public Task Unlock_edit_search_copy_and_lock() => InApp(async () =>
    {
        var path = Demo();
        var w = new DatabaseWindow(AppData.Add(path));
        w.Show();
        Shot(w, "1-unlock");
        Get<TextBox>(w, "MasterBox").Text = "wrong";
        await w.Unlock();
        Assert.True(w.Locked);
        Shot(w, "2-wrong");
        Get<TextBox>(w, "MasterBox").Text = "demo";
        await w.Unlock();

        Press(w, PhysicalKey.Digit1, RawInputModifiers.Control);
        var list = Get<ListBox>(w, "Entries");
        Assert.True(list.ItemCount > 0);
        list.SelectedIndex = 0;
        Shot(w, "3-all");

        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        Get<TextBox>(w, "TitleBox").Text = "Headless entry";
        Get<TextBox>(w, "UserBox").Text = "me";
        Get<TextBox>(w, "PasswordBox").Text = "typed-Pass9";
        Get<TextBox>(w, "OtpBox").Text = "jbsw y3dp ehpk 3pxp";
        Get<TextBox>(w, "TagsBox").Text = "one, two";
        Shot(w, "4-editor");
        Click(Get<Button>(w, "SaveButton"));
        await Until(() => Find(path, "Headless entry") != null);
        var saved = Find(path, "Headless entry")!;
        Assert.Equal(("typed-Pass9", "one two"), (saved.Password, string.Join(' ', saved.Tags)));
        Assert.NotNull(saved.Totp);
        await Until(() => Directory.GetFiles(AppData.Backups).Length == 1 && Get<TextBlock>(w, "Status").Text!.StartsWith("Personal"));

        Click(Named(Get<Border>(w, "Detail"), "Show or Hide Password"));
        Shot(w, "5-entry");
        Press(w, PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal("typed-Pass9", await w.Clipboard!.TryGetTextAsync());

        Get<TextBox>(w, "SearchBox").Text = "headless";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, list.ItemCount);
        Shot(w, "6-search");
        Press(w, PhysicalKey.Digit2, RawInputModifiers.Control);
        Shot(w, "7-codes");

        await w.Lock("Locked after a period of inactivity.");
        Assert.Null(await w.Clipboard!.TryGetTextAsync());
        Assert.Equal(0, list.ItemCount);
        Assert.Null(Get<Border>(w, "Detail").Child);
        Shot(w, "8-locked");
        w.Close();
    });

    [Fact]
    public Task Locking_by_itself_keeps_what_was_being_edited() => InApp(async () =>
    {
        var path = Demo();
        var w = await Unlocked(path);
        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        Get<TextBox>(w, "TitleBox").Text = "Half done";
        await w.Lock("Locked after a period of inactivity.");
        Assert.True(w.Locked);
        Assert.NotNull(Find(path, "Half done"));
        w.Close();
    });

    [Fact]
    public Task Merges_with_changes_another_app_saved() => InApp(async () =>
    {
        var path = Demo();
        var w = await Unlocked(path);
        var other = Vault.Open(path, "demo", null);
        other.AddEntry(other.Root, new EntryEdit { Fields = [new Field("Title", "Theirs", false)] });
        other.Save();

        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        Get<TextBox>(w, "TitleBox").Text = "Mine";
        Click(Get<Button>(w, "SaveButton"));
        await Until(() => w.OwnedWindows.Count == 1);
        Shot(w.OwnedWindows[0], "9-conflict");
        Assert.Null(Find(path, "Mine"));
        Click(Named(w.OwnedWindows[0], "Merge Changes"));
        await Until(() => Find(path, "Mine") != null);
        Assert.NotNull(Find(path, "Theirs"));
        await Until(() => Get<TextBlock>(w, "Status").Text!.StartsWith("Personal"));
        await w.Lock("done");
        w.Close();
    });

    [Fact]
    public Task Groups_delete_restore_and_history() => InApp(async () =>
    {
        var path = Demo();
        var w = await Unlocked(path);
        async Task Saved() { await Task.Delay(100); await Until(() => !w.Busy && Get<TextBlock>(w, "Status").Text!.StartsWith("Personal") && w.OwnedWindows.Count == 0); }
        async Task Answer(string button, string? text = null)
        {
            await Until(() => w.OwnedWindows.Count == 1);
            if (text != null) Get<TextBox>(w.OwnedWindows[0], "Value").Text = text;
            Click(Named(w.OwnedWindows[0], button));
            await Saved();
        }
        void Menu(Control at, string item)
        {
            at.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = InputElement.ContextRequestedEvent });
            Dispatcher.UIThread.RunJobs();
            var menu = w.GetVisualDescendants().OfType<MenuItem>().Last(m => m.Header as string == item);
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        var (list, side) = (Get<ListBox>(w, "Entries"), Get<ListBox>(w, "Sidebar"));

        Press(w, PhysicalKey.N, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Answer("Create", "Fresh");
        Assert.Contains(Vault.Open(path, "demo", null).Root.AllGroups, g => g.Name == "Fresh");
        Press(w, PhysicalKey.Digit1, RawInputModifiers.Control);
        var total = list.ItemCount;
        list.SelectedIndex = 0;
        list.SelectedItems!.Add(list.Items[1]);
        Dispatcher.UIThread.RunJobs();
        Shot(w, "16-selection");
        Menu(list, "Move to Group…");
        await Until(() => w.OwnedWindows.Count == 1);
        Shot(w.OwnedWindows[0], "17-groups");
        var groups = w.OwnedWindows[0].GetVisualDescendants().OfType<ListBox>().First();
        groups.SelectedItem = groups.Items.Cast<ListBoxItem>().First(i => ((VaultGroup)i.Tag!).Name == "Fresh");
        Click(Named(w.OwnedWindows[0], "Move"));
        await Saved();
        await Until(() => Vault.Open(path, "demo", null).Root.AllGroups.First(g => g.Name == "Fresh").Entries.Count() == 2);

        // Delete both, then restore them by hand from the Recycle Bin.
        list.SelectedIndex = 0;
        list.SelectedItems!.Add(list.Items[1]);
        Press(w, PhysicalKey.Backspace, RawInputModifiers.Control);
        await Answer("Delete");
        Assert.Equal(total - 2, list.ItemCount);
        side.SelectedItem = side.Items.Cast<ListBoxItem>().Last(i => i.Tag?.ToString()?.Contains("bin") == true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.ItemCount);
        list.SelectedIndex = 0;
        Shot(w, "18-bin");
        Menu(list, "Restore to Group…");
        await Answer("Restore");
        Assert.Equal(1, list.ItemCount);

        // Duplicate, edit twice, then go back to the first version.
        Press(w, PhysicalKey.Digit1, RawInputModifiers.Control);
        list.SelectedIndex = 3;
        Press(w, PhysicalKey.D, RawInputModifiers.Control);
        await Saved();
        Assert.Equal(total, list.ItemCount);
        foreach (var title in new[] { "First", "Second" })
        {
            Press(w, PhysicalKey.E, RawInputModifiers.Control);
            Get<TextBox>(w, "TitleBox").Text = title;
            Press(w, PhysicalKey.S, RawInputModifiers.Control);
            await Saved();
            await Task.Delay(1100); // Versions are told apart by their second.
        }
        Click(Named(w, "2 Earlier Versions"));
        await Until(() => w.OwnedWindows.Count == 1);
        Shot(w.OwnedWindows[0], "19-history");
        Click(Named(w.OwnedWindows[0], "Restore…"));
        await Until(() => w.OwnedWindows[0].OwnedWindows.Count == 1);
        Click(Named(w.OwnedWindows[0].OwnedWindows[0], "Restore"));
        await Saved();
        await Until(() => Find(path, "First") != null && Find(path, "Second") == null);

        Click(Named(w, "Menu"));
        Dispatcher.UIThread.RunJobs();
        Shot(w, "20-menu");
        Press(w, PhysicalKey.Escape, default);
        Click(Named(w, "Show or Hide Sidebar"));
        Shot(w, "21-no-sidebar");
        w.Database.ReadOnly = true;
        w.Refresh();
        Press(w, PhysicalKey.N, RawInputModifiers.Control);
        Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "TitleBox");
        await w.Lock("done");
        w.Close();
    });

    [Fact]
    public Task Other_windows_open() => InApp(async () =>
    {
        var d = AppData.Add(Demo());
        (d.Opened, d.QuickLaunch) = (DateTime.Now.AddDays(-2), true);
        var launcher = new DatabasesWindow();
        launcher.Show();
        Assert.Equal(1, Get<ListBox>(launcher, "Databases").ItemCount);
        Shot(launcher, "10-databases");
        var settings = new SettingsWindow();
        settings.Show();
        Shot(settings, "11-settings");
        settings.Close();

        var w = await Unlocked(d.Path);
        foreach (var (key, name) in new[] { (PhysicalKey.I, "12-database-settings") })
        {
            Press(w, key, RawInputModifiers.Control);
            await Until(() => w.OwnedWindows.Count == 1);
            Shot(w.OwnedWindows[0], name);
            w.OwnedWindows[0].Close();
        }
        _ = Generator.Show(w);
        await Until(() => w.OwnedWindows.Count == 1);
        Shot(w.OwnedWindows[0], "13-generator");
        w.OwnedWindows[0].Close();
        LargeType.Show(w, "hN7!q2-Zx");
        await Until(() => w.OwnedWindows.Count == 1);
        Shot(w.OwnedWindows[0], "14-large");
        w.OwnedWindows[0].Close();

        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        Press(w, PhysicalKey.Digit1, RawInputModifiers.Control);
        Get<ListBox>(w, "Entries").SelectedIndex = 1;
        Shot(w, "15-dark");
        await w.Lock("done");
        w.Close();
        launcher.Close();
    });
}
