using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>Small dialogs built in code. Each returns null or false when the user cancels.</summary>
public static class Dialogs
{
    public static readonly FilePickerFileType VaultType = new("KeePass database") { Patterns = ["*.kdbx"] };

    public static Task Tell(Window owner, string title, string message) => Choose(owner, title, message, ["OK"]);

    public static async Task<bool> Confirm(Window owner, string title, string message, string action, bool danger = true) =>
        await Choose(owner, title, message, [action, "Cancel"], danger) == 0;

    /// <summary>The position of the chosen button. The last one is also what Escape does.</summary>
    public static async Task<int> Choose(Window owner, string title, string message, string[] buttons, bool danger = false)
    {
        var d = new Dialog(title);
        for (var i = buttons.Length - 1; i >= 0; i--)
        {
            var n = i;
            d.AddButton(buttons[i], i == 0 ? danger ? "alarm" : "primary" : "capsule", () => { d.Close(n); return Task.CompletedTask; });
        }
        d.Body.Children.Add(Ui.Wrapped(message, "secondary"));
        return await d.ShowDialog<int?>(owner) ?? buttons.Length - 1;
    }

    public static async Task<string?> Text(Window owner, string title, string label, string value, string action, bool required = true)
    {
        var d = new Dialog(title);
        var box = new TextBox { Text = value, Name = "Value" };
        d.Body.Children.AddRange([Ui.Wrapped(label, "secondary"), box]);
        d.AddButton("Cancel", "capsule", () => { d.Close(null); return Task.CompletedTask; });
        d.AddButton(action, "primary", () =>
        {
            if (required && string.IsNullOrWhiteSpace(box.Text)) d.Fail("Enter a name.");
            else d.Close(box.Text?.Trim() ?? "");
            return Task.CompletedTask;
        });
        d.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        return await d.ShowDialog<string?>(owner);
    }

    public static async Task<VaultGroup?> Group(Window owner, string title, Vault vault, Func<VaultGroup, bool> allowed, string action)
    {
        var d = new Dialog(title);
        var list = new ListBox { MaxHeight = 320, Margin = new Avalonia.Thickness(-6, 0) }.With("blue");
        void Add(VaultGroup g, int depth)
        {
            if (vault.InBin(g)) return;
            if (allowed(g))
                list.Items.Add(new ListBoxItem { Tag = g, Height = 28, Content = new Border { Padding = new Avalonia.Thickness(depth * 16, 0, 0, 0), Child = Ui.Line(8, Glyph.For(g, 16), Ui.Text(g.Name)) } });
            foreach (var c in g.Groups.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)) Add(c, depth + 1);
        }
        Add(vault.Root, 0);
        d.Body.Children.Add(list);
        void Done() { if (list.SelectedItem is ListBoxItem { Tag: VaultGroup g }) d.Close(g); }
        list.DoubleTapped += (_, _) => Done();
        d.AddButton("Cancel", "capsule", () => { d.Close(null); return Task.CompletedTask; });
        d.AddButton(action, "primary", () => { Done(); return Task.CompletedTask; });
        list.SelectedIndex = 0;
        d.Opened += (_, _) => list.Focus();
        return await d.ShowDialog<VaultGroup?>(owner);
    }

    /// <summary>Standard KeePass icons in a grid.</summary>
    public static async Task<int?> PickIcon(Window owner, int current)
    {
        var d = new Dialog("Choose an Icon");
        var grid = new WrapPanel();
        for (var i = 0; i < Glyph.StandardCount; i++)
        {
            var n = i;
            var b = Ui.IconButton("key", $"Icon {i}", () => d.Close(n));
            (b.Content, b.Width, b.Height) = (Glyph.Standard(i, 22), 42, 38);
            if (i == current) b.BorderThickness = new Avalonia.Thickness(2);
            grid.Children.Add(b);
        }
        d.Body.Children.Add(grid);
        d.AddButton("Cancel", "capsule", () => { d.Close(null); return Task.CompletedTask; });
        return await d.ShowDialog<int?>(owner);
    }

    /// <summary>Asks for a new key and runs <paramref name="use"/> with it, staying open if that fails.</summary>
    public static async Task<bool> NewKey(Window owner, string title, string action, string? name, Func<string?, string?, byte[]?, string?, Task> use)
    {
        var d = new Dialog(title);
        var nameBox = new TextBox { Text = name, Name = "DatabaseName" };
        var (first, again) = (Ui.Secret("First"), Ui.Secret("Again"));
        var meter = new ContentControl();
        first.TextChanged += (_, _) => meter.Content = string.IsNullOrEmpty(first.Text) ? null : Ui.Strength(first.Text);
        byte[]? key = null;
        string? keyPath = null;
        var keyName = Ui.Text("None selected", "secondary");
        void Use(string? path, byte[]? data) => (keyPath, key, keyName.Text) = (path, data, path == null ? "None selected" : Path.GetFileName(path));

        if (name != null) d.Body.Children.AddRange([Ui.Text("Name"), nameBox]);
        d.Body.Children.AddRange([Ui.Text("Master Password"), first, meter, Ui.Text("Confirm Password"), again,
            Ui.Line(8, Ui.Text("Key File:"), keyName),
            Ui.Line(16, Ui.Button("Select…", "link", async () => { if (await Files.Open(d, "Choose a Key File") is { } p) Use(p, await File.ReadAllBytesAsync(p)); }),
                Ui.Button("Create…", "link", async () =>
                {
                    if (await Files.Save(d, "Create a Key File", "Key File.keyx") is not { } p) return;
                    var data = Passwords.NewKeyFile();
                    await File.WriteAllBytesAsync(p, data);
                    Use(p, data);
                }),
                Ui.Button("Clear", "link", () => Use(null, null))),
            Ui.Wrapped("There is no way to open the database without this password and key file. Keep a copy of both somewhere safe.", "secondary", 12)]);
        d.AddButton("Cancel", "capsule", () => { d.Close(false); return Task.CompletedTask; });
        d.AddButton(action, "primary", async () =>
        {
            if (string.IsNullOrEmpty(first.Text) && key == null) { d.Fail("Enter a master password or choose a key file."); return; }
            if ((first.Text ?? "") != (again.Text ?? "")) { d.Fail("The passwords don't match."); return; }
            if (name != null && string.IsNullOrWhiteSpace(nameBox.Text)) { d.Fail("Enter a name."); return; }
            await use(nameBox.Text?.Trim(), first.Text, key, keyPath);
            d.Close(true);
        });
        d.Opened += (_, _) => (name != null ? nameBox : first).Focus();
        return await d.ShowDialog<bool>(owner);
    }
}

