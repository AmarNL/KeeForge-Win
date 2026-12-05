using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The small building blocks every window shares.</summary>
public static class Ui
{
    public static readonly FontFamily Mono = new("Cascadia Mono,Consolas,SF Mono,Menlo,DejaVu Sans Mono,monospace");
    public const string Hidden = "••••••••••••";

    public static TextBlock Text(string text, string classes = "", double size = 13) => new TextBlock
    { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.With(classes);

    public static TextBlock Wrapped(string text, string classes = "", double size = 13)
    {
        var t = Text(text, classes, size);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    public static T With<T>(this T control, string classes) where T : Control
    {
        control.Classes.AddRange(classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return control;
    }

    public static T Named<T>(this T control, string name) where T : Control
    {
        control.Name = name;
        return control;
    }

    public static T At<T>(this T control, int column, int row = 0) where T : Control
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        return control;
    }

    public static StackPanel Column(double spacing, params Control?[] items) => Stack(Orientation.Vertical, spacing, items);
    public static StackPanel Line(double spacing, params Control?[] items) => Stack(Orientation.Horizontal, spacing, items);

    private static StackPanel Stack(Orientation o, double spacing, Control?[] items)
    {
        var p = new StackPanel { Orientation = o, Spacing = spacing };
        p.Children.AddRange(items.OfType<Control>());
        return p;
    }

    public static Grid Columns(string widths, params Control?[] items)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(widths) };
        for (var i = 0; i < items.Length; i++) if (items[i] is { } c) g.Children.Add(c.At(i));
        return g;
    }

    public static Button IconButton(string icon, string tip, Func<Task> run, double size = 16)
    {
        var b = new Button { Content = new Glyph(icon, size), Classes = { "icon" } };
        ToolTip.SetTip(b, tip);
        AutomationProperties.SetName(b, tip);
        b.Click += async (_, _) => await App.Try(b, run);
        return b;
    }

    public static Button IconButton(string icon, string tip, Action run, double size = 16) => IconButton(icon, tip, () => { run(); return Task.CompletedTask; }, size);

    public static Button Button(string text, string style, Func<Task> run)
    {
        var b = new Button { Content = text, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center }.With(style);
        b.Click += async (_, _) => await App.Try(b, run);
        return b;
    }

    public static Button Button(string text, string style, Action run) => Button(text, style, () => { run(); return Task.CompletedTask; });

    /// <summary>A copy button that shows a green tick for a moment.</summary>
    public static Button CopyButton(string tip, Func<Task> copy)
    {
        Button b = null!;
        b = IconButton("copy", tip, async () =>
        {
            await copy();
            b.Content = new Glyph("check").With("success");
            DispatcherTimer.RunOnce(() => b.Content = new Glyph("copy"), TimeSpan.FromSeconds(1.5));
        });
        return b;
    }

    /// <summary>A rounded group of rows with lines between them.</summary>
    public static Border Card(IEnumerable<Control?> rows)
    {
        var p = new StackPanel();
        foreach (var row in rows.OfType<Control>())
        {
            if (p.Children.Count > 0) p.Children.Add(new Border { Margin = new Thickness(14, 0, 0, 0) }.With("line"));
            p.Children.Add(row);
        }
        return new Border { Child = p, IsVisible = p.Children.Count > 0 }.With("card");
    }

    /// <summary>A grey label on the right of its column, the value, then the buttons.</summary>
    public static Border Field(string label, Control value, params Control?[] buttons)
    {
        value.VerticalAlignment = VerticalAlignment.Center;
        var name = Text(label, "secondary", 12);
        name.TextAlignment = TextAlignment.Right;
        name.Margin = new Thickness(0, 0, 16, 0);
        ToolTip.SetTip(name, label);
        return new Border { MinHeight = 36, Padding = new Thickness(0, 4, 8, 4), Child = Columns("120,*,Auto", name, value, Line(2, buttons)) };
    }

    public static TextBox Secret(string name, string placeholder = "")
    {
        var box = new TextBox { PasswordChar = '•', PlaceholderText = placeholder, Name = name };
        ToggleEye(box);
        return box;
    }

    public static void ToggleEye(TextBox box)
    {
        Button eye = null!;
        eye = IconButton("eye", "Show or Hide", () =>
        {
            box.RevealPassword = !box.RevealPassword;
            eye.Content = new Glyph(box.RevealPassword ? "eyeoff" : "eye", 15);
        }, 15);
        (eye.Width, eye.Height, eye.Focusable) = (26, 24, false);
        box.InnerRightContent = eye.With("secondary");
    }

    /// <summary>Digits in blue and symbols in orange, so similar characters stand apart.</summary>
    public static void Colour(TextBlock block, string text)
    {
        // Text set earlier would stay in front of the coloured parts.
        (block.Text, block.Inlines) = (null, []);
        for (int i = 0, j; i < text.Length; i = j)
        {
            var kind = Kind(text[i]);
            for (j = i + 1; j < text.Length && Kind(text[j]) == kind; j++) { }
            var run = new Run(text[i..j]);
            if (kind != null) run.Bind(TextElement.ForegroundProperty, block.GetResourceObservable(kind));
            block.Inlines.Add(run);
        }
        static string? Kind(char c) => char.IsDigit(c) ? "Digits" : char.IsLetter(c) ? null : "Symbols";
    }

