using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>Edits one entry, or makes a new one.</summary>
public sealed class EntryEditor : UserControl
{
    private const int MaxAttachment = 50 * 1024 * 1024;

    public VaultEntry? Entry { get; }
    public VaultGroup Group => (_group.SelectedItem as ComboBoxItem)?.Tag as VaultGroup ?? _home;
    public bool Changed => Snapshot() != _start;

    private readonly VaultGroup _home;
    private readonly List<Field> _original;
    private readonly string _start, _otpStart;
    private readonly TextBox _title = new() { Name = "TitleBox", PlaceholderText = "Title", FontSize = 22, FontWeight = FontWeight.SemiBold };
    private readonly TextBox _user = Box("UserBox"), _password = Ui.Secret("PasswordBox").With("bare"), _url = Box("UrlBox"), _otp = Ui.Secret("OtpBox", "Paste a setup link or setup key").With("bare");
    private readonly TextBox _notes = Box("NotesBox"), _tags = Box("TagsBox", "Separate tags with commas");
    private readonly ComboBox _group = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _expires = new() { Content = "Expires" };
    private readonly CalendarDatePicker _date = new() { Width = 150 };
    private readonly StackPanel _sites = new(), _custom = new() { Spacing = 8 }, _files = new() { Spacing = 4 };
    private readonly ContentControl _strength = new();
    private readonly TextBlock _error = Ui.Wrapped("", "danger");
    private readonly Dictionary<string, byte[]> _add = [];
    private readonly HashSet<string> _remove = [];

    private static TextBox Box(string name, string placeholder = "") => new TextBox { Name = name, PlaceholderText = placeholder }.With("bare");