public sealed class Dialog : Window
{
    private readonly TextBlock _error = Ui.Wrapped("", "danger", 12).Named("DialogError");
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
    public StackPanel Body { get; } = new() { Spacing = 9 };

    public Dialog(string title, double width = 400)
    {
        (Title, Width, SizeToContent, CanResize, ShowInTaskbar) = (title, width, SizeToContent.Height, false, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _error.IsVisible = false;
        _buttons.Margin = new Avalonia.Thickness(0, 8, 0, 0);
        var heading = Ui.Wrapped(title, "bold", 15);
        Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12, Children = { heading, Body, _error, _buttons } };
    }

    protected override Type StyleKeyOverride => typeof(Window);

    public void Fail(string message) => (_error.Text, _error.IsVisible) = (message, true);

    /// <summary>The blue or red button answers Return, and "Cancel" or a lone button answers Escape.</summary>
    public void AddButton(string text, string style, Func<Task> run)
    {
        var b = Ui.Button(text, style, async () =>
        {
            try { IsHitTestVisible = false; await run(); }
            catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException) { Fail(e.Message); }
            finally { IsHitTestVisible = true; }
        });
        (b.IsDefault, b.IsCancel) = (style != "capsule", text is "Cancel" or "OK" or "Keep Editing");
        _buttons.Children.Add(b);
    }
}

public static class Files
{
    public static async Task<string?> Open(Window owner, string title, params FilePickerFileType[] types)
    {
        using var _ = App.Picking();
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = types.Length > 0 ? types : null });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public static async Task<string?> Save(Window owner, string title, string name, params FilePickerFileType[] types)
    {
        using var _ = App.Picking();
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = title, SuggestedFileName = name, DefaultExtension = Path.GetExtension(name).TrimStart('.'), FileTypeChoices = types.Length > 0 ? types : null });
        return file?.TryGetLocalPath();
    }
}
