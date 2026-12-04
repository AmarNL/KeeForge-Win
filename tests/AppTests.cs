using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeeForgeX.App;
using KeeForgeX.Core;

namespace KeeForgeX.Tests;

/// <summary>Drives the real window without a display. Set KFW_SHOTS to a folder to keep screenshots.</summary>
public sealed class AppTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kfwui").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<KeeForgeX.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static void Shot(TopLevel w, string name)
    {
        if (Environment.GetEnvironmentVariable("KFW_SHOTS") is not { } dir) return;
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static async Task Until(Func<bool> ready)
    {
        for (var i = 0; i < 600 && !ready(); i++) await Task.Delay(50);
        Assert.True(ready());
        Dispatcher.UIThread.RunJobs();
    }

    private static T Get<T>(Control w, string name) where T : Control => w.FindControl<T>(name) ?? throw new Exception(name);
    private static void Click(Control w, string name) => Get<Button>(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public void Keeps_data_from_before_the_rename()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "KeeForge-Win", "Backups"));
        Assert.Equal(Path.Combine(_dir, "KeeForge-X"), AppData.Locate(_dir));
        Assert.True(Directory.Exists(Path.Combine(_dir, "KeeForge-X", "Backups")));
    }

    [Fact]
    public async Task Unlock_add_search_and_lock()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(AppTests));
        // Returning a value picks the overload that waits for the async body.
        Assert.True(await session.Dispatch(async () =>
        {
            AppData.Dir = _dir;
            var path = Path.Combine(_dir, "demo.kdbx");
            File.Copy(Path.Combine(VaultTests.Fixtures, "demo.kdbx"), path);
            var w = new MainWindow(path);
            w.Show();
            Shot(w, "1-unlock");

            Get<TextBox>(w, "MasterBox").Text = "wrong";
            await w.Unlock();
            Assert.True(Get<TextBlock>(w, "UnlockError").IsVisible);
            Shot(w, "2-wrong");

            Get<TextBox>(w, "MasterBox").Text = "demo";
            await w.Unlock();
            var list = Get<ListBox>(w, "EntryList");
            Assert.True(list.ItemCount > 0);
            Shot(w, "3-vault");
            var totp = list.Items.Cast<VaultEntry>().FirstOrDefault(e => e.Totp != null);
            if (totp != null) { list.SelectedItem = totp; Shot(w, "4-totp"); }

            Click(w, "NewEntryButton");
            await Until(() => w.OwnedWindows.Count == 1);
            var d = w.OwnedWindows[0];
            Get<TextBox>(d, "TitleBox").Text = "Headless entry";
            Get<TextBox>(d, "PasswordBox").Text = "typed";
            Get<TextBox>(d, "OtpBox").Text = "jbsw y3dp ehpk 3pxp";
            Shot(d, "5-editor");
            Click(d, "SaveButton");
            await Until(() => Vault.Open(path, "demo", null).Root.AllEntries.Any(e => e.Title == "Headless entry"));
            var saved = VaultTests.Find(Vault.Open(path, "demo", null), "Headless entry");
            Assert.Equal("typed", saved["Password"]);
            Assert.NotNull(saved.Totp);
            Assert.Single(Directory.GetFiles(AppData.Backups));

            await Until(() => Get<Control>(w, "VaultPanel").IsEnabled);
            Get<TextBox>(w, "SearchBox").Text = "headless";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, list.ItemCount);
            Shot(w, "6-search");

            // Copy buttons put the secret on the clipboard, and locking takes it off again.
            var copy = Get<StackPanel>(w, "Detail").GetVisualDescendants().OfType<Button>().First(b => (string?)b.Content == "Copy");
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("typed", await w.Clipboard!.TryGetTextAsync());

            await w.Lock();
            Assert.Null(await w.Clipboard!.TryGetTextAsync());
            Assert.True(Get<Control>(w, "UnlockPanel").IsVisible);
            Assert.Empty(Get<StackPanel>(w, "Detail").Children);
            Shot(w, "7-locked");
            w.Close();
            return true;
        }, CancellationToken.None));
    }
}