    public EntryEditor(Vault vault, VaultEntry? entry, VaultGroup group, Func<Task> save, Func<Task> cancel)
    {
        (Entry, _home, _original) = (entry, entry?.Parent ?? group, entry?.Fields ?? []);
        if (entry != null)
        {
            (_title.Text, _user.Text, _password.Text, _url.Text, _notes.Text) = (entry.Title, entry.RawUserName, entry["Password"], entry["URL"], entry["Notes"]);
            (_tags.Text, _expires.IsChecked, _date.SelectedDate) = (string.Join(", ", entry.Tags), entry.Expires != null, entry.Expires?.Date);
        }
        _otpStart = _original.FirstOrDefault(f => f.Name.Equals("otp", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        _otp.Text = _otpStart;
        // A code in another app's fields still works; typing here replaces it.
        if (_otpStart.Length == 0 && entry?.Totp != null) _otp.PlaceholderText = "Set up in another app. Paste a new key to replace it.";
        (_notes.AcceptsReturn, _notes.TextWrapping, _notes.MinHeight, _notes.MaxHeight) = (true, TextWrapping.Wrap, 84, 260);
        _password.FontFamily = Ui.Mono;
        _password.TextChanged += (_, _) => _strength.Content = string.IsNullOrEmpty(_password.Text) ? null : Ui.Strength(_password.Text);
        _expires.IsCheckedChanged += (_, _) => { _date.IsVisible = _expires.IsChecked == true; if (_date.IsVisible) _date.SelectedDate ??= DateTime.Today.AddMonths(12); };
        _date.IsVisible = entry?.Expires != null;

        var done = Ui.Button(entry == null ? "Create" : "Save", "primary", save).Named("SaveButton");
        var head = Ui.Columns("*,Auto,Auto", _title, Ui.Button("Cancel", "capsule", cancel), done);
        (head.ColumnSpacing, done.VerticalAlignment) = (8, VerticalAlignment.Center);

        Button generate = null!;
        generate = Ui.IconButton("wand", "Generate Password", () => Generator.Popup(generate, p => { _password.Text = p; _password.RevealPassword = true; }));
        Button presets = null!;
        presets = Ui.IconButton("down", "Expire In", () => Ui.Menu(new[] { 1, 3, 6, 12 }.Select(m => (Control)Ui.Item(Ui.Plural(m, "Month", "Months"), () => { _expires.IsChecked = true; _date.SelectedDate = DateTime.Today.AddMonths(m); })).ToArray()).ShowAt(presets), 12);

        foreach (var f in _original.Where(f => f.Name.StartsWith("KP2A_URL"))) AddSite(f.Value);
        foreach (var f in _original.Where(f => !VaultEntry.IsInternal(f.Name))) AddField(f.Name, f.Value, f.Protected);
        foreach (var name in entry?.Attachments ?? []) AddFileRow(name);
        void AddGroup(VaultGroup g, int depth)
        {
            if (vault.InBin(g)) return;
            _group.Items.Add(new ComboBoxItem { Tag = g, Content = new Border { Padding = new Thickness(depth * 12, 0, 0, 0), Child = Ui.Line(6, Glyph.For(g, 15), Ui.Text(g.Name)) } });
            foreach (var c in g.Groups.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)) AddGroup(c, depth + 1);
        }
        AddGroup(vault.Root, 0);
        _group.SelectedItem = _group.Items.Cast<ComboBoxItem>().FirstOrDefault(i => _home.Equals(i.Tag));

        var page = new StackPanel { Spacing = 20, MaxWidth = 760, Margin = new Thickness(40, 18, 40, 32) };
        page.Children.AddRange([head, _error,
            Ui.Card([
                Ui.Field("Username", _user),
                Ui.Field("Password", new StackPanel { Spacing = 4, Children = { _password, _strength } }, generate),
                Ui.Field("Website", new StackPanel { Spacing = 4, Children = { _url, _sites, Ui.Button("Add Another URL", "link", () => AddSite("")) } }),
                Ui.Field("Verification Code", _otp)]),
            Ui.Card([Ui.Field("Notes", _notes), Ui.Field("Tags", _tags), entry == null ? Ui.Field("Group", _group) : null, Ui.Field("", Ui.Line(10, _expires, _date, presets))]),
            Ui.Card([new Border { Padding = new Thickness(14, 10), Child = Ui.Column(8, Ui.Text("Custom Fields", "secondary", 12), _custom, Ui.Button("Add Field", "link", () => AddField("", "", false))) },
                new Border { Padding = new Thickness(14, 10), Child = Ui.Column(8, Ui.Text("Attachments", "secondary", 12), _files, Ui.Button("Add Attachment…", "link", AddFile)) }])]);
        _error.IsVisible = false;
        Content = new ScrollViewer { Content = page };
        AttachedToVisualTree += (_, _) => _title.Focus();
        _start = Snapshot();
    }

    private void AddSite(string value)
    {
        Grid row = null!;
        row = Ui.Columns("*,Auto", new TextBox { Text = value }.With("bare"), Ui.IconButton("minus", "Remove Website", () => _sites.Children.Remove(row), 13));
        row.Margin = new Thickness(0, 0, 0, 4);
        _sites.Children.Add(row);
    }

    private void AddField(string name, string value, bool secret)
    {
        var text = new TextBox { Text = value, PlaceholderText = "Field Value", AcceptsReturn = !secret, PasswordChar = secret ? '•' : default }.With("bare");
        if (secret) Ui.ToggleEye(text);
        var protect = new CheckBox { Content = "Protect", IsChecked = secret };
        protect.IsCheckedChanged += (_, _) =>
        {
            (text.PasswordChar, text.AcceptsReturn, text.InnerRightContent) = (protect.IsChecked == true ? '•' : default, protect.IsChecked != true, null);
            if (protect.IsChecked == true) Ui.ToggleEye(text);
        };
        Grid row = null!;
        row = Ui.Columns("150,*,Auto,Auto", new TextBox { Text = name, PlaceholderText = "Field Name" }.With("bare"), text, protect, Ui.IconButton("minus", "Remove Field", () => _custom.Children.Remove(row), 13));
        row.ColumnSpacing = 8;
        _custom.Children.Add(row);
    }

    private void AddFileRow(string name)
    {
        Grid row = null!;
        row = Ui.Columns("Auto,*,Auto", new Glyph("clip", 14).With("secondary"), Ui.Text(name), Ui.IconButton("minus", "Remove Attachment", () =>
        {
            _files.Children.Remove(row);
            if (!_add.Remove(name)) _remove.Add(name);
        }, 13));
        (row.Tag, row.ColumnSpacing) = (name, 8);
        _files.Children.Add(row);
    }

    private async Task AddFile()
    {
        if (TopLevel.GetTopLevel(this) is not Window w || await Files.Open(w, "Add Attachment") is not { } path) return;
        var name = Path.GetFileName(path);
        if (new FileInfo(path).Length > MaxAttachment) throw new IOException("Attachments can be up to 50 MB.");
        if (_files.Children.Any(c => (string?)c.Tag == name)) throw new IOException($"There is already an attachment called {name}.");
        _add[name] = await File.ReadAllBytesAsync(path);
        AddFileRow(name);
    }

    private string Snapshot() => string.Join('\u0001', Build(strict: false)!.Fields.Select(f => $"{f.Name}\u0002{f.Value}\u0002{f.Protected}")) + $"\u0001{_otp.Text}\u0001{_tags.Text}\u0001{_expires.IsChecked}\u0001{_date.SelectedDate}\u0001{string.Join('\u0002', _files.Children.Select(c => c.Tag))}";

    private EntryEdit? Fail(string message)
    {
        (_error.Text, _error.IsVisible) = (message, true);
        (Content as ScrollViewer)?.ScrollToHome();
        return null;
    }

    /// <summary>The changes to save. Strict shows what is wrong and returns null; otherwise the faulty part keeps a usable value.</summary>
    public EntryEdit? Build(bool strict)
    {
        // Title first, then the rest in KeePass's order; a field that was secret stays secret.
        Field Make(string name, string? value, bool secret) => new(name, value ?? "", _original.FirstOrDefault(f => f.Name == name)?.Protected ?? secret);
        List<Field> fields =
        [
            Make("Title", _title.Text, false), Make("UserName", _user.Text, false), Make("Password", _password.Text, true),
            Make("URL", _url.Text?.Trim(), false), Make("Notes", _notes.Text, false),
        ];
        var sites = _sites.Children.Cast<Grid>().Select(g => ((TextBox)g.Children[0]).Text?.Trim() ?? "").Where(s => s.Length > 0).ToList();
        fields.AddRange(sites.Select((s, i) => Make(i == 0 ? "KP2A_URL" : $"KP2A_URL_{i}", s, false)));

        var otp = _otp.Text?.Trim() ?? "";
        if (otp != _otpStart && otp.Length > 0 && Totp.Parse(otp) == null)
        {
            if (Totp.Base32(otp) is { Length: > 0 }) otp = $"otpauth://totp/{Uri.EscapeDataString(_title.Text ?? "")}?secret={otp.Replace(" ", "").Replace("-", "").ToUpperInvariant()}";
            else if (strict) return Fail("The verification code must be a setup key or an otpauth://totp link.");
            else otp = _otpStart;
        }
        if (otp.Length > 0) fields.Add(Make(_original.FirstOrDefault(f => f.Name.Equals("otp", StringComparison.OrdinalIgnoreCase))?.Name ?? "otp", otp, true));
        // Passkeys, and codes in another app's format, stay as they are.
        fields.AddRange(_original.Where(f => VaultEntry.IsInternal(f.Name) && !f.Name.StartsWith("KP2A_URL") && !f.Name.Equals("otp", StringComparison.OrdinalIgnoreCase) && !VaultEntry.Standard.Contains(f.Name)));

        foreach (var row in _custom.Children.Cast<Grid>())
        {
            var (name, value) = (((TextBox)row.Children[0]).Text?.Trim() ?? "", ((TextBox)row.Children[1]).Text ?? "");
            if (name.Length == 0 && value.Length == 0) continue;
            if (name.Length == 0 || fields.Any(f => f.Name == name) || VaultEntry.IsInternal(name))
            {
                if (strict) return Fail(name.Length == 0 ? "Every custom field needs a name." : $"The field name “{name}” is already used.");
                for (var i = 2; name.Length == 0 || fields.Any(f => f.Name == name) || VaultEntry.IsInternal(name); i++) name = $"Field {i}";
            }
            fields.Add(new Field(name, value, ((CheckBox)row.Children[2]).IsChecked == true));
        }

        var (on, date) = (_expires.IsChecked == true, _date.SelectedDate ?? DateTime.Today);
        // The picker only shows the day, so an unchanged day keeps its time.
        (bool, DateTime)? expiry = on == (Entry?.Expires != null) && (!on || date == Entry!.Expires!.Value.Date) ? null : (on, date.ToUniversalTime());
        return new EntryEdit
        {
            Fields = fields, AddAttachments = new(_add), RemoveAttachments = [.. _remove], Expiry = expiry,
            Tags = (_tags.Text ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList(),
        };
    }
}
