using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeskDancer.Sounds;

namespace DeskDancer.Reminders;

/// <summary>
/// One of the user's own reminders: a timer ("in 25 minutes", or "every 45 minutes") or a
/// date ("on the 14th at 9:30", once or again and again).
/// </summary>
public sealed class Reminder
{
    public string Id = "", Title = "", Link = "";
    public bool On = true;
    /// <summary>
    /// Its colour (one of <see cref="ReminderColours"/>; "" is gold) and its sound (a choice as
    /// <see cref="SoundLibrary"/> keeps it; "" is the usual sound).
    /// </summary>
    public string Colour = "", Sound = "";
    /// <summary>True for a timer, false for a date.</summary>
    public bool IsTimer;

    /// <summary>A timer: how many minutes it counts, whether it starts again once answered, and when it next rings (in UTC).</summary>
    public int Minutes;
    public bool Again;
    public long Due;

    /// <summary>
    /// A date: its first time (as the clock shows it), how it repeats (one of
    /// <see cref="ReminderBook.Repeats"/>), and when it was made: a repeating date never rings
    /// for a time before that.
    /// </summary>
    public long At;
    public string Repeat = "none";
    public long Made;

    /// <summary>The reminder as an event whose dates <see cref="IcsReader"/> can work out.</summary>
    public IcsEvent AsEvent() => new()
    {
        Uid = Id, Title = Title, Start = At, Link = Link,
        Rule = Repeat == "none" ? null
            : IcsReader.ReadRule("FREQ=" + (Repeat == "weekdays" ? "WEEKLY;BYDAY=MO,TU,WE,TH,FR" : Repeat.ToUpperInvariant())),
    };
}

/// <summary>A calendar in the book: where it came from, and what was read from its file.</summary>
public sealed class ReminderCalendar
{
    public string Id = "", Name = "", Source = "";
    /// <summary>True for one fetched from a web address (<see cref="Source"/>), false for a file the user picked.</summary>
    public bool FromWeb;
    public bool On = true;
    /// <summary>The colour and the sound of all its events: see <see cref="Reminder.Colour"/>.</summary>
    public string Colour = "", Sound = "";
    /// <summary>When it was added (as the clock shows it): nothing due before that is rung.</summary>
    public long Since;
    /// <summary>When its file was last read, in UTC.</summary>
    public long Read;
    /// <summary>For a file: when the file it came from was last changed, in UTC.</summary>
    public long Stamp;
    /// <summary>What was read from its file. Not saved: the file is read again at every start.</summary>
    public IcsCalendar Content = new();
}

/// <summary>
/// One thing that happens at one time: a timer running out, a date, or an event of a
/// calendar. <see cref="Key"/> is its own name (the reminder's or calendar's id, "@", and for
/// a calendar the event, then the start); <see cref="Id"/> the reminder or the calendar;
/// <see cref="Kind"/> "timer", "date" or "event"; <see cref="Due"/> when it is to be said;
/// <see cref="Calendar"/> the calendar's name ("" for the user's own). Times are as this
/// computer's clock shows them. Its colour and its sound are not part of it: they are the
/// reminder's or the calendar's, as they are when the note is shown
/// (<see cref="ReminderBook.ColourOf"/>, <see cref="ReminderBook.SoundOf"/>).
/// </summary>
public sealed record Occurrence(string Key, string Id, string Kind, string Title, long Start, long End, bool AllDay, long Due,
    string Link, string Place, string Notes, string Calendar, bool Repeats);

/// <summary>
/// THE REMINDER BOOK: everything the user asked to be reminded of, and what is coming up.
/// <para>
/// Two kinds of thing are in it: the user's own reminders (<see cref="Reminders"/>), timers
/// and dates; and calendars (<see cref="Calendars"/>) read from calendar files (.ics, see
/// <see cref="IcsReader"/>): a file the user picked, or a web address the calendar is fetched
/// from again now and then.
/// </para>
/// <para>
/// The book answers three questions: what happens between two times (<see cref="Occurrences"/>,
/// for the calendar and the list of what is coming up), what is due now (<see cref="Due"/>,
/// for <see cref="ReminderKeeper"/>, which has a mate say so), and what the user did about it
/// (<see cref="Done"/>, <see cref="Snooze"/>).
/// </para>
/// <para>
/// Times are seconds on this computer's own clock, as <see cref="IcsReader"/> counts them
/// (<see cref="Now"/>). Nothing here asks what time it is: every question is given "now", so
/// the checks can ask about any moment. A date is kept as the clock shows it ("9:30 on the
/// 14th" stays 9:30 when the clocks change). A timer, and "remind me again in 10 minutes",
/// count time that really goes by, so they are kept in UTC, which never jumps:
/// <see cref="ClockBias"/> says how far this computer's clock is from it now.
/// </para>
/// <para>
/// Saved in reminders.json beside the settings (whole or not at all): the user's reminders,
/// the list of calendars, the options, and what was answered. The calendars themselves are
/// kept as the files they came as, in the "calendars" folder there, and read again at every
/// start.
/// </para>
/// <para>
/// What is never rung: a calendar's events from before it was added (nobody wants a year of
/// old meetings at once); anything already answered; a date more than an hour gone (or, for a
/// longer event, over) by the time the program could say so. The one thing kept however late
/// is a date the user set to happen once: that was asked for, and is said the next time the
/// program can.
/// </para>
/// </summary>
public sealed class ReminderBook
{
    /// <summary>Something in the book changed (and was saved).</summary>
    public event Action? Changed;

