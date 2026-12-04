using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KeeForgeWin.App;

/// <summary>Small dialogs built in code. Each returns null when the user cancels.</summary>
public static class Dialogs
{
    public static async Task<bool> Ask(Window owner, string title, string message, string action, bool cancel = true) =>
        await Show(owner, title, action, cancel, () => null, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });

    public static async Task<string?> Text(Window owner, string title, string label, string value, string action)
    {
        var box = new TextBox { Text = value, Name = "Value" };
        return await Show(owner, title, action, true, () => string.IsNullOrWhiteSpace(box.Text) ? "Enter a name." : null,
            new TextBlock { Text = label }, box) ? box.Text!.Trim() : null;
    }

    public static async Task<string?> NewPassword(Window owner)
    {
        var first = new TextBox { PasswordChar = '•', Name = "First" };
        var again = new TextBox { PasswordChar = '•', Name = "Again" };
        return await Show(owner, "Create vault", "Create", true,
            () => string.IsNullOrEmpty(first.Text) ? "Enter a master password." : first.Text != again.Text ? "The passwords don't match." : null,
            new TextBlock { Text = "Master password" }, first, new TextBlock { Text = "Repeat password" }, again,
            new TextBlock { Text = "There is no way to recover the vault if you forget this password.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } })
            ? first.Text : null;
    }

    private static async Task<bool> Show(Window owner, string title, string action, bool cancel, Func<string?> validate, params Control[] body)
    {
        var error = new TextBlock { Foreground = Brushes.IndianRed, IsVisible = false };
        var ok = new Button { Content = action, IsDefault = true, Classes = { "accent" }, Name = "Ok" };
        var no = new Button { Content = "Cancel", IsCancel = true, IsVisible = cancel };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { no, ok } };
        var panel = new StackPanel { Margin = new(20), Spacing = 10 };
        panel.Children.AddRange([.. body, error, buttons]);
        var window = new Window
        {
            Title = title, Content = panel, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        ok.Click += (_, _) =>
        {
            error.Text = validate();
            error.IsVisible = error.Text != null;
            if (error.Text == null) window.Close(true);
        };
        no.Click += (_, _) => window.Close(false);
        window.Opened += (_, _) => (body.OfType<TextBox>().FirstOrDefault() as Control ?? ok).Focus();
        return await window.ShowDialog<bool>(owner);
    }
}
