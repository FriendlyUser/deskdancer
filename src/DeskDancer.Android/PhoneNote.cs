using Android.Content;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using DeskDancer.Reminders;
using AColor = Android.Graphics.Color;

namespace DeskDancer.Droid;

/// <summary>
/// The note a mate on the phone's screen holds up when a reminder is due: the desktop's
/// ReminderNote, in the same colours. It says who reminds you, what of, and when, with
/// <b>Done</b>, <b>In 10 min</b> and, for a reminder with a link, <b>Open the link</b>. Its
/// edge, and the line that says who reminds you, are the reminder's colour (made light enough
/// to read in a dark colour of the user's own). <see cref="MateOverlay"/> puts it in a window of
/// its own above the mate, and moves it with the mate.
/// </summary>
public sealed class PhoneNote
{
    static readonly AColor Paper = AColor.ParseColor("#f71b1d3a"), Ink = AColor.ParseColor("#e8ebff"),
        Muted = AColor.ParseColor("#9aa0c3"), ButtonFill = AColor.ParseColor("#343955");

    readonly Action<string, string> _answer;
    readonly GradientDrawable _back = new();
    readonly TextView _name, _title, _when, _more;
    readonly Button _done, _snooze, _open;
    readonly float _density;

    /// <summary>The note's own view, which goes in the window.</summary>
    public LinearLayout View { get; }
    /// <summary>What the note is about (one of <see cref="PhoneReminders.Due"/>): its key, or "" before it is filled in.</summary>
    public string Key { get; private set; } = "";

    /// <param name="answer">Called with the key and the answer: "done", "snooze" or "open".</param>
    public PhoneNote(Context context, Action<string, string> answer)
    {
        _answer = answer;
        _density = context.Resources!.DisplayMetrics!.Density;
        View = new LinearLayout(context) { Orientation = Orientation.Vertical };
        View.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));
        _back.SetCornerRadius(Dp(10));
        _back.SetColor(Paper);
        View.Background = _back;

        _name = Line(context, 13, Muted);
        _title = Line(context, 17, Ink);
        _title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
        _when = Line(context, 14, Ink);
        _more = Line(context, 12, Muted);

        var buttons = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        buttons.SetPadding(0, Dp(6), 0, 0);
        _done = Button(context, buttons, "done");
        _snooze = Button(context, buttons, "snooze");
        _open = Button(context, buttons, "open");
        _done.Text = "Done";
        _open.Text = "Open the link";
        View.AddView(buttons);
    }

    int Dp(double value) => (int)Math.Round(value * _density);

    TextView Line(Context context, float size, AColor colour)
    {
        var line = new TextView(context);
        line.SetTextSize(Android.Util.ComplexUnitType.Sp, size);
        line.SetTextColor(colour);
        line.SetMaxLines(3);
        line.Ellipsize = TextUtils.TruncateAt.End;
        View.AddView(line);
        return line;
    }

    Button Button(Context context, LinearLayout row, string answer)
    {
        var button = new Button(context);
        button.SetAllCaps(false);
        button.SetTextColor(Ink);
        button.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
        button.SetMinHeight(0);
        button.SetMinimumHeight(0);
        button.SetPadding(Dp(12), Dp(6), Dp(12), Dp(6));
        var back = new GradientDrawable();
        back.SetCornerRadius(Dp(8));
        back.SetColor(ButtonFill);
        button.Background = back;
        button.Click += (_, _) =>
        {
            if (Key != "") _answer(Key, answer);
        };
        var place = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        place.SetMargins(0, 0, Dp(6), 0);
        row.AddView(button, place);
        return button;
    }

    /// <summary>Says what is due: <paramref name="more"/> is how many more are waiting after it.</summary>
    public void Fill(Occurrence what, string mate, long now, int more, int snoozeMinutes, string colour)
    {
        Key = what.Key;
        string clean = ReminderColours.Clean(colour);
        _back.SetStroke(Dp(2), AColor.ParseColor(ReminderColours.HexOf(clean)));
        _name.SetTextColor(AColor.ParseColor(ReminderColours.TextHexOf(clean)));
        _name.Text = $"{mate} reminds you";
        _title.Text = ReminderWords.Title(what);
        _when.Text = ReminderWords.NoteLine(what, now);
        _more.Text = $"Waiting after this one: {more}";
        _more.Visibility = more > 0 ? ViewStates.Visible : ViewStates.Gone;
        _snooze.Text = $"In {snoozeMinutes} min";
        _open.Visibility = what.Link != "" ? ViewStates.Visible : ViewStates.Gone;
    }

    /// <summary>Where the note's Done button is on the screen (its middle), for the log the emulator test reads.</summary>
    public (int X, int Y) DoneAt()
    {
        int[] at = new int[2];
        _done.GetLocationOnScreen(at);
        return (at[0] + _done.Width / 2, at[1] + _done.Height / 2);
    }
}
