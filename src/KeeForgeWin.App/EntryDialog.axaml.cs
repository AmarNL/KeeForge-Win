using Avalonia.Controls;
using Avalonia.Platform.Storage;
using KeeForgeWin.Core;

namespace KeeForgeWin.App;

public sealed record EntryResult(EntryEdit Edit, VaultGroup Group);

public sealed partial class EntryDialog : Window
{
    private const long MaxAttachment = 50 * 1024 * 1024;
    private readonly EntryEdit _edit = new();
    private readonly List<Field> _original = [];
    private readonly string _originalOtp = "";

    public EntryDialog() => InitializeComponent();

    public EntryDialog(Vault vault, VaultGroup group, VaultEntry? entry) : this()
    {
        Title = entry == null ? "New entry" : "Edit entry";
        var groups = AllGroups(vault.Root).ToList();
        GroupBox.ItemsSource = groups;
        GroupBox.SelectedItem = groups.FirstOrDefault(g => g.Id == group.Id) ?? groups[0];
        if (entry != null)
        {
            _original = entry.Fields;
            (TitleBox.Text, UserBox.Text, PasswordBox.Text) = (entry.Title, entry.UserName, entry["Password"]);
            (UrlBox.Text, NotesBox.Text, OtpBox.Text) = (entry["URL"], entry["Notes"], entry["otp"]);
            _originalOtp = entry["otp"];
            foreach (var f in _original.Where(f => !VaultEntry.Standard.Contains(f.Name) && !Totp.IsTotpField(f.Name))) AddFieldRow(f);
            foreach (var a in entry.Attachments) AddFileRow(a);
        }
        else PasswordBox.Text = PasswordGenerator.Generate();

        RevealButton.IsCheckedChanged += (_, _) => PasswordBox.PasswordChar = RevealButton.IsChecked == true ? '\0' : '•';
        GenerateButton.Click += (_, _) => PasswordBox.Text = PasswordGenerator.Generate((int)(LengthBox.Value ?? 20), SymbolsBox.IsChecked == true);
        AddFieldButton.Click += (_, _) => AddFieldRow(new Field("", "", false));
        AddFileButton.Click += async (_, _) => await AddFile();
        CancelButton.Click += (_, _) => Close(null);
        SaveButton.Click += (_, _) => Save();
        Opened += (_, _) => TitleBox.Focus();
    }

    private static IEnumerable<VaultGroup> AllGroups(VaultGroup g) => g.Groups.SelectMany(AllGroups).Prepend(g);

    private void AddFieldRow(Field f)
    {
        var name = new TextBox { Text = f.Name, PlaceholderText = "Name" };
        var value = new TextBox { Text = f.Value, PlaceholderText = "Value", AcceptsReturn = f.Value.Contains('\n'), PasswordChar = f.Protected ? '•' : '\0' };
        var secret = new CheckBox { Content = "Secret", IsChecked = f.Protected };
        var remove = new Button { Content = "Remove" };
        var row = new Grid { ColumnDefinitions = new("*,*,Auto,Auto"), ColumnSpacing = 8, Children = { name, value, secret, remove } };
        for (var i = 0; i < 4; i++) Grid.SetColumn(row.Children[i], i);
        secret.IsCheckedChanged += (_, _) => value.PasswordChar = secret.IsChecked == true ? '•' : '\0';
        remove.Click += (_, _) => CustomPanel.Children.Remove(row);
        CustomPanel.Children.Add(row);
    }

    private void AddFileRow(string name)
    {
        var remove = new Button { Content = "Remove" };
        var row = new DockPanel { Tag = name, Children = { remove, new TextBlock { Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } } };
        DockPanel.SetDock(remove, Dock.Right);
        remove.Click += (_, _) =>
        {
            FilePanel.Children.Remove(row);
            if (!_edit.AddAttachments.Remove(name)) _edit.RemoveAttachments.Add(name);
        };
        FilePanel.Children.Add(row);
    }

    private async Task AddFile()
    {
        try
        {
            foreach (var file in await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true }))
            {
                var path = file.TryGetLocalPath() ?? throw new IOException("That file is not on this computer.");
                if (new FileInfo(path).Length > MaxAttachment) throw new IOException("Attachments can be up to 50 MB.");
                if (FilePanel.Children.Any(c => (string?)c.Tag == file.Name)) throw new IOException($"There is already an attachment called {file.Name}.");
                _edit.AddAttachments[file.Name] = await File.ReadAllBytesAsync(path);
                AddFileRow(file.Name);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(e.Message); }
    }

    private void Fail(string message) => (ErrorText.Text, ErrorText.IsVisible) = (message, true);

    private void Save()
    {
        // Title first, then the rest in KeePass's order; a field that was secret stays secret.
        Field Make(string name, string? value, bool secret) => new(name, value ?? "", _original.FirstOrDefault(f => f.Name == name)?.Protected ?? secret);
        List<Field> fields =
        [
            Make("Title", TitleBox.Text, false), Make("UserName", UserBox.Text, false), Make("Password", PasswordBox.Text, true),
            Make("URL", UrlBox.Text, false), Make("Notes", NotesBox.Text, false),
        ];

        var otp = OtpBox.Text?.Trim() ?? "";
        if (otp != _originalOtp && otp.Length > 0)
        {
            if (Totp.Parse(otp) == null)
            {
                if (Totp.Base32(otp) is not { Length: > 0 }) { Fail("The one-time code must be a secret key or an otpauth://totp link."); return; }
                otp = $"otpauth://totp/{Uri.EscapeDataString(TitleBox.Text ?? "")}?secret={otp.Replace(" ", "").ToUpperInvariant()}";
            }
        }
        if (otp.Length > 0) fields.Add(Make("otp", otp, true));
        // Codes stored in another app's format stay as they are.
        fields.AddRange(_original.Where(f => Totp.IsTotpField(f.Name) && f.Name != "otp"));

        foreach (Grid row in CustomPanel.Children.Cast<Grid>())
        {
            var name = ((TextBox)row.Children[0]).Text?.Trim() ?? "";
            var value = ((TextBox)row.Children[1]).Text ?? "";
            if (name.Length == 0 && value.Length == 0) continue;
            if (name.Length == 0 || fields.Any(f => f.Name == name)) { Fail(name.Length == 0 ? "Every field needs a name." : $"The field name \"{name}\" is already used."); return; }
            fields.Add(new Field(name, value, ((CheckBox)row.Children[2]).IsChecked == true));
        }
        _edit.Fields.AddRange(fields);
        Close(new EntryResult(_edit, (VaultGroup)GroupBox.SelectedItem!));
    }
}