    /// <summary>How a date can repeat.</summary>
    public static readonly string[] Repeats = ["none", "daily", "weekdays", "weekly", "monthly", "yearly"];
    /// <summary>The choices offered for "how long before an event" and "remind me again in", in minutes.</summary>
    public static readonly int[] Leads = [0, 5, 10, 15, 30, 60];
    public static readonly int[] Snoozes = [5, 10, 15, 30, 60];
    /// <summary>The most reminders and calendars kept, and the longest name of one.</summary>
    public const int MostReminders = 200, MostCalendars = 20, MostTitle = 120;
    /// <summary>The longest timer, in minutes (a week).</summary>
    public const int MostMinutes = 7 * 24 * 60;
    /// <summary>How long after it started a date is still worth saying, in seconds.</summary>
    public const long LateSeconds = 3600;
    /// <summary>How long an answer is remembered for, in seconds.</summary>
    public const long RememberSeconds = 45 * IcsReader.Day;
    /// <summary>A calendar file bigger than this is not read (in bytes, and in characters).</summary>
    public const int MostFileBytes = 20 * 1024 * 1024;

    /// <summary>The user's own reminders, in the order they were made.</summary>
    public List<Reminder> Reminders = [];
    public List<ReminderCalendar> Calendars = [];

    /// <summary>How many minutes before an event of a calendar it is said.</summary>
    public int Lead { get; private set; } = 10;
    /// <summary>The time of day (minutes after midnight) an all-day event is said.</summary>
    public int AllDayAt { get; private set; } = 9 * 60;
    /// <summary>How many minutes "remind me again" waits.</summary>
    public int SnoozeMinutes { get; private set; } = 10;
    /// <summary>The first day of the week in the calendar, 0 Sunday to 6 Saturday.</summary>
    public int WeekStart { get; private set; } = 1;

    /// <summary>What a mate does to catch the eye: a hop, a dance picked at random, or one of its own actions.</summary>
    public const string AlertHop = Engine.MateBrain.AlertHop, AlertDance = Engine.MateBrain.AlertDance, AlertAction = Engine.MateBrain.AlertAction;
    /// <summary>The longest a choice of mate or of what it does is, in characters.</summary>
    public const int MostChoice = 200;
    /// <summary>
    /// Which mate holds up the note: the id of its character, or "" for the first mate out.
    /// (While that character is not out, the first mate holds it.)
    /// </summary>
    public string Teller { get; private set; } = "";
    /// <summary>
    /// What the mate does to catch the eye when it holds up a note: <see cref="AlertHop"/>,
    /// <see cref="AlertDance"/>, <see cref="AlertAction"/>, or one dance or action by the name
    /// the settings know it by (see <see cref="Engine.Moves.KeyOf(Engine.DanceMove, string)"/>).
    /// A mate that cannot do it hops instead.
    /// </summary>
    public string Alert { get; private set; } = AlertHop;

    /// <summary>What was answered with "done": the key of each -> when it was due.</summary>
    public Dictionary<string, long> Handled = [];
    /// <summary>What was put off with "remind me again": key -> until when (in UTC), and the thing itself.</summary>
    public Dictionary<string, (long Until, Occurrence What)> Snoozed = [];

    /// <summary>The time zone this computer's clock is in. (The checks stand in others.)</summary>
    public TimeZoneInfo Zone = TimeZoneInfo.Local;
    /// <summary>
    /// How far this computer's clock is from UTC now, in seconds (east of it is more).
    /// <see cref="ReminderKeeper"/> keeps it up to date; "now" in UTC is "now" on this
    /// computer's clock less this.
    /// </summary>
    public long ClockBias;
    /// <summary>False for throwaway runs (the smoke test, --fresh) that must not write over the saved book.</summary>
    public bool Persist = true;
    /// <summary>Goes up by one at every change: <see cref="ReminderKeeper"/> looks again at what is due when it has moved.</summary>
    public int Version;
    /// <summary>Where the book is saved, and where the calendars' files are kept.</summary>
    public string FilePath = Path.Combine(Settings.ConfigDir, "reminders.json");
    public string CalendarsFolder = Path.Combine(Settings.ConfigDir, "calendars");

    int _nextId = 1;
    /// <summary>The text of calendars in a book that is not saved.</summary>
    readonly Dictionary<string, string> _texts = [];

    public ReminderBook() => ClockBias = Bias(UtcNow());

    // ---- The clock ----

    /// <summary>The time in UTC now.</summary>
    public static long UtcNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>How far this computer's clock is from UTC at a UTC time, in seconds.</summary>
    public long Bias(long utc) => IcsReader.OffsetAtUtc(Zone, utc);

    /// <summary>What this computer's clock shows at a UTC time.</summary>
    public long WallOf(long utc) => utc + Bias(utc);

    /// <summary>The time on this computer's clock now.</summary>
    public long Now() => WallOf(UtcNow());

    // ---- Loading and saving ----

