namespace DeskDancer.Reminders;

/// <summary>
/// Puts dates, times and reminders into words: "Today 14:30", "Mon 14 December", "in 10 min".
/// Used by the note a mate holds up, the Reminders window and a mate's menu.
/// </summary>
public static class ReminderWords
{
    /// <summary>The days of the week, Sunday first, and the months.</summary>
    public static readonly string[] Days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    public static readonly string[] LongDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    public static readonly string[] Months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    /// <summary>The name of something as it is shown: its own, or "(no name)" for an event of a calendar that came without one.</summary>
    public static string Title(Occurrence what) => what.Title != "" ? what.Title : "(no name)";

    /// <summary>A time of day: "09:05".</summary>
    public static string Clock(long time)
    {
        long inDay = IcsReader.Mod(time, IcsReader.Day);
        return $"{inDay / 3600:00}:{inDay % 3600 / 60:00}";
    }

    static int YearOf(long time) => IcsReader.DateOfDay(IcsReader.DayOf(time)).Year;

    /// <summary>
    /// The day a time is on: "Today", "Tomorrow", "Yesterday", or its date ("Mon 14 December",
    /// with the year when it is not this year's), seen from <paramref name="now"/>.
    /// </summary>
    public static string Day(long time, long now) => (IcsReader.DayOf(time) - IcsReader.DayOf(now)) switch
    {
        0 => "Today",
        1 => "Tomorrow",
        -1 => "Yesterday",
        _ => Date(time, YearOf(time) != YearOf(now)),
    };

    /// <summary>A day and a time of day: "Today 14:30".</summary>
    static string DayAndClock(long time, long now) => $"{Day(time, now)} {Clock(time)}";

    /// <summary>The date a time is on: "Mon 14 December", or with the year "Mon 14 December 2026".</summary>
    public static string Date(long time, bool withYear = false)
    {
        long day = IcsReader.DayOf(time);
        var (y, m, d) = IcsReader.DateOfDay(day);
        return $"{Days[IcsReader.WeekdayOfDay(day)]} {d} {Months[m - 1]}{(withYear ? $" {y}" : "")}";
    }

    /// <summary>A month and its year: "December 2026".</summary>
    public static string Month(int year, int month) => $"{Months[month - 1]} {year}";

    /// <summary>When something happens, seen from <paramref name="now"/>: "Today 14:30 - 15:00", "Tomorrow, all day", "Mon 14 December 09:00".</summary>
    public static string When(Occurrence what, long now)
    {
        long start = what.Start, end = what.End;
        if (what.AllDay)
        {
            long last = end > start ? end - 1 : start;
            return IcsReader.DayOf(last) > IcsReader.DayOf(start) ? $"{Day(start, now)} to {Day(last, now)}, all day" : $"{Day(start, now)}, all day";
        }
        if (end <= start) return DayAndClock(start, now);
        return IcsReader.DayOf(end) == IcsReader.DayOf(start) ? $"{Day(start, now)} {Clock(start)} - {Clock(end)}"
            : $"{Day(start, now)} {Clock(start)} - {Day(end, now)} {Clock(end)}";
    }

    /// <summary>
    /// What a note (or a phone's notification) says under the name of what is due: "Your timer
    /// is up", or when it is and how soon ("Today 14:30 (in 10 min)").
    /// </summary>
    public static string NoteLine(Occurrence what, long now)
    {
        if (what.Kind == "timer") return "Your timer is up";
        string soon = HowSoon(what.Start, now), when = When(what, now);
        return what.AllDay || soon == "" ? when : $"{when} ({soon})";
    }

    /// <summary>A length of time in minutes: "45 min", "2 h", "2 h 5 min".</summary>
    public static string Length(long minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    /// <summary>
    /// How far off a time is from <paramref name="now"/>: "now", "in 10 min", "in 2 h 5 min",
    /// "25 min ago". Empty when it is a day or more away either way (the date says it better).
    /// </summary>
    public static string HowSoon(long time, long now)
    {
        long minutes = (Math.Abs(time - now) + 30) / 60;
        if (minutes == 0) return "now";
        if (minutes >= 24 * 60) return "";
        return time > now ? $"in {Length(minutes)}" : $"{Length(minutes)} ago";
    }

    /// <summary>How a date repeats, in words: one of <see cref="ReminderBook.Repeats"/>.</summary>
    public static string RepeatName(string repeat) => repeat switch
    {
        "daily" => "Every day",
        "weekdays" => "Every weekday (Monday to Friday)",
        "weekly" => "Every week",
        "monthly" => "Every month",
        "yearly" => "Every year",
        _ => "Once",
    };

    /// <summary>How long before a calendar event it is said, in words.</summary>
    public static string LeadName(int minutes) => minutes == 0 ? "When it starts" : $"{Length(minutes)} before";

    /// <summary>One line about a reminder of the user's own: "every 45 min (next: Today 14:30)", "once, Today 14:30", "Every week at 09:30, from Mon 14 December".</summary>
    public static string Summary(Reminder reminder, long now, ReminderBook book)
    {
        if (reminder.IsTimer)
        {
            long rings = book.WallOf(reminder.Due);
            string next = DayAndClock(rings, now);
            return reminder.Again ? $"every {Length(reminder.Minutes)} (next: {next})" : $"once, {next}";
        }
        if (reminder.Repeat == "none") return DayAndClock(reminder.At, now);
        return $"{RepeatName(reminder.Repeat)} at {Clock(reminder.At)}, from {Date(reminder.At, YearOf(reminder.At) != YearOf(now))}";
    }

    /// <summary>What went wrong, in words, for one of the problems the book and the keeper name.</summary>
    public static string Problem(string problem) => problem switch
    {
        "no_title" => "Say what to remind you of first.",
        "bad_minutes" => "Choose between 1 minute and a week.",
        "in_the_past" => "That time has gone by already: pick a later one, or make it repeat.",
        "too_many" => "There is no room for more: remove one first.",
        "bad_link" => "The link has to be a web address that starts with https:// or http://.",
        "empty" => "That file is empty.",
        "not_a_calendar" => "That is not a calendar file (.ics).",
        "no_events" => "That calendar has no events in it.",
        "too_big" => "That calendar is too big to read.",
        "not_saved" => "The calendar could not be saved on this computer.",
        "no_file" => "The file could not be read: it may have been moved or deleted.",
        "bad_address" => "That is not a web address: it has to start with https://, http:// or webcal://.",
        "not_fetched" => "The calendar could not be fetched from that address.",
        "no_calendar" => "That calendar is not in the list any more.",
        _ => "That did not work.",
    };

    /// <summary>What there is to say about a calendar that was just read: how many events, and what could not be followed.</summary>
    public static string ReadReport(ReminderCalendar calendar)
    {
        var read = calendar.Content;
        string report = $"The calendar was read. Events: {read.Events.Count}.";
        if (read.UnknownRepeats > 0)
            report += $" Events that repeat in a way DeskDancer does not know, shown on their first date only: {read.UnknownRepeats}.";
        if (read.UnknownZones.Count > 0)
            report += $" Times in these time zones are taken as this computer's time, as nothing explains them: {string.Join(", ", read.UnknownZones)}.";
        if (read.LeftOut > 0) report += $" Events that could not be read, and were left out: {read.LeftOut}.";
        return report;
    }
}
