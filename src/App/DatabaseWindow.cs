using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>One database: its unlock page, and everything inside it once open. This part opens, saves and locks.</summary>
public sealed partial class DatabaseWindow : Window
{
    public Database Database { get; }
    public bool Locked => _vault == null;
    internal bool Busy => _busy;

    private Vault? _vault;
    private bool _busy, _closing, _locking, _asking;
    private string? _lockWhenIdle;
    /// <summary>Changes the file does not have yet, so they can be repeated on a newer copy of it.</summary>
    private readonly List<Func<Vault, string?>> _unsaved = [];

    private readonly Panel _unlock = new(), _work = new() { IsVisible = false };
    private readonly TextBox _password = Ui.Secret("MasterBox", "Master Password");
    private readonly StackPanel _form = new() { Spacing = 12 }, _opening = new() { Spacing = 14, IsVisible = false };
    private readonly TextBlock _failTitle = Ui.Wrapped("", "bold danger"), _failText = Ui.Wrapped("", "", 12).Named("UnlockError");
    private readonly Border _failure = new Border { IsVisible = false }.With("failure");
    private readonly TextBlock _name = Ui.Centre(Ui.Text("", "bold", 30)), _reason = Ui.Text("", "secondary", 12);
    private readonly StackPanel _reasonLine, _keyLine = Ui.Line(6);

    protected override Type StyleKeyOverride => typeof(Window);

    public DatabaseWindow() : this(new Database()) { }

    public DatabaseWindow(Database database, Vault? open = null)
    {
        Database = database;
        (Width, Height, MinWidth, MinHeight) = (1080, 700, 900, 620);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://KeeForge-X/Assets/app.ico")));

        // --- Unlock page ---
        (_password.Height, _password.CornerRadius, _password.VerticalContentAlignment) = (34, new CornerRadius(9), VerticalAlignment.Center);
        _password.InnerLeftContent = new Glyph("lock", 15) { Margin = new Thickness(10, 0, 0, 0) }.With("secondary");
        _failure.Child = Ui.Column(3, _failTitle, _failText);
        _keyLine.HorizontalAlignment = HorizontalAlignment.Center;
        var go = Ui.Button("Unlock Database", "primary", Unlock).Named("UnlockButton");
        (go.IsDefault, go.Height, go.CornerRadius, go.HorizontalAlignment) = (true, 32, new CornerRadius(16), HorizontalAlignment.Stretch);
        _form.Children.AddRange([_password, _failure, go, _keyLine]);
        _opening.Children.AddRange([new ProgressBar { IsIndeterminate = true, Width = 160 }, Ui.Centre(Ui.Text("Opening…", "secondary"))]);
        var logo = Ui.Logo(76);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        _unlock.Children.Add(new StackPanel
        {
            Width = 320, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 4,
            Children = { logo, new Border { Height = 8 }, _name, Ui.Centre(Ui.Text(database.Place, "secondary")), new Border { Height = 14 }, _form, _opening },
        });
        _reasonLine = Ui.Line(6, new Glyph("clock", 14).With("secondary"), _reason);
        (_reasonLine.HorizontalAlignment, _reasonLine.VerticalAlignment, _reasonLine.Margin, _reasonLine.IsVisible) = (HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 22), false);
        _unlock.Children.Add(_reasonLine);
        var back = Ui.IconButton("menu", "Databases", App.ShowDatabases);
        (back.HorizontalAlignment, back.VerticalAlignment, back.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(10));
        _unlock.Children.Add(back);

        BuildWorkspace();
        Content = new Panel { Children = { _unlock, _work } };
        ShowNames();

