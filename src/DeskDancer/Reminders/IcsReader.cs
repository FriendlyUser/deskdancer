using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DeskDancer.Reminders;

/// <summary>How an event repeats: what an RRULE says, as far as DeskDancer follows it.</summary>
public sealed class IcsRule
{
    /// <summary>"daily", "weekly", "monthly" or "yearly"; empty for a rule that names none of them.</summary>
    public string Freq = "";
    public int Interval = 1;
    /// <summary>How many times it happens; 0 for no such end.</summary>
    public int Count;
    /// <summary>The last moment it may start, or <see cref="IcsReader.NoEnd"/>.</summary>
    public long Until = IcsReader.NoEnd;
    /// <summary>True while <see cref="Until"/> is still a UTC time: see <see cref="IcsReader.Read"/>.</summary>
    public bool UntilUtc;
    /// <summary>Weekdays (0 Sunday to 6 Saturday), each with its place: 0 for every such day, 2 for the second, -1 for the last.</summary>
    public List<(int Place, int Weekday)> Days = [];
    public List<int> MonthDays = [], Months = [], Places = [];
    /// <summary>The day weeks start on, 0 Sunday to 6 Saturday.</summary>
    public int WeekStart = 1;
    /// <summary>False for a rule that asks for more than DeskDancer can follow.</summary>
    public bool Known = true;
}

/// <summary>One event of a calendar file.</summary>
public sealed class IcsEvent
{
    public string Uid = "", Title = "", Notes = "", Place = "", Link = "";
    public bool AllDay;
    /// <summary>When it first starts, on the wall of <see cref="Zone"/>.</summary>
    public long Start;
    /// <summary>How long it lasts, in seconds.</summary>
    public long Seconds;
    /// <summary>Whose clock <see cref="Start"/> is on: "" for this computer's, "utc", or the name of a time zone.</summary>
    public string Zone = "";
    /// <summary>How it repeats; null for an event that happens once.</summary>
    public IcsRule? Rule;
    /// <summary>Starts that are left out, and starts that are added.</summary>
    public List<long> Skip = [], Extra = [];
    /// <summary>When it is last heard of (its last start and its length), or <see cref="IcsReader.ForEver"/>. Filled in by <see cref="ReminderBook"/>.</summary>
    public long Last = IcsReader.ForEver;

    internal bool Cancelled;
    internal long? MovedFrom;
}

/// <summary>What was read from a calendar file.</summary>
public sealed class IcsCalendar
{
    /// <summary>Null, or why nothing could be read: "empty" or "not_a_calendar".</summary>
    public string? Problem;
    /// <summary>The calendar's own name, if it gives one, and the time zone it says it is kept in.</summary>
    public string Name = "", ZoneName = "";
    public List<IcsEvent> Events = [];
    /// <summary>
    /// The time zones the file gives rules for: every change of the clocks, earliest first,
    /// each the moment in UTC, the clock time from which a time on the wall is read with the
    /// new distance, and the seconds from UTC before and after.
    /// </summary>
    public Dictionary<string, List<long[]>> Zones = [];
    /// <summary>Zones the file names without rules, which this computer has rules for.</summary>
    public Dictionary<string, TimeZoneInfo> SystemZones = [];
    /// <summary>Events that repeat in a way that is not followed (kept on their first date).</summary>
    public int UnknownRepeats;
    /// <summary>Zone names nobody has rules for: their times are taken as this computer's.</summary>
    public List<string> UnknownZones = [];
    /// <summary>Events that could not be read at all.</summary>
    public int LeftOut;
}

/// <summary>
/// Reads calendar files (.ics, the iCalendar format every calendar app can save: RFC 5545)
/// and works out when their events happen. <see cref="ReminderBook"/> keeps the calendars;
/// this only reads.
/// <para>
/// A time here is a whole number of seconds counted the way a clock on the wall shows it:
/// 1970-01-01 00:00 is 0 and every day has 86400 of them (<see cref="At"/> makes one). Whose
/// wall it is, is said beside it: an event's <see cref="IcsEvent.Zone"/>.
/// </para>
/// <para>
/// Read from an event: its name, notes, place, a link (its URL, or the first web address in
/// the place or the notes), when it starts and how long it lasts, how it repeats (every day,
/// week, month or year; each so many; a number of times or until a date; on given weekdays,
/// "the 2nd Tuesday" and "the last Friday" among them; on days of the month, in months, and
/// by place in the set), the dates left out or added, and single dates that were moved.
/// Cancelled events are left out, and so are the alarms inside events: DeskDancer has its own
/// "how long before". A rule that asks for more (by the hour, by week number) is not guessed
/// at: the event is kept on its first date only, and counted.
/// </para>
/// <para>
/// A time written with a zone is worked out with the rules for that zone inside the file,
/// or, when the file gives none, this computer's own rules for a zone of that name. A time
/// ending in Z is UTC, and one with neither is the time on this computer's clock.
/// </para>
/// </summary>
public static class IcsReader
{
    public const long Day = 86400;
    /// <summary>"No end": what a rule's "until" is when it has none. (Not -1: times before 1970 are below zero.)</summary>
    public const long NoEnd = -(1L << 60);
    /// <summary>"For ever": when an event that never stops is last heard of.</summary>
    public const long ForEver = 1L << 60;
    /// <summary>The most events read from one file; the rest are counted as left out.</summary>
    public const int MostEvents = 20000;
    public const int MostTitle = 200, MostNotes = 600;
    /// <summary>The most dates worked out for one question.</summary>
    public const int MostStarts = 2000;
    const int MostPeriods = 60000, LastZoneYear = 2100;

    static readonly string[] Weekdays = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
    static readonly string[] Frequencies = ["daily", "weekly", "monthly", "yearly"];
    static readonly string[] UtcNames = ["utc", "etc/utc", "gmt", "etc/gmt", "z", "zulu", "etc/zulu", "etc/universal", "universal"];

