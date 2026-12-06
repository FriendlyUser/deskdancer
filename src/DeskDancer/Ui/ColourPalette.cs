using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using DeskDancer.Reminders;

namespace DeskDancer.Ui;

/// <summary>
/// THE COLOURS A REMINDER CAN BE GIVEN, AS A ROW OF ROUND BUTTONS: the eight that come with
/// the program (<see cref="ReminderColours.All"/>), the user's own colour if they have picked
/// one, and "Custom colour...", which opens the colour picker (<see cref="ColourDialog"/>) to
/// pick any colour at all.
/// <para>
/// The button of the colour in use has a ring around it. A colour of the user's own stays on
/// offer beside the eight after another is chosen, until the window is closed, so that trying
/// one of the eight does not lose it.
/// </para>
/// </summary>
public sealed class ColourPalette : WrapPanel
{
    /// <summary>What the choice that opens the colour picker is called, here and in the menus of the rows.</summary>
    public const string PickLabel = "Custom colour...";

    string _colour = "", _own = "";

    /// <summary>The round buttons of the eight colours, by what each is kept as ("" for gold).</summary>
    public Dictionary<string, Button> Swatches { get; } = [];
    /// <summary>The round button of the user's own colour: only there while they have one.</summary>
    public Button OwnSwatch { get; }
    /// <summary>"Custom colour...": opens the colour picker.</summary>
    public Button PickButton { get; }

    /// <summary>The colour in use, as it is kept: "" for gold, one of the eight, or "#rrggbb".</summary>
    public string Colour => _colour;
    /// <summary>The user's own colour on offer ("#rrggbb"), or "" for none.</summary>
    public string Own => _own;

    /// <summary>The user chose a colour (with a button here, or in the colour picker): what it is kept as.</summary>
    public event Action<string>? Chosen;

    /// <summary>
    /// Opens the colour picker, starting from the colour given, and answers with the colour
    /// picked ("#rrggbb"), or null if the user thought better of it. The window that holds
    /// this row sets it. (The smoke test puts an answer of its own here.)
    /// </summary>
    public Func<string, Task<string?>>? Ask;

    public ColourPalette()
    {
        Orientation = Orientation.Horizontal;
        LineSpacing = 4;
        foreach (var (key, name) in ReminderColours.Choices())
        {
            var swatch = Round(key, name);
            Swatches[key] = swatch;
            Children.Add(swatch);
        }
        OwnSwatch = Round("", "");
        OwnSwatch.IsVisible = false;
        Children.Add(OwnSwatch);
        PickButton = new Button
        {
            Content = PickLabel, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4), Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(PickButton, "Pick any colour");
        PickButton.Click += async (_, _) => await Pick();
        Children.Add(PickButton);
        Show("");
    }