        // Keys typed while saving would change the vault under the writer.
        AddHandler(KeyDownEvent, (_, e) => e.Handled |= _busy, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, (_, e) => e.Handled |= _busy, RoutingStrategies.Tunnel);
        Opened += (_, _) => { if (open != null) Enter(open); else _password.Focus(); };
        Closing += async (_, e) =>
        {
            if (_closing || _vault == null) return;
            e.Cancel = true;
            if (_busy || !await Lock()) return;
            _closing = true;
            Close();
        };
    }

    private void ShowNames()
    {
        (_name.Text, Title) = (Database.Title, Database.Title);
        _keyLine.Children.Clear();
        _keyLine.Children.AddRange([Ui.Text("Key File:", "secondary", 12), Ui.Text(Database.KeyFile == null ? "None selected" : Path.GetFileName(Database.KeyFile), "", 12)]);
        if (Database.KeyFile != null) _keyLine.Children.Add(Ui.Button("Clear", "link", () => SetKeyFile(null)));
        _keyLine.Children.Add(Ui.Button(Database.KeyFile == null ? "Select…" : "Change…", "link", async () => { if (await Files.Open(this, "Choose a Key File") is { } p) SetKeyFile(p); }));
    }

    private void SetKeyFile(string? path)
    {
        Database.KeyFile = path;
        AppData.Save();
        ShowNames();
    }

    // --- Opening ---

    internal async Task Unlock()
    {
        if (_busy || _vault != null) return;
        var (path, password, key) = (Database.Path, _password.Text, Database.KeyFile);
        _failure.IsVisible = false;
        (_form.IsVisible, _opening.IsVisible, _reasonLine.IsVisible) = (false, true, false);
        Vault? vault = null;
        try { vault = await Work(() => Vault.Open(path, password, key == null ? null : File.ReadAllBytes(key))); }
        catch (Exception e) when (App.IsExpected(e))
        {
            (_failTitle.Text, _failText.Text, _failure.IsVisible) = ("Couldn't Open the Database", e.Message, true);
        }
        (_form.IsVisible, _opening.IsVisible) = (true, false);
        if (vault != null) Enter(vault);
        else { _password.Focus(); _password.SelectAll(); }
    }

    private void Enter(Vault vault)
    {
        _vault = vault;
        _password.Text = "";
        Database.Opened = DateTime.Now;
        AppData.Save();
        (_unlock.IsVisible, _work.IsVisible, _failure.IsVisible) = (false, true, false);
        // Many databases keep nothing in the top group; an empty first view looks like lost entries.
        _place = vault.Root.Entries.Any() ? new Place("group", vault.Root.Id) : new Place("all");
        _search.Text = "";
        Refresh();
        _entries.Focus();
        App.Refresh();
    }

    /// <summary>Runs key derivation and file work off the UI thread, ignoring input meanwhile.</summary>
    private async Task<T> Work<T>(Func<T> work)
    {
        (_busy, _work.IsHitTestVisible) = (true, false);
        try { return await Task.Run(work); }
        finally
        {
            (_busy, _work.IsHitTestVisible) = (false, true);
            if (_lockWhenIdle is { } reason) { _lockWhenIdle = null; Dispatcher.UIThread.Post(() => _ = Lock(reason)); }
        }
    }

    // --- Saving: each change is written straight away ---

    private bool CanEdit => _vault is { ReadOnly: false } && !Database.ReadOnly && !_busy;

    /// <summary>Edits must find their items by ID, so a merge can repeat them. They return the ID of the entry to select.</summary>
    private async Task<bool> Change(Func<Vault, string?> edit, bool quiet = false)
    {
        if (!CanEdit) return false;
        var select = edit(_vault!);
        _unsaved.Add(edit);
        Refresh(select);
        return await Save(quiet);
    }

    private async Task<bool> Save(bool quiet = false)
    {
        if (_vault is not { Dirty: true } v || _busy) return true;
        Say("Saving…");
        try
        {
            await Work(() => { v.Save(AppData.Backups); return 0; });
            _unsaved.Clear();
            Say(null);
            return true;
        }
        catch (Exception e) when (App.IsExpected(e))
        {
            Say(null);
            if (quiet) return false;
            if (e is not VaultConflictException)
            {
                await Dialogs.Tell(this, "Couldn't Save Database", e.Message + "\n\nYour changes are still here. Try Save again, or use Export… in the menu to keep them in a new file.");
                return false;
            }
            var choice = await Dialogs.Choose(this, "Save Conflict", "The database changed outside KeeForge-X. Merge both sets of changes, or save yours as a separate copy next to it.",
                ["Merge Changes", "Save as Conflict Copy", "Cancel"]);
            return _vault == v && choice switch { 0 => await Merge(v), 1 => await SaveConflictCopy(v), _ => false };
        }
    }

    private async Task<bool> Merge(Vault mine)
    {
        Vault? fresh = null;
        try
        {
            fresh = await Work(mine.Reopen);
            string? select = null;
            foreach (var edit in _unsaved) select = edit(fresh) ?? select;
            (_vault, var old) = (fresh, mine);
            old.Close();
            Refresh(select);
        }
        catch (Exception e) when (App.IsExpected(e))
        {
            fresh?.Close();
            await Dialogs.Tell(this, "Couldn't Merge Changes", e.Message);
            return false;
        }
        return await Save();
    }

    private async Task<bool> SaveConflictCopy(Vault mine)
    {
        var copy = Path.Combine(Path.GetDirectoryName(mine.Path)!, $"{Path.GetFileNameWithoutExtension(mine.Path)} (conflict {DateTime.Now:yyyy-MM-dd HHmmss}).kdbx");
        try
        {
            var fresh = await Work(() => { mine.SaveCopy(copy); return mine.Reopen(); });
            mine.Close();
            _vault = fresh;
            _unsaved.Clear();
            Refresh();
            await Dialogs.Tell(this, "Conflict Copy Saved", $"Your changes are in {copy}. This window now shows the other version.");
            return true;
        }
        catch (Exception e) when (App.IsExpected(e)) { await Dialogs.Tell(this, "Couldn't Save the Copy", e.Message); return false; }
    }

    private async Task Export()
    {
        if (_vault is not { } v || await Files.Save(this, "Export", v.Name + " copy.kdbx", Dialogs.VaultType) is not { } path) return;
        if (Path.GetFullPath(path) == Path.GetFullPath(v.Path)) throw new IOException("Choose another file than the open database.");
        if (v.ReadOnly) await Work(() => { File.Copy(v.Path, path, overwrite: true); return 0; });
        else await Work(() => { v.SaveCopy(path); return 0; });
        Say("Exported");
    }

    // --- Locking ---

    /// <summary>A reason means the app locks by itself, so nobody is there to answer questions.</summary>
    public async Task<bool> Lock(string? reason = null)
    {
        if (_vault is not { } vault) return true;
        if (_busy) { _lockWhenIdle = reason ?? _lockWhenIdle; return false; }
        // An automatic lock may close other questions, but not the one about losing changes.
        if (_asking || _locking && reason == null) return false;
        foreach (var w in OwnedWindows.ToList()) w.Close();
        if (_locking) return false;
        _locking = true;
        try
        {
            if (_editor is { Changed: true })
            {
                var choice = reason != null ? 0 : await Dialogs.Choose(this, "Save Changes Before Locking?", "Your changes to this entry haven't been saved.", ["Save and Lock", "Discard and Lock", "Keep Editing"]);
                if (choice == 2 || choice == 0 && !await SaveEditor(quiet: reason != null) && reason == null) return false;
            }
            string? notice = null;
            if (vault.Dirty && _vault == vault)
            {
                // The last save failed, so keep the edits in an encrypted copy rather than drop them.
                var copy = Path.Combine(AppData.Backups, $"{Path.GetFileNameWithoutExtension(vault.Path)}-unsaved-{DateTime.Now:yyyyMMdd-HHmmss}.kdbx");
                try
                {
                    await Work(() => { Directory.CreateDirectory(AppData.Backups); vault.SaveCopy(copy); return 0; });
                    notice = $"They were kept in {copy}";
                }
                catch (Exception e) when (App.IsExpected(e))
                {
                    _asking = true;
                    if (!await Dialogs.Confirm(this, "Lock and Discard Unsaved Changes?", $"Your last changes could not be saved: {e.Message}", "Lock and Discard")) return false;
                }
            }
            _vault!.Close();
            _vault = null;
            _unsaved.Clear();
            ClearWorkspace();
            (_unlock.IsVisible, _work.IsVisible) = (true, false);
            (_reason.Text, _reasonLine.IsVisible) = (reason, reason != null);
            if (notice != null) (_failTitle.Text, _failText.Text, _failure.IsVisible) = ("Some Changes Weren't Saved", notice, true);
            ShowNames();
            _password.Focus();
            await App.ClearClipboard();
            App.Refresh();
            return true;
        }
        finally { _locking = _asking = false; }
    }
}