    /// <summary>
    /// Reads the saved book, or returns an empty one if there is none. A file that cannot be
    /// read is kept as reminders.json.unreadable first. With <paramref name="readCalendars"/>
    /// false the calendars are listed but not read yet: <see cref="ReminderKeeper"/> reads
    /// them in the background (<see cref="TakeRead"/>), a big one takes a moment.
    /// <paramref name="complain"/> is told of a file that cannot be read (the log, when left out).
    /// </summary>
    public static ReminderBook Load(bool readCalendars = true, string? path = null, Action<string>? complain = null)
    {
        var book = new ReminderBook();
        if (path != null)
        {
            book.FilePath = path;
            book.CalendarsFolder = Path.Combine(Path.GetDirectoryName(path) ?? "", "calendars");
        }
        if (!File.Exists(book.FilePath)) return book;
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            if (JsonNode.Parse(File.ReadAllText(book.FilePath), null, options) is not JsonObject data)
                throw new JsonException("not a book");
            book.Apply(data);
        }
        catch (Exception ex)
        {
            string kept = "";
            try
            {
                File.Copy(book.FilePath, book.FilePath + ".unreadable", true);
                kept = $" (what was in it is kept in {book.FilePath}.unreadable)";
            }
            catch (Exception)
            {
                // Nothing more can be done for it.
            }
            string problem = $"Could not read {book.FilePath}, starting with no reminders{kept}: {ex.Message}";
            if (complain != null) complain(problem);
            else Log.Error(problem);
            return book;
        }
        if (readCalendars)
            foreach (var calendar in book.Calendars)
                book.TakeRead(calendar, IcsReader.Read(book.CalendarText(calendar.Id)));
        return book;
    }

    static bool IsNumber(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue held || held.GetValueKind() != JsonValueKind.Number) return false;
        if (!held.TryGetValue(out double number))
        {
            try
            {
                number = held.GetValue<double>();
            }
            catch (Exception)
            {
                return false;
            }
        }
        if (!double.IsFinite(number) || Math.Abs(number) >= 1.0e15) return false;
        value = (long)number;
        return true;
    }

    static long Whole(JsonNode? node, long otherwise) => IsNumber(node, out long value) ? value : otherwise;

    static string? Text(JsonNode? node) =>
        node is JsonValue held && held.GetValueKind() == JsonValueKind.String ? held.GetValue<string>() : null;

    static bool IsFalse(JsonNode? node) => node is JsonValue held && held.GetValueKind() == JsonValueKind.False;

    static bool IsTrue(JsonNode? node) => node is JsonValue held && held.GetValueKind() == JsonValueKind.True;

    /// <summary>One line of text, at most <paramref name="most"/> characters; "" for none.</summary>
    public static string Line(string? value, int most)
    {
        if (value == null) return "";
        string text = value.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Trim();
        return text.Length > most ? text[..most].Trim() : text;
    }

    static bool IsId(string? id) =>
        id is { Length: >= 2 and <= 12 } && (id[0] == 'r' || id[0] == 'c') && id[1..].All(c => c is >= '0' and <= '9');

    static long NumberOf(string id) => long.Parse(id[1..], CultureInfo.InvariantCulture);

    /// <summary>Takes over a saved book. Anything missing or of the wrong kind is left out.</summary>
    public void Apply(JsonObject data)
    {
        Reminders = [];
        Calendars = [];
        Handled = [];
        Snoozed = [];
        _nextId = (int)Math.Clamp(Whole(data["next_id"], 1), 1, 1_000_000_000);
        if (data["options"] is JsonObject options)
            SetOptions(IsNumber(options["lead"], out long lead) ? (int)Math.Clamp(lead, -1, 100000) : null,
                IsNumber(options["all_day"], out long allDay) ? (int)Math.Clamp(allDay, -1, 100000) : null,
                IsNumber(options["snooze"], out long snooze) ? (int)Math.Clamp(snooze, -1, 100000) : null,
                IsNumber(options["week_start"], out long weekStart) ? (int)Math.Clamp(weekStart, -1, 100000) : null,
                Text(options["teller"]), Text(options["alert"]));
        if (data["reminders"] is JsonArray reminders)
            foreach (var entry in reminders)
                if (Checked(entry) is { } one && Reminders.Count < MostReminders && Find(one.Id) == null) Reminders.Add(one);
        if (data["calendars"] is JsonArray calendars)
            foreach (var entry in calendars)
            {
                if (entry is not JsonObject held || Text(held["id"]) is not { } id || !IsId(id)) continue;
                if (Calendars.Count >= MostCalendars || FindCalendar(id) != null) continue;
                Calendars.Add(new ReminderCalendar
                {
                    Id = id, Name = Line(Text(held["name"]), MostTitle), FromWeb = Text(held["from"]) == "web",
                    Source = Line(Text(held["source"]), 2000), On = !IsFalse(held["on"]), Since = Whole(held["since"], 0),
                    Read = Whole(held["read"], 0), Stamp = Whole(held["stamp"], 0),
                    Colour = ReminderColours.Clean(Text(held["colour"])), Sound = SoundLibrary.Clean(Text(held["sound"])),
                });
            }
        if (data["handled"] is JsonObject handled)
            foreach (var (key, value) in handled)
                if (IsNumber(value, out long when)) Handled[key] = when;
        if (data["snoozed"] is JsonObject snoozed)
            foreach (var (key, value) in snoozed)
                if (value is JsonObject entry && IsNumber(entry["until"], out long until) && CheckedOccurrence(entry["what"]) is { } what
                    && what.Key == key)
                    Snoozed[key] = (until, what);
        // (The ids already given out are never given again.)
        foreach (var reminder in Reminders) _nextId = (int)Math.Max(_nextId, Math.Min(NumberOf(reminder.Id) + 1, 1_000_000_000));
        foreach (var calendar in Calendars) _nextId = (int)Math.Max(_nextId, Math.Min(NumberOf(calendar.Id) + 1, 1_000_000_000));
    }

    /// <summary>A reminder read back from the file, or null if it cannot be one.</summary>
    static Reminder? Checked(JsonNode? node)
    {
        if (node is not JsonObject entry) return null;
        string title = Line(Text(entry["title"]), MostTitle);
        if (title == "" || Text(entry["id"]) is not { } id || !IsId(id)) return null;
        var one = new Reminder
        {
            Id = id, Title = title, On = !IsFalse(entry["on"]), Link = IcsReader.WebLink(Line(Text(entry["link"]), 2000)),
            Colour = ReminderColours.Clean(Text(entry["colour"])), Sound = SoundLibrary.Clean(Text(entry["sound"])),
        };
        switch (Text(entry["kind"]))
        {
            case "timer":
                if (!IsNumber(entry["minutes"], out long minutes) || !IsNumber(entry["due"], out long due)) return null;
                if (minutes < 1 || minutes > MostMinutes) return null;
                one.IsTimer = true;
                one.Minutes = (int)minutes;
                one.Again = IsTrue(entry["repeat"]);
                one.Due = due;
                return one;
            case "date":
                if (!IsNumber(entry["at"], out long at)) return null;
                one.At = at;
                one.Repeat = Text(entry["repeat"]) is { } repeat && Repeats.Contains(repeat) ? repeat : "none";
                one.Made = Whole(entry["made"], at);
                return one;
        }
        return null;
    }

    /// <summary>An occurrence read back from the file (see <see cref="Snoozed"/>), or null if it is not whole.</summary>
    static Occurrence? CheckedOccurrence(JsonNode? node)
    {
        if (node is not JsonObject entry) return null;
        var texts = new Dictionary<string, string>();
        foreach (string key in new[] { "key", "id", "kind", "title", "link", "place", "notes", "calendar" })
        {
            if (Text(entry[key]) is not { } text) return null;
            texts[key] = text;
        }
        if (!IsNumber(entry["start"], out long start) || !IsNumber(entry["end"], out long end) || !IsNumber(entry["due"], out long due))
            return null;
        return new Occurrence(texts["key"], texts["id"], texts["kind"], texts["title"], start, end, IsTrue(entry["all_day"]), due,
            IcsReader.WebLink(texts["link"]), texts["place"], texts["notes"], texts["calendar"], IsTrue(entry["repeats"]));
    }

    /// <summary>The book as it is saved.</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", 1);
            json.WriteNumber("next_id", _nextId);
            json.WriteStartObject("options");
            json.WriteNumber("lead", Lead);
            json.WriteNumber("all_day", AllDayAt);
            json.WriteNumber("snooze", SnoozeMinutes);
            json.WriteNumber("week_start", WeekStart);
            json.WriteString("teller", Teller);
            json.WriteString("alert", Alert);
            json.WriteEndObject();
            json.WriteStartArray("reminders");
            foreach (var reminder in Reminders)
            {
                json.WriteStartObject();
                json.WriteString("id", reminder.Id);
                json.WriteString("kind", reminder.IsTimer ? "timer" : "date");
                json.WriteString("title", reminder.Title);
                json.WriteBoolean("on", reminder.On);
                json.WriteString("link", reminder.Link);
                json.WriteString("colour", reminder.Colour);
                json.WriteString("sound", reminder.Sound);
                if (reminder.IsTimer)
                {
                    json.WriteNumber("minutes", reminder.Minutes);
                    json.WriteBoolean("repeat", reminder.Again);
                    json.WriteNumber("due", reminder.Due);
                }
                else
                {
                    json.WriteNumber("at", reminder.At);
                    json.WriteString("repeat", reminder.Repeat);
                    json.WriteNumber("made", reminder.Made);
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("calendars");
            foreach (var calendar in Calendars)
            {
                json.WriteStartObject();
                json.WriteString("id", calendar.Id);
                json.WriteString("name", calendar.Name);
                json.WriteString("from", calendar.FromWeb ? "web" : "file");
                json.WriteString("source", calendar.Source);
                json.WriteBoolean("on", calendar.On);
                json.WriteString("colour", calendar.Colour);
                json.WriteString("sound", calendar.Sound);
                json.WriteNumber("since", calendar.Since);
                json.WriteNumber("read", calendar.Read);
                json.WriteNumber("stamp", calendar.Stamp);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartObject("handled");
            foreach (var (key, when) in Handled.OrderBy(pair => pair.Key, StringComparer.Ordinal)) json.WriteNumber(key, when);
            json.WriteEndObject();
            json.WriteStartObject("snoozed");
            foreach (var (key, (until, what)) in Snoozed.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                json.WriteStartObject(key);
                json.WriteNumber("until", until);
                json.WriteStartObject("what");
                json.WriteString("key", what.Key);
                json.WriteString("id", what.Id);
                json.WriteString("kind", what.Kind);
                json.WriteString("title", what.Title);
                json.WriteNumber("start", what.Start);
                json.WriteNumber("end", what.End);
                json.WriteBoolean("all_day", what.AllDay);
                json.WriteNumber("due", what.Due);
                json.WriteString("link", what.Link);
                json.WriteString("place", what.Place);
                json.WriteString("notes", what.Notes);
                json.WriteString("calendar", what.Calendar);
                json.WriteBoolean("repeats", what.Repeats);
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Writes a text file whole or not at all: to a file beside it first, which then takes
    /// its place. Returns false (and says why in the log) if that could not be done.
    /// </summary>
    static bool WriteWhole(string path, string text)
    {
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            string beside = path + ".tmp";
            File.WriteAllText(beside, text, new UTF8Encoding(false));
            File.Move(beside, path, true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not write {path}", ex);
            return false;
        }
    }

    /// <summary>
    /// Goes by the time zone <paramref name="zone"/> from now on: the computer's own, when the
    /// user has changed it while the app runs. Nothing is written, since what the book keeps does
    /// not depend on it; what is listed, and when, does. Returns false if that is the zone already.
    /// </summary>
    public bool UseZone(TimeZoneInfo zone)
    {
        if (zone.Equals(Zone)) return false;
        Zone = zone;
        ClockBias = Bias(UtcNow());
        Version++;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Writes the book to disk and tells everyone it changed. Returns false if it could not be written.</summary>
    public bool Save()
    {
        Version++;
        bool saved = !Persist || WriteWhole(FilePath, ToJson());
        Changed?.Invoke();
        return saved;
    }

    /// <summary>
    /// Changes the options given; anything left out, or that is not one of the choices, stays
    /// as it is. Call <see cref="Save"/> afterwards.
    /// </summary>
    public void SetOptions(int? lead = null, int? allDayAt = null, int? snooze = null, int? weekStart = null, string? teller = null, string? alert = null)
    {
        if (lead is { } l && Leads.Contains(l)) Lead = l;
        if (snooze is { } s && Snoozes.Contains(s)) SnoozeMinutes = s;
        if (allDayAt is >= 0 and < 24 * 60) AllDayAt = allDayAt.Value;
        if (weekStart is >= 0 and <= 6) WeekStart = weekStart.Value;
        if (teller != null && IsChoice(teller)) Teller = teller;
        if (alert != null && IsChoice(alert)) Alert = alert == "" ? AlertHop : alert;
    }

    /// <summary>True for what can be kept as a choice of mate or of what it does: one short line (or nothing at all).</summary>
    static bool IsChoice(string choice) => choice.Length <= MostChoice && choice == Line(choice, MostChoice) && !choice.Any(char.IsControl);

    // ---- The user's own reminders ----

    string TakeId(char letter) => $"{letter}{_nextId++}";

    /// <summary>
    /// Adds a timer: <paramref name="title"/> is said <paramref name="minutes"/> from
    /// <paramref name="atTime"/> on, and, with <paramref name="again"/>, every so many minutes
    /// after it is answered. Returns the problem ("" or one of "no_title", "bad_minutes",
    /// "bad_link", "too_many") and the new reminder's id. <paramref name="sound"/> and
    /// <paramref name="colour"/> are its own (see <see cref="SetLook"/>); anything that is not
    /// a sound or a colour is the usual one.
    /// </summary>
    public (string Problem, string Id) AddTimer(string title, int minutes, bool again, long atTime, string link = "", string sound = "",
        string colour = "")
    {
        if (Line(title, MostTitle) == "") return ("no_title", "");
        if (minutes < 1 || minutes > MostMinutes) return ("bad_minutes", "");
        if (CleanLink(link) is not { } safe) return ("bad_link", "");
        if (Reminders.Count >= MostReminders) return ("too_many", "");
        var one = new Reminder
        {
            Id = TakeId('r'), IsTimer = true, Title = Line(title, MostTitle), Minutes = minutes, Again = again,
            Due = atTime - ClockBias + minutes * 60L, Link = safe, Sound = SoundLibrary.Clean(sound), Colour = ReminderColours.Clean(colour),
        };
        Reminders.Add(one);
        Save();
        return ("", one.Id);
    }

    /// <summary>
    /// Adds a date: <paramref name="title"/> is said at <paramref name="when"/>, and again as
    /// <paramref name="repeat"/> says (one of <see cref="Repeats"/>). Returns the problem (""
    /// or one of "no_title", "in_the_past" (a date that happens once and is over already),
    /// "bad_link", "too_many") and the new reminder's id. <paramref name="sound"/> and
    /// <paramref name="colour"/> are as for <see cref="AddTimer"/>.
    /// </summary>
    public (string Problem, string Id) AddDate(string title, long when, string repeat, long atTime, string link = "", string sound = "",
        string colour = "")
    {
        if (Line(title, MostTitle) == "") return ("no_title", "");
        if (!Repeats.Contains(repeat)) repeat = "none";
        if (repeat == "none" && when <= atTime) return ("in_the_past", "");
        if (CleanLink(link) is not { } safe) return ("bad_link", "");
        if (Reminders.Count >= MostReminders) return ("too_many", "");
        var one = new Reminder
        {
            Id = TakeId('r'), Title = Line(title, MostTitle), At = when, Repeat = repeat, Made = atTime, Link = safe,
            Sound = SoundLibrary.Clean(sound), Colour = ReminderColours.Clean(colour),
        };
        Reminders.Add(one);
        Save();
        return ("", one.Id);
    }

    /// <summary>A link as it is kept: "" for none, the web address itself, or null for anything that is not one.</summary>
    static string? CleanLink(string? link)
    {
        string typed = Line(link, 2000);
        if (typed == "") return "";
        return IcsReader.WebLink(typed) == typed ? typed : null;
    }

    /// <summary>The reminder with this id, or null.</summary>
    public Reminder? Find(string id) => Reminders.FirstOrDefault(reminder => reminder.Id == id);

    /// <summary>Takes the reminder out of the book. Returns false if there is none.</summary>
    public bool Remove(string id)
    {
        if (Find(id) is not { } reminder) return false;
        Reminders.Remove(reminder);
        Forget(id);
        Save();
        return true;
    }

    /// <summary>
    /// Switches a reminder on or off. A timer switched on starts counting from
    /// <paramref name="atTime"/>; a date switched on does not ring for what went by while it was off.
    /// </summary>
    public void SetOn(string id, bool on, long atTime)
    {
        if (Find(id) is not { } reminder || reminder.On == on) return;
        reminder.On = on;
        if (on && reminder.IsTimer) reminder.Due = atTime - ClockBias + reminder.Minutes * 60L;
        else if (on) reminder.Made = atTime;
        if (!on) Forget(id);
        Save();
    }

    // ---- Colours and sounds ----

    /// <summary>
    /// Gives a reminder or a calendar (by its id) a colour, a sound, or both: one of
    /// <see cref="ReminderColours"/> ("" for gold), and a choice as <see cref="SoundLibrary"/>
    /// keeps it ("" for the usual sound, "none", one that comes with the program, or "file:"
    /// and one of the user's files). What is left out stays as it is, and so does what is given
    /// something that is neither. Returns true if anything changed (it is then saved).
    /// </summary>
    public bool SetLook(string id, string? colour = null, string? sound = null)
    {
        var reminder = Find(id);
        var calendar = reminder == null ? FindCalendar(id) : null;
        if (reminder == null && calendar == null) return false;
        string wasColour = reminder?.Colour ?? calendar!.Colour, wasSound = reminder?.Sound ?? calendar!.Sound;
        string nowColour = wasColour, nowSound = wasSound;
        if (colour != null && (colour == "" || colour == ReminderColours.All[0].Id || ReminderColours.Clean(colour) != ""))
            nowColour = ReminderColours.Clean(colour);
        if (sound != null && (sound == SoundLibrary.Usual || SoundLibrary.Clean(sound) != SoundLibrary.Usual)) nowSound = SoundLibrary.Clean(sound);
        if (nowColour == wasColour && nowSound == wasSound) return false;
        if (reminder != null) (reminder.Colour, reminder.Sound) = (nowColour, nowSound);
        else (calendar!.Colour, calendar.Sound) = (nowColour, nowSound);
        Save();
        return true;
    }

    /// <summary>
    /// The colour of what a note says: its reminder's, or its calendar's, as it is now ("" for
    /// gold, and for a reminder or a calendar that is no longer in the book).
    /// </summary>
    public string ColourOf(Occurrence what) => ColourOf(what.Id);

    /// <summary>The colour of a reminder or a calendar (by its id), as it is kept; "" (gold) too for an id that is neither.</summary>
    public string ColourOf(string id) => Find(id)?.Colour ?? FindCalendar(id)?.Colour ?? "";

    /// <summary>
    /// The sound of what a note says, as it was chosen: its reminder's, or its calendar's, as
    /// it is now ("" for the usual sound). What is really played is
    /// <see cref="SoundLibrary.Resolve"/>'s to say.
    /// </summary>
    public string SoundOf(Occurrence what) => Find(what.Id)?.Sound ?? FindCalendar(what.Id)?.Sound ?? "";

    /// <summary>Forgets what was put off or answered for a reminder or a calendar.</summary>
    void Forget(string id)
    {
        foreach (string key in Snoozed.Where(pair => pair.Value.What.Id == id).Select(pair => pair.Key).ToList()) Snoozed.Remove(key);
        foreach (string key in Handled.Keys.Where(key => key.StartsWith(id + "@", StringComparison.Ordinal)).ToList()) Handled.Remove(key);
    }

    // ---- Calendars ----

    /// <summary>
    /// Adds a calendar from the text of a calendar file. <paramref name="name"/> is what to
    /// call it when the file does not say; <paramref name="fromWeb"/> and
    /// <paramref name="source"/> say where it came from, so it can be read again. Returns the
    /// problem ("" or one of "empty", "not_a_calendar", "no_events", "too_big", "too_many",
    /// "not_saved"), the new calendar's id, and how many events it has.
    /// </summary>
    public (string Problem, string Id, int Events) AddCalendar(string text, string name, bool fromWeb, string source, long atTime)
    {
        if (Calendars.Count >= MostCalendars) return ("too_many", "", 0);
        var calendar = new ReminderCalendar
        {
            Id = $"c{_nextId}", Name = Line(name, MostTitle), FromWeb = fromWeb, Source = Line(source, 2000), Since = atTime,
            Read = atTime - ClockBias,
        };
        string problem = TakeText(calendar, text);
        if (problem != "") return (problem, "", 0);
        _nextId++;
        Calendars.Add(calendar);
        Save();
        return ("", calendar.Id, calendar.Content.Events.Count);
    }

    /// <summary>
    /// Reads a calendar again from its file as it is now. What was answered stays answered.
    /// With a problem (as <see cref="AddCalendar"/>, or "no_calendar"), the calendar stays as it was.
    /// </summary>
    public (string Problem, string Id, int Events) ReadAgain(string id, string text, long atTime)
    {
        if (FindCalendar(id) is not { } calendar) return ("no_calendar", id, 0);
        var fresh = new ReminderCalendar { Id = calendar.Id, Name = calendar.Name };
        string problem = TakeText(fresh, text);
        if (problem != "") return (problem, id, calendar.Content.Events.Count);
        calendar.Name = fresh.Name;
        calendar.Content = fresh.Content;
        calendar.Read = atTime - ClockBias;
        Save();
        return ("", id, calendar.Content.Events.Count);
    }

    /// <summary>Reads a text into a calendar and keeps the text as the calendar's file. Returns "" or the problem.</summary>
    string TakeText(ReminderCalendar calendar, string text)
    {
        if (text.Length > MostFileBytes) return "too_big";
        string problem = TakeRead(calendar, IcsReader.Read(text));
        if (problem != "") return problem;
        if (calendar.Content.Events.Count == 0) return "no_events";
        if (!Persist) _texts[calendar.Id] = text;
        else if (!WriteWhole(CalendarFile(calendar.Id), text)) return "not_saved";
        return "";
    }

    /// <summary>Where a calendar keeps its file.</summary>
    public string CalendarFile(string id) => Path.Combine(CalendarsFolder, id + ".ics");

    /// <summary>The text of a calendar's file, or "" if it has none.</summary>
    public string CalendarText(string id)
    {
        if (_texts.TryGetValue(id, out string? text)) return text;
        try
        {
            string path = CalendarFile(id);
            return IsId(id) && File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch (Exception ex)
        {
            Log.Error("Could not read a calendar's file", ex);
            return "";
        }
    }

    /// <summary>
    /// Fills a calendar with what <see cref="IcsReader.Read"/> made of its file. Returns "" or
    /// the problem; with a problem the calendar has no events.
    /// </summary>
    public string TakeRead(ReminderCalendar calendar, IcsCalendar read)
    {
        Version++;
        if (read.Problem != null)
        {
            calendar.Content = new IcsCalendar();
            return read.Problem;
        }
        calendar.Content = read;
        if (read.Name != "") calendar.Name = Line(read.Name, MostTitle);
        foreach (var made in read.Events)
        {
            long last = IcsReader.LastStart(made);
            made.Last = last == IcsReader.ForEver ? last : last + made.Seconds;
        }
        return "";
    }

    /// <summary>The calendar with this id, or null.</summary>
    public ReminderCalendar? FindCalendar(string id) => Calendars.FirstOrDefault(calendar => calendar.Id == id);

    /// <summary>Takes a calendar out of the book, and deletes its file. Returns false if there is none.</summary>
    public bool RemoveCalendar(string id)
    {
        if (FindCalendar(id) is not { } calendar) return false;
        Calendars.Remove(calendar);
        Forget(id);
        _texts.Remove(id);
        if (Persist)
        {
            try
            {
                File.Delete(CalendarFile(id));
            }
            catch (Exception ex)
            {
                Log.Error("Could not delete a calendar's file", ex);
            }
        }
        Save();
        return true;
    }

    /// <summary>Switches a calendar on or off. Switched on again, it does not ring for what went by while it was off.</summary>
    public void SetCalendarOn(string id, bool on, long atTime)
    {
        if (FindCalendar(id) is not { } calendar || calendar.On == on) return;
        calendar.On = on;
        if (on) calendar.Since = atTime;
        else Forget(id);
        Save();
    }

    // ---- What happens when ----

    /// <summary>
    /// Everything that happens from <paramref name="from"/> up to (not including)
    /// <paramref name="to"/>, earliest first: the dates and timers of the user's own reminders
    /// that are on, and the events of the calendars that are on. An event that began before
    /// <paramref name="from"/> and is still going on is there too. At most <paramref name="most"/>.
    /// </summary>
    public List<Occurrence> Occurrences(long from, long to, int most = 500)
    {
        var all = new List<Occurrence>();
        foreach (var reminder in Reminders)
        {
            if (!reminder.On) continue;
            if (reminder.IsTimer)
            {
                long rings = WallOf(reminder.Due);
                if (rings >= from && rings < to) all.Add(TimerOccurrence(reminder));
            }
            else
                foreach (long start in IcsReader.Starts(reminder.AsEvent(), from, to, most)) all.Add(DateOccurrence(reminder, start));
        }
        foreach (var calendar in Calendars)
            if (calendar.On)
                foreach (var made in calendar.Content.Events) AddEventOccurrences(all, calendar, made, from, to, most);
        all.Sort(Earlier);
        if (all.Count > most) all.RemoveRange(most, all.Count - most);
        return all;
    }

    /// <summary>The occurrences of one event of a calendar that are going on at some time from <paramref name="from"/> up to <paramref name="to"/>.</summary>
    void AddEventOccurrences(List<Occurrence> all, ReminderCalendar calendar, IcsEvent made, long from, long to, int most)
    {
        // (An event's own wall can be up to 26 hours from this computer's clock.)
        const long slack = 26 * 3600;
        if (made.Start - slack >= to || (made.Last != IcsReader.ForEver && made.Last + slack < from)) return;
        long lead = made.AllDay ? 0 : Lead * 60L;
        foreach (long wall in IcsReader.Starts(made, from - made.Seconds - slack, to + slack, most))
        {
            long local = IcsReader.LocalTime(wall, made.Zone, calendar.Content, Zone);
            if (local >= to || local + Math.Max(made.Seconds, 1) <= from) continue;
            all.Add(new Occurrence($"{calendar.Id}@{made.Uid}@{wall}", calendar.Id, "event", made.Title, local, local + made.Seconds,
                made.AllDay, made.AllDay ? local + AllDayAt * 60L : local - lead, made.Link, made.Place, made.Notes, calendar.Name,
                made.Rule != null));
        }
    }

    Occurrence TimerOccurrence(Reminder reminder)
    {
        long due = WallOf(reminder.Due);
        return new Occurrence($"{reminder.Id}@{reminder.Due}", reminder.Id, "timer", reminder.Title, due, due, false, due, reminder.Link,
            "", "", "", reminder.Again);
    }

    static Occurrence DateOccurrence(Reminder reminder, long start) =>
        new($"{reminder.Id}@{start}", reminder.Id, "date", reminder.Title, start, start, false, start, reminder.Link, "", "", "",
            reminder.Repeat != "none");

    static int Earlier(Occurrence a, Occurrence b)
    {
        if (a.Start != b.Start) return a.Start.CompareTo(b.Start);
        int byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
        return byTitle != 0 ? byTitle : string.CompareOrdinal(a.Key, b.Key);
    }

    /// <summary>
    /// What is coming up from <paramref name="atTime"/> on, for <paramref name="days"/> days:
    /// what has not ended yet, earliest first, at most <paramref name="most"/>.
    /// </summary>
    public List<Occurrence> Upcoming(long atTime, int days = 30, int most = 50)
    {
        // (Something with no length that is "now" has just gone; a timer shows until it rings.)
        var coming = Occurrences(atTime, atTime + days * IcsReader.Day, most + 50).Where(one => one.End > atTime || one.Start >= atTime).ToList();
        if (coming.Count > most) coming.RemoveRange(most, coming.Count - most);
        return coming;
    }

    /// <summary>
    /// How many things happen on each day from the day <paramref name="firstDay"/> to the day
    /// <paramref name="lastDay"/> (day numbers, see <see cref="IcsReader.DayNumber"/>). An
    /// event that lasts several days counts on each of them.
    /// </summary>
    public Dictionary<long, int> CountsByDay(long firstDay, long lastDay)
    {
        var counts = new Dictionary<long, int>();
        foreach (var one in Occurrences(firstDay * IcsReader.Day, (lastDay + 1) * IcsReader.Day, 200000))
        {
            long from = Math.Max(firstDay, IcsReader.DayOf(one.Start));
            long to = Math.Min(lastDay, IcsReader.DayOf(Math.Max(one.Start, one.End - 1)));
            for (long day = from; day <= to; day++) counts[day] = counts.GetValueOrDefault(day) + 1;
        }
        return counts;
    }

    // ---- What is due ----

    /// <summary>What is to be said at <paramref name="atTime"/>, the longest overdue first: see the top of this file for what is, and what is never.</summary>
    public List<Occurrence> Due(long atTime)
    {
        var due = new List<Occurrence>();
        var seen = new HashSet<string>();
        long utc = atTime - ClockBias;
        // What was put off comes back when its time is up, however long ago it began.
        foreach (var (key, (until, what)) in Snoozed)
            if (until <= utc && StillWanted(what))
            {
                due.Add(what with { Due = WallOf(until) });
                seen.Add(key);
            }
        foreach (var reminder in Reminders)
        {
            if (!reminder.On) continue;
            if (reminder.IsTimer)
            {
                if (reminder.Due <= utc) due.Add(TimerOccurrence(reminder));
            }
            else if (reminder.Repeat == "none")
            {
                var one = DateOccurrence(reminder, reminder.At);
                if (reminder.At <= atTime && !Snoozed.ContainsKey(one.Key) && !Handled.ContainsKey(one.Key)) due.Add(one);
            }
            else
                foreach (long start in IcsReader.Starts(reminder.AsEvent(), Math.Max(atTime - LateSeconds, reminder.Made + 1), atTime + 1, 50))
                {
                    var one = DateOccurrence(reminder, start);
                    if (!Snoozed.ContainsKey(one.Key) && !Handled.ContainsKey(one.Key)) due.Add(one);
                }
        }
        var window = new List<Occurrence>();
        foreach (var calendar in Calendars)
            if (calendar.On)
                foreach (var made in calendar.Content.Events)
                    AddEventOccurrences(window, calendar, made, atTime - 2 * IcsReader.Day, atTime + Lead * 60L + 1, 200);
        foreach (var one in window)
        {
            if (one.Due > atTime || Snoozed.ContainsKey(one.Key) || Handled.ContainsKey(one.Key) || seen.Contains(one.Key)) continue;
            if (one.Due < FindCalendar(one.Id)!.Since) continue;
            // Still worth saying: within the hour, or while it is going on (the first day of an all-day event).
            long until = one.AllDay ? one.Start + IcsReader.Day : Math.Max(one.Start + LateSeconds, one.End);
            if (atTime < until) due.Add(one);
        }
        due.Sort((a, b) => a.Due != b.Due ? a.Due.CompareTo(b.Due) : string.CompareOrdinal(a.Key, b.Key));
        return due;
    }

    /// <summary>
    /// When something next becomes due after <paramref name="atTime"/>, looking
    /// <paramref name="seconds"/> ahead; -1 if nothing does. (<see cref="ReminderKeeper"/>
    /// need not look again before then.)
    /// </summary>
    public long NextDue(long atTime, long seconds = 3600)
    {
        long next = -1;
        void Take(long when)
        {
            if (when > atTime && (next < 0 || when < next)) next = when;
        }
        foreach (var (until, _) in Snoozed.Values) Take(until + ClockBias);
        foreach (var reminder in Reminders)
            if (reminder.On && reminder.IsTimer) Take(reminder.Due + ClockBias);
        foreach (var one in Occurrences(atTime - IcsReader.Day, atTime + seconds + Lead * 60L + 1, 2000))
            if (one.Kind != "timer" && !Handled.ContainsKey(one.Key) && !Snoozed.ContainsKey(one.Key)) Take(one.Due);
        return next >= 0 && next <= atTime + seconds ? next : -1;
    }

    /// <summary>True while the reminder or calendar an occurrence came from is still there and on.</summary>
    public bool StillWanted(Occurrence what) => Find(what.Id) is { } reminder ? reminder.On : FindCalendar(what.Id) is { On: true };

    /// <summary>
    /// The user has seen <paramref name="what"/> (one of <see cref="Due"/>) and is done with
    /// it: it is not said again. A timer that repeats starts counting again from
    /// <paramref name="atTime"/>; a timer or a date that happens once is finished, and leaves the book.
    /// </summary>
    public void Done(Occurrence what, long atTime)
    {
        Snoozed.Remove(what.Key);
        var reminder = Find(what.Id);
        if (reminder is { IsTimer: true })
        {
            if (reminder.Again) reminder.Due = atTime - ClockBias + reminder.Minutes * 60L;
            else Reminders.Remove(reminder);
        }
        else if (reminder is { Repeat: "none" }) Reminders.Remove(reminder);
        else Handled[what.Key] = what.Due;
        Prune(atTime);
        Save();
    }

    /// <summary>The user wants <paramref name="what"/> said again in so many minutes (the book's own "snooze" when left out).</summary>
    public void Snooze(Occurrence what, long atTime, int minutes = -1)
    {
        long wait = (minutes > 0 ? minutes : SnoozeMinutes) * 60L;
        if (Find(what.Id) is { IsTimer: true } timer) timer.Due = atTime - ClockBias + wait;
        else Snoozed[what.Key] = (atTime - ClockBias + wait, what);
        Save();
    }

    /// <summary>
    /// Puts the book right for a new start at <paramref name="atTime"/> (the program has just
    /// started, or reminders were switched on again): a repeating timer whose time went by
    /// meanwhile starts counting afresh rather than ringing at once, and answers too old to
    /// matter are forgotten. Returns true if anything changed (it is then saved).
    /// </summary>
    public bool Wake(long atTime)
    {
        string before = ToJson();
        foreach (var reminder in Reminders)
            if (reminder.IsTimer && reminder.Again && reminder.Due <= atTime - ClockBias)
                reminder.Due = atTime - ClockBias + reminder.Minutes * 60L;
        Prune(atTime);
        if (ToJson() == before) return false;
        Save();
        return true;
    }

    /// <summary>Forgets the answers that are too old to be asked about again.</summary>
    void Prune(long atTime)
    {
        foreach (string key in Handled.Where(pair => pair.Value < atTime - RememberSeconds).Select(pair => pair.Key).ToList()) Handled.Remove(key);
    }
}