    Button Round(string key, string name)
    {
        var swatch = new Button
        {
            Content = ReminderLook.Dot(key, 16),
            Tag = key,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(2),
            Margin = new Thickness(0, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(swatch, name);
        // (Its Tag is read when it is pressed: the button of the user's own colour changes what it stands for.)
        swatch.Click += (_, _) => Choose(swatch.Tag as string);
        return swatch;
    }

    /// <summary>Shows <paramref name="colour"/> as the one in use, without saying that the user chose it.</summary>
    public void Show(string? colour)
    {
        _colour = ReminderColours.Clean(colour);
        if (ReminderColours.IsCustom(_colour) && _own != _colour)
        {
            _own = _colour;
            OwnSwatch.Tag = _own;
            OwnSwatch.Content = ReminderLook.Dot(_own, 16);
            ToolTip.SetTip(OwnSwatch, ReminderColours.NameOf(_own));
            OwnSwatch.IsVisible = true;
        }
        foreach (var (key, swatch) in Swatches) Ring(swatch, key == _colour);
        Ring(OwnSwatch, _own != "" && _own == _colour);
    }

    /// <summary>The ring around the colour in use: the other buttons keep the room for one, so nothing moves.</summary>
    static void Ring(Button swatch, bool on)
    {
        swatch.BorderBrush = on ? ReminderLook.Ink : Brushes.Transparent;
        swatch.Classes.Set("chosen", on);
    }

    /// <summary>True if the button of a colour (as it is kept) has the ring of the one in use around it.</summary>
    public bool IsRinged(string colour)
    {
        string clean = ReminderColours.Clean(colour);
        var swatch = Swatches.TryGetValue(clean, out var found) ? found : clean == _own && _own != "" ? OwnSwatch : null;
        return swatch != null && swatch.IsVisible && swatch.Classes.Contains("chosen");
    }

    /// <summary>Chooses a colour, as pressing its button does.</summary>
    public void Choose(string? colour)
    {
        Show(colour);
        Chosen?.Invoke(_colour);
    }

    /// <summary>
    /// Opens the colour picker, as "Custom colour..." does, and chooses what is picked there.
    /// Returns the colour picked ("#rrggbb"), or null if none was.
    /// </summary>
    public async Task<string?> Pick()
    {
        if (Ask == null) return null;
        string? picked;
        try
        {
            picked = await Ask(_colour);
        }
        catch (Exception ex)
        {
            Log.Error("Could not show the colour picker", ex);
            return null;
        }
        if (!ReminderColours.IsCustom(picked)) return null;
        Choose(picked);
        return _colour;
    }
}

/// <summary>
/// THE COLOUR PICKER: a small window to pick any colour for a reminder or a calendar, opened
/// by "Custom colour..." on the Reminders window.
/// <para>
/// It has three pages (Avalonia's own colour picker, <see cref="ColorView"/>): the whole
/// spectrum to click in, a palette of ready-made colours, and the numbers of the colour, with
/// a box for its "#rrggbb". Under them is a sample of a reminder's note in the colour, as it
/// will look: the edge in the colour itself, the words made light enough to read if the colour
/// is a dark one. "Use this colour" answers with the colour (<see cref="Result"/>); Cancel,
/// Escape or closing the window answers with none.
/// </para>
/// <para>
/// A colour here has no see-through part: a reminder's colour is kept as "#rrggbb".
/// </para>
/// </summary>
public sealed class ColourDialog : Window
{
    /// <summary>Avalonia's colour picker, set to pick colours that are not see-through.</summary>
    public ColorView View { get; }
    /// <summary>The sample note: its edge is in the colour, and so is <see cref="SampleLine"/>, lightened if need be.</summary>
    public Border Sample { get; }
    public TextBlock SampleLine { get; }
    /// <summary>Says what the colour is ("#12abef"), under the sample.</summary>
    public TextBlock HexLine { get; }
    public Button UseButton { get; }
    public Button CancelButton { get; }

    /// <summary>The colour picked when the window was closed with "Use this colour" ("#rrggbb"), or null.</summary>
    public string? Result { get; private set; }

    /// <summary>The colour the picker is on now, as it would be kept: "#rrggbb" in small letters.</summary>
    public string Colour
    {
        get
        {
            var colour = View.Color;
            return $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}";
        }
    }

    /// <summary>A colour picker that starts on <paramref name="start"/> (a colour as it is kept; gold for "").</summary>
    public ColourDialog(string? start)
    {
        Title = "Choose a colour";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        Background = ReminderLook.Page;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ReminderLook.Restyle(this);

        View = new ColorView
        {
            Color = Color.Parse(ReminderColours.HexOf(start)),
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        SampleLine = new TextBlock { Text = "Your mate reminds you", FontSize = 12, FontWeight = FontWeight.SemiBold };
        Sample = new Border
        {
            Background = ReminderLook.NoteFill,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8),
            Child = new StackPanel
            {
                Spacing = 2,
                Children = { SampleLine, new TextBlock { Text = "A reminder in this colour", Foreground = ReminderLook.Ink, FontWeight = FontWeight.SemiBold } },
            },
        };
        HexLine = new TextBlock { Foreground = ReminderLook.Muted, FontSize = 12 };
        UseButton = new Button { Content = "Use this colour", CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        CancelButton = new Button { Content = "Cancel", CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), IsCancel = true };
        UseButton.Click += (_, _) => Accept();
        CancelButton.Click += (_, _) => Cancel();
        var answers = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { UseButton, CancelButton } };
        // (On a page of its own colour, as the Reminders window is: a picture of the window then shows it as it is.)
        Content = new Border
        {
            Background = ReminderLook.Page,
            Child = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { View, Sample, HexLine, answers } },
        };

        View.ColorChanged += (_, _) => ShowSample();
        ShowSample();
    }

    void ShowSample()
    {
        string colour = Colour;
        Sample.BorderBrush = ReminderLook.Of(colour);
        SampleLine.Foreground = ReminderLook.TextOf(colour);
        HexLine.Text = ReminderColours.TextHexOf(colour) == colour ? colour : $"{colour} (the words on a note are made lighter, to be read)";
    }

    /// <summary>Closes the window with the colour it is on, as "Use this colour" does.</summary>
    public void Accept()
    {
        Result = Colour;
        Close(Result);
    }

    /// <summary>Closes the window with no colour, as Cancel does.</summary>
    public void Cancel()
    {
        Result = null;
        Close(null);
    }

    /// <summary>
    /// Shows a colour picker over <paramref name="owner"/>, starting on <paramref name="start"/>,
    /// and answers with the colour picked ("#rrggbb"), or null if none was.
    /// </summary>
    public static async Task<string?> Ask(Window owner, string? start)
    {
        var dialog = new ColourDialog(start);
        return await dialog.ShowDialog<string?>(owner);
    }
}
