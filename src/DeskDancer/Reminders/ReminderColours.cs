namespace DeskDancer.Reminders;

/// <summary>
/// THE COLOURS A REMINDER CAN HAVE: the colour of the edge of its note, of the line that says
/// who reminds you, and of its dot in the lists of the Reminders window.
/// <para>
/// A colour is kept as its id ("red"), and gold, the colour every reminder had before there
/// was a choice, as "": so a reminder that was never given a colour, and a book saved before
/// there were colours, are gold.
/// </para>
/// <para>
/// A colour of the user's own, picked with the colour picker of the Reminders window, is kept
/// as what it is: "#rrggbb", six digits, in small letters (<see cref="IsCustom"/>). It is not
/// turned into one of the eight even where it is the same colour as one.
/// </para>
/// </summary>
public static class ReminderColours
{
    /// <summary>The colours, each with its id, its name and what it is (as #rrggbb). Gold, the first, is the usual one.</summary>
    public static readonly (string Id, string Name, string Hex)[] All =
    [
        ("gold", "Gold", "#ffd166"), ("red", "Red", "#ff6b6b"), ("orange", "Orange", "#ff9f43"), ("green", "Green", "#5fd38d"),
        ("teal", "Teal", "#3fd6c8"), ("blue", "Blue", "#6ea8ff"), ("purple", "Purple", "#b794f6"), ("pink", "Pink", "#ff8fc7"),
    ];

    /// <summary>
    /// How light a colour has to be to be read as words on a reminder's note, which is dark: its
    /// luma (0.299 red + 0.587 green + 0.114 blue, each from 0 to 255). The eight colours are
    /// all lighter than this.
    /// </summary>
    public const double LegibleLuma = 140;

    /// <summary>True for a colour of the user's own as it may be written: "#" and six digits of 0-9 and a-f, in small or capital letters.</summary>
    public static bool IsCustom(string? colour) => colour is { Length: 7 } && colour[0] == '#' && colour.Skip(1).All(Uri.IsHexDigit);

    /// <summary>
    /// A colour as it is kept: the id of one of the eight, a colour of the user's own as
    /// "#rrggbb" in small letters, or "" for gold and for anything that is neither.
    /// </summary>
    public static string Clean(string? colour)
    {
        for (int i = 1; i < All.Length; i++)
            if (All[i].Id == colour) return All[i].Id;
        return IsCustom(colour) ? colour!.ToLowerInvariant() : "";
    }

    static (string Id, string Name, string Hex) Of(string? colour)
    {
        string clean = Clean(colour);
        if (IsCustom(clean)) return (clean, $"Custom ({clean})", clean);
        foreach (var one in All)
            if (one.Id == clean) return one;
        return All[0];
    }

    /// <summary>What a colour is, as #rrggbb.</summary>
    public static string HexOf(string? colour) => Of(colour).Hex;

    /// <summary>What a colour is called: "Blue", or "Custom (#12abef)" for one of the user's own.</summary>
    public static string NameOf(string? colour) => Of(colour).Name;

    /// <summary>
    /// A colour for words on the note, as #rrggbb: the colour itself where it is light enough to
    /// be read there (<see cref="LegibleLuma"/>), and otherwise mixed with white just as far as
    /// it takes. The note's edge and the dots are in the colour as it was chosen.
    /// </summary>
    public static string TextHexOf(string? colour)
    {
        string hex = HexOf(colour);
        double r = Convert.ToInt32(hex[1..3], 16), g = Convert.ToInt32(hex[3..5], 16), b = Convert.ToInt32(hex[5..7], 16);
        double luma = 0.299 * r + 0.587 * g + 0.114 * b;
        if (luma >= LegibleLuma) return hex;
        // (Luma is a weighted sum, so mixing this much white in brings it exactly there.)
        double white = (LegibleLuma - luma) / (255 - luma);
        static int Mixed(double part, double white) => (int)Math.Clamp(Math.Round(part + (255 - part) * white), 0, 255);
        return $"#{Mixed(r, white):x2}{Mixed(g, white):x2}{Mixed(b, white):x2}";
    }

    /// <summary>
    /// The colours to choose from, each with what it is kept as ("" for gold): the eight, and
    /// after them <paramref name="chosen"/> when it is a colour of the user's own.
    /// </summary>
    public static List<(string Key, string Name)> Choices(string? chosen = null)
    {
        var choices = All.Select(one => (Clean(one.Id), one.Name)).ToList();
        if (IsCustom(Clean(chosen))) choices.Add((Clean(chosen), NameOf(chosen)));
        return choices;
    }
}