    public static Control Strength(string password, bool bits = false)
    {
        var (level, name, size) = Passwords.Strength(password);
        var tone = level switch { 1 => "danger", 2 => "warning", _ => "success" };
        var bars = Line(3);
        for (var i = 1; i <= 4; i++)
        {
            var bar = new Border { Width = 18, Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
            bar.Bind(Border.BackgroundProperty, bar.GetResourceObservable(i > level ? "Fill" : level switch { 1 => "Danger", 2 => "Warning", _ => "Success" }));
            bars.Children.Add(bar);
        }
        return Line(8, bars, Text(bits ? $"{name} · ~{size} bits" : name, tone, 11));
    }

    public static Control Empty(string icon, string title, string text, Control? action = null) => new StackPanel
    {
        Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 260,
        Children =
        {
            new Glyph(icon, 34) { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) }.With("secondary"),
            Centre(Text(title, "bold", 15)), Centre(Wrapped(text, "secondary", 12)), action ?? new Control(),
        },
    };

    public static TextBlock Centre(TextBlock t) { t.TextAlignment = TextAlignment.Center; return t; }

    /// <summary>The gold key and X on dark ink, as in the app icon.</summary>
    public static Border Logo(double size)
    {
        var gold = new SolidColorBrush(Color.Parse("#E8B84B"));
        var key = new Glyph("goldkey", size * 0.62) { Foreground = gold, Margin = new Thickness(size * 0.12, 0, 0, size * 0.04), HorizontalAlignment = HorizontalAlignment.Left };
        var x = new Glyph("bigx", size * 0.34) { Foreground = gold, Margin = new Thickness(0, 0, size * 0.13, size * 0.21), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.23), Background = new SolidColorBrush(Color.Parse("#1E2238")),
            Child = new Panel { Children = { key, x } },
        };
    }

    public static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? Plural((int)d.TotalMinutes, "minute", "minutes") + " ago"
            : d.TotalDays < 1 ? Plural((int)d.TotalHours, "hour", "hours") + " ago" : d.TotalDays < 7 ? Plural((int)d.TotalDays, "day", "days") + " ago"
            : d.TotalDays < 30 ? Plural((int)(d.TotalDays / 7), "week", "weeks") + " ago" : d.TotalDays < 365 ? Plural((int)(d.TotalDays / 30.4), "month", "months") + " ago"
            : Plural((int)(d.TotalDays / 365), "year", "years") + " ago";
    }

    public static MenuItem Item(string text, Action run, bool enabled = true, bool? check = null)
    {
        var m = new MenuItem { Header = text.Replace("_", "__"), IsEnabled = enabled };
        if (check is { } on) (m.ToggleType, m.IsChecked) = (MenuItemToggleType.CheckBox, on);
        m.Click += (_, _) => run();
        return m;
    }

    public static MenuFlyout Menu(params Control?[] items)
    {
        var f = new MenuFlyout();
        foreach (var i in items.OfType<Control>()) f.Items.Add(i);
        return f;
    }
}

/// <summary>A live one-time code with a ring that empties as the code runs out.</summary>
public sealed class CodeView : StackPanel
{
    private sealed class Ring : Control
    {
        public double Left;
        public bool Late;
        public TextBlock Text = null!;
        public override void Render(DrawingContext c)
        {
            IBrush Get(string key) => this.TryFindResource(key, ActualThemeVariant, out var b) && b is IBrush x ? x : Brushes.Gray;
            var r = Bounds.Width / 2 - 1.5;
            var mid = Bounds.Center - Bounds.Position;
            c.DrawEllipse(null, new Pen(Get("Fill"), 2.4), mid, r, r);
            var angle = Math.Min(Left, 0.9999) * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(mid.X, mid.Y - r), false);
                s.ArcTo(new Point(mid.X - r * Math.Sin(angle), mid.Y - r * Math.Cos(angle)), new Size(r, r), 0, Left > 0.5, SweepDirection.CounterClockwise);
            }
            c.DrawGeometry(null, new Pen(Late ? Get("Symbols") : Text.Foreground, 2.4, lineCap: PenLineCap.Round), g);
        }
    }

    private readonly Totp _totp;
    private readonly TextBlock _text;
    private readonly Ring _ring;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public CodeView(Totp totp, double size)
    {
        (_totp, Orientation, Spacing) = (totp, Orientation.Horizontal, size / 2.2);
        _text = new TextBlock { FontFamily = Ui.Mono, FontSize = size, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }.With("accent");
        _ring = new Ring { Text = _text, Width = size * 0.9, Height = size * 0.9, VerticalAlignment = VerticalAlignment.Center };
        Children.AddRange([_text, _ring]);
        _timer.Tick += (_, _) => Update();
        Update();
    }

    private void Update()
    {
        var now = DateTimeOffset.Now;
        var code = _totp.Code(now);
        _text.Text = code.Length < 6 ? code : code[..((code.Length + 1) / 2)] + " " + code[((code.Length + 1) / 2)..];
        (_ring.Left, _ring.Late) = ((double)_totp.SecondsLeft(now) / _totp.Period, _totp.SecondsLeft(now) <= 5);
        _ring.InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Update(); _timer.Start(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _timer.Stop(); }
}
