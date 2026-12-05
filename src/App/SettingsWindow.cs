using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace KeeForgeX.App;

public sealed class SettingsWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);

    public SettingsWindow()
    {
        (Title, Width, SizeToContent, CanResize) = ("Settings", 560, SizeToContent.Height, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var s = AppData.Settings;

        var about = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        var logo = Ui.Logo(72);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        about.Children.AddRange([logo, Ui.Centre(Ui.Text("KeeForge-X", "bold", 20)), Ui.Centre(Ui.Text(DatabasesWindow.Made, "secondary")), Ui.Centre(Ui.Text($"Version {DatabasesWindow.Version}", "secondary", 12)),
            Ui.Centre(Ui.Wrapped("Based on KeeForge, a KeePass app for iPhone, iPad and Mac. Free software under the GPL-3.0 license.", "secondary", 12)),
            Ui.Centre(Ui.Text(DatabasesWindow.Author, "secondary", 12)),
            Centred(Ui.Button("Source Code and Licenses", "link", () => Launcher.LaunchUriAsync(new Uri("https://github.com/AmarNL/KeeForge-X"))))]);

        Content = new TabControl
        {
            Margin = new Thickness(12),
            Items =
            {
                Tab("General",
                    Row("Default sort order:", Choice(["Title", "Date Created", "Date Modified"], (int)s.Sort, i => s.Sort = (SortBy)i)),
                    Row("", Choice(["Ascending", "Descending"], s.Descending ? 1 : 0, i => s.Descending = i == 1)),
                    Row("", Check("Show Usage Stats in Database List", s.UsageStats, on => s.UsageStats = on))),
                Tab("Security",
                    Row("Auto-lock after:", Choice(["30 Seconds", "1 Minute", "5 Minutes", "Never"], Find(s.AutoLock, 30, 60, 300, 0), i => s.AutoLock = new[] { 30, 60, 300, 0 }[i])),
                    Row("", Check("Lock when the screen locks or the computer sleeps", s.LockOnSleep, on => s.LockOnSleep = on)),
                    Row("Clear clipboard after:", Choice(["10 Seconds", "30 Seconds", "1 Minute", "Never"], Find(s.ClearClipboard, 10, 30, 60, 0), i => s.ClearClipboard = new[] { 10, 30, 60, 0 }[i])),
                    // Only Windows lets an app keep itself out of screenshots.
                    OperatingSystem.IsWindows() ? Row("Screen capture:", Check("Hide windows from screenshots and recording", s.HideFromCapture, on => { s.HideFromCapture = on; App.HideFromCapture(); })) : null),
                Tab("Appearance", Row("Theme:", Choice(["System", "Light", "Dark"], Find(s.Theme, "System", "Light", "Dark"), i => { s.Theme = new[] { "System", "Light", "Dark" }[i]; App.ApplyTheme(); }))),
                new TabItem { Header = "About", FontSize = 14, Content = new Border { Padding = new Thickness(24), Child = about } },
            },
        };
    }

    private static int Find<T>(T value, params T[] options) => Math.Max(0, Array.IndexOf(options, value));
    private static Control Centred(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; return c; }
    private static TabItem Tab(string title, params Control?[] rows) => new() { Header = title, FontSize = 14, Content = new Border { Padding = new Thickness(12, 18), MinHeight = 170, Child = Ui.Column(10, rows) } };

    private static Grid Row(string label, Control control)
    {
        var t = Ui.Text(label);
        (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Right, new Thickness(0, 0, 12, 0));
        control.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Columns("170,*", t, control);
    }

    private static void Changed() { AppData.Save(); App.Refresh(); foreach (var w in App.Databases) w.Refresh(); }

    private static ComboBox Choice(string[] options, int selected, Action<int> set)
    {
        var box = new ComboBox { ItemsSource = options, SelectedIndex = selected, MinWidth = 170 };
        box.SelectionChanged += (_, _) => { set(box.SelectedIndex); Changed(); };
        return box;
    }

    private static CheckBox Check(string text, bool on, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = on };
        box.IsCheckedChanged += (_, _) => { set(box.IsChecked == true); Changed(); };
        return box;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape || e is { Key: Key.W, KeyModifiers: KeyModifiers.Control }) Close();
    }
}
