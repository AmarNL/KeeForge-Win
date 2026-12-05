using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The sidebar, the entry list and the commands that work on them.</summary>
public sealed partial class DatabaseWindow
{
    /// <summary>What the sidebar has selected: all, codes, passkeys, tag, group or bin.</summary>
    private sealed record Place(string Kind, string Key = "");
    private sealed record Row(VaultEntry Entry, string? Path) { public override string ToString() => Entry.Title; }
    private sealed record Command(string Menu, string Text, Key Key, KeyModifiers Keys, Func<Task> Run, Func<bool> Can);

    private Place _place = new("all");
    private readonly HashSet<string> _folded = [];
    private readonly List<Command> _commands = [];
    private bool _refreshing;
    private EntryEditor? _editor;

    private readonly ListBox _side = new ListBox { Name = "Sidebar", Margin = new Thickness(8, 0) }.With("grey");
    private readonly ListBox _entries = new ListBox { Name = "Entries", Margin = new Thickness(8, 0, 8, 8), SelectionMode = SelectionMode.Multiple }.With("blue");
    private readonly TextBox _search = new() { Name = "SearchBox", CornerRadius = new CornerRadius(15), Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _listTitle = Ui.Text("", "bold", 15), _listInfo = Ui.Text("", "secondary", 11), _cardName = Ui.Text("", "bold", 12), _status = Ui.Text("", "secondary", 11).Named("Status");
    private readonly ContentControl _emptyList = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _detail = new Border { Name = "Detail" }.With("surface");
    private readonly StackPanel _sideTools = Ui.Line(2), _listTools = Ui.Line(2);
    private Button _add = null!, _sort = null!, _menu = null!, _sideToggle = null!;
    private Grid _columns = null!;
    private Control _sidePane = null!, _listPane = null!;
    private IDisposable? _sayTimer;

    private IEnumerable<VaultEntry> Selected => (_entries.SelectedItems ?? new List<object>()).OfType<Row>().Select(r => r.Entry);
    private VaultEntry? One => _entries.SelectedItems?.Count == 1 ? Selected.First() : null;

    private void BuildWorkspace()
    {
        AddCommands();
        _menu = Ui.IconButton("menu", "Menu", () => MainMenu().ShowAt(_menu));
        _sideToggle = Ui.IconButton("sidebar", "Show or Hide Sidebar", ToggleSidebar);
        _sideTools.Children.AddRange([_menu, _sideToggle]);
        _sideTools.Margin = new Thickness(10, 10, 10, 8);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _cardName, _status } };
        var card = new Border { Margin = new Thickness(8), Padding = new Thickness(10, 7, 4, 7), Child = Ui.Columns("*,Auto,Auto", info,
            Ui.IconButton("adjust", "Database Settings", DatabaseSettings), Ui.IconButton("lock", "Lock", () => Lock()).Named("LockButton")) }.With("card");
        _sidePane = new Border { Child = Docked(_sideTools, _side, card) }.With("side");

