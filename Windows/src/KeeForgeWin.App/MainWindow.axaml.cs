using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KeeForgeWin.Core;

namespace KeeForgeWin.App;

public sealed record GroupNode(VaultGroup Group, string Name, List<GroupNode> Children)
{
    public static GroupNode Build(VaultGroup g) => new(g, g.Name, g.Groups.Select(Build).ToList());
    public IEnumerable<GroupNode> All => Children.SelectMany(c => c.All).Prepend(this);
}

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(5);
    private static readonly FilePickerFileType VaultType = new("KeePass vault") { Patterns = ["*.kdbx"] };
    private static readonly FontFamily Mono = new("Consolas,Menlo,monospace");

    private Vault? _vault;
    private string? _groupId;
    private bool _busy, _refreshing, _closing;
    private DateTime _lastInput = DateTime.UtcNow;
    private Action? _tick;
    private readonly SecretClipboard _clipboard;

    public MainWindow() : this(null) { }

    public MainWindow(string? path)
    {
        InitializeComponent();
        _clipboard = new SecretClipboard(Clipboard!);
        PathBox.Text = path ?? AppData.Recent().FirstOrDefault() ?? "";
        ShowRecent();

        BrowseButton.Click += async (_, _) => PathBox.Text = await Pick("Open vault", VaultType) ?? PathBox.Text;
        KeyButton.Click += async (_, _) => KeyBox.Text = await Pick("Choose key file") ?? KeyBox.Text;
        UnlockButton.Click += async (_, _) => await Unlock();
        CreateButton.Click += async (_, _) => await Create();
        LockButton.Click += async (_, _) => await Lock();
        SearchBox.TextChanged += (_, _) => ShowEntries();
        GroupTree.SelectionChanged += (_, _) =>
        {
            if (_refreshing || GroupTree.SelectedItem is not GroupNode n) return;
            _groupId = n.Group.Id;
            SearchBox.Text = "";
            ShowEntries();
        };
        EntryList.SelectionChanged += (_, _) => ShowDetail();
        EntryList.DoubleTapped += async (_, _) => await EditEntry();
        NewEntryButton.Click += async (_, _) => await NewEntry();
        NewGroupItem.Click += async (_, _) =>
        {
            if (await Dialogs.Text(this, "New group", "Name", "", "Create") is { } name) await Change(v => _groupId = v.AddGroup(CurrentGroup, name).Id);
        };
        RenameGroupItem.Click += async (_, _) =>
        {
            var g = CurrentGroup;
            if (await Dialogs.Text(this, "Rename group", "Name", g.Name, "Rename") is { } name) await Change(v => v.RenameGroup(g, name));
        };
        DeleteGroupItem.Click += async (_, _) => await Delete(CurrentGroup, CurrentGroup.Name);
        RetrySaveButton.Click += async (_, _) => await Save();
        SaveCopyButton.Click += async (_, _) => await SaveCopy();

        // Tunnelling class handlers also see input in dialogs.
        PointerMovedEvent.AddClassHandler<TopLevel>((_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel);
        KeyDownEvent.AddClassHandler<TopLevel>((_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel);
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, async (_, _) =>
        {
            _tick?.Invoke();
            if (_vault != null && !_busy && DateTime.UtcNow - _lastInput > IdleLimit) await Lock();
        });
        timer.Start();
        Opened += (_, _) => (PathBox.Text is { Length: > 0 } ? MasterBox : (Control)BrowseButton).Focus();
        Closing += async (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true;
            if (_busy) return;
            _closing = true;
            await Lock();
            if (_vault != null) return; // Kept open to rescue unsaved changes.
            await _clipboard.Clear();
            Close();
        };
    }

    // --- Unlock screen ---

    private void ShowRecent()
    {
        var recent = AppData.Recent().Where(File.Exists).ToList();
        PathBox.ItemsSource = recent;
        RecentLabel.IsVisible = recent.Count > 0;
        RecentPanel.Children.Clear();
        foreach (var path in recent.Take(4))
        {
            var b = new Button { Content = Path.GetFileName(path), HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
            ToolTip.SetTip(b, path);
            b.Click += (_, _) => { PathBox.Text = path; MasterBox.Focus(); };
            RecentPanel.Children.Add(b);
        }
    }

    private async Task<string?> Pick(string title, params FilePickerFileType[] types)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = types.Length > 0 ? types : null });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    internal async Task Unlock()
    {
        var (path, password, keyPath) = (PathBox.Text?.Trim() ?? "", MasterBox.Text, KeyBox.Text?.Trim() ?? "");
        if (path.Length == 0) { Fail("Choose a vault first."); return; }
        await Open(() => Vault.Open(path, password, keyPath.Length > 0 ? File.ReadAllBytes(keyPath) : null));
    }

    private async Task Create()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "Create vault", SuggestedFileName = "Passwords.kdbx", DefaultExtension = "kdbx", FileTypeChoices = [VaultType] });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (File.Exists(path) && new FileInfo(path).Length > 0) { Fail("That file already exists. Choose a new name."); return; }
        if (await Dialogs.NewPassword(this) is not { } password) return;
        await Open(() =>
        {
            File.Delete(path); // Some pickers leave an empty placeholder behind.
            var v = Vault.Create(path, password, null, Path.GetFileNameWithoutExtension(path));
            v.Save();
            return v;
        });
    }

    private void Fail(string message) => (UnlockError.Text, UnlockError.IsVisible) = (message, true);

    private async Task Open(Func<Vault> open)
    {
        UnlockError.IsVisible = false;
        UnlockButton.Content = "Unlocking…";
        try
        {
            _vault = await Work(open);
            AppData.AddRecent(_vault.Path);
            (MasterBox.Text, SearchBox.Text, _groupId) = ("", "", _vault.Root.Id);
            (UnlockPanel.IsVisible, VaultPanel.IsVisible) = (false, true);
            Title = $"{_vault.Name} – KeeForge-Win";
            NewEntryButton.IsEnabled = GroupMenuButton.IsEnabled = !_vault.ReadOnly;
            _lastInput = DateTime.UtcNow;
            Refresh(null);
            SearchBox.Focus();
        }
        catch (Exception e) when (IsExpected(e)) { Fail(e.Message); MasterBox.Focus(); }
        finally { UnlockButton.Content = "Unlock"; }
    }

    private static bool IsExpected(Exception e) => e is VaultException or IOException or UnauthorizedAccessException;

    /// <summary>Runs key derivation and file work off the UI thread, with the window disabled meanwhile.</summary>
    private async Task<T> Work<T>(Func<T> work)
    {
        _busy = true;
        UnlockPanel.IsEnabled = VaultPanel.IsEnabled = false;
        try { return await Task.Run(work); }
        finally
        {
            _busy = false;
            UnlockPanel.IsEnabled = VaultPanel.IsEnabled = true;
        }
    }

    internal async Task Lock()
    {
        if (_vault is not { } vault || _busy) return;
        foreach (var w in OwnedWindows.ToList()) w.Close();
        string? notice = null;
        if (vault.Dirty)
        {
            // The last save failed, so keep the edits in an encrypted copy rather than drop them.
            var copy = Path.Combine(AppData.Backups, $"{vault.Name}-unsaved-{DateTime.Now:yyyyMMdd-HHmmss}.kdbx");
            try
            {
                await Work(() => { Directory.CreateDirectory(AppData.Backups); vault.SaveCopy(copy); return 0; });
                notice = $"Your unsaved changes were kept in {copy}";
            }
            catch (Exception e) when (IsExpected(e))
            {
                if (!await Dialogs.Ask(this, "Unsaved changes", $"Your last changes could not be saved: {e.Message}\n\nLock anyway and lose them?", "Lock and lose changes")) { _closing = false; return; }
            }
        }
        vault.Close();
        (_vault, _tick) = (null, null);
        GroupTree.ItemsSource = null;
        EntryList.ItemsSource = null;
        Detail.Children.Clear();
        (UnlockPanel.IsVisible, VaultPanel.IsVisible) = (true, false);
        Title = "KeeForge-Win";
        PathBox.Text = vault.Path;
        ShowRecent();
        if (notice != null) Fail(notice);
        MasterBox.Focus();
        await _clipboard.Clear();
    }

    // --- Vault screen ---

    private VaultGroup CurrentGroup => GroupNode.Build(_vault!.Root).All.FirstOrDefault(n => n.Group.Id == _groupId)?.Group ?? _vault!.Root;

    private void Refresh(string? entryId)
    {
        var tree = GroupNode.Build(_vault!.Root);
        var selected = tree.All.FirstOrDefault(n => n.Group.Id == _groupId) ?? tree;
        _groupId = selected.Group.Id;
        _refreshing = true;
        GroupTree.ItemsSource = new[] { tree };
        GroupTree.UpdateLayout(); // Nested items can only be selected once they exist.
        GroupTree.SelectedItem = selected;
        _refreshing = false;
        ShowEntries(entryId);
        ShowStatus();
    }

    private void ShowEntries(string? select = null)
    {
        if (_vault == null) return;
        var query = SearchBox.Text?.Trim() ?? "";
        var bin = _vault.RecycleBin()?.AllEntries.Select(e => e.Id).ToHashSet() ?? [];
        // The top group lists everything, since many vaults keep no entries there.
        var all = query.Length > 0 || _groupId == _vault.Root.Id;
        var entries = (all ? _vault.Root.AllEntries.Where(e => !bin.Contains(e.Id)) : CurrentGroup.Entries)
            .Where(e => e.Matches(query)).OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        EntryList.ItemsSource = entries;
        EntryList.SelectedItem = entries.FirstOrDefault(e => e.Id == select) ?? entries.FirstOrDefault();
        EmptyText.Text = query.Length > 0 ? "No entries match." : "No entries here yet.";
        EmptyText.IsVisible = entries.Count == 0;
        ShowDetail();
    }

    private void ShowStatus()
    {
        var v = _vault!;
        StatusText.Text = v.ReadOnly ? "Read-only: this vault uses the older KDBX 3.1 format." : v.Dirty ? "Not saved." : v.Path;
        RetrySaveButton.IsVisible = SaveCopyButton.IsVisible = v.Dirty;
    }

    private void ShowDetail()
    {
        Detail.Children.Clear();
        _tick = null;
        if (EntryList.SelectedItem is not VaultEntry e || _vault == null) return;

        Detail.Children.Add(new TextBlock { Text = e.Title.Length > 0 ? e.Title : "(no title)", Classes = { "title" }, TextWrapping = TextWrapping.Wrap });
        if (!_vault.ReadOnly)
            Detail.Children.Add(Row(Action("Edit", EditEntry), Action("Delete", () => Delete(e, e.Title))));
        AddField("Username", e.UserName);
        AddField("Password", e["Password"], secret: true);
        if (e.Totp is { } totp)
        {
            var code = new TextBlock { FontFamily = Mono, FontSize = 22 };
            var left = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
            _tick = () => (code.Text, left.Text) = (totp.Code(DateTimeOffset.Now), $"{totp.SecondsLeft(DateTimeOffset.Now)} s");
            _tick();
            AddRow("One-time code", Row(code, left, Action("Copy", () => Copy("One-time code", totp.Code(DateTimeOffset.Now)))));
        }
        AddField("Website", e["URL"], link: true);
        AddField("Notes", e["Notes"]);
        foreach (var f in e.Fields.Where(f => !VaultEntry.Standard.Contains(f.Name) && !Totp.IsTotpField(f.Name))) AddField(f.Name, f.Value, f.Protected);
        foreach (var name in e.Attachments)
            AddRow("Attachment", Row(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }, Action("Save as…", () => SaveAttachment(e, name))));
        Detail.Children.Add(new TextBlock { Classes = { "muted" }, Text = $"In {e.GroupName}" + (e.HistoryCount > 0 ? $" · {e.HistoryCount} earlier version{(e.HistoryCount == 1 ? "" : "s")} kept" : "") });
    }

    private void AddField(string label, string value, bool secret = false, bool link = false)
    {
        if (value.Length == 0) return;
        const string hidden = "••••••••••";
        var text = new SelectableTextBlock { Text = secret ? hidden : value, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center };
        if (secret) text.FontFamily = Mono;
        var row = Row(text);
        if (secret)
        {
            var show = new ToggleButton { Content = "Show" };
            show.IsCheckedChanged += (_, _) => text.Text = show.IsChecked == true ? value : hidden;
            row.Children.Add(show);
        }
        row.Children.Add(Action("Copy", () => Copy(label, value)));
        // Only web links: a vault may come from elsewhere, and other schemes can start programs.
        if (link && Uri.TryCreate(value.Contains("://") ? value : "https://" + value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            row.Children.Add(Action("Open", () => Launcher.LaunchUriAsync(uri)));
        AddRow(label, row);
    }

    private void AddRow(string label, Control content) =>
        Detail.Children.Add(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label, Classes = { "muted" } }, content } });

    private static WrapPanel Row(params Control[] items)
    {
        var p = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        p.Children.AddRange(items);
        return p;
    }

    private static Button Action(string text, Func<Task> run)
    {
        var b = new Button { Content = text };
        b.Click += async (_, _) => await run();
        return b;
    }

    private async Task Copy(string label, string value)
    {
        await _clipboard.Copy(value);
        StatusText.Text = $"{label} copied. The clipboard clears in {SecretClipboard.Seconds} seconds.";
    }

    private async Task SaveAttachment(VaultEntry e, string name)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = Path.GetFileName(name) });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { await File.WriteAllBytesAsync(path, e.ReadAttachment(name)); StatusText.Text = $"Saved {path}"; }
        catch (Exception ex) when (IsExpected(ex)) { await Dialogs.Ask(this, "Attachment not saved", ex.Message, "OK", cancel: false); }
    }

    // --- Changes: each one is saved straight away ---

    private async Task NewEntry()
    {
        if (_vault is not { ReadOnly: false } v) return;
        var result = await new EntryDialog(v, CurrentGroup, null).ShowDialog<EntryResult?>(this);
        if (result != null && _vault == v) await Change(x => x.AddEntry(result.Group, result.Edit).Id);
    }

    private async Task EditEntry()
    {
        if (_vault is not { ReadOnly: false } v || EntryList.SelectedItem is not VaultEntry e) return;
        var from = GroupNode.Build(v.Root).All.First(n => n.Group.Entries.Any(x => x.Id == e.Id)).Group;
        var result = await new EntryDialog(v, from, e).ShowDialog<EntryResult?>(this);
        if (result == null || _vault != v) return;
        await Change(x =>
        {
            x.UpdateEntry(e, result.Edit);
            if (result.Group.Id != from.Id) x.Move(e, result.Group);
            return e.Id;
        });
    }

    private async Task Delete(VaultItem item, string name)
    {
        var v = _vault!;
        var forever = v.DeletesPermanently(item);
        if (await Dialogs.Ask(this, forever ? "Delete permanently?" : "Delete?",
                forever ? $"\"{name}\" will be deleted for good. This cannot be undone." : $"\"{name}\" will move to the Recycle Bin.", "Delete") && _vault == v)
            await Change(x => { x.Delete(item); return null; });
    }

    private Task Change(Action<Vault> edit) => Change(v => { edit(v); return null; });

    private async Task Change(Func<Vault, string?> edit)
    {
        if (_vault == null) return;
        string? select;
        try { select = edit(_vault); }
        catch (VaultException e) { await Dialogs.Ask(this, "Not changed", e.Message, "OK", cancel: false); return; }
        Refresh(select);
        await Save();
    }

    internal async Task Save()
    {
        var v = _vault!;
        StatusText.Text = "Saving…";
        try
        {
            await Work(() => { v.Save(AppData.Backups); return 0; });
            ShowStatus();
        }
        catch (Exception e) when (IsExpected(e))
        {
            ShowStatus();
            await Dialogs.Ask(this, "Vault not saved",
                e.Message + "\n\nYour changes are still here. Use \"Save a copy…\" at the bottom of the window to keep them in a new file.", "OK", cancel: false);
        }
    }

    private async Task SaveCopy()
    {
        var v = _vault!;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "Save a copy", SuggestedFileName = v.Name + " copy.kdbx", DefaultExtension = "kdbx", FileTypeChoices = [VaultType] });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { await Work(() => { v.SaveCopy(path); return 0; }); StatusText.Text = $"Copy saved to {path}"; }
        catch (Exception e) when (IsExpected(e)) { await Dialogs.Ask(this, "Copy not saved", e.Message, "OK", cancel: false); }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _vault == null || _busy || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        var entry = EntryList.SelectedItem as VaultEntry;
        switch (e.Key)
        {
            case Key.F: SearchBox.Focus(); break;
            case Key.N: await NewEntry(); break;
            case Key.L: await Lock(); break;
            case Key.B when entry != null: await Copy("Username", entry.UserName); break;
            case Key.C when entry != null: await Copy("Password", entry["Password"]); break;
        }
    }
}
