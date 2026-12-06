using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DeskDancer.Platform;
using DeskDancer.Reminders;

namespace DeskDancer.Ui;

/// <summary>The colours the note and the Reminders window share with the Settings window, and the buttons' look.</summary>
static class ReminderLook
{
    public static readonly IBrush Page = Brush("#1d2033"), CardFill = Brush("#2a2e45"), CardEdge = Brush("#474c6b"),
        Field = Brush("#171a2a"), Accent = Brush("#3cf2ff"), AccentDark = Brush("#1f8a99"), Ink = Brush("#e8ebff"),
        Muted = Brush("#9aa0c3"), Warning = Brush("#ffb85c"), ButtonFill = Brush("#343955"), ButtonHover = Brush("#42486b"),
        Gold = Brush("#ffd166"), NoteFill = Brush("#f71b1d3a");

    public static SolidColorBrush Brush(string colour) => new(Color.Parse(colour));

    static readonly Dictionary<string, IBrush> Colours = [];

    /// <summary>The brush of one of a reminder's colours (see <see cref="ReminderColours"/>); gold for "" and for what is none of them.</summary>
    public static IBrush Of(string? colour)
    {
        string clean = ReminderColours.Clean(colour);
        if (clean == "") return Gold;
        // (Only the eight are kept: a colour of the user's own can be any of millions.)
        if (ReminderColours.IsCustom(clean)) return Brush(clean);
        if (!Colours.TryGetValue(clean, out var brush)) Colours[clean] = brush = Brush(ReminderColours.HexOf(clean));
        return brush;
    }

    /// <summary>
    /// The brush for words in one of a reminder's colours on the note: the colour itself, or a
    /// lighter one where it would be too dark to read there (<see cref="ReminderColours.TextHexOf"/>).
    /// </summary>
    public static IBrush TextOf(string? colour)
    {
        string hex = ReminderColours.HexOf(colour), legible = ReminderColours.TextHexOf(colour);
        return legible == hex ? Of(colour) : Brush(legible);
    }

    /// <summary>A dot in one of a reminder's colours, for the lists of the Reminders window. Its Tag is the colour as it is kept ("" for gold).</summary>
    public static Avalonia.Controls.Shapes.Ellipse Dot(string? colour, double size = 10) =>
        new() { Width = size, Height = size, Fill = Of(colour), VerticalAlignment = VerticalAlignment.Center, Tag = ReminderColours.Clean(colour) };

    /// <summary>Saves what a window looks like to a PNG.</summary>
    public static void Snapshot(Window window, string path)
    {
        if (window.Content is not Control content || content.Bounds.Width < 1 || content.Bounds.Height < 1) return;
        double s = window.RenderScaling;
        using var target = new RenderTargetBitmap(
            new PixelSize((int)Math.Ceiling(content.Bounds.Width * s), (int)Math.Ceiling(content.Bounds.Height * s)), new Vector(96 * s, 96 * s));
        target.Render(content);
        target.Save(path, new PngBitmapEncoderOptions());
    }

