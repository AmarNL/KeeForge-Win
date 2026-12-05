using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The list of databases, and where new ones are made.</summary>
public sealed class DatabasesWindow : Window
{
    public const string Made = "for Windows and Linux", Author = "Made by Amar Rassam";
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    private readonly ListBox _list = new ListBox { Name = "Databases", Margin = new Thickness(8, 0) }.With("grey");
    private readonly Control _empty = Ui.Empty("newdb", "No Databases", "Create a database or open a .kdbx file to get started.");

    protected override Type StyleKeyOverride => typeof(Window);

    public DatabasesWindow()
    {
        (Title, Width, Height, MinWidth, MinHeight) = ("KeeForge-X", 820, 480, 780, 440);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://KeeForge-X/Assets/app.ico")));

        Control Action(string icon, string text, Func<Task> run)
        {
            var tile = new Border { Width = 28, Height = 28, Child = new Glyph(icon, 16) { HorizontalAlignment = HorizontalAlignment.Center }.With("accent") }.With("pill");
            tile.CornerRadius = new CornerRadius(7);
            tile.Padding = default;
            var b = Ui.Button("", "row", run);
            (b.Content, b.Height, b.HorizontalContentAlignment) = (Ui.Line(10, tile, Ui.Text(text)), 44, HorizontalAlignment.Left);
            return b;
        }
        var logo = Ui.Logo(84);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        var brand = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 4,
            Children = { logo, new Border { Height = 8 }, Ui.Centre(Ui.Text("KeeForge-X", "bold", 26)), Ui.Centre(Ui.Text(Made, "secondary")), Ui.Centre(Ui.Text($"Version {Version}", "secondary", 12)) },
        };
        var actions = Ui.Column(0, Action("newdb", "New Database…", NewDatabase), Action("openfile", "Open Database File…", OpenFile),
            Action("gear", "Settings…", () => { App.ShowSettings(); return Task.CompletedTask; }));
        var left = new Border { Padding = new Thickness(14), Child = new DockPanel { Children = { actions, brand } } }.With("side");
        DockPanel.SetDock(actions, Dock.Bottom);

        var heading = Ui.Text("Databases", "secondary small bold");
        heading.Margin = new Thickness(18, 16, 0, 8);
        DockPanel.SetDock(heading, Dock.Top);
        var author = Ui.Text(Author, "secondary", 11);
        (author.HorizontalAlignment, author.Margin) = (HorizontalAlignment.Right, new Thickness(0, 6, 16, 12));
        DockPanel.SetDock(author, Dock.Bottom);
        var right = new Border { Child = new DockPanel { Children = { heading, author, new Panel { Children = { _list, _empty } } } } }.With("surface");
        Content = Ui.Columns("260,*", left, right);