        _search.InnerLeftContent = new Glyph("search", 14) { Margin = new Thickness(10, 0, 0, 0) }.With("secondary");
        _search.TextChanged += (_, _) => { if (!_refreshing) ShowEntries(); };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _search.Text = ""; _entries.Focus(); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Enter && _entries.ItemCount > 0) { _entries.ContainerFromIndex(Math.Max(0, _entries.SelectedIndex))?.Focus(); e.Handled = true; }
        };
        _add = Ui.IconButton("plus", "New Entry", NewEntry).Named("NewEntryButton");
        _sort = Ui.IconButton("sort", "Sort", () => SortMenu().ShowAt(_sort), 15);
        var top = Ui.Columns("Auto,*,Auto", _listTools, _search, _add);
        (top.Margin, top.ColumnSpacing) = (new Thickness(10, 10, 8, 8), 6);
        var head = Ui.Columns("*,Auto", new StackPanel { Spacing = 1, Children = { _listTitle, _listInfo } }, _sort);
        head.Margin = new Thickness(16, 2, 8, 8);
        _entries.ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? new Control() : EntryRow(r));
        _entries.SelectionChanged += (_, _) => { if (!_refreshing) { ShowHeader(); ShowDetail(); } };
        _entries.DoubleTapped += (_, _) => EditEntry();
        _entries.ContextRequested += (_, e) => { if (Selected.Any()) { EntryMenu().ShowAt(_entries, showAtPointer: true); e.Handled = true; } };
        _entries.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None }) { EditEntry(); e.Handled = true; }
            else if (e is { Key: Key.Delete, KeyModifiers: KeyModifiers.None }) { _ = App.Try(this, DeleteEntries); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        _listPane = new Border { Child = Docked(new StackPanel { Children = { top, head } }, new Panel { Children = { _entries, _emptyList } }, null) }.With("surface");

        _side.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _side.SelectedItem is not ListBoxItem { Tag: Place p }) return;
            (_place, _refreshing) = (p, true);
            _search.Text = "";
            _refreshing = false;
            ShowEntries();
        };
        _columns = Ui.Columns("240,Auto,320,Auto,*", _sidePane, new GridSplitter(), _listPane, new GridSplitter(), _detail);
        (_columns.ColumnDefinitions[0].MinWidth, _columns.ColumnDefinitions[0].MaxWidth) = (200, 340);
        (_columns.ColumnDefinitions[2].MinWidth, _columns.ColumnDefinitions[2].MaxWidth) = (260, 460);
        _work.Children.Add(_columns);
    }

    private static DockPanel Docked(Control top, Control fill, Control? bottom)
    {
        var d = new DockPanel { Children = { top } };
        DockPanel.SetDock(top, Dock.Top);
        if (bottom != null) { DockPanel.SetDock(bottom, Dock.Bottom); d.Children.Add(bottom); }
        d.Children.Add(fill);
        return d;
    }

    private void ToggleSidebar()
    {
        var hide = _sidePane.IsVisible;
        _sidePane.IsVisible = !hide;
        var c = _columns.ColumnDefinitions[0];
        (c.MinWidth, c.Width) = hide ? (0, new GridLength(0)) : (200, new GridLength(240));
        // The menu has to stay reachable.
        var (from, to) = hide ? (_sideTools, _listTools) : (_listTools, _sideTools);
        from.Children.Clear();
        to.Children.AddRange([_menu, _sideToggle]);
    }

    private void ClearWorkspace()
    {
        _refreshing = true;
        (_editor, _detail.Child, _entries.ItemsSource) = (null, null, null);
        _side.Items.Clear();
        (_search.Text, _listTitle.Text, _listInfo.Text) = ("", "", "");
        _sidePane.IsEnabled = _listPane.IsEnabled = true;
        _refreshing = false;
    }

    // --- Sidebar ---

    public void Refresh() { if (_vault != null && _editor == null) Refresh(null); }

    private void Refresh(string? select)
    {
        ShowNames();
        if (_vault is not { } v) return;
        var bin = v.RecycleBin();
        if (_place.Kind == "group" && v.Root.AllGroups.All(g => g.Id != _place.Key)) _place = new Place("group", v.Root.Id);
        var live = Live(v.Root, bin).ToList();
        _refreshing = true;
        _side.Items.Clear();

        if (Section("Library"))
        {
            Add(new Place("all"), new Glyph("key").With("accent"), "All Entries", live.Count);
            Add(new Place("codes"), new Glyph("timer").With("accent"), "Verification Codes", live.Count(e => e.Totp != null));
            Add(new Place("passkeys"), new Glyph("passkey").With("accent"), "Passkeys", live.Count(e => e.Passkey.Length > 0));
        }
        if (Section("Groups")) AddGroup(v.Root, 0, bin);
        if (Section("Tags"))
        {
            var tags = live.SelectMany(e => e.Tags).GroupBy(t => t).OrderBy(t => t.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var t in tags) Add(new Place("tag", t.Key), new Glyph("tag").With("accent"), t.Key, t.Count());
            if (tags.Count == 0) _side.Items.Add(new ListBoxItem { Focusable = false, IsHitTestVisible = false, Padding = new Thickness(10, 4), Content = Ui.Wrapped("No tags yet. Tags you add to entries appear here.", "secondary", 11) });
        }
        if (bin != null && (bin.Entries.Any() || bin.Groups.Any()) && Section("Recycle Bin"))
        {
            Add(new Place("bin"), new Glyph("trash").With("accent"), "Deleted Entries", bin.Entries.Count());
            foreach (var g in bin.Groups) AddGroup(g, 0, null);
        }
        else if (_place.Kind == "bin") _place = new Place("group", v.Root.Id);
        _side.SelectedItem = _side.Items.Cast<ListBoxItem>().FirstOrDefault(i => _place.Equals(i.Tag));
        _refreshing = false;

        _cardName.Text = Database.Title;
        _add.IsEnabled = CanEdit;
        Say(null);
        ShowEntries(select);
    }

    private static IEnumerable<VaultEntry> Live(VaultGroup g, VaultGroup? bin) => g.Equals(bin) ? [] : g.Entries.Concat(g.Groups.SelectMany(c => Live(c, bin)));

    /// <summary>A heading that folds its section. Returns whether the section is open.</summary>
    private bool Section(string name)
    {
        var open = !_folded.Contains(name);
        var head = new Border { Background = Avalonia.Media.Brushes.Transparent, Padding = new Thickness(0, 12, 0, 4), Child = Ui.Line(4, Ui.Text(name, "secondary small bold"), new Glyph(open ? "down" : "right", 9).With("secondary")) };
        head.PointerPressed += (_, e) => { e.Handled = true; Fold(name); };
        _side.Items.Add(new ListBoxItem { Focusable = false, Content = head });
        return open;
    }

    private void Fold(string key)
    {
        if (!_folded.Remove(key)) _folded.Add(key);
        Dispatcher.UIThread.Post(() => Refresh(One?.Id));
    }

    private ListBoxItem Add(Place place, Control icon, string text, int count, int depth = 0, Control? fold = null)
    {
        var number = Ui.Text(count.ToString(), "secondary", 11);
        var name = Ui.Text(text);
        name.Margin = new Thickness(8, 0);
        var item = new ListBoxItem { Tag = place, Height = 28, Content = Ui.Columns("Auto,Auto,*,Auto", fold ?? new Border { Width = depth * 14 }, icon, name, number) };
        _side.Items.Add(item);
        return item;
    }

    private void AddGroup(VaultGroup g, int depth, VaultGroup? bin)
    {
        var children = g.Groups.Where(c => !c.Equals(bin)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var open = !_folded.Contains(g.Id);
        var arrow = new Border { Background = Avalonia.Media.Brushes.Transparent, Width = 14 + depth * 14, Height = 28, Child = children.Count == 0 ? null : new Glyph(open ? "down" : "right", 10) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0) }.With("secondary") };
        if (children.Count > 0) arrow.PointerPressed += (_, e) => { e.Handled = true; Fold(g.Id); };
        var item = Add(new Place("group", g.Id), Glyph.For(g, 16), g.Name, Live(g, bin).Count(), depth, arrow);
        item.ContextRequested += (_, e) => { _side.SelectedItem = item; GroupMenu(_vault!.Group(g.Id)).ShowAt(item, showAtPointer: true); e.Handled = true; };
        if (open) foreach (var c in children) AddGroup(c, depth + 1, bin);
    }

    /// <summary>The line under the database's name; a message shows for a few seconds.</summary>
    private void Say(string? message)
    {
        _sayTimer?.Dispose();
        var v = _vault;
        _status.Text = message ?? (v == null ? "" : v.Dirty ? "Not saved. Press Ctrl+S to try again." : v.ReadOnly ? $"Read-only ({v.Format})" : Database.ReadOnly ? "Read-only" : Database.Place);
        ToolTip.SetTip(_status, v?.Path);
        if (message != null) _sayTimer = DispatcherTimer.RunOnce(() => Say(null), TimeSpan.FromSeconds(message.EndsWith('…') ? 60 : 3));
    }

    // --- Entry list ---

    private string Query => _search.Text?.Trim() ?? "";

    private void ShowEntries(string? select = null)
    {
        if (_vault is not { } v) return;
        select ??= One?.Id;
        var bin = v.RecycleBin();
        var all = Live(v.Root, bin);
        var found = Query.Length > 0 ? all.Where(e => e.Matches(Query)) : _place.Kind switch
        {
            "codes" => all.Where(e => e.Totp != null),
            "passkeys" => all.Where(e => e.Passkey.Length > 0),
            "tag" => all.Where(e => e.Tags.Contains(_place.Key)),
            "group" => v.Group(_place.Key).Entries,
            "bin" => bin?.Entries ?? [],
            _ => all,
        };
        var s = AppData.Settings;
        var byTitle = StringComparer.CurrentCultureIgnoreCase;
        var sorted = (s.Sort, s.Descending) switch
        {
            (SortBy.Title, false) => found.OrderBy(e => e.Title, byTitle),
            (SortBy.Title, true) => found.OrderByDescending(e => e.Title, byTitle),
            (var by, false) => found.OrderBy(e => by == SortBy.Created ? e.Created : e.Modified).ThenBy(e => e.Title, byTitle),
            (var by, true) => found.OrderByDescending(e => by == SortBy.Created ? e.Created : e.Modified).ThenBy(e => e.Title, byTitle),
        };
        var spans = Query.Length > 0 || _place.Kind is not ("group" or "bin");
        var rows = sorted.Select(e => new Row(e, spans ? PathOf(e) : null)).ToList();

        _refreshing = true;
        _entries.ItemsSource = rows;
        _entries.SelectedItem = rows.FirstOrDefault(r => r.Entry.Id == select);
        if (_entries.SelectedItem is { } hit) _entries.ScrollIntoView(hit);
        _refreshing = false;
        _search.PlaceholderText = $"Search {Database.Title}";
        _sort.IsEnabled = rows.Count > 0;
        _emptyList.Content = rows.Count > 0 ? null : Query.Length > 0 ? Ui.Empty("search", "No Results", $"No entries matched “{Query}”.") : _place.Kind switch
        {
            "codes" => Ui.Empty("timer", "No Verification Codes", "Entries with a verification code appear here."),
            "passkeys" => Ui.Empty("passkey", "No Passkeys", "Passkeys saved by other KeePass apps appear here."),
            "bin" => Ui.Empty("trash", "Recycle Bin Is Empty", ""),
            _ => Ui.Empty("key", "No Entries", _place.Kind == "group" && CanEdit ? "Entries you add to this group appear here." : ""),
        };
        ShowHeader();
        ShowDetail();
    }

    private static string PathOf(VaultEntry e)
    {
        var names = new List<string>();
        for (var g = e.Parent; g != null; g = g.Parent) names.Insert(0, g.Name);
        return string.Join(" › ", names);
    }

    private void ShowHeader()
    {
        if (_vault is not { } v) return;
        var (n, picked) = (_entries.ItemCount, _entries.SelectedItems?.Count ?? 0);
        var count = picked > 1 ? $"{picked} of {n} selected" : Ui.Plural(n, "entry", "entries");
        (_listTitle.Text, _listInfo.Text) = Query.Length > 0 ? ("Search", $"Results: {n} · All of {Database.Title}") : _place.Kind switch
        {
            "codes" => ("Verification Codes", $"{Database.Title} · {count}"),
            "passkeys" => ("Passkeys", $"{Database.Title} · {count}"),
            "bin" => ("Deleted Entries", $"Recycle Bin · {count}"),
            "tag" => (_place.Key, $"Tag · {count} in {Ui.Plural(_entries.Items.OfType<Row>().Select(r => r.Path).Distinct().Count(), "group", "groups")}"),
            "group" => (v.Group(_place.Key).Name, $"{Database.Title} · {count}"),
            _ => ("All Entries", $"{Database.Title} · {count}"),
        };
    }

    private Control EntryRow(Row r)
    {
        var e = r.Entry;
        var title = Ui.Text(e.Title.Length > 0 ? e.Title : "(untitled)", "bold");
        var user = string.Join("  ·  ", new[] { e.UserName, r.Path }.Where(s => !string.IsNullOrEmpty(s)));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0), Children = { title } };
        if (user.Length > 0) text.Children.Add(Ui.Text(user, "secondary", 11));
        Control end;
        if (_place.Kind == "codes" && Query.Length == 0 && e.Totp is { } totp)
        {
            var b = Ui.Button("", "row", () => Copy("Verification code", totp.Code(DateTimeOffset.Now)));
            (b.Content, b.Padding, end) = (new CodeView(totp, 14), new Thickness(6, 3), b);
            ToolTip.SetTip(b, "Copy Verification Code");
        }
        else end = Ui.Line(5, e.Passkey.Length > 0 ? new Glyph("passkey", 14).With("secondary") : null, e.Totp != null ? new Glyph("timer", 14).With("secondary") : null,
            e.Expired ? Ui.Text("Expired", "danger", 11) : null);
        return new Border { Height = 42, Background = Avalonia.Media.Brushes.Transparent, Child = Ui.Columns("Auto,*,Auto", Glyph.For(e, 20), text, end) };
    }

    private MenuFlyout SortMenu()
    {
        var s = AppData.Settings;
        MenuItem Item(string text, bool on, Action set) => Ui.Item(text, () => { set(); AppData.Save(); ShowEntries(); }, check: on);
        return Ui.Menu(Item("Title", s.Sort == SortBy.Title, () => s.Sort = SortBy.Title), Item("Date Created", s.Sort == SortBy.Created, () => s.Sort = SortBy.Created),
            Item("Date Modified", s.Sort == SortBy.Modified, () => s.Sort = SortBy.Modified), new Separator(),
            Item("Ascending", !s.Descending, () => s.Descending = false), Item("Descending", s.Descending, () => s.Descending = true));
    }

    // --- Entry and group actions ---

    private Task Copy(string what, string text) => text.Length == 0 ? Task.CompletedTask : CopyAndSay(what, text);
    private async Task CopyAndSay(string what, string text) { await App.Copy(this, text); Say($"{what} copied"); }

    private MenuItem Do(string text, Func<Task> run, bool enabled = true) => Ui.Item(text, () => _ = App.Try(this, run), enabled);

    private MenuFlyout EntryMenu()
    {
        var (one, v, deleted) = (One, _vault!, Selected.All(_vault!.InBin));
        return Ui.Menu(
            one == null ? null : Do("Copy Username", () => Copy("Username", one.UserName), one.UserName.Length > 0),
            one == null ? null : Do("Copy Password", () => Copy("Password", one.Password), one.Password.Length > 0),
            one == null ? null : new Separator(),
            one == null || deleted ? null : Do("Edit Entry", () => { EditEntry(); return Task.CompletedTask; }, CanEdit),
            one == null || deleted ? null : Do("Duplicate", Duplicate, CanEdit),
            deleted && Selected.All(e => v.PreviousGroup(e) != null) ? Do("Restore", () => Move(null), CanEdit) : null,
            Do(deleted ? "Restore to Group…" : "Move to Group…", MoveEntries, CanEdit),
            new Separator(),
            Do(deleted ? "Delete Permanently" : "Delete", DeleteEntries, CanEdit));
    }

    private MenuFlyout GroupMenu(VaultGroup g)
    {
        var v = _vault!;
        var (deleted, top, id) = (v.InBin(g), g.Equals(v.Root), g.Id);
        async Task Into(string title, string action)
        {
            if (await Dialogs.Group(this, title, v, t => !g.AllGroups.Contains(t) && !t.Equals(g.Parent), action) is { } to)
                await Change(x => { x.Move(x.Group(id), x.Group(to.Id)); return null; });
        }
        return Ui.Menu(
            deleted ? null : Do("New Entry", () => { NewEntry(); return Task.CompletedTask; }, CanEdit),
            deleted ? null : Do("New Subgroup…", () => NewGroup(g), CanEdit),
            Do("Edit Group…", async () => { if (await Dialogs.Text(this, "Edit Group", "Name", g.Name, "Save") is { } n) await Change(x => { x.RenameGroup(x.Group(id), n); return null; }); }, CanEdit),
            deleted && v.PreviousGroup(g) is { } back ? Do("Restore", () => Change(x => { x.Move(x.Group(id), x.Group(back.Id)); return null; }), CanEdit) : null,
            Do(deleted ? "Restore to Group…" : "Move to Group…", () => Into(deleted ? "Restore to Group" : "Move to Group", deleted ? "Restore" : "Move"), CanEdit && !top),
            new Separator(),
            Do(deleted ? "Delete Permanently…" : "Delete…", () => DeleteGroup(g), CanEdit && !top));
    }

    /// <summary>The group new entries go to.</summary>
    private VaultGroup Target => _place.Kind == "group" && !_vault!.InBin(_vault.Group(_place.Key)) ? _vault.Group(_place.Key) : _vault!.Root;

    private async Task NewGroup(VaultGroup parent)
    {
        if (await Dialogs.Text(this, "New Group", $"Name of the new group in “{parent.Name}”", "", "Create") is not { } name) return;
        await Change(v => { _place = new Place("group", v.AddGroup(v.Group(parent.Id), name).Id); return null; });
    }

    private async Task DeleteGroup(VaultGroup g)
    {
        var (v, id) = (_vault!, g.Id);
        var (forever, inside) = (v.DeletesPermanently(g), Ui.Plural(g.AllEntries.Count(), "entry", "entries"));
        if (await Dialogs.Confirm(this, forever ? "Delete Permanently?" : "Delete Group?", forever
                ? $"“{g.Name}” and its {inside} will be deleted. This cannot be undone." : $"“{g.Name}” and its {inside} will be moved to the Recycle Bin.", "Delete"))
            await Change(x => { x.Delete(x.Group(id)); return null; });
    }

    private async Task Duplicate()
    {
        if (One?.Id is { } id) await Change(v => v.Duplicate(v.Entry(id)).Id);
    }

    private async Task MoveEntries()
    {
        var deleted = Selected.All(_vault!.InBin);
        if (Selected.Any() && await Dialogs.Group(this, deleted ? "Restore to Group" : "Move to Group", _vault, _ => true, deleted ? "Restore" : "Move") is { } to) await Move(to.Id);
    }

    /// <summary>Null puts each entry back where it was deleted from.</summary>
    private async Task Move(string? group)
    {
        var ids = Selected.Select(e => e.Id).ToList();
        await Change(v =>
        {
            foreach (var e in ids.Select(v.Entry)) v.Move(e, group != null ? v.Group(group) : v.PreviousGroup(e) ?? v.Root);
            return null;
        });
    }

    private async Task DeleteEntries()
    {
        var (v, list) = (_vault!, Selected.ToList());
        if (list.Count == 0 || !CanEdit) return;
        var forever = list.Any(v.DeletesPermanently);
        var what = list.Count == 1 ? "The entry" : $"{list.Count} entries";
        if (!await Dialogs.Confirm(this, forever ? "Delete Permanently?" : list.Count == 1 ? "Delete Entry?" : $"Delete {list.Count} Entries?",
                forever ? $"{what} will be deleted from the database. This cannot be undone." : $"{what} will be moved to the Recycle Bin.", "Delete")) return;
        var ids = list.Select(e => e.Id).ToList();
        await Change(x => { foreach (var id in ids) x.Delete(x.Entry(id)); return null; });
    }

    // --- Commands: one table for the menu and the keyboard ---

    private void AddCommands()
    {
        const KeyModifiers ctrl = KeyModifiers.Control, shift = KeyModifiers.Shift, alt = KeyModifiers.Alt;
        void Add(string menu, string text, Key key, KeyModifiers keys, Func<Task> run, Func<bool>? can = null) => _commands.Add(new(menu, text, key, keys, run, can ?? (() => true)));
        Func<Task> Now(Action run) => () => { run(); return Task.CompletedTask; };
        Func<Task> Go(string kind) => Now(() => { _place = new Place(kind); _search.Text = ""; Refresh(null); });
        bool edit() => CanEdit && _editor == null;
        bool one() => One != null && _editor == null;

        Add("File", "New Entry", Key.N, ctrl, Now(NewEntry), edit);
        Add("File", "New Group", Key.N, ctrl | shift, () => NewGroup(Target), edit);
        Add("File", "New Database…", Key.N, ctrl | alt, () => DatabasesWindow.New(this));
        Add("File", "Open Database File…", Key.O, ctrl, () => DatabasesWindow.OpenFrom(this));
        Add("File", "Save", Key.S, ctrl, async () => { if (_editor != null) await SaveEditor(); else await Save(); }, () => _editor != null || _vault is { Dirty: true });
        Add("File", "Export…", Key.None, default, Export);
        Add("File", "Close Window", Key.W, ctrl, Now(Close));
        Add("Edit", "Copy Username", Key.B, ctrl | shift, () => Copy("Username", One!.UserName), one);
        Add("Edit", "Copy Password", Key.C, ctrl | shift, () => Copy("Password", One!.Password), one);
        Add("Edit", "Copy URL", Key.U, ctrl | shift, () => Copy("URL", One!["URL"]), one);
        Add("Edit", "Copy Verification Code", Key.T, ctrl | shift, () => Copy("Verification code", One!.Totp?.Code(DateTimeOffset.Now) ?? ""), one);
        Add("Edit", "Edit Entry", Key.E, ctrl, Now(EditEntry), () => one() && edit());
        Add("Edit", "Duplicate", Key.D, ctrl, Duplicate, () => one() && edit());
        Add("Edit", "Move to Group…", Key.None, default, MoveEntries, () => edit() && Selected.Any());
        Add("Edit", "Delete", Key.Back, ctrl, DeleteEntries, () => edit() && Selected.Any());
        Add("Edit", "Find", Key.F, ctrl, Now(() => { _search.Focus(); _search.SelectAll(); }), () => _editor == null);
        Add("View", "All Entries", Key.D1, ctrl, Go("all"), () => _editor == null);
        Add("View", "Verification Codes", Key.D2, ctrl, Go("codes"), () => _editor == null);
        Add("View", "Passkeys", Key.D3, ctrl, Go("passkeys"), () => _editor == null);
        Add("View", "Show or Hide Sidebar", Key.None, default, Now(ToggleSidebar));
        Add("View", "Expand All Groups", Key.Right, ctrl | alt, Now(() => { _folded.Clear(); Refresh(One?.Id); }), () => _editor == null);
        Add("View", "Collapse All Groups", Key.Left, ctrl | alt, Now(() => { foreach (var g in _vault!.Root.AllGroups.Skip(1)) _folded.Add(g.Id); Refresh(One?.Id); }), () => _editor == null);
        Add("View", "Show in Large Type", Key.None, default, Now(() => LargeType.Show(this, One!.Password)), () => one() && One!.Password.Length > 0);
        Add("Database", "Lock", Key.L, ctrl, () => Lock());
        Add("Database", "Lock All Databases", Key.L, ctrl | alt, () => App.LockAll());
        Add("Database", "Database Settings…", Key.I, ctrl, DatabaseSettings);
        Add("Database", "Change Master Key…", Key.None, default, ChangeMasterKey, edit);
        Add("Database", "Password Generator", Key.None, default, () => Generator.Show(this));
        Add("", "Databases", Key.D0, ctrl | shift, Now(App.ShowDatabases));
        Add("", "Settings…", Key.OemComma, ctrl, Now(App.ShowSettings));
    }

    private MenuFlyout MainMenu()
    {
        MenuItem Item(Command c)
        {
            var m = Do(c.Text, c.Run, c.Can());
            if (c.Key != Key.None) m.InputGesture = new KeyGesture(c.Key, c.Keys);
            return m;
        }
        var menu = Ui.Menu();
        foreach (var group in _commands.GroupBy(c => c.Menu))
        {
            if (group.Key.Length == 0) { menu.Items.Add(new Separator()); foreach (var c in group) menu.Items.Add(Item(c)); continue; }
            var sub = new MenuItem { Header = group.Key };
            foreach (var c in group) sub.Items.Add(Item(c));
            menu.Items.Add(sub);
        }
        return menu;
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Ctrl+Alt also types characters on many keyboards.
        if (e.Handled || e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Alt) && FocusManager?.GetFocusedElement() is TextBox) return;
        if (e.Key == Key.Escape && _editor != null) { e.Handled = true; await CancelEditor(); return; }
        var c = _commands.FirstOrDefault(c => c.Key == e.Key && c.Key != Key.None && c.Keys == e.KeyModifiers);
        if (c == null || _vault == null && c.Text is not ("New Database…" or "Open Database File…" or "Close Window" or "Databases" or "Settings…")) return;
        e.Handled = true;
        if (c.Can()) await App.Try(this, c.Run);
    }

    // --- Database settings ---

    private async Task DatabaseSettings()
    {
        var v = _vault!;
        var d = new Dialog("Database Settings", 460);
        var name = new TextBox { Text = Database.Name, PlaceholderText = Path.GetFileNameWithoutExtension(Database.Path) };
        var quick = new CheckBox { Content = "Quick Launch: open when KeeForge-X starts", IsChecked = Database.QuickLaunch };
        var ro = new CheckBox { Content = "Read-only", IsChecked = Database.ReadOnly };
        Control Info(string label, string value) { var t = new SelectableTextBlock { Text = value, TextWrapping = Avalonia.Media.TextWrapping.Wrap }; return Ui.Field(label, t); }
        d.Body.Children.AddRange([Ui.Text("Name"), name, quick, ro, Ui.Card([
            Info("File", v.Path), Info("Format", v.Format), Info("Contents", $"{Ui.Plural(v.Root.AllEntries.Count(), "entry", "entries")} in {Ui.Plural(v.Root.AllGroups.Count(), "group", "groups")}")]),
            Ui.Line(16, Ui.Button("Change Master Key…", "link", async () => { d.Close(false); await ChangeMasterKey(); }), Ui.Button("Export Copy…", "link", async () => { d.Close(false); await Export(); }))]);
        d.AddButton("Cancel", "capsule", () => { d.Close(false); return Task.CompletedTask; });
        d.AddButton("Save", "primary", () => { d.Close(true); return Task.CompletedTask; });
        if (!await d.ShowDialog<bool>(this)) return;
        Database.Name = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim();
        if (quick.IsChecked != Database.QuickLaunch) DatabasesWindow.SetQuickLaunch(Database, quick.IsChecked == true);
        Database.ReadOnly = ro.IsChecked == true;
        AppData.Save();
        Refresh();
        App.Refresh();
    }

    private async Task ChangeMasterKey()
    {
        if (!CanEdit) return;
        string? keyFile = null;
        if (!await Dialogs.NewKey(this, "Change Master Key", "Change", null, async (_, password, key, path) =>
            {
                keyFile = path;
                if (!await Change(v => { v.ChangeKey(password, key); return null; })) throw new VaultException("The new master key has not been saved yet.");
            })) return;
        Database.KeyFile = keyFile;
        AppData.Save();
        Say("Master key changed");
    }
}