    /// <summary>Gives the buttons, lists and switches of a window these colours, for that window alone.</summary>
    public static void Restyle(Window window)
    {
        var resources = window.Resources;
        foreach (string key in new[] { "ButtonBackground", "ComboBoxBackground" }) resources[key] = ButtonFill;
        foreach (string key in new[] { "ButtonBackgroundPointerOver", "ComboBoxBackgroundPointerOver" }) resources[key] = ButtonHover;
        foreach (string key in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver" })
            resources[key] = AccentDark;
        foreach (string key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ComboBoxForeground" }) resources[key] = Ink;
        resources["ButtonBackgroundPressed"] = Accent;
        resources["ButtonForegroundPressed"] = Brushes.Black;
        foreach (string key in new[] { "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed",
                     "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed" })
            resources[key] = Accent;
        foreach (string key in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" })
            resources[key] = Field;
    }
}

/// <summary>
/// THE NOTE A MATE HOLDS UP WHEN A REMINDER IS DUE: what it is, when, and buttons to answer it.
/// <para>
/// <see cref="ReminderKeeper"/> makes one, fills it in (<see cref="Fill"/>) and shows it: a
/// little window of its own that floats just above the mate and follows it about, always on
/// top, and never taking the keyboard from what the user is typing in. It is shown as a
/// window that belongs to the mate's (its owner), which keeps it in front of the mate's own
/// window: that one reaches up past the note, to leave the mate room to jump. It stays until
/// it is answered. Its edge, and the line that says who reminds you, are in the reminder's
/// colour (<see cref="SetColour"/>): gold, unless the reminder or its calendar was given another.
/// </para>
/// <list type="bullet">
/// <item>Open the link (only when the reminder has a web address): opens it, and is done;</item>
/// <item>Done: seen, not said again;</item>
/// <item>In 10 min: said again in so many minutes (an option on the Reminders window);</item>
/// <item>Turn reminders off: switches every reminder off at once (they come back on from a
/// mate's menu, the Settings window or the Reminders window).</item>
/// </list>
/// </summary>
public sealed class ReminderNote : Window
{
    /// <summary>How wide the note is, and how far above the mate it floats, in device-independent pixels.</summary>
    public const double NoteWidth = 320, Gap = 8;

    readonly MateWindow _mate;
    readonly Border _panel;
    readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(40) };
    PixelPoint _placed = new(int.MinValue, int.MinValue);

    public TextBlock NameLine { get; } = Line(13, ReminderLook.Gold);
    public TextBlock TitleLine { get; } = Line(18, Brushes.White);
    public TextBlock WhenLine { get; } = Line(14, ReminderLook.Ink);
    public TextBlock PlaceLine { get; } = Line(13, ReminderLook.Muted);
    public TextBlock MoreLine { get; } = Line(12, ReminderLook.Muted);
    public Button OpenButton { get; }
    public Button DoneButton { get; }
    public Button SnoozeButton { get; }
    public Button OffButton { get; }
    /// <summary>The colour of the note's edge (one of <see cref="ReminderColours"/>; "" is gold), and the edge itself as it is drawn.</summary>
    public string Colour { get; private set; } = "";
    public IBrush? Edge => _panel.BorderBrush;

    /// <summary>A note above <paramref name="mate"/>; <paramref name="answered"/> is told which button was pressed: "open", "done", "snooze" or "off".</summary>
    public ReminderNote(MateWindow mate, Action<string> answered)
    {
        _mate = mate;
        Title = "DeskDancer - Reminder";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;      // (it never takes the keyboard from what the user is typing in)
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ReminderLook.Restyle(this);

        Button Answer(string what)
        {
            var button = new Button { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
            button.Click += (_, _) => answered(what);
            return button;
        }
        OpenButton = Answer("open");
        DoneButton = Answer("done");
        SnoozeButton = Answer("snooze");
        OffButton = Answer("off");
        OffButton.Background = Brushes.Transparent;
        OffButton.BorderThickness = new Thickness(0);
        OffButton.Foreground = ReminderLook.Muted;
        OffButton.FontSize = 12;
        OffButton.Padding = new Thickness(0, 2);
        OffButton.HorizontalAlignment = HorizontalAlignment.Left;
        TitleLine.FontWeight = FontWeight.SemiBold;

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, LineSpacing = 6, Children = { OpenButton, DoneButton, SnoozeButton } };
        _panel = new Border
        {
            Width = NoteWidth,
            Background = ReminderLook.NoteFill,
            BorderBrush = ReminderLook.Gold,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 6, Children = { NameLine, TitleLine, WhenLine, PlaceLine, MoreLine, buttons, OffButton } },
        };
        Content = _panel;

        _follow.Tick += (_, _) => Place();
        Opened += (_, _) =>
        {
            Place();
            _follow.Start();
        };
        Closed += (_, _) => _follow.Stop();
    }

    static TextBlock Line(double size, IBrush colour) =>
        new() { FontSize = size, Foreground = colour, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>
    /// Fills the note in for <paramref name="what"/> (one of <see cref="ReminderBook.Due"/>),
    /// said by the mate called <paramref name="mate"/> at <paramref name="now"/>.
    /// <paramref name="more"/> is how many others are waiting behind it,
    /// <paramref name="snoozeMinutes"/> what "remind me again" waits, and
    /// <paramref name="colour"/> the colour of its edge (see <see cref="SetColour"/>).
    /// </summary>
    public void Fill(Occurrence what, string mate, long now, int more, int snoozeMinutes, string colour = "")
    {
        SetColour(colour);
        NameLine.Text = $"{mate} reminds you";
        TitleLine.Text = ReminderWords.Title(what);
        string soon = ReminderWords.HowSoon(what.Start, now), when = ReminderWords.When(what, now);
        WhenLine.Text = what.Kind == "timer" ? "Your timer is up" : what.AllDay || soon == "" ? when : $"{when} ({soon})";
        string where = string.Join(" · ", new[] { what.Place, what.Calendar }.Where(part => part != ""));
        PlaceLine.Text = where;
        PlaceLine.IsVisible = where != "";
        MoreLine.Text = $"Waiting after this one: {more}";
        MoreLine.IsVisible = more > 0;
        OpenButton.Content = "Open the link";
        OpenButton.IsVisible = what.Link != "";
        ToolTip.SetTip(OpenButton, what.Link != "" ? what.Link : null);
        DoneButton.Content = "Done";
        SnoozeButton.Content = $"In {snoozeMinutes} min";
        OffButton.Content = "Turn reminders off";
        Place();
    }

    /// <summary>
    /// Gives the note's edge, and the line that says who reminds you, one of a reminder's
    /// colours (see <see cref="ReminderColours"/>: one of the eight, or one of the user's own);
    /// "" and anything that is no colour is gold.
    /// </summary>
    public void SetColour(string? colour)
    {
        string clean = ReminderColours.Clean(colour);
        if (clean == Colour && _panel.BorderBrush is ISolidColorBrush edge && edge.Color == Color.Parse(ReminderColours.HexOf(clean))) return;
        Colour = clean;
        var brush = ReminderLook.Of(clean);
        _panel.BorderBrush = brush;
        // (The line that says who reminds you is words: in a dark colour of the user's own it is made light enough to read.)
        NameLine.Foreground = ReminderColours.TextHexOf(clean) == ReminderColours.HexOf(clean) ? brush : ReminderLook.TextOf(clean);
    }

    /// <summary>Saves what the note looks like to a PNG.</summary>
    public void Snapshot(string path) => ReminderLook.Snapshot(this, path);

    /// <summary>The note's size on the screen, in the units screens are measured in.</summary>
    public PixelSize SizeOnScreen
    {
        get
        {
            var size = Bounds.Size;
            if (!IsVisible || size.Width < 1 || size.Height < 1)
            {
                // Not on the screen yet: as big as what is in it asks to be.
                _panel.Measure(Size.Infinity);
                size = _panel.DesiredSize;
            }
            double scaling = ScreenUnits.PerDip(IsVisible ? this : _mate);
            return new PixelSize((int)Math.Ceiling(size.Width * scaling), (int)Math.Ceiling(size.Height * scaling));
        }
    }

    /// <summary>
    /// Keeps the note just above the mate holding it (beside it where there is no room above),
    /// inside the screen the mate is on: clear of the part of the mate's window that takes
    /// clicks while it rests (<see cref="MateWindow.SolidOnScreen"/>), not only of its body.
    /// </summary>
    void Place()
    {
        double scaling = ScreenUnits.PerDip(IsVisible ? this : _mate);
        var at = PlaceFor(_mate.SolidOnScreen, SizeOnScreen, _mate.ScreenArea, (int)Math.Round(Gap * scaling));
        if (at == _placed) return;
        _placed = at;
        Position = at;
    }

    /// <summary>
    /// Where a note of <paramref name="size"/> goes for a mate that takes up
    /// <paramref name="body"/>, on a screen whose usable part is <paramref name="area"/> (all
    /// in the same units): centred above the mate, <paramref name="gap"/> clear of it; beside
    /// it (on the roomier side) when there is no room above; and always whole on the screen.
    /// </summary>
    public static PixelPoint PlaceFor(PixelRect body, PixelSize size, PixelRect area, int gap)
    {
        int x = body.X + (int)Math.Floor((body.Width - size.Width) / 2.0), y = body.Y - gap - size.Height;
        if (y < area.Y)
        {
            int roomRight = area.Right - body.Right, roomLeft = body.X - area.X;
            x = roomRight >= roomLeft ? body.Right + gap : body.X - gap - size.Width;
            y = body.Y;
        }
        x = Math.Clamp(x, area.X, Math.Max(area.X, area.Right - size.Width));
        y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - size.Height));
        return new PixelPoint(x, y);
    }
}