    // ---- Times ----

    /// <summary>Whole division that rounds down for negative numbers too (-1 / 7 is -1, not 0).</summary>
    public static long FloorDiv(long a, long b) => (a - Mod(a, b)) / b;

    /// <summary>The remainder that is never negative.</summary>
    public static long Mod(long a, long b) => ((a % b) + b) % b;

    /// <summary>The number of a day, counted from 1970-01-01 (day 0). Days before it are negative.</summary>
    public static long DayNumber(long y, long m, long d)
    {
        if (m <= 2) y -= 1;
        long era = FloorDiv(y, 400);
        long yearOfEra = y - era * 400;
        long dayOfYear = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
        long dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        return era * 146097 + dayOfEra - 719468;
    }

    /// <summary>The date of a day number.</summary>
    public static (int Year, int Month, int Day) DateOfDay(long number)
    {
        long z = number + 719468;
        long era = FloorDiv(z, 146097);
        long dayOfEra = z - era * 146097;
        long yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36524 - dayOfEra / 146096) / 365;
        long dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        long shiftedMonth = (5 * dayOfYear + 2) / 153;
        long d = dayOfYear - (153 * shiftedMonth + 2) / 5 + 1;
        long m = shiftedMonth + (shiftedMonth < 10 ? 3 : -9);
        return ((int)(yearOfEra + era * 400 + (m <= 2 ? 1 : 0)), (int)m, (int)d);
    }

    /// <summary>The weekday of a day number: 0 for Sunday to 6 for Saturday.</summary>
    public static int WeekdayOfDay(long number) => (int)Mod(number + 4, 7);   // 1970-01-01 was a Thursday

    public static int DaysInMonth(long y, long m) =>
        m == 2 ? (y % 4 == 0 && (y % 100 != 0 || y % 400 == 0) ? 29 : 28) : m is 4 or 6 or 9 or 11 ? 30 : 31;

    /// <summary>True if there is such a date and such a time of day.</summary>
    public static bool IsReal(long y, long m, long d, long hour = 0, long minute = 0, long second = 0) =>
        m is >= 1 and <= 12 && d >= 1 && d <= DaysInMonth(y, m) && y is >= 1 and <= 9999
        && hour is >= 0 and <= 23 && minute is >= 0 and <= 59 && second is >= 0 and <= 60;

    /// <summary>The time of hour:minute:second on a date.</summary>
    public static long At(long y, long m, long d, long hour = 0, long minute = 0, long second = 0) =>
        DayNumber(y, m, d) * Day + hour * 3600 + minute * 60 + second;

    /// <summary>The day a time is in.</summary>
    public static long DayOf(long time) => FloorDiv(time, Day);

    /// <summary>A time as a date and time of no particular zone, for putting into words. Kept within the years a date can have.</summary>
    public static DateTime Moment(long time)
    {
        var (y, m, d) = DateOfDay(DayOf(time));
        if (y < 1) return DateTime.MinValue;
        if (y > 9999) return DateTime.MaxValue;
        return new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Unspecified).AddSeconds(Mod(time, Day));
    }

    /// <summary>The time a date and time of no particular zone stands for.</summary>
    public static long TimeOf(DateTime moment) => At(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, moment.Second);

    // ---- Reading a file ----

    sealed record Line(string Name, Dictionary<string, string> Params, string Value);

    /// <summary>Reads the text of a calendar file.</summary>
    public static IcsCalendar Read(string? text)
    {
        var result = new IcsCalendar();
        if (string.IsNullOrWhiteSpace(text))
        {
            result.Problem = "empty";
            return result;
        }
        var inside = new List<string>();        // the parts we are inside, outermost first
        bool foundCalendar = false;
        var rawEvents = new List<List<Line>>();
        var rawZones = new Dictionary<string, List<List<Line>>>();
        List<Line>? eventLines = null, zonePart = null;
        string zoneName = "";
        var zoneParts = new List<List<Line>>();
        foreach (string folded in Unfold(text))
        {
            if (SplitLine(folded) is not { } line) continue;
            if (line.Name == "BEGIN")
            {
                string what = line.Value.Trim().ToUpperInvariant();
                inside.Add(what);
                if (what == "VCALENDAR") foundCalendar = true;
                else if (what == "VEVENT" && inside.Count == 2) eventLines = [];
                else if (what == "VTIMEZONE" && inside.Count == 2)
                {
                    zoneName = "";
                    zoneParts = [];
                }
                else if (what is "STANDARD" or "DAYLIGHT" && inside.Count == 3 && inside[1] == "VTIMEZONE") zonePart = [];
                continue;
            }
            if (line.Name == "END")
            {
                string what = line.Value.Trim().ToUpperInvariant();
                // A file that closes what it never opened is read as far as it makes sense.
                if (inside.Count == 0 || inside[^1] != what) continue;
                if (what == "VEVENT" && inside.Count == 2 && eventLines != null)
                {
                    rawEvents.Add(eventLines);
                    eventLines = null;
                }
                else if (what == "VTIMEZONE" && inside.Count == 2)
                {
                    if (zoneName != "") rawZones[zoneName] = zoneParts;
                }
                else if (what is "STANDARD" or "DAYLIGHT" && inside.Count == 3 && inside[1] == "VTIMEZONE" && zonePart != null)
                {
                    zoneParts.Add(zonePart);
                    zonePart = null;
                }
                inside.RemoveAt(inside.Count - 1);
                continue;
            }
            if (inside.Count == 1 && inside[0] == "VCALENDAR")
            {
                if (line.Name == "X-WR-CALNAME" && result.Name == "") result.Name = CleanText(line.Value, MostTitle);
                else if (line.Name == "X-WR-TIMEZONE" && result.ZoneName == "") result.ZoneName = line.Value.Trim();
            }
            else if (inside.Count == 2 && inside[1] == "VEVENT") eventLines?.Add(line);
            else if (inside.Count == 2 && inside[1] == "VTIMEZONE")
            {
                if (line.Name == "TZID") zoneName = line.Value.Trim();
            }
            else if (inside.Count == 3 && inside[1] == "VTIMEZONE" && inside[2] is "STANDARD" or "DAYLIGHT") zonePart?.Add(line);
        }
        if (!foundCalendar)
        {
            result.Problem = "not_a_calendar";
            return result;
        }
        foreach (var (name, parts) in rawZones)
        {
            var table = ZoneTable(parts);
            if (table.Count > 0) result.Zones[name] = table;
        }
        var events = new List<IcsEvent>();
        var moved = new Dictionary<string, List<long>>();   // an event's uid -> the starts another entry takes the place of
        foreach (var lines in rawEvents)
        {
            if (ReadEvent(lines, result) is not { } made) continue;
            if (made.MovedFrom is { } from)
            {
                if (!moved.TryGetValue(made.Uid, out var list)) moved[made.Uid] = list = [];
                list.Add(from);
                made.MovedFrom = null;
                made.Rule = null;       // one date of the others, never a row of its own
                made.Extra = [];
            }
            if (made.Cancelled) continue;
            if (events.Count >= MostEvents)
            {
                result.LeftOut++;
                continue;
            }
            events.Add(made);
        }
        foreach (var made in events)
            if (made.Rule != null && moved.TryGetValue(made.Uid, out var starts))
                foreach (long start in starts)
                    if (!made.Skip.Contains(start)) made.Skip.Add(start);
        result.Events = events;
        return result;
    }

    /// <summary>
    /// The lines of a calendar file, with the long ones that were folded over several lines
    /// put back together: a line that starts with a space or a tab goes on from the one before.
    /// </summary>
    public static List<string> Unfold(string text)
    {
        var lines = new List<string>();
        foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.StartsWith(' ') || raw.StartsWith('\t'))
            {
                if (lines.Count > 0) lines[^1] += raw[1..];
            }
            else if (raw != "") lines.Add(raw);
        }
        return lines;
    }

    /// <summary>
    /// Takes one line apart: its name (in capitals), its parameters (names in capitals) and
    /// its value. Null for a line that is not "NAME;PARAM=...:value". A colon or a semicolon
    /// inside double quotes is part of a parameter, not the end of it.
    /// </summary>
    public static (string Name, Dictionary<string, string> Params, string Value)? Split(string line) =>
        SplitLine(line) is { } split ? (split.Name, split.Params, split.Value) : null;

    static Line? SplitLine(string line)
    {
        bool quoted = false;
        int colon = -1;
        var cuts = new List<int>();     // where the semicolons are, before the colon
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') quoted = !quoted;
            else if (c == ':' && !quoted)
            {
                colon = i;
                break;
            }
            else if (c == ';' && !quoted) cuts.Add(i);
        }
        if (colon <= 0) return null;
        cuts.Add(colon);
        string name = line[..cuts[0]].Trim().ToUpperInvariant();
        if (name == "") return null;
        var parameters = new Dictionary<string, string>();
        for (int i = 0; i < cuts.Count - 1; i++)
        {
            string param = line.Substring(cuts[i] + 1, cuts[i + 1] - cuts[i] - 1);
            int equals = param.IndexOf('=');
            if (equals <= 0) continue;
            string value = param[(equals + 1)..].Trim();
            if (value.StartsWith('"')) value = value[1..];
            if (value.EndsWith('"')) value = value[..^1];
            parameters[param[..equals].Trim().ToUpperInvariant()] = value;
        }
        return new Line(name, parameters, line[(colon + 1)..]);
    }

    /// <summary>
    /// A text value as it was typed: "\n" is a new line, and "\," "\;" and "\\" are the
    /// character alone. Cut to <paramref name="most"/> characters, without the spaces around it.
    /// </summary>
    public static string CleanText(string value, int most)
    {
        var text = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                char next = value[++i];
                text.Append(next is 'n' or 'N' ? '\n' : next);
            }
            else text.Append(c);
        }
        string cleaned = text.ToString().Trim();
        return cleaned.Length > most ? cleaned[..most].Trim() : cleaned;
    }

    /// <summary>
    /// The first web address (http or https) in a text, or "". Anything else an event could
    /// name (a file, a program) is never taken for a link: opening one must be safe.
    /// </summary>
    public static string WebLink(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        int best = -1;
        foreach (string scheme in new[] { "https://", "http://" })
        {
            int found = text.IndexOf(scheme, StringComparison.OrdinalIgnoreCase);
            if (found >= 0 && (best < 0 || found < best)) best = found;
        }
        if (best < 0) return "";
        int end = best;
        while (end < text.Length && text[end] > ' ' && " \t\n\r<>\"'\\|`^{}".IndexOf(text[end]) < 0) end++;
        string link = text[best..end];
        while (link != "" && ".,;:)]!?".IndexOf(link[^1]) >= 0) link = link[..^1];
        string rest = link[(link.IndexOf("://", StringComparison.Ordinal) + 3)..];
        return rest != "" && !rest.StartsWith('/') && link.Length <= 2000 ? link : "";
    }

    static bool AllDigits(string text) => text.Length > 0 && text.All(c => c is >= '0' and <= '9');

    /// <summary>
    /// Reads a date or a date with a time, as calendar files write them: "20270315" (a whole
    /// day), "20270315T093000" or "20270315T093000Z" (UTC). Null if it is not one.
    /// </summary>
    public static (long Time, bool Date, bool Utc)? ReadTime(string value)
    {
        string text = value.Trim().ToUpperInvariant();
        bool utc = text.EndsWith('Z');
        if (utc) text = text[..^1];
        if (text.Length != 8 && text.Length != 15) return null;
        if (!AllDigits(text[..8])) return null;
        int y = int.Parse(text[..4], CultureInfo.InvariantCulture), m = int.Parse(text[4..6], CultureInfo.InvariantCulture),
            d = int.Parse(text[6..8], CultureInfo.InvariantCulture);
        if (text.Length == 8) return IsReal(y, m, d) && !utc ? (At(y, m, d), true, false) : null;
        string clock = text[9..];
        if (text[8] != 'T' || !AllDigits(clock)) return null;
        int hour = int.Parse(clock[..2], CultureInfo.InvariantCulture), minute = int.Parse(clock[2..4], CultureInfo.InvariantCulture),
            second = int.Parse(clock[4..6], CultureInfo.InvariantCulture);
        if (!IsReal(y, m, d, hour, minute, second)) return null;
        return (At(y, m, d, hour, minute, Math.Min(second, 59)), false, utc);
    }

    /// <summary>Reads a length of time ("PT1H30M", "P2D", "P1W", "-PT15M") in seconds, or null if it is not one.</summary>
    public static long? ReadDuration(string value)
    {
        string text = value.Trim().ToUpperInvariant();
        int sign = 1;
        if (text.StartsWith('-'))
        {
            sign = -1;
            text = text[1..];
        }
        else if (text.StartsWith('+')) text = text[1..];
        if (!text.StartsWith('P') || text.Length < 3) return null;
        long total = 0;
        string digits = "";
        bool inTime = false, any = false;
        foreach (char c in text[1..])
        {
            if (c == 'T')
            {
                if (inTime || digits != "") return null;
                inTime = true;
            }
            else if (c is >= '0' and <= '9') digits += c;
            else
            {
                if (digits == "" || digits.Length > 7) return null;
                long n = long.Parse(digits, CultureInfo.InvariantCulture);
                digits = "";
                any = true;
                if (c == 'W' && !inTime) total += n * 7 * Day;
                else if (c == 'D' && !inTime) total += n * Day;
                else if (c == 'H' && inTime) total += n * 3600;
                else if (c == 'M' && inTime) total += n * 60;
                else if (c == 'S' && inTime) total += n;
                else return null;
            }
        }
        return any && digits == "" ? sign * total : null;
    }

    /// <summary>Reads an offset from UTC ("+0100", "-0800", "+053000") in seconds, or null if it is not one.</summary>
    public static long? ReadOffset(string value)
    {
        string text = value.Trim();
        if (text.Length != 5 && text.Length != 7) return null;
        if (text[0] != '+' && text[0] != '-') return null;
        string digits = text[1..];
        if (!AllDigits(digits)) return null;
        long seconds = int.Parse(digits[..2], CultureInfo.InvariantCulture) * 3600 + int.Parse(digits[2..4], CultureInfo.InvariantCulture) * 60;
        if (digits.Length == 6) seconds += int.Parse(digits[4..6], CultureInfo.InvariantCulture);
        return text[0] == '+' ? seconds : -seconds;
    }

    /// <summary>A whole number as text, with a sign or without; null for anything else, or one too big to matter.</summary>
    static int? Whole(string text)
    {
        string digits = text.StartsWith('-') || text.StartsWith('+') ? text[1..] : text;
        if (!AllDigits(digits)) return null;
        return digits.Length <= 9 ? int.Parse(text, CultureInfo.InvariantCulture) : text.StartsWith('-') ? int.MinValue + 1 : int.MaxValue;
    }

    /// <summary>Reads how something repeats: an RRULE's value, such as "FREQ=WEEKLY;BYDAY=MO,WE;COUNT=10".</summary>
    public static IcsRule ReadRule(string value)
    {
        var rule = new IcsRule();
        foreach (string part in value.Trim().Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('=');
            if (equals <= 0) continue;
            string key = part[..equals].Trim().ToUpperInvariant();
            string text = part[(equals + 1)..].Trim().ToUpperInvariant();
            string[] words = text.Split(',', StringSplitOptions.RemoveEmptyEntries);
            switch (key)
            {
                case "FREQ":
                    rule.Freq = Frequencies.Contains(text.ToLowerInvariant()) ? text.ToLowerInvariant() : "";
                    break;
                case "INTERVAL":
                    rule.Interval = Whole(text) is >= 1 and var interval ? Math.Min(interval, 100000) : 0;
                    break;
                case "COUNT":
                    rule.Count = Whole(text) is { } count ? Math.Clamp(count, 1, 1000000) : -1;
                    break;
                case "UNTIL":
                    if (ReadTime(text) is { } until)
                    {
                        // A date alone: up to the end of that day.
                        rule.Until = until.Time + (until.Date ? Day - 1 : 0);
                        rule.UntilUtc = until.Utc;
                    }
                    else rule.Known = false;
                    break;
                case "BYDAY":
                    foreach (string word in words)
                    {
                        int day = word.Length >= 2 ? Array.IndexOf(Weekdays, word[^2..]) : -1;
                        string place = word.Length >= 2 ? word[..^2] : "";
                        int? number = place == "" ? 0 : Whole(place);
                        if (day < 0 || number == null || Math.Abs((long)number.Value) > 53) rule.Known = false;
                        else rule.Days.Add((number.Value, day));
                    }
                    break;
                case "BYMONTHDAY":
                    foreach (string word in words)
                        if (Whole(word) is { } n && n != 0 && Math.Abs((long)n) <= 31) rule.MonthDays.Add(n);
                        else rule.Known = false;
                    break;
                case "BYMONTH":
                    foreach (string word in words)
                        if (Whole(word) is >= 1 and <= 12 and var n) rule.Months.Add(n);
                        else rule.Known = false;
                    break;
                case "BYSETPOS":
                    foreach (string word in words)
                        if (Whole(word) is { } n && n != 0 && Math.Abs((long)n) <= 366) rule.Places.Add(n);
                        else rule.Known = false;
                    break;
                case "WKST":
                    if (Array.IndexOf(Weekdays, text) is >= 0 and var start) rule.WeekStart = start;
                    else rule.Known = false;
                    break;
                default:
                    // By the hour, by the week's number, by the day of the year...: not followed.
                    rule.Known = false;
                    break;
            }
        }
        if (rule.Freq == "" || rule.Interval < 1 || rule.Count < 0) rule.Known = false;
        // "The 2nd Tuesday" only means something in a month or a year.
        if (rule.Freq is "daily" or "weekly" && rule.Days.Any(day => day.Place != 0)) rule.Known = false;
        if (rule.Freq == "weekly" && rule.MonthDays.Count > 0) rule.Known = false;
        return rule;
    }

    /// <summary>One event, from the lines between its BEGIN and END; null for one that cannot be used (which is counted).</summary>
    static IcsEvent? ReadEvent(List<Line> lines, IcsCalendar report)
    {
        string uid = "", title = "", notes = "", place = "", link = "", startZone = "", endZone = "";
        (long Time, bool Date, bool Utc)? start = null, end = null;
        long? length = null;
        IcsRule? rule = null;
        var skip = new List<((long Time, bool Date, bool Utc) Time, string Zone)>();
        var extra = new List<((long Time, bool Date, bool Utc) Time, string Zone)>();
        bool cancelled = false;
        ((long Time, bool Date, bool Utc) Time, string Zone)? movedFrom = null;
        foreach (var line in lines)
        {
            switch (line.Name)
            {
                case "UID":
                    uid = line.Value.Trim();
                    if (uid.Length > 300) uid = uid[..300];
                    break;
                case "SUMMARY": title = CleanText(line.Value, MostTitle).Replace('\n', ' '); break;
                case "DESCRIPTION": notes = CleanText(line.Value, MostNotes); break;
                case "LOCATION": place = CleanText(line.Value, MostNotes).Replace('\n', ' '); break;
                case "URL": link = WebLink(line.Value.Trim()); break;
                case "STATUS": cancelled = line.Value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
                case "DTSTART":
                    start = ReadTime(line.Value);
                    startZone = ZoneOf(start, line.Params, report);
                    break;
                case "DTEND":
                    end = ReadTime(line.Value);
                    endZone = ZoneOf(end, line.Params, report);
                    break;
                case "DURATION": length = ReadDuration(line.Value); break;
                case "RRULE": rule ??= ReadRule(line.Value); break;
                case "EXDATE" or "RDATE":
                    if (line.Params.GetValueOrDefault("VALUE", "").Equals("PERIOD", StringComparison.OrdinalIgnoreCase)) break;
                    foreach (string word in line.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        if (ReadTime(word) is { } one) (line.Name == "EXDATE" ? skip : extra).Add((one, ZoneOf(one, line.Params, report)));
                    break;
                case "RECURRENCE-ID":
                    if (ReadTime(line.Value) is { } from) movedFrom = (from, ZoneOf(from, line.Params, report));
                    break;
            }
        }
        if (start is not { } first)
        {
            report.LeftOut++;
            return null;
        }
        bool allDay = first.Date;
        long seconds = 0;
        if (end is { } last && last.Date == allDay)
            // An end written in another zone than the start is brought to the start's first.
            seconds = SameWall(last.Time, endZone, startZone, report) - first.Time;
        else if (length is { } given) seconds = given;
        else if (allDay) seconds = Day;
        if (seconds < 0) seconds = 0;
        // Whole days: at least one, and a whole number of them.
        if (allDay) seconds = Math.Max(Day, FloorDiv(seconds + Day - 1, Day) * Day);
        if (rule != null)
        {
            if (!rule.Known)
            {
                report.UnknownRepeats++;
                rule = null;
            }
            else if (rule.UntilUtc)
            {
                // "Until" is written in UTC: brought to the wall the event's own times are on.
                rule.Until = SameWall(rule.Until, "utc", startZone, report);
                rule.UntilUtc = false;
            }
        }
        if (uid == "")
            uid = $"no-uid-{first.Time}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(title))).ToLowerInvariant()[..12]}";
        if (link == "") link = WebLink(place) is { Length: > 0 } inPlace ? inPlace : WebLink(notes);
        var made = new IcsEvent
        {
            Uid = uid, Title = title, Notes = notes, Place = place, Link = link, AllDay = allDay, Start = first.Time,
            Seconds = seconds, Zone = startZone, Rule = rule, Cancelled = cancelled,
        };
        foreach (var pair in skip) made.Skip.Add(ListedStart(pair, made, report));
        foreach (var pair in extra) made.Extra.Add(ListedStart(pair, made, report));
        if (movedFrom is { } moved) made.MovedFrom = ListedStart(moved, made, report);
        return made;
    }

    /// <summary>
    /// The zone a time just read is in: "" (this computer's clock; always so for a whole day),
    /// "utc", or the name of a zone there are rules for. A zone nobody has rules for counts as
    /// this computer's, and is noted.
    /// </summary>
    static string ZoneOf((long Time, bool Date, bool Utc)? time, Dictionary<string, string> parameters, IcsCalendar report)
    {
        if (time is not { } read || read.Date) return "";
        if (read.Utc) return "utc";
        string zone = parameters.GetValueOrDefault("TZID", "").Trim();
        if (zone == "") return "";
        if (UtcNames.Contains(zone.ToLowerInvariant())) return "utc";
        if (report.Zones.ContainsKey(zone) || report.SystemZones.ContainsKey(zone)) return zone;
        if (!report.UnknownZones.Contains(zone))
        {
            // The file gives no rules for it: this computer may know a zone of that name.
            if (FindSystemZone(zone) is { } known)
            {
                report.SystemZones[zone] = known;
                return zone;
            }
            report.UnknownZones.Add(zone);
        }
        return "";
    }

    static TimeZoneInfo? FindSystemZone(string name)
    {
        try
        {
            return TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone) ? zone : null;
        }
        catch (Exception)
        {
            return null;    // a system with no time zone data to look in
        }
    }

    /// <summary>
    /// A start from a list (a date left out, added or moved), as a time on the event's own
    /// wall. A date alone stands for the event's own time of day on that date.
    /// </summary>
    static long ListedStart(((long Time, bool Date, bool Utc) Time, string Zone) pair, IcsEvent made, IcsCalendar calendar)
    {
        if (pair.Time.Date && !made.AllDay) return pair.Time.Time + Mod(made.Start, Day);
        return SameWall(pair.Time.Time, pair.Zone, made.Zone, calendar);
    }

    /// <summary>
    /// A time written on the wall of one zone, as the wall of another shows it. ("" is this
    /// computer's clock, which only this computer knows: left as it is.)
    /// </summary>
    static long SameWall(long time, string from, string to, IcsCalendar calendar)
    {
        if (from == to || from == "" || to == "") return time;
        long utc = from == "utc" ? time : time - OffsetAtWall(calendar, from, time);
        return to == "utc" ? utc : utc + OffsetAtUtc(calendar, to, utc);
    }

    // ---- When an event happens ----

    /// <summary>
    /// The starts of an event from <paramref name="from"/> up to (not including)
    /// <paramref name="to"/>, earliest first, on the event's own wall. At most <paramref name="most"/>.
    /// </summary>
    public static List<long> Starts(IcsEvent made, long from, long to, int most = MostStarts)
    {
        var starts = new List<long>();
        if (made.Rule == null)
        {
            if (made.Start >= from && made.Start < to && !made.Skip.Contains(made.Start)) starts.Add(made.Start);
        }
        else
        {
            foreach (long time in RuleStarts(made.Start, made.Rule, from, to, most + made.Skip.Count))
                if (!made.Skip.Contains(time)) starts.Add(time);
        }
        bool added = false;
        foreach (long time in made.Extra)
            if (time >= from && time < to && !made.Skip.Contains(time) && !starts.Contains(time))
            {
                starts.Add(time);
                added = true;
            }
        if (added) starts.Sort();
        if (starts.Count > most) starts.RemoveRange(most, starts.Count - most);
        return starts;
    }

    /// <summary>The last time an event starts, or <see cref="ForEver"/> for one that goes on for ever.</summary>
    public static long LastStart(IcsEvent made)
    {
        long last = made.Start;
        foreach (long time in made.Extra) last = Math.Max(last, time);
        if (made.Rule is not { } rule) return last;
        if (rule.Count == 0 && rule.Until == NoEnd) return ForEver;
        if (rule.Until != NoEnd) return Math.Max(last, rule.Until);
        // Counted: a rule asked for more periods than are ever looked through goes on, as far as anyone will see.
        var all = RuleStarts(made.Start, rule, made.Start, At(9999, 1, 1), 1000000, onlyLast: true);
        return all.Count > 0 ? Math.Max(last, all[0]) : last;
    }

    /// <summary>The starts a rule gives; with <paramref name="onlyLast"/>, only the very last one.</summary>
    static List<long> RuleStarts(long start, IcsRule rule, long from, long to, int most, bool onlyLast = false)
    {
        var starts = new List<long>();
        long timeOfDay = Mod(start, Day), firstDay = FloorDiv(start, Day);
        int interval = Math.Max(1, rule.Interval);
        int made = 0;
        long last = NoEnd;
        long period = 0;
        // Not counted from the beginning: start looking just before the first period wanted.
        if (rule.Count == 0) period = Math.Max(0, PeriodOf(rule, firstDay, interval, FloorDiv(from, Day)) - 1);
        List<long> Only() => last == NoEnd ? [] : [last];
        for (int guard = 0; guard < MostPeriods; guard++)
        {
            if (PeriodFirstDay(rule, firstDay, interval, period) * Day >= to) break;
            var days = PeriodDays(rule, firstDay, interval, period);
            if (period == 0 && !days.Contains(firstDay))
            {
                // The first date always counts, even when the rule itself would not land on it.
                days.Add(firstDay);
                days.Sort();
            }
            foreach (long day in days)
            {
                long time = day * Day + timeOfDay;
                if (time < start) continue;
                if ((rule.Until != NoEnd && time > rule.Until) || (rule.Count > 0 && made >= rule.Count)) return onlyLast ? Only() : starts;
                made++;
                last = time;
                if (time >= to) return onlyLast ? Only() : starts;
                if (time >= from && !onlyLast)
                {
                    starts.Add(time);
                    if (starts.Count >= most) return starts;
                }
            }
            period++;
        }
        return onlyLast ? Only() : starts;
    }

    /// <summary>Which period (counted from the one the first date is in) a day falls in or after.</summary>
    static long PeriodOf(IcsRule rule, long firstDay, int interval, long day)
    {
        switch (rule.Freq)
        {
            case "daily": return FloorDiv(day - firstDay, interval);
            case "weekly": return FloorDiv(day - WeekStartOf(rule, firstDay), 7L * interval);
            case "monthly":
                var a = DateOfDay(firstDay);
                var b = DateOfDay(day);
                return FloorDiv((b.Year * 12L + b.Month) - (a.Year * 12L + a.Month), interval);
        }
        return FloorDiv(DateOfDay(day).Year - DateOfDay(firstDay).Year, interval);
    }

    /// <summary>The first day of the week a day is in, as the rule counts weeks.</summary>
    static long WeekStartOf(IcsRule rule, long day) => day - Mod(WeekdayOfDay(day) - rule.WeekStart, 7);

    static long PeriodFirstDay(IcsRule rule, long firstDay, int interval, long period)
    {
        switch (rule.Freq)
        {
            case "daily": return firstDay + period * interval;
            case "weekly": return WeekStartOf(rule, firstDay) + period * interval * 7;
            case "monthly":
                var first = DateOfDay(firstDay);
                long month = first.Year * 12L + (first.Month - 1) + period * interval;
                return DayNumber(FloorDiv(month, 12), Mod(month, 12) + 1, 1);
        }
        return DayNumber(Math.Min(DateOfDay(firstDay).Year + period * interval, 9999), 1, 1);
    }

    /// <summary>The days the rule lands on in one period, earliest first.</summary>
    static List<long> PeriodDays(IcsRule rule, long firstDay, int interval, long period)
    {
        var days = new List<long>();
        var first = DateOfDay(firstDay);
        switch (rule.Freq)
        {
            case "daily":
            {
                long day = firstDay + period * interval;
                var date = DateOfDay(day);
                bool fits = rule.Months.Count == 0 || rule.Months.Contains(date.Month);
                if (fits && rule.Days.Count > 0) fits = HasWeekday(rule, WeekdayOfDay(day));
                if (fits && rule.MonthDays.Count > 0)
                    fits = rule.MonthDays.Contains(date.Day) || rule.MonthDays.Contains(date.Day - DaysInMonth(date.Year, date.Month) - 1);
                if (fits) days.Add(day);
                break;
            }
            case "weekly":
            {
                long week = WeekStartOf(rule, firstDay) + period * interval * 7;
                var wanted = rule.Days.Count > 0 ? rule.Days : [(0, WeekdayOfDay(firstDay))];
                foreach (var (_, weekday) in wanted)
                {
                    long day = week + Mod(weekday - rule.WeekStart, 7);
                    if ((rule.Months.Count == 0 || rule.Months.Contains(DateOfDay(day).Month)) && !days.Contains(day)) days.Add(day);
                }
                break;
            }
            case "monthly":
            {
                long month = first.Year * 12L + (first.Month - 1) + period * interval;
                long y = FloorDiv(month, 12), m = Mod(month, 12) + 1;
                if (rule.Months.Count == 0 || rule.Months.Contains((int)m)) days = MonthDays(rule, y, m, first.Day);
                break;
            }
            case "yearly":
            {
                long y = first.Year + period * interval;
                if (y > 9999) return days;
                if (rule.Months.Count == 0 && rule.Days.Count > 0 && rule.MonthDays.Count == 0) days = YearWeekdays(rule, y);
                else
                    foreach (int m in rule.Months.Count > 0 ? rule.Months : [first.Month])
                        foreach (long day in MonthDays(rule, y, m, first.Day))
                            if (!days.Contains(day)) days.Add(day);
                break;
            }
        }
        days.Sort();
        if (rule.Places.Count == 0 || days.Count == 0) return days;
        var picked = new List<long>();
        foreach (int place in rule.Places)
        {
            int index = place > 0 ? place - 1 : days.Count + place;
            if (index >= 0 && index < days.Count && !picked.Contains(days[index])) picked.Add(days[index]);
        }
        picked.Sort();
        return picked;
    }

    static bool HasWeekday(IcsRule rule, int weekday) => rule.Days.Any(day => day.Weekday == weekday);

    /// <summary>The days of one month a rule lands on (not yet in order).</summary>
    static List<long> MonthDays(IcsRule rule, long y, long m, int usualDay)
    {
        var days = new List<long>();
        int length = DaysInMonth(y, m);
        long first = DayNumber(y, m, 1);
        if (rule.MonthDays.Count > 0)
        {
            foreach (int wanted in rule.MonthDays)
            {
                int d = wanted > 0 ? wanted : length + 1 + wanted;
                if (d >= 1 && d <= length && (rule.Days.Count == 0 || HasWeekday(rule, WeekdayOfDay(first + d - 1))) && !days.Contains(first + d - 1))
                    days.Add(first + d - 1);
            }
        }
        else if (rule.Days.Count > 0)
        {
            foreach (var (place, weekday) in rule.Days)
                foreach (long day in NthWeekdays(first, length, place, weekday))
                    if (!days.Contains(day)) days.Add(day);
        }
        // A month without that day, the 31st in April, has none: it is passed over.
        else if (usualDay <= length) days.Add(first + usualDay - 1);
        return days;
    }

    /// <summary>
    /// The days in a stretch of <paramref name="length"/> days from <paramref name="first"/>
    /// that are a given weekday: all of them (place 0), the place-th, or the place-th from the end.
    /// </summary>
    static List<long> NthWeekdays(long first, long length, int place, int weekday)
    {
        var days = new List<long>();
        long earliest = first + Mod(weekday - WeekdayOfDay(first), 7);
        if (place == 0)
        {
            for (long day = earliest; day < first + length; day += 7) days.Add(day);
        }
        else if (place > 0)
        {
            long day = earliest + (place - 1) * 7L;
            if (day < first + length) days.Add(day);
        }
        else
        {
            long end = first + length - 1;
            long day = end - Mod(WeekdayOfDay(end) - weekday, 7) + (place + 1) * 7L;
            if (day >= first) days.Add(day);
        }
        return days;
    }

    /// <summary>The days of a year a rule with weekdays and no months lands on: "every Monday", or "the 20th Monday of the year".</summary>
    static List<long> YearWeekdays(IcsRule rule, long y)
    {
        var days = new List<long>();
        long first = DayNumber(y, 1, 1), length = DayNumber(y + 1, 1, 1) - first;
        foreach (var (place, weekday) in rule.Days)
            foreach (long day in NthWeekdays(first, length, place, weekday))
                if (!days.Contains(day)) days.Add(day);
        return days;
    }

    // ---- Time zones ----

    /// <summary>The table of one time zone, from the standard and daylight parts the file gives for it.</summary>
    static List<long[]> ZoneTable(List<List<Line>> parts)
    {
        var table = new List<long[]>();
        foreach (var part in parts)
        {
            (long Time, bool Date, bool Utc)? start = null;
            long? from = null, to = null;
            IcsRule? rule = null;
            var extra = new List<long>();
            foreach (var line in part)
            {
                switch (line.Name)
                {
                    case "DTSTART": start = ReadTime(line.Value); break;
                    case "TZOFFSETFROM": from = ReadOffset(line.Value); break;
                    case "TZOFFSETTO": to = ReadOffset(line.Value); break;
                    case "RRULE": rule = ReadRule(line.Value); break;
                    case "RDATE":
                        foreach (string word in line.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            if (ReadTime(word) is { } one) extra.Add(one.Time);
                        break;
                }
            }
            if (start is not { } first || from is not { } before || to is not { } after) continue;
            if (rule != null)
            {
                if (!rule.Known) rule = null;
                else if (rule.UntilUtc)
                {
                    rule.Until += before;
                    rule.UntilUtc = false;
                }
            }
            var changes = Starts(new IcsEvent { Start = first.Time, Rule = rule, Extra = extra }, first.Time, At(LastZoneYear + 1, 1, 1), 1000);
            // On the wall the change counts from the later of its two clock times: the hour the
            // clocks skip when they go forward is read with the time before it, as the format says.
            foreach (long wall in changes) table.Add([wall - before, wall + Math.Max(0, after - before), before, after]);
        }
        table.Sort((a, b) => a[0].CompareTo(b[0]));
        return table;
    }

    /// <summary>How far a zone of the file is from UTC, in seconds, at a UTC time. An empty table is UTC itself.</summary>
    public static long OffsetAtUtc(List<long[]> table, long utc) => Offset(table, utc, 0);

    /// <summary>
    /// How far a zone of the file is from UTC, in seconds, when its own clocks show
    /// <paramref name="wall"/>. In the hour the clocks are put back, which comes twice, the
    /// first of the two is meant; a time in the hour they skip when they go forward is read
    /// as the clocks stood before, as RFC 5545 has it.
    /// </summary>
    public static long OffsetAtWall(List<long[]> table, long wall) => Offset(table, wall, 1);

    static long Offset(List<long[]> table, long time, int column)
    {
        if (table.Count == 0) return 0;
        if (table[0][column] > time) return table[0][2];
        // The last change at or before the time: looked for by halving, the tables are long.
        int low = 0, high = table.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (table[middle][column] <= time) low = middle;
            else high = middle - 1;
        }
        return table[low][3];
    }

    /// <summary>How far one of this computer's zones is from UTC, in seconds, at a UTC time.</summary>
    public static long OffsetAtUtc(TimeZoneInfo zone, long utc) =>
        (long)zone.GetUtcOffset(DateTime.UnixEpoch.AddSeconds(Math.Clamp(utc, MinUnix, MaxUnix))).TotalSeconds;

    /// <summary>The seconds from 1970 a date and time can stand for.</summary>
    static readonly long MinUnix = (long)(DateTime.MinValue - DateTime.UnixEpoch).TotalSeconds + 2 * Day,
        MaxUnix = (long)(DateTime.MaxValue - DateTime.UnixEpoch).TotalSeconds - 2 * Day;

    /// <summary>
    /// How far one of this computer's zones is from UTC when its own clocks show
    /// <paramref name="wall"/>, with the same two rules as for a zone of the file: the first
    /// of an hour that comes twice, and an hour that is skipped read as the clocks stood before.
    /// </summary>
    public static long OffsetAtWall(TimeZoneInfo zone, long wall)
    {
        long before = OffsetAtUtc(zone, wall - Day), after = OffsetAtUtc(zone, wall + Day);
        if (before == after || OffsetAtUtc(zone, wall - before) == before) return before;
        return OffsetAtUtc(zone, wall - after) == after ? after : before;
    }

    /// <summary>How far the zone called <paramref name="zone"/> in a calendar is from UTC at a UTC time.</summary>
    public static long OffsetAtUtc(IcsCalendar calendar, string zone, long utc) =>
        calendar.Zones.TryGetValue(zone, out var table) ? OffsetAtUtc(table, utc)
        : calendar.SystemZones.TryGetValue(zone, out var known) ? OffsetAtUtc(known, utc) : 0;

    /// <summary>How far the zone called <paramref name="zone"/> in a calendar is from UTC when its clocks show <paramref name="wall"/>.</summary>
    public static long OffsetAtWall(IcsCalendar calendar, string zone, long wall) =>
        calendar.Zones.TryGetValue(zone, out var table) ? OffsetAtWall(table, wall)
        : calendar.SystemZones.TryGetValue(zone, out var known) ? OffsetAtWall(known, wall) : 0;

    /// <summary>
    /// A time on the wall of <paramref name="zone"/> ("" for this computer's clock, "utc", or
    /// a zone of the calendar), as the clock of <paramref name="here"/> shows it.
    /// </summary>
    public static long LocalTime(long time, string zone, IcsCalendar calendar, TimeZoneInfo here)
    {
        if (zone == "") return time;
        long utc = zone == "utc" ? time : time - OffsetAtWall(calendar, zone, time);
        return utc + OffsetAtUtc(here, utc);
    }
}
