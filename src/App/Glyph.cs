using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using KeeForgeX.Core;

namespace KeeForgeX.App;

/// <summary>The app's own icons, drawn on a 24-unit grid. A leading "/" marks an outline; the rest are filled.</summary>
public sealed class Glyph : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Glyph>();
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private readonly Geometry _shape;
    private readonly bool _outline;

    static Glyph() => AffectsRender<Glyph>(ForegroundProperty);

    public Glyph(string name, double size = 16)
    {
        var data = Shapes[name];
        _outline = data[0] == '/';
        _shape = Geometry.Parse(_outline ? data[1..] : data);
        (Width, Height) = (size, size);
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public override void Render(DrawingContext c)
    {
        using var _ = c.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24));
        if (_outline) c.DrawGeometry(null, new Pen(Foreground, 1.7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), _shape);
        else c.DrawGeometry(Foreground, null, _shape);
    }

    /// <summary>The icon a vault item shows: its own picture, or one of the 69 standard KeePass icons.</summary>
    public static Control For(VaultItem item, double size)
    {
        if (item.CustomIcon is { } data)
            try
            {
                using var s = new MemoryStream(data);
                return new Image { Source = Bitmap.DecodeToWidth(s, (int)size * 2), Width = size, Height = size };
            }
            catch (Exception) { } // A damaged picture falls back to the standard icon.
        // Some apps leave groups on icon 0, the key, where KeeForge shows a folder.
        return Standard(item is VaultGroup && item.Icon == 0 ? 48 : item.Icon, size);
    }

    public static Glyph Standard(int id, double size)
    {
        var (name, color) = id >= 0 && id < StandardIcons.Length ? StandardIcons[id] : StandardIcons[0];
        var icon = new Glyph(name, size) { Classes = { "standard" } };
        // Style priority lets a selected row turn the icon white.
        icon.SetValue(ForegroundProperty, new SolidColorBrush(Color.Parse(color)), Avalonia.Data.BindingPriority.Template);
        return icon;
    }

    public static int StandardCount => StandardIcons.Length;

    private const string Blue = "#1A86FF", Gold = "#F5BE1B", Red = "#FF4A3F", Gray = "#8E8E93", Green = "#30B94D", Orange = "#FF9500",
        Brown = "#A2845E", Purple = "#AF52DE", Teal = "#3FB1C9", Pink = "#F0456F";

    private static readonly (string Name, string Color)[] StandardIcons =
    [
        ("goldkey", Gold), ("globe", Blue), ("warning", Red), ("server", Gray), ("pin", Red), ("chat", Blue), ("gear", Gray), ("notepad", Gold),
        ("plug", Gray), ("idcard", Blue), ("doc", Blue), ("camera", Gray), ("antenna", Red), ("goldkey", Gold), ("bolt", Gold), ("printer", Teal),
        ("globe", Blue), ("disc", Blue), ("display", Blue), ("mail", Teal), ("gear", Gray), ("clipboard", Orange), ("doc", Blue), ("display", Blue),
        ("bolt", Gold), ("tray", Teal), ("drive", Blue), ("drive", Gray), ("play", Purple), ("lockfill", Gold), ("terminal", Green), ("printer", Gray),
        ("grid", Purple), ("play", Green), ("sliders", Gray), ("globe", Blue), ("archive", Brown), ("bank", Green), ("display", Blue), ("clockfill", Blue),
        ("mail", Teal), ("flag", Red), ("chip", Green), ("trashfill", Green), ("pencil", Gold), ("xcircle", Red), ("info", Blue), ("archive", Brown),
        ("folder", Blue), ("folder", Blue), ("folder", Orange), ("unlockfill", Gold), ("lockfill", Gold), ("checkcircle", Green), ("pencil", Gray), ("photo", Blue),
        ("book", Brown), ("list", Purple), ("person", Gold), ("hammer", Gray), ("house", Orange), ("star", Gold), ("laptop", Gray), ("pencil", Pink),
        ("laptop", Gray), ("book", Purple), ("banknote", Green), ("rosette", Red), ("phone", Blue),
    ];

    private static readonly Dictionary<string, string> Shapes = new()
    {
        // Outlines: buttons and sidebar rows.
        ["key"] = "/M12,2.5 A4.7,4.7 0 1 1 11.99,2.5 Z M12,12 V21.5 M12,17 H15.2 M12,21 H15.2",
        ["timer"] = "/M12,5.5 A8,8 0 1 1 11.99,5.5 Z M12,9.5 V13.5 L14.8,15.2 M9.8,2.2 H14.2",
        ["passkey"] = "/M9,3.5 A3.6,3.6 0 1 1 8.99,3.5 Z M2,20 C2,15.5 5,13.6 9,13.6 C10.4,13.6 11.6,13.8 12.6,14.3 M18,9.5 A2.6,2.6 0 1 1 17.99,9.5 Z M18,14.7 V21.2 M18,18.6 H20.2",
        ["trash"] = "/M4,6.5 H20 M9,6.5 V4 H15 V6.5 M5.8,6.5 L6.8,20.5 H17.2 L18.2,6.5 M10,10 L10.3,17 M14,10 L13.7,17",
        ["tag"] = "/M3.5,4.5 V11.8 L12.4,20.7 L20.7,12.4 L11.8,3.5 H4.5 Z M7.9,7.4 A0.5,0.5 0 1 1 7.89,7.4 Z",
        ["search"] = "/M10.5,3.8 A6.6,6.6 0 1 1 10.49,3.8 Z M15.4,15.4 L20.5,20.5",
        ["plus"] = "/M12,4.5 V19.5 M4.5,12 H19.5",
        ["minus"] = "/M5,12 H19",
        ["close"] = "/M6,6 L18,18 M18,6 L6,18",
        ["sort"] = "/M8,4 V20 M4.3,16.3 L8,20 L11.7,16.3 M16,20 V4 M12.3,7.7 L16,4 L19.7,7.7",
        ["copy"] = "/M9.5,7.5 H18 A1.5,1.5 0 0 1 19.5,9 V20 A1.5,1.5 0 0 1 18,21.5 H9.5 A1.5,1.5 0 0 1 8,20 V9 A1.5,1.5 0 0 1 9.5,7.5 Z M5.8,17 A1.3,1.3 0 0 1 4.5,15.7 V4 A1.5,1.5 0 0 1 6,2.5 H14 A1.4,1.4 0 0 1 15.4,3.9",
        ["eye"] = "/M2,12 C5,7 8.3,5.2 12,5.2 C15.7,5.2 19,7 22,12 C19,17 15.7,18.8 12,18.8 C8.3,18.8 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z",
        ["eyeoff"] = "/M2,12 C5,7 8.3,5.2 12,5.2 C15.7,5.2 19,7 22,12 C19,17 15.7,18.8 12,18.8 C8.3,18.8 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z M4,3.5 L20,20.5",
        ["large"] = "/M2,18.5 L5.6,9.5 L9.2,18.5 M3.3,15.6 H7.9 M11,18.5 L16.4,4.8 L21.8,18.5 M12.9,14 H19.9",
        ["open"] = "/M11,5 H6 A1.5,1.5 0 0 0 4.5,6.5 V18 A1.5,1.5 0 0 0 6,19.5 H17.5 A1.5,1.5 0 0 0 19,18 V13 M14.5,4 H20 V9.5 M20,4 L11.5,12.5",
        ["check"] = "/M5,12.8 L9.8,17.5 L19,6.8",
        ["clock"] = "/M12,3.5 A8.5,8.5 0 1 1 11.99,3.5 Z M12,7.5 V12 L15.2,14",
        ["lock"] = "/M6.5,10.5 H17.5 A1.5,1.5 0 0 1 19,12 V19.5 A1.5,1.5 0 0 1 17.5,21 H6.5 A1.5,1.5 0 0 1 5,19.5 V12 A1.5,1.5 0 0 1 6.5,10.5 Z M8,10.5 V7 A4,4 0 0 1 16,7 V10.5",
        ["adjust"] = "/M3,7 H12 M17,7 H21 M14.5,4.5 A2.5,2.5 0 1 1 14.49,4.5 Z M3,17 H7 M12,17 H21 M9.5,14.5 A2.5,2.5 0 1 1 9.49,14.5 Z",
        ["menu"] = "/M4,6.5 H20 M4,12 H20 M4,17.5 H20",
        ["sidebar"] = "/M4.5,4.5 H19.5 A1.5,1.5 0 0 1 21,6 V18 A1.5,1.5 0 0 1 19.5,19.5 H4.5 A1.5,1.5 0 0 1 3,18 V6 A1.5,1.5 0 0 1 4.5,4.5 Z M9,4.5 V19.5",
        ["down"] = "/M6,9 L12,15 L18,9",
        ["right"] = "/M9,6 L15,12 L9,18",
        ["pen"] = "/M4,20 L5,15.5 L16.2,4.3 A1.6,1.6 0 0 1 18.5,4.3 L19.7,5.5 A1.6,1.6 0 0 1 19.7,7.8 L8.5,19 Z",
        ["refresh"] = "/M19.5,8 A8.3,8.3 0 1 0 20.3,13 M20,3.5 V8.3 H15.2",
        ["clip"] = "/M19.5,11 L11.5,19 A4.6,4.6 0 0 1 5,12.5 L13,4.5 A3,3 0 0 1 17.3,8.8 L9.5,16.6 A1.4,1.4 0 0 1 7.5,14.6 L14.5,7.6",
        ["newdb"] = "/M14,3 H6.5 A1.5,1.5 0 0 0 5,4.5 V19.5 A1.5,1.5 0 0 0 6.5,21 H17.5 A1.5,1.5 0 0 0 19,19.5 V8 Z M14,3 V8 H19 M12,11 V17 M9,14 H15",
        ["openfile"] = "/M3,18.5 V6 A1.5,1.5 0 0 1 4.5,4.5 H9 L11,6.8 H18 A1.5,1.5 0 0 1 19.5,8.3 V10.5 M3,18.5 L6,10.5 H21.5 L18.8,18 A1.5,1.5 0 0 1 17.4,19 H3.4 Z",
        ["computer"] = "/M4.5,4 H19.5 A1.5,1.5 0 0 1 21,5.5 V15 A1.5,1.5 0 0 1 19.5,16.5 H4.5 A1.5,1.5 0 0 1 3,15 V5.5 A1.5,1.5 0 0 1 4.5,4 Z M12,16.5 V20 M8,20 H16",
        ["more"] = "/M5,11.8 A0.4,0.4 0 1 1 4.99,11.8 Z M12,11.8 A0.4,0.4 0 1 1 11.99,11.8 Z M19,11.8 A0.4,0.4 0 1 1 18.99,11.8 Z",
        ["alert"] = "/M12,3.8 L21.5,20 H2.5 Z M12,10 V14.5 M12,17.2 V17.3",
        ["wand"] = "/M4,20 L14.5,9.5 M17.5,2.5 V7.5 M15,5 H20 M19,12 V15 M17.5,13.5 H20.5 M9,3.5 V6.5 M7.5,5 H10.5",

        // Filled: the standard KeePass icons.
        ["goldkey"] = "F1 M12,1.5 A5.5,5.5 0 1 1 11.99,1.5 Z M12,4 A1.6,1.6 0 1 0 12.01,4 Z M10,11 H14 V14 L15.5,15.2 L14,16.4 L15.5,17.8 L14,19 V20.5 L12,22.5 L10,20.5 Z",
        ["bigx"] = "M4,1.2 L12,9.2 L20,1.2 L22.8,4 L14.8,12 L22.8,20 L20,22.8 L12,14.8 L4,22.8 L1.2,20 L9.2,12 L1.2,4 Z",
        ["folder"] = "M2,7 A2,2 0 0 1 4,5 H8.6 A1.6,1.6 0 0 1 9.8,5.6 L11,7 H20 A2,2 0 0 1 22,9 V17.5 A2,2 0 0 1 20,19.5 H4 A2,2 0 0 1 2,17.5 Z M2,9.6 V10.3 H22 V9.6 Z",
        ["globe"] = "/M12,2.8 A9.2,9.2 0 1 1 11.99,2.8 Z M12,2.8 C6.5,8 6.5,16 12,21.2 C17.5,16 17.5,8 12,2.8 M3.2,9 H20.8 M3.2,15 H20.8",
        ["warning"] = "M12,2.5 L22.5,21 H1.5 Z M11,9 V15 H13 V9 Z M11,16.8 V18.8 H13 V16.8 Z",
        ["server"] = "M3,3.5 H21 V8.5 H3 Z M3,9.7 H21 V14.3 H3 Z M3,15.5 H21 V20.5 H3 Z M16.5,5.2 V6.8 H18.5 V5.2 Z M16.5,11.2 V12.8 H18.5 V11.2 Z M16.5,17.2 V18.8 H18.5 V17.2 Z",
        ["pin"] = "F1 M8,2 H16 V4 L15,5 V10 L18,13 V15 H13 V21 L12,23 L11,21 V15 H6 V13 L9,10 V5 L8,4 Z",
        ["chat"] = "M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H11 L6,21.5 V17 H4 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z",
        ["gear"] = "M10.3,1.8 H13.7 L14.3,4.9 L16.3,5.8 L19,4 L21.3,6.4 L19.4,9 L20.2,11 L23,11.5 V14 L20,14.6 L19.2,16.6 L21,19.3 L18.6,21.6 L16,19.8 L14.2,20.5 L13.7,23 H10.3 L9.7,20.5 L7.8,19.7 L5.3,21.5 L2.9,19 L4.6,16.5 L3.8,14.6 L1,14 V11 L3.9,10.4 L4.7,8.4 L3,6 L5.3,3.6 L7.8,5.3 L9.7,4.5 Z M12,8.5 A4,4 0 1 1 11.99,8.5 Z",
        ["notepad"] = "M5,2.5 H19 A1.5,1.5 0 0 1 20.5,4 V20 A1.5,1.5 0 0 1 19,21.5 H5 A1.5,1.5 0 0 1 3.5,20 V4 A1.5,1.5 0 0 1 5,2.5 Z M7,7 V8.7 H17 V7 Z M7,11 V12.7 H17 V11 Z M7,15 V16.7 H13 V15 Z",
        ["plug"] = "F1 M7.5,2 H9.5 V7 H14.5 V2 H16.5 V7 H19 V11 C19,14.5 16.5,16.5 13,17 V22 H11 V17 C7.5,16.5 5,14.5 5,11 V7 H7.5 Z",
        ["idcard"] = "M4,4.5 H20 A2,2 0 0 1 22,6.5 V17.5 A2,2 0 0 1 20,19.5 H4 A2,2 0 0 1 2,17.5 V6.5 A2,2 0 0 1 4,4.5 Z M8,7.5 A2.2,2.2 0 1 1 7.99,7.5 Z M4.5,16.5 C4.5,13.8 6,13 8,13 C10,13 11.5,13.8 11.5,16.5 Z M14,9 V10.6 H19.5 V9 Z M14,13 V14.6 H18 V13 Z",
        ["doc"] = "M6,2 H14 L19.5,7.5 V20 A2,2 0 0 1 17.5,22 H6 A2,2 0 0 1 4,20 V4 A2,2 0 0 1 6,2 Z M7.5,11 V12.6 H16 V11 Z M7.5,15 V16.6 H16 V15 Z",
        ["camera"] = "M8.5,4.5 H15.5 L17,7 H20 A2,2 0 0 1 22,9 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V9 A2,2 0 0 1 4,7 H7 Z M12,9 A4.2,4.2 0 1 1 11.99,9 Z",
        ["antenna"] = "/M12,10 A2,2 0 1 1 11.99,10 Z M7.5,7.5 A6.4,6.4 0 0 0 7.5,16.5 M16.5,7.5 A6.4,6.4 0 0 1 16.5,16.5 M4.5,4.5 A10.6,10.6 0 0 0 4.5,19.5 M19.5,4.5 A10.6,10.6 0 0 1 19.5,19.5",
        ["bolt"] = "M13.5,1.5 L4,13.5 H11 L9.5,22.5 L20,9.8 H12.8 Z",
        ["printer"] = "M6.5,2.5 H17.5 V7 H6.5 Z M4,8 H20 A2,2 0 0 1 22,10 V17 H18.5 V13.5 H5.5 V17 H2 V10 A2,2 0 0 1 4,8 Z M7,15 H17 V21.5 H7 Z",
        ["disc"] = "M12,2 A10,10 0 1 1 11.99,2 Z M12,9 A3,3 0 1 1 11.99,9 Z",
        ["display"] = "M4,3.5 H20 A2,2 0 0 1 22,5.5 V15 A2,2 0 0 1 20,17 H14 V19 H16.5 V21 H7.5 V19 H10 V17 H4 A2,2 0 0 1 2,15 V5.5 A2,2 0 0 1 4,3.5 Z",
        ["mail"] = "M4,4.5 H20 A2,2 0 0 1 21.8,5.8 L12,13 L2.2,5.8 A2,2 0 0 1 4,4.5 Z M2,8 L12,15.3 L22,8 V17.5 A2,2 0 0 1 20,19.5 H4 A2,2 0 0 1 2,17.5 Z",
        ["clipboard"] = "M8.5,2 H15.5 V4 H18 A2,2 0 0 1 20,6 V20 A2,2 0 0 1 18,22 H6 A2,2 0 0 1 4,20 V6 A2,2 0 0 1 6,4 H8.5 Z M7.5,10 V11.6 H16.5 V10 Z M7.5,14 V15.6 H16.5 V14 Z",
        ["tray"] = "M6,4 H18 L22,13 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V13 Z M7.3,6 L4.3,13 H9 A3,3 0 0 0 15,13 H19.7 L16.7,6 Z",
        ["drive"] = "M5.5,4.5 H18.5 L21,12 H3 Z M3,13.5 H21 A1,1 0 0 1 22,14.5 V18.5 A1.5,1.5 0 0 1 20.5,20 H3.5 A1.5,1.5 0 0 1 2,18.5 V14.5 A1,1 0 0 1 3,13.5 Z M16.5,16 V17.6 H19 V16 Z",
        ["play"] = "M12,2 A10,10 0 1 1 11.99,2 Z M9.5,7.5 V16.5 L17,12 Z",
        ["lockfill"] = "M6,10 H7 V7 A5,5 0 0 1 17,7 V10 H18 A1.8,1.8 0 0 1 19.8,11.8 V20 A1.8,1.8 0 0 1 18,21.8 H6 A1.8,1.8 0 0 1 4.2,20 V11.8 A1.8,1.8 0 0 1 6,10 Z M9,10 H15 V7 A3,3 0 0 0 9,7 Z",
        ["unlockfill"] = "F1 M6,10 H15 V6.5 A3,3 0 0 1 21,6.5 V8 H22.8 V6.5 A5,5 0 0 0 13,6.5 V10 H6 A1.8,1.8 0 0 0 4.2,11.8 V20 A1.8,1.8 0 0 0 6,21.8 H18 A1.8,1.8 0 0 0 19.8,20 V11.8 A1.8,1.8 0 0 0 18,10 H6 Z",
        ["terminal"] = "M4,3.5 H20 A2,2 0 0 1 22,5.5 V18.5 A2,2 0 0 1 20,20.5 H4 A2,2 0 0 1 2,18.5 V5.5 A2,2 0 0 1 4,3.5 Z M5,8 L8.5,11 L5,14 L6.2,15.3 L11,11 L6.2,6.7 Z M12,14 V15.7 H18 V14 Z",
        ["grid"] = "M3,3 H8.2 V8.2 H3 Z M9.4,3 H14.6 V8.2 H9.4 Z M15.8,3 H21 V8.2 H15.8 Z M3,9.4 H8.2 V14.6 H3 Z M9.4,9.4 H14.6 V14.6 H9.4 Z M15.8,9.4 H21 V14.6 H15.8 Z M3,15.8 H8.2 V21 H3 Z M9.4,15.8 H14.6 V21 H9.4 Z M15.8,15.8 H21 V21 H15.8 Z",
        ["sliders"] = "/M3,7 H12 M17,7 H21 M14.5,4.5 A2.5,2.5 0 1 1 14.49,4.5 Z M3,17 H7 M12,17 H21 M9.5,14.5 A2.5,2.5 0 1 1 9.49,14.5 Z",
        ["archive"] = "M2.5,4 H21.5 V8.5 H2.5 Z M3.8,9.8 H20.2 V18.5 A1.8,1.8 0 0 1 18.4,20.3 H5.6 A1.8,1.8 0 0 1 3.8,18.5 Z M9,12 V13.8 H15 V12 Z",
        ["bank"] = "M12,2 L22,7.5 V9 H2 V7.5 Z M4.5,10.5 H7.5 V17 H4.5 Z M10.5,10.5 H13.5 V17 H10.5 Z M16.5,10.5 H19.5 V17 H16.5 Z M2,18.5 H22 V21 H2 Z",
        ["clockfill"] = "M12,2 A10,10 0 1 1 11.99,2 Z M11,6.5 V13 L15.8,15.7 L16.7,14.1 L12.8,11.9 V6.5 Z",
        ["flag"] = "M4.5,2 H6.5 V3.5 C10,2 14,6 20,4 V13.5 C14,15.5 10,11.5 6.5,13 V22 H4.5 Z",
        ["chip"] = "M6,6 H18 V18 H6 Z M9,9 V15 H15 V9 Z M8,2.5 H9.7 V5 H8 Z M14.3,2.5 H16 V5 H14.3 Z M8,19 H9.7 V21.5 H8 Z M14.3,19 H16 V21.5 H14.3 Z M2.5,8 H5 V9.7 H2.5 Z M2.5,14.3 H5 V16 H2.5 Z M19,8 H21.5 V9.7 H19 Z M19,14.3 H21.5 V16 H19 Z",
        ["trashfill"] = "M9,2.5 H15 V4.5 H20.5 V6.5 H3.5 V4.5 H9 Z M5,8 H19 L18,21.5 H6 Z M9,10.5 L9.4,18.5 H10.9 L10.6,10.5 Z M13.4,10.5 L13.1,18.5 H14.6 L15,10.5 Z",
        ["pencil"] = "M3,21 L4.2,15.8 L14.5,5.5 L18.5,9.5 L8.2,19.8 Z M15.6,4.4 L17.2,2.8 A1.6,1.6 0 0 1 19.4,2.8 L21.2,4.6 A1.6,1.6 0 0 1 21.2,6.8 L19.6,8.4 Z",
        ["xcircle"] = "M12,2 A10,10 0 1 1 11.99,2 Z M8.5,7 L7,8.5 L10.5,12 L7,15.5 L8.5,17 L12,13.5 L15.5,17 L17,15.5 L13.5,12 L17,8.5 L15.5,7 L12,10.5 Z",
        ["info"] = "M12,2 A10,10 0 1 1 11.99,2 Z M11,6.5 V8.7 H13 V6.5 Z M11,10.3 V17.5 H13 V10.3 Z",
        ["checkcircle"] = "M12,2 A10,10 0 1 1 11.99,2 Z M8.3,11.2 L6.8,12.7 L10.7,16.6 L17.4,9.1 L15.8,7.7 L10.6,13.5 Z",
        ["photo"] = "M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M7.5,7 A1.8,1.8 0 1 1 7.49,7 Z M4.5,17.5 L9.5,12 L12.5,15 L16,10.5 L19.5,17.5 Z",
        ["book"] = "M6,2 H19.5 V17 H6.5 A1.4,1.4 0 0 0 6.5,20 H19.5 V22 H6 A2.5,2.5 0 0 1 3.5,19.5 V4.5 A2.5,2.5 0 0 1 6,2 Z M8,6 V7.7 H16 V6 Z",
        ["list"] = "M3,5 H6 V8 H3 Z M8.5,5.6 H21 V7.4 H8.5 Z M3,10.5 H6 V13.5 H3 Z M8.5,11.1 H21 V12.9 H8.5 Z M3,16 H6 V19 H3 Z M8.5,16.6 H21 V18.4 H8.5 Z",
        ["person"] = "M12,2.5 A4.8,4.8 0 1 1 11.99,2.5 Z M2.8,21.5 C2.8,16 6.5,13.6 12,13.6 C17.5,13.6 21.2,16 21.2,21.5 Z",
        ["hammer"] = "F1 M3,7 L7.5,2.5 C10,1.8 13,2.5 15,4.5 L17.5,7 L16.5,8 L18,9.5 L15.8,11.7 L14.3,10.2 L13.2,11.3 L22,20 L19.8,22.2 L11,13.5 L10,14.5 L8,12.5 L11.5,9 C9.5,7 7.5,6.5 5,9 Z",
        ["house"] = "M12,2.2 L22.5,11.5 H19.5 V21 H14 V14.5 H10 V21 H4.5 V11.5 H1.5 Z",
        ["star"] = "M12,1.8 L15.1,8.6 L22.5,9.4 L17,14.4 L18.5,21.8 L12,18 L5.5,21.8 L7,14.4 L1.5,9.4 L8.9,8.6 Z",
        ["laptop"] = "M5.5,4 H18.5 A1.5,1.5 0 0 1 20,5.5 V16 H4 V5.5 A1.5,1.5 0 0 1 5.5,4 Z M6,6 V14 H18 V6 Z M1.5,17 H22.5 V18 A1.8,1.8 0 0 1 20.7,19.8 H3.3 A1.8,1.8 0 0 1 1.5,18 Z",
        ["banknote"] = "M2,6 H22 V18 H2 Z M12,8.8 A3.2,3.2 0 1 1 11.99,8.8 Z M4.5,11 V13 H6.5 V11 Z M17.5,11 V13 H19.5 V11 Z",
        ["rosette"] = "M12,2 A6.8,6.8 0 1 1 11.99,2 Z M12,5.8 A3,3 0 1 1 11.99,5.8 Z M7.5,15 L6,22.5 L12,19.5 L18,22.5 L16.5,15 C14,16.8 10,16.8 7.5,15 Z",
        ["phone"] = "M7.5,1.8 H16.5 A2,2 0 0 1 18.5,3.8 V20.2 A2,2 0 0 1 16.5,22.2 H7.5 A2,2 0 0 1 5.5,20.2 V3.8 A2,2 0 0 1 7.5,1.8 Z M7.3,4.8 V18 H16.7 V4.8 Z M10.5,19.3 V20.5 H13.5 V19.3 Z",
    };
}