        _list.DoubleTapped += (_, _) => OpenSelected();
        // The list's own Return handling would only select.
        _list.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; OpenSelected(); }
            else if (e.Key is Key.Delete or Key.Back && Selected is { } d) { e.Handled = true; await Remove(d); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            foreach (var f in e.DataTransfer.TryGetFiles() ?? [])
                if (Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f) is { } p && File.Exists(p)) App.Show(AppData.Add(p));
            Refresh();
        });
        Opened += (_, _) => { Refresh(); _list.Focus(); };
        Activated += (_, _) => Refresh();
    }

    private Database? Selected => (_list.SelectedItem as ListBoxItem)?.Tag as Database;

    private void OpenSelected() { if (Selected is { } d) OpenDatabase(d); }

    private async void OpenDatabase(Database d)
    {
        if (File.Exists(d.Path)) { App.Show(d); return; }
        if (await Dialogs.Confirm(this, "Database Not Found", $"{d.Path} was moved or deleted.", "Locate…", danger: false)) await Locate(d);
    }

    private async Task Locate(Database d)
    {
        if (await Files.Open(this, $"Locate {d.Title}", Dialogs.VaultType) is not { } p) return;
        d.Path = p;
        AppData.Save();
        Refresh();
        App.Show(d);
    }

    public void Refresh()
    {
        var keep = Selected;
        _list.Items.Clear();
        foreach (var d in AppData.Databases.OrderByDescending(d => d.Opened ?? DateTime.MinValue)) _list.Items.Add(Row(d));
        _list.SelectedItem = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag == keep) ?? _list.Items.FirstOrDefault();
        _empty.IsVisible = _list.ItemCount == 0;
    }

    private ListBoxItem Row(Database d)
    {
        static Control Pill(string text) => new Border { Child = Ui.Text(text, "secondary", 9), VerticalAlignment = VerticalAlignment.Center }.With("pill");
        var open = App.Databases.Any(w => w.Database == d && !w.Locked);
        var missing = !File.Exists(d.Path);
        Control state = missing ? Ui.Text("Not Found", "danger", 12) : open
            ? Ui.Line(5, new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.Parse("#30B94D")), VerticalAlignment = VerticalAlignment.Center }, Ui.Text("Open", "secondary", 12))
            : new Glyph("lock", 14).With("secondary");
        var info = AppData.Settings.UsageStats && d.Opened is { } t ? $"Last opened {Ui.Ago(t)}" : null;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Margin = new Thickness(12, 0) };
        text.Children.Add(Ui.Line(6, Ui.Text(d.Title, "bold"), d.QuickLaunch ? Pill("QUICK LAUNCH") : null, d.ReadOnly ? Pill("READ-ONLY") : null));
        text.Children.Add(Ui.Text(d.Place, "secondary", 12));
        if (info != null) text.Children.Add(Ui.Text(info, "secondary", 11));
        var tile = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Child = new Glyph("computer", 18) { HorizontalAlignment = HorizontalAlignment.Center }.With("accent") }.With("pill");
        tile.Padding = default;
        var row = new ListBoxItem { Tag = d, Height = info == null ? 56 : 70, Content = Ui.Columns("Auto,*,Auto", tile, text, state), ContextFlyout = Menu(d) };
        ToolTip.SetTip(row, d.Path);
        return row;
    }

    private MenuFlyout Menu(Database d)
    {
        void Set(Action change) { change(); AppData.Save(); Refresh(); }
        return Ui.Menu(
            Ui.Item("Open", () => OpenDatabase(d)),
            new Separator(),
            Ui.Item("Rename…", async () => { if (await AskName(this, d)) Refresh(); }),
            Ui.Item(d.KeyFile == null ? "Set Key File…" : "Change Key File…", async () => { if (await Files.Open(this, "Choose a Key File") is { } p) Set(() => d.KeyFile = p); }),
            d.KeyFile == null ? null : Ui.Item("Clear Key File", () => Set(() => d.KeyFile = null)),
            new Separator(),
            Ui.Item("Quick Launch", () => Set(() => SetQuickLaunch(d, !d.QuickLaunch)), check: d.QuickLaunch),
            Ui.Item("Read-only", () => Set(() => d.ReadOnly = !d.ReadOnly), !App.Databases.Any(w => w.Database == d && !w.Locked), d.ReadOnly),
            new Separator(),
            Ui.Item("Remove", async () => await Remove(d)));
    }

    /// <summary>Only one database can open by itself when the app starts.</summary>
    public static void SetQuickLaunch(Database d, bool on)
    {
        foreach (var other in AppData.Databases) other.QuickLaunch = false;
        d.QuickLaunch = on;
    }

    public static async Task<bool> AskName(Window owner, Database d)
    {
        if (await Dialogs.Text(owner, "Rename Database", $"Use a custom name for {Path.GetFileName(d.Path)}.", d.Name ?? d.Title, "Save", required: false) is not { } name) return false;
        d.Name = name.Length > 0 ? name : null;
        AppData.Save();
        return true;
    }

    private async Task Remove(Database d)
    {
        if (App.Databases.Any(w => w.Database == d)) { await Dialogs.Tell(this, "Can't Remove Database", "Close its window first."); return; }
        if (!await Dialogs.Confirm(this, "Remove Database?", $"“{d.Title}” will be removed from this list. The file itself stays where it is.", "Remove")) return;
        AppData.Databases.Remove(d);
        AppData.Save();
        Refresh();
    }

    public Task NewDatabase() => New(this);
    public Task OpenFile() => OpenFrom(this);

    public static async Task OpenFrom(Window owner)
    {
        if (await Files.Open(owner, "Open Database File", Dialogs.VaultType) is { } path) App.Show(AppData.Add(path));
        App.Refresh();
    }

    public static async Task New(Window owner)
    {
        await Dialogs.NewKey(owner, "New Database", "Create…", "Personal", async (name, password, key, keyPath) =>
        {
            if (await Files.Save(owner, "Save the New Database", name + ".kdbx", Dialogs.VaultType) is not { } path) throw new IOException("Choose where to save the database.");
            if (File.Exists(path) && new FileInfo(path).Length > 0) throw new IOException("That file already exists. Choose a new name.");
            var vault = await Task.Run(() =>
            {
                File.Delete(path); // Some pickers leave an empty placeholder behind.
                var v = Vault.Create(path, password, key, name!);
                v.Save();
                return v;
            });
            var d = AppData.Add(path);
            d.KeyFile = keyPath;
            new DatabaseWindow(d, vault).Show();
        });
        App.Refresh();
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.N, KeyModifiers.Control | KeyModifiers.Alt): await NewDatabase(); break;
            case (Key.O, KeyModifiers.Control): await OpenFile(); break;
            case (Key.W, KeyModifiers.Control): Close(); break;
            case (Key.OemComma, KeyModifiers.Control): App.ShowSettings(); break;
        }
    }
}
