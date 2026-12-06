namespace DeskDancer.Reminders;

/// <summary>
/// THE COLOURS A REMINDER CAN HAVE: the colour of the edge of its note, of the line that says
/// who reminds you, and of its dot in the lists of the Reminders window.
/// <para>
/// A colour is kept as its id ("red"), and gold, the colour every reminder had before there
/// was a choice, as "": so a reminder that was never given a colour, and a book saved before
/// there were colours, are gold.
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

    /// <summary>A colour as it is kept: its id, or "" for gold and for anything that is not one of the colours.</summary>
    public static string Clean(string? colour)
    {
        for (int i = 1; i < All.Length; i++)
            if (All[i].Id == colour) return All[i].Id;
        return "";
    }

    static (string Id, string Name, string Hex) Of(string? colour)
    {
        string clean = Clean(colour);
        foreach (var one in All)
            if (one.Id == clean) return one;
        return All[0];
    }

    /// <summary>What a colour is, as #rrggbb.</summary>
    public static string HexOf(string? colour) => Of(colour).Hex;

    /// <summary>What a colour is called.</summary>
    public static string NameOf(string? colour) => Of(colour).Name;

    /// <summary>The colours to choose from, each with what it is kept as ("" for gold).</summary>
    public static List<(string Key, string Name)> Choices() => All.Select(one => (Clean(one.Id), one.Name)).ToList();
}
