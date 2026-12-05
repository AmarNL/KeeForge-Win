using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The password generator, as a popup in the editor or a window of its own.</summary>
public static class Generator
{
    private static GeneratorOptions _options = new();

    public static void Popup(Control at, Action<string> use)
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var (panel, current) = Panel();
        panel.Children.Add(Ui.Button("Use Password", "primary", () => { use(current()); flyout.Hide(); }));
        flyout.Content = panel;
        flyout.ShowAt(at);
    }

    public static async Task Show(Window owner)
    {
        var d = new Dialog("Password Generator", 400);
        var (panel, current) = Panel();
        d.Body.Children.Add(panel);
        d.AddButton("OK", "capsule", () => { d.Close(); return Task.CompletedTask; });
        d.AddButton("Copy Password", "primary", () => App.Copy(owner, current()));
        await d.ShowDialog(owner);
    }

    private static (StackPanel Panel, Func<string> Current) Panel()
    {
        var password = "";
        var text = new TextBlock { FontFamily = Ui.Mono, FontSize = 15, TextWrapping = TextWrapping.Wrap, MinHeight = 44, VerticalAlignment = VerticalAlignment.Center };
        var strength = new ContentControl();
        void Next()
        {
            password = Passwords.Generate(_options);
            Ui.Colour(text, password);
            strength.Content = Ui.Strength(password, bits: true);
        }
        void Set(GeneratorOptions o) { _options = o; Next(); }

        Control Amount(string label, string unit, int min, int max, int value, Action<int> set)
        {
            var t = Ui.Text($"{value} {unit}", "secondary");
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 150 };
            slider.ValueChanged += (_, _) => { t.Text = $"{(int)slider.Value} {unit}"; set((int)slider.Value); };
            return Ui.Line(10, Ui.Text(label), slider, t);
        }
        CheckBox Check(string label, bool on, Action<bool> set)
        {
            var c = new CheckBox { Content = label, IsChecked = on };
            c.IsCheckedChanged += (_, _) => set(c.IsChecked == true);
            return c;
        }
        var chars = Ui.Column(4,
            Amount("Length", "characters", 8, 128, _options.Length, n => Set(_options with { Length = n })),
            Ui.Line(14, Check("A–Z", _options.Upper, on => Set(_options with { Upper = on })), Check("a–z", _options.Lower, on => Set(_options with { Lower = on })),
                Check("0–9", _options.Digits, on => Set(_options with { Digits = on })), Check("!@#", _options.Symbols, on => Set(_options with { Symbols = on }))),
            Check("Exclude Look-Alike Characters", _options.NoLookAlikes, on => Set(_options with { NoLookAlikes = on })));
        var separator = new TextBox { Text = _options.Separator, Width = 60, MaxLength = 3 };
        separator.TextChanged += (_, _) => Set(_options with { Separator = separator.Text ?? "" });
        var words = Ui.Column(8, Amount("Words", "words", 4, 12, _options.Words, n => Set(_options with { Words = n })), Ui.Line(10, Ui.Text("Separator"), separator));

        RadioButton Kind(string label, bool passphrase)
        {
            var r = new RadioButton { Content = label, GroupName = "kind", IsChecked = _options.Passphrase == passphrase };
            r.IsCheckedChanged += (_, _) =>
            {
                if (r.IsChecked != true) return;
                (chars.IsVisible, words.IsVisible) = (!passphrase, passphrase);
                Set(_options with { Passphrase = passphrase });
            };
            return r;
        }
        (chars.IsVisible, words.IsVisible) = (!_options.Passphrase, _options.Passphrase);
        Next();
        var box = new Border { Padding = new Thickness(12, 8, 6, 8), Child = Ui.Columns("*,Auto", text, Ui.IconButton("refresh", "Generate Another", Next)) }.With("card");
        return (new StackPanel { Width = 340, Spacing = 12, Children = { box, strength, Ui.Line(18, Kind("Password", false), Kind("Passphrase", true)), chars, words } }, () => password);
    }
}

/// <summary>A secret in big numbered tiles, for reading it out or typing it on another device.</summary>
public static class LargeType
{
    public static void Show(Window owner, string text)
    {
        var tiles = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 6, LineSpacing = 6 };
        var n = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var big = new TextBlock { FontFamily = Ui.Mono, FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center };
            Ui.Colour(big, rune.ToString());
            tiles.Children.Add(new Border { Width = 60, Height = 86, Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { big, Ui.Centre(Ui.Text($"{++n}", "secondary", 11)) } } }.With("card"));
        }
        var w = new Dialog("Large Type", 760);
        w.Body.Children.AddRange([new ScrollViewer { MaxHeight = 480, Content = tiles }, Ui.Centre(Ui.Text("Press Esc or click anywhere to close.", "secondary", 12))]);
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        w.PointerPressed += (_, _) => w.Close();
        _ = w.ShowDialog(owner);
    }
}
