using System.Text.Json.Nodes;
using Avalonia;
using DeskDancer.Reminders;
using DeskDancer.Sounds;
using DeskDancer.Ui;

namespace DeskDancer.Tools;

/// <summary>
/// The checks of the reminders that need no window: reading calendar files (.ics), working
/// out when things repeat, time zones and the nights the clocks change, the reminder book
/// (what is due and when, what was answered, saving and reading back), putting it all
/// into words, and the reminders' sounds and colours (reading and writing .wav files, the
/// sounds that come with the program and the user's own, which sound and which colour a
/// reminder has). The smoke test runs them (<see cref="Run"/>), so they run on Windows, Linux
/// and macOS with every build; what a mate does about a reminder is checked there too, with
/// the real note and the real window.
/// </summary>
public static class ReminderChecks
{
    /// <summary>A calendar file with a bit of everything in it. It says it is kept in New York.</summary>
    public const string CalendarFile = """
        BEGIN:VCALENDAR
        VERSION:2.0
        PRODID:-//Checks//EN
        X-WR-CALNAME:Work\, mostly
        X-WR-TIMEZONE:America/New_York
        BEGIN:VTIMEZONE
        TZID:America/New_York
        BEGIN:DAYLIGHT
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        DTSTART:20070311T020000
        RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=2SU
        END:DAYLIGHT
        BEGIN:STANDARD
        TZOFFSETFROM:-0400
        TZOFFSETTO:-0500
        DTSTART:20071104T020000
        RRULE:FREQ=YEARLY;BYMONTH=11;BYDAY=1SU
        END:STANDARD
        END:VTIMEZONE
        BEGIN:VTIMEZONE
        TZID:Europe/London
        BEGIN:DAYLIGHT
        TZOFFSETFROM:+0000
        TZOFFSETTO:+0100
        DTSTART:19960331T010000
        RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU
        END:DAYLIGHT
        BEGIN:STANDARD
        TZOFFSETFROM:+0100
        TZOFFSETTO:+0000
        DTSTART:19961027T020000
        RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU
        END:STANDARD
        END:VTIMEZONE
        BEGIN:VEVENT
        UID:standup@example.com
        SUMMARY:Stand-up with a name so long that the file folds it over two l
         ines\; really
        DTSTART;TZID=America/New_York:20261207T093000
        DTEND;TZID=America/New_York:20261207T094500
        RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=6
        EXDATE;TZID=America/New_York:20261211T093000
        LOCATION:Room 4
        DESCRIPTION:Bring notes.\nJoin: https://meet.example.com/standup.
        BEGIN:VALARM
        ACTION:DISPLAY
        DESCRIPTION:An alarm's own words
        TRIGGER:-PT15M
        END:VALARM
        END:VEVENT
        BEGIN:VEVENT
        UID:standup@example.com
        RECURRENCE-ID;TZID=America/New_York:20261209T093000
        SUMMARY:Stand-up (moved)
        DTSTART;TZID=America/New_York:20261209T110000
        DURATION:PT30M
        END:VEVENT
        BEGIN:VEVENT
        UID:holiday@example.com
        SUMMARY:Holiday
        DTSTART;VALUE=DATE:20261224
        DTEND;VALUE=DATE:20261227
        END:VEVENT
        BEGIN:VEVENT
        UID:london@example.com
        SUMMARY:Call London
        DTSTART;TZID=Europe/London:20261208T140000
        DTEND;TZID=Europe/London:20261208T150000
        URL:https://example.com/call
        END:VEVENT
        BEGIN:VEVENT
        UID:utc-winter@example.com
        SUMMARY:Launch
        DTSTART:20261210T150000Z
        DTEND:20261210T160000Z
        END:VEVENT
        BEGIN:VEVENT
        UID:utc-summer@example.com
        SUMMARY:Summer launch
        DTSTART:20270710T150000Z
        END:VEVENT
        BEGIN:VEVENT
        UID:floating@example.com
        SUMMARY:Lunch
        DTSTART:20261208T123000
        END:VEVENT
        BEGIN:VEVENT
        UID:cancelled@example.com
        SUMMARY:Called off
        STATUS:CANCELLED
        DTSTART:20261208T100000
        END:VEVENT
        BEGIN:VEVENT
        UID:hourly@example.com
        SUMMARY:Every hour
        DTSTART:20261208T080000
        RRULE:FREQ=HOURLY
        END:VEVENT
        BEGIN:VEVENT
        UID:elsewhere@example.com
        SUMMARY:Somewhere
        DTSTART;TZID=Mars/Olympus:20261209T070000
        END:VEVENT
        BEGIN:VEVENT
        UID:nostart@example.com
        SUMMARY:No start
        END:VEVENT
        END:VCALENDAR

        """;

    /// <summary>
    /// New York's clock, made by hand so that the checks do not depend on what time zones the
    /// machine they run on happens to know: five hours behind UTC, four from the second
    /// Sunday of March to the first of November. Tokyo's: nine hours ahead, all year.
    /// </summary>
    public static readonly TimeZoneInfo NewYork = TimeZoneInfo.CreateCustomTimeZone("Checks/New_York", TimeSpan.FromHours(-5), "New York", "EST", "EDT",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday))]);
    public static readonly TimeZoneInfo Tokyo = TimeZoneInfo.CreateCustomTimeZone("Checks/Tokyo", TimeSpan.FromHours(9), "Tokyo", "JST");

    static long At(int y, int m, int d, int hour = 0, int minute = 0, int second = 0) => IcsReader.At(y, m, d, hour, minute, second);

    static IcsEvent Repeating(long start, string rule) => new() { Start = start, Rule = IcsReader.ReadRule(rule) };

    /// <summary>A book for the checks: nothing saved, and a clock that is UTC (so "now" is both) unless told otherwise.</summary>
    static ReminderBook ScratchBook(TimeZoneInfo? zone = null, long utc = 0)
    {
        var book = new ReminderBook { Persist = false, Zone = zone ?? TimeZoneInfo.Utc };
        book.ClockBias = book.Bias(utc);
        return book;
    }

    /// <summary>What is due at a time, as "title@HH:MM" of their starts.</summary>
    static string DueNames(ReminderBook book, long when) =>
        string.Join(", ", book.Due(when).Select(one => $"{one.Title}@{ReminderWords.Clock(one.Start)}"));

    /// <summary>
    /// Runs every check. Returns how many there were; throws, naming each one that failed, if
    /// any did. <paramref name="folder"/> is somewhere of the checks' own to save a book in.
    /// </summary>
    public static int Run(string folder)
    {
        int passed = 0;
        var failed = new List<string>();
        void Check(bool ok, string what)
        {
            if (ok) passed++;
            else failed.Add(what);
        }
        CalendarFiles(Check);
        Book(Check, folder);
        Words(Check);
        WavFiles(Check);
        SoundsThereAre(Check, folder);
        SoundsAndColours(Check, folder);
        if (failed.Count > 0) throw new InvalidOperationException($"reminders: {failed.Count} check(s) failed: " + string.Join("; ", failed));
        return passed;
    }

    static bool Same(List<long> got, params long[] want) => got.SequenceEqual(want);

    static void CalendarFiles(Action<bool, string> check)
    {
        // Days and dates, checked against the system's own.
        int wrong = 0;
        for (long day = -700000; day < 2900000; day += 373)
        {
            var (y, m, d) = IcsReader.DateOfDay(day);
            var real = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc);
            if ((long)(real - DateTime.UnixEpoch).TotalDays != day || IcsReader.DayNumber(y, m, d) != day || (int)real.DayOfWeek != IcsReader.WeekdayOfDay(day)
                || IcsReader.DaysInMonth(y, m) != DateTime.DaysInMonth(y, m))
                wrong++;
        }
        check(wrong == 0, $"days, dates and weekdays agree with the system's, before 1970 too ({wrong} differ)");
        check(IcsReader.Moment(At(2026, 12, 5, 19, 4, 9)) == new DateTime(2026, 12, 5, 19, 4, 9) && IcsReader.Moment(-1) == new DateTime(1969, 12, 31, 23, 59, 59)
              && IcsReader.TimeOf(new DateTime(2026, 12, 5, 19, 4, 9)) == At(2026, 12, 5, 19, 4, 9) && IcsReader.FloorDiv(-1, 7) == -1 && IcsReader.Mod(-1, 7) == 6
              && IcsReader.DayOf(At(2026, 12, 5, 19, 4)) * IcsReader.Day == At(2026, 12, 5), "a time is taken apart, the second before 1970 too");
        check(IcsReader.IsReal(2028, 2, 29) && !IcsReader.IsReal(2027, 2, 29) && !IcsReader.IsReal(2027, 13, 1) && !IcsReader.IsReal(2027, 4, 31)
              && !IcsReader.IsReal(2027, 1, 1, 24), "only real dates and times are taken");

        // The little pieces a file is made of.
        check(IcsReader.Unfold("A:one\r\n two\r\n\tthree\r\nB:x\n\n").SequenceEqual(["A:onetwothree", "B:x"]), "lines folded over several lines are put back together");
        var line = IcsReader.Split("dtstart;TZID=\"Odd:Zone;x\";VALUE=DATE-TIME:20270101T090000");
        check(line is { Name: "DTSTART", Value: "20270101T090000" } && line.Value.Params.Count == 2 && line.Value.Params["TZID"] == "Odd:Zone;x"
              && line.Value.Params["VALUE"] == "DATE-TIME" && IcsReader.Split("no colon here") == null && IcsReader.Split(":x") == null,
            "a line is its name, its parameters (quoted ones whole) and its value");
        check(IcsReader.CleanText("  a\\, b\\; c\\\\d\\nline two \\N3 ", 100) == "a, b; c\\d\nline two \n3" && IcsReader.CleanText(new string('x', 500), 20).Length == 20,
            "text is as it was typed, and kept short");
        check(IcsReader.WebLink("Join at https://meet.example.com/a?b=1. Thanks") == "https://meet.example.com/a?b=1"
              && IcsReader.WebLink("see (HTTP://Example.com/x), ok") == "HTTP://Example.com/x" && IcsReader.WebLink("file:///etc/passwd") == ""
              && IcsReader.WebLink("javascript:alert(1)") == "" && IcsReader.WebLink("C:\\Windows\\calc.exe") == "" && IcsReader.WebLink("https://") == ""
              && IcsReader.WebLink("ftp://example.com/x") == "" && IcsReader.WebLink("") == "" && IcsReader.WebLink(null) == "",
            "only a web address (http or https) is ever taken for a link");
        check(IcsReader.ReadTime("20270315") == (At(2027, 3, 15), true, false) && IcsReader.ReadTime("20270315T093000") == (At(2027, 3, 15, 9, 30), false, false)
              && IcsReader.ReadTime("20270315t093000z") is { Utc: true } && IcsReader.ReadTime("20270230") == null && IcsReader.ReadTime("20270315T250000") == null
              && IcsReader.ReadTime("2027-03-15") == null && IcsReader.ReadTime("") == null && IcsReader.ReadTime("+0270315") == null
              && IcsReader.ReadTime("20270315T0930") == null && IcsReader.ReadTime("20270315X093000") == null, "dates and times are read; nonsense is not");
        check(IcsReader.ReadDuration("PT1H30M") == 5400 && IcsReader.ReadDuration("P2D") == 2 * 86400 && IcsReader.ReadDuration("P1W") == 7 * 86400
              && IcsReader.ReadDuration("-PT15M") == -900 && IcsReader.ReadDuration("P1DT2H3M4S") == 86400 + 7384 && IcsReader.ReadDuration("PT") == null
              && IcsReader.ReadDuration("1H") == null && IcsReader.ReadDuration("P1H") == null, "lengths of time are read");
        check(IcsReader.ReadOffset("+0100") == 3600 && IcsReader.ReadOffset("-0800") == -28800 && IcsReader.ReadOffset("+053000") == 19800
              && IcsReader.ReadOffset("0100") == null && IcsReader.ReadOffset("+1") == null, "offsets from UTC are read");

        // How things repeat. (Every case below was worked out by hand on a calendar.)
        long monday = At(2026, 12, 7, 9, 30), far = At(2100, 1, 1);
        check(Same(IcsReader.Starts(Repeating(monday, "FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=6"), 0, far), monday, At(2026, 12, 9, 9, 30), At(2026, 12, 11, 9, 30),
            At(2026, 12, 14, 9, 30), At(2026, 12, 16, 9, 30), At(2026, 12, 18, 9, 30)), "every Monday, Wednesday and Friday, six times");
        check(Same(IcsReader.Starts(Repeating(monday, "FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=6"), At(2026, 12, 10), At(2026, 12, 15)), At(2026, 12, 11, 9, 30),
            At(2026, 12, 14, 9, 30)), "only those between two times are given");
        check(IcsReader.LastStart(Repeating(monday, "FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=6")) == At(2026, 12, 18, 9, 30)
              && IcsReader.LastStart(Repeating(monday, "FREQ=DAILY")) == IcsReader.ForEver
              && IcsReader.LastStart(Repeating(monday, "FREQ=DAILY;UNTIL=20261210T093000")) == At(2026, 12, 10, 9, 30)
              && IcsReader.LastStart(new IcsEvent { Start = monday }) == monday, "when a row of dates ends, if it does");
        check(IcsReader.Starts(Repeating(monday, "FREQ=DAILY;UNTIL=20261209T093000"), 0, far).Count == 3
              && IcsReader.Starts(Repeating(monday, "FREQ=DAILY;UNTIL=20261209"), 0, far).Count == 3
              && IcsReader.Starts(Repeating(monday, "FREQ=DAILY;UNTIL=20261209T092959"), 0, far).Count == 2, "\"until\" counts the last day in");
        check(Same(IcsReader.Starts(Repeating(monday, "FREQ=DAILY;INTERVAL=3"), At(2027, 12, 1), At(2027, 12, 8)), At(2027, 12, 2, 9, 30), At(2027, 12, 5, 9, 30)),
            "every third day, a year on");
        long friday = At(2026, 12, 25, 18);
        check(Same(IcsReader.Starts(Repeating(friday, "FREQ=MONTHLY;BYDAY=-1FR"), 0, At(2027, 4, 1)), friday, At(2027, 1, 29, 18), At(2027, 2, 26, 18), At(2027, 3, 26, 18)),
            "the last Friday of every month");
        check(Same(IcsReader.Starts(Repeating(At(2026, 12, 8, 8), "FREQ=MONTHLY;BYDAY=2TU"), 0, At(2027, 3, 1)), At(2026, 12, 8, 8), At(2027, 1, 12, 8), At(2027, 2, 9, 8)),
            "the second Tuesday of every month");
        check(Same(IcsReader.Starts(Repeating(At(2027, 1, 31, 7), "FREQ=MONTHLY"), 0, At(2027, 6, 1)), At(2027, 1, 31, 7), At(2027, 3, 31, 7), At(2027, 5, 31, 7)),
            "the 31st of every month passes over the months that have none");
        check(Same(IcsReader.Starts(Repeating(At(2027, 1, 31, 7), "FREQ=MONTHLY;BYMONTHDAY=-1"), 0, At(2027, 4, 1)), At(2027, 1, 31, 7), At(2027, 2, 28, 7), At(2027, 3, 31, 7)),
            "the last day of every month");
        check(Same(IcsReader.Starts(Repeating(At(2026, 12, 31, 17), "FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1"), 0, At(2027, 3, 1)), At(2026, 12, 31, 17),
            At(2027, 1, 29, 17), At(2027, 2, 26, 17)), "the last working day of every month");
        check(Same(IcsReader.Starts(Repeating(At(2024, 2, 29, 12), "FREQ=YEARLY"), 0, At(2033, 1, 1)), At(2024, 2, 29, 12), At(2028, 2, 29, 12), At(2032, 2, 29, 12)),
            "a 29th of February comes only in leap years");
        check(Same(IcsReader.Starts(Repeating(At(1968, 5, 12), "FREQ=YEARLY"), At(2026, 1, 1), At(2028, 1, 1)), At(2026, 5, 12), At(2027, 5, 12)), "a birthday from before 1970");
        check(Same(IcsReader.Starts(Repeating(At(2026, 11, 26, 16), "FREQ=YEARLY;BYMONTH=11;BYDAY=4TH"), 0, At(2029, 1, 1)), At(2026, 11, 26, 16), At(2027, 11, 25, 16),
            At(2028, 11, 23, 16)), "the fourth Thursday of November");
        // Every other week, on Tuesday and Sunday: which Sunday goes with which Tuesday depends
        // on the day the week starts.
        long tuesday = At(2026, 12, 8, 10);
        check(Same(IcsReader.Starts(Repeating(tuesday, "FREQ=WEEKLY;INTERVAL=2;BYDAY=TU,SU;WKST=MO;COUNT=4"), 0, far), tuesday, At(2026, 12, 13, 10), At(2026, 12, 22, 10),
                  At(2026, 12, 27, 10))
              && Same(IcsReader.Starts(Repeating(tuesday, "FREQ=WEEKLY;INTERVAL=2;BYDAY=TU,SU;WKST=SU;COUNT=4"), 0, far), tuesday, At(2026, 12, 20, 10), At(2026, 12, 22, 10),
                  At(2027, 1, 3, 10)), "every other week goes by the day the week starts on");
        check(Same(IcsReader.Starts(Repeating(tuesday, "FREQ=WEEKLY;BYDAY=MO;COUNT=3"), 0, far), tuesday, At(2026, 12, 14, 10), At(2026, 12, 21, 10)),
            "the first date counts, even one the rule would not land on");
        var withLists = Repeating(monday, "FREQ=DAILY;COUNT=4");
        withLists.Skip = [At(2026, 12, 8, 9, 30)];
        withLists.Extra = [At(2026, 12, 20, 9, 30), At(2026, 12, 9, 9, 30)];
        check(Same(IcsReader.Starts(withLists, 0, far), monday, At(2026, 12, 9, 9, 30), At(2026, 12, 10, 9, 30), At(2026, 12, 20, 9, 30)),
            "dates left out are left out, and dates added are added once");
        var known = new[] { "FREQ=HOURLY", "FREQ=WEEKLY;BYDAY=2MO", "FREQ=YEARLY;BYWEEKNO=20", "FREQ=DAILY;BYHOUR=9,17", "INTERVAL=2", "FREQ=DAILY;INTERVAL=0",
            "FREQ=DAILY;COUNT=x", "FREQ=MONTHLY;BYDAY=XX", "FREQ=DAILY;UNTIL=soon", "FREQ=YEARLY;BYYEARDAY=100" }.Where(words => IcsReader.ReadRule(words).Known).ToList();
        check(known.Count == 0 && IcsReader.ReadRule("freq=weekly;byday=mo").Known,
            "a rule that asks for more than the program can follow is not guessed at: " + string.Join(" ", known));

        // A whole file.
        var read = IcsReader.Read(CalendarFile);
        var byUid = read.Events.ToDictionary(made => made.Uid + (made.Title.Contains("moved") ? "/moved" : ""));
        check(read.Problem == null && read.Name == "Work, mostly" && read.ZoneName == "America/New_York" && read.Events.Count == 9 && read.UnknownRepeats == 1
              && read.UnknownZones.SequenceEqual(["Mars/Olympus"]) && read.LeftOut == 1 && !byUid.ContainsKey("cancelled@example.com"),
            $"a calendar file is read: {read.Events.Count} events, and what could not be used is counted");
        var standup = byUid["standup@example.com"];
        check(standup is { Title: "Stand-up with a name so long that the file folds it over two lines; really", Place: "Room 4",
                Notes: "Bring notes.\nJoin: https://meet.example.com/standup.", Link: "https://meet.example.com/standup", Zone: "America/New_York", Seconds: 900, AllDay: false },
            "an event's name, place, notes and link (the alarm inside it is not taken for the event)");
        check(Same(IcsReader.Starts(standup, 0, far), monday, At(2026, 12, 14, 9, 30), At(2026, 12, 16, 9, 30), At(2026, 12, 18, 9, 30)),
            "its dates, without the one left out and the one that was moved");
        var moved = byUid["standup@example.com/moved"];
        check(moved.Start == At(2026, 12, 9, 11) && moved is { Seconds: 1800, Rule: null }, "the moved one is there once, at its new time");
        var holiday = byUid["holiday@example.com"];
        check(holiday.AllDay && holiday.Start == At(2026, 12, 24) && holiday is { Seconds: 3 * 86400, Zone: "" }, "a whole-day event, three days long");
        check(byUid["london@example.com"] is { Link: "https://example.com/call", Zone: "Europe/London" } && byUid["utc-winter@example.com"].Zone == "utc"
              && byUid["floating@example.com"].Zone == "" && byUid["elsewhere@example.com"].Zone == "" && byUid["hourly@example.com"].Rule == null,
            "each event knows whose clock its time is on");
        check(IcsReader.Read("").Problem == "empty" && IcsReader.Read(null).Problem == "empty" && IcsReader.Read("Dear diary,\ntoday...").Problem == "not_a_calendar"
              && IcsReader.Read("BEGIN:VCALENDAR\nEND:VCALENDAR") is { Problem: null, Events.Count: 0 }, "a file that is empty, or no calendar, says so");
        check(IcsReader.Read("BEGIN:VCALENDAR\nEND:VEVENT\nBEGIN:VEVENT\nSUMMARY:Cut off\nDTSTART:20270101T100000\n") is { Problem: null, Events.Count: 0 },
            "a file cut off in the middle of an event gives the events that are whole");

        // Time zones: the clocks in New York go forward on 14 March 2027 and back on 7 November.
        var newYork = read.Zones["America/New_York"];
        var london = read.Zones["Europe/London"];
        check(IcsReader.OffsetAtWall(newYork, At(2027, 3, 14, 1, 59)) == -5 * 3600 && IcsReader.OffsetAtWall(newYork, At(2027, 3, 14, 3)) == -4 * 3600
              && IcsReader.OffsetAtWall(newYork, At(2027, 11, 7, 1, 30)) == -4 * 3600 && IcsReader.OffsetAtWall(newYork, At(2027, 11, 7, 2)) == -5 * 3600
              && IcsReader.OffsetAtUtc(newYork, At(2027, 3, 14, 6, 59)) == -5 * 3600 && IcsReader.OffsetAtUtc(newYork, At(2027, 3, 14, 7)) == -4 * 3600
              && IcsReader.OffsetAtUtc(newYork, At(2027, 11, 7, 5, 59)) == -4 * 3600 && IcsReader.OffsetAtUtc(newYork, At(2027, 11, 7, 6)) == -5 * 3600
              && IcsReader.OffsetAtUtc(newYork, At(2000, 1, 1)) == -5 * 3600 && IcsReader.OffsetAtUtc(new List<long[]>(), 0) == 0,
            "a zone's rules say how far it is from UTC, to the minute the clocks change");
        // 02:30 on the night the clocks go forward never comes: it is read as the clocks stood
        // before (the moment that is 03:30 after the change). 01:30 on the night they go back
        // comes twice: the first of the two is meant.
        check(IcsReader.OffsetAtWall(newYork, At(2027, 3, 14, 2)) == -5 * 3600 && IcsReader.OffsetAtWall(newYork, At(2027, 3, 14, 2, 30)) == -5 * 3600
              && IcsReader.OffsetAtWall(newYork, At(2027, 3, 14, 2, 59, 59)) == -5 * 3600 && IcsReader.OffsetAtWall(newYork, At(2027, 11, 7, 1, 59, 59)) == -4 * 3600
              && IcsReader.OffsetAtWall(london, At(2027, 3, 28, 1, 30)) == 0 && IcsReader.OffsetAtWall(london, At(2027, 3, 28, 2)) == 3600,
            "the hour the clocks skip is read as they stood before, and the hour that comes twice as its first time");
        check(IcsReader.OffsetAtUtc(london, At(2027, 3, 28, 0, 59)) == 0 && IcsReader.OffsetAtUtc(london, At(2027, 3, 28, 1)) == 3600
              && IcsReader.OffsetAtUtc(london, At(2027, 10, 31, 0, 59)) == 3600 && IcsReader.OffsetAtUtc(london, At(2027, 10, 31, 1)) == 0, "London's too");
        // The computer's own zones follow the same two rules, and agree with the file's all year.
        wrong = 0;
        for (long time = At(2026, 1, 1); time < At(2029, 1, 1); time += 1777)
            if (IcsReader.OffsetAtUtc(NewYork, time) != IcsReader.OffsetAtUtc(newYork, time) || IcsReader.OffsetAtWall(NewYork, time) != IcsReader.OffsetAtWall(newYork, time))
                wrong++;
        check(wrong == 0 && IcsReader.OffsetAtWall(NewYork, At(2027, 3, 14, 2, 30)) == -5 * 3600 && IcsReader.OffsetAtWall(NewYork, At(2027, 3, 14, 3)) == -4 * 3600
              && IcsReader.OffsetAtWall(NewYork, At(2027, 11, 7, 1, 30)) == -4 * 3600 && IcsReader.OffsetAtWall(NewYork, At(2027, 11, 7, 2)) == -5 * 3600
              && IcsReader.OffsetAtWall(Tokyo, At(2027, 3, 14, 2, 30)) == 9 * 3600,
            $"a zone of the computer's own is read the same way, every half hour of three years ({wrong} differ)");
        // On a computer in New York...
        check(IcsReader.LocalTime(monday, "America/New_York", read, NewYork) == monday
              && IcsReader.LocalTime(At(2026, 12, 8, 14), "Europe/London", read, NewYork) == At(2026, 12, 8, 9)
              && IcsReader.LocalTime(At(2026, 12, 10, 15), "utc", read, NewYork) == At(2026, 12, 10, 10)
              && IcsReader.LocalTime(At(2027, 7, 10, 15), "utc", read, NewYork) == At(2027, 7, 10, 11)
              && IcsReader.LocalTime(At(2027, 7, 10, 14), "Europe/London", read, NewYork) == At(2027, 7, 10, 9)
              && IcsReader.LocalTime(At(2027, 3, 20, 14), "Europe/London", read, NewYork) == At(2027, 3, 20, 10)
              && IcsReader.LocalTime(At(2026, 12, 8, 12, 30), "", read, NewYork) == At(2026, 12, 8, 12, 30),
            "times are brought to this computer's clock, summer time and the weeks between the two changes too");
        // ...and on one in Tokyo: nine hours ahead, every day.
        check(IcsReader.LocalTime(monday, "America/New_York", read, Tokyo) == At(2026, 12, 7, 23, 30)
              && IcsReader.LocalTime(At(2027, 7, 10, 9, 30), "America/New_York", read, Tokyo) == At(2027, 7, 10, 22, 30)
              && IcsReader.LocalTime(At(2027, 7, 10, 15), "utc", read, Tokyo) == At(2027, 7, 11), "and to a clock on the other side of the world");
        // "Until" written in UTC is brought to the event's own clock: 14:30 UTC is 09:30 in New York.
        string zonesOfFile = CalendarFile[CalendarFile.IndexOf("BEGIN:VTIMEZONE", StringComparison.Ordinal)..CalendarFile.IndexOf("BEGIN:VEVENT", StringComparison.Ordinal)];
        var until = IcsReader.Read("BEGIN:VCALENDAR\n" + zonesOfFile
                                   + "BEGIN:VEVENT\nUID:u\nDTSTART;TZID=America/New_York:20261207T093000\nRRULE:FREQ=DAILY;UNTIL=20261209T143000Z\nEND:VEVENT\n"
                                   + "BEGIN:VEVENT\nUID:v\nDTSTART;TZID=America/New_York:20261207T093000\nRRULE:FREQ=DAILY;UNTIL=20261209T142959Z\nEND:VEVENT\nEND:VCALENDAR");
        check(until.Events.Count == 2 && IcsReader.Starts(until.Events[0], 0, far).Count == 3 && IcsReader.Starts(until.Events[1], 0, far).Count == 2,
            "\"until\" in UTC ends the row at the right date");
        // A file that names a zone without giving its rules: this computer's own rules for a
        // zone of that name are used where it has them, and the zone is counted where not.
        var bare = IcsReader.Read("BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:b\nSUMMARY:Bare\nDTSTART;TZID=America/New_York:20270710T093000\nEND:VEVENT\n"
                                  + "BEGIN:VEVENT\nUID:z\nDTSTART;TZID=UTC:20270710T093000\nEND:VEVENT\nEND:VCALENDAR");
        bool systemKnows = TimeZoneInfo.TryFindSystemTimeZoneById("America/New_York", out _);
        check(bare.Events.Count == 2 && bare.Events[1].Zone == "utc"
              && (systemKnows ? bare.Events[0].Zone == "America/New_York" && bare.UnknownZones.Count == 0
                                && IcsReader.LocalTime(bare.Events[0].Start, "America/New_York", bare, TimeZoneInfo.Utc) == At(2027, 7, 10, 13, 30)
                  : bare.Events[0].Zone == "" && bare.UnknownZones.SequenceEqual(["America/New_York"])),
            $"a zone the file does not explain is looked up on this computer (which {(systemKnows ? "knows" : "does not know")} New York)");
    }

    static void Book(Action<bool, string> check, string folder)
    {
        long saturday = At(2026, 12, 5, 12);    // (a Saturday)
        var book = ScratchBook();
        // What cannot be a reminder.
        check(book.AddTimer("  ", 5, false, saturday).Problem == "no_title" && book.AddTimer("Tea", 0, false, saturday).Problem == "bad_minutes"
              && book.AddTimer("Tea", ReminderBook.MostMinutes + 1, false, saturday).Problem == "bad_minutes"
              && book.AddDate("", saturday + 60, "none", saturday).Problem == "no_title" && book.AddDate("Gone", saturday, "none", saturday).Problem == "in_the_past"
              && book.AddTimer("Tea", 5, false, saturday, "file:///etc/passwd").Problem == "bad_link"
              && book.AddDate("Tea", saturday + 60, "none", saturday, "see https://example.com").Problem == "bad_link" && book.Reminders.Count == 0,
            "a reminder needs a name, a sensible number of minutes, a web address if it has a link, and, if it happens once, a time still to come");

        // A timer that rings once.
        string tea = book.AddTimer("Tea", 4, false, saturday, "https://example.com/tea").Id;
        check(book.Due(saturday + 239).Count == 0 && DueNames(book, saturday + 240) == "Tea@12:04" && book.Due(saturday + 240)[0].Link == "https://example.com/tea"
              && book.NextDue(saturday, 600) == saturday + 240 && book.NextDue(saturday, 60) == -1, "a timer rings when its minutes are up, and not a second before");
        check(book.Upcoming(saturday, 30) is [{ Kind: "timer" }], "and shows in what is coming up until then");
        book.Snooze(book.Due(saturday + 240)[0], saturday + 240, 5);
        check(book.Due(saturday + 539).Count == 0 && book.Due(saturday + 540).Count == 1, "put off, it rings again that much later");
        book.Done(book.Due(saturday + 540)[0], saturday + 540);
        check(book.Find(tea) == null && book.Due(saturday + 9999).Count == 0, "answered, a timer that rings once is finished and gone");

        // A timer that goes round and round counts from when it was answered.
        string water = book.AddTimer("Water", 45, true, saturday).Id;
        check(book.Due(saturday + 45 * 60).Count == 1, "a timer that repeats rings after its minutes");
        book.Done(book.Due(saturday + 50 * 60)[0], saturday + 50 * 60);
        check(book.Find(water) != null && book.Due(saturday + 94 * 60).Count == 0 && book.Due(saturday + 95 * 60).Count == 1, "and again that long after it was answered");
        check(book.Wake(saturday + 10 * 3600) && book.Due(saturday + 10 * 3600).Count == 0 && book.Due(saturday + 10 * 3600 + 45 * 60).Count == 1
              && !book.Wake(saturday + 10 * 3600), "after a long sleep it starts counting afresh instead of ringing at once");
        book.Remove(water);
        check(book.Reminders.Count == 0 && !book.Remove(water), "a reminder can be removed");

        // Timers count time that really goes by. In New York the clocks go back at 02:00 on
        // 1 November 2026: 01:30 comes twice. A 45-minute timer set at the first 01:30 (05:30
        // UTC) rings at 06:15 UTC, which the clock on the wall then calls 01:15.
        var clocks = ScratchBook(NewYork, At(2026, 11, 1, 5, 30));
        long Wall(long utc)
        {
            clocks.ClockBias = clocks.Bias(utc);
            return clocks.WallOf(utc);
        }
        clocks.AddTimer("Stretch", 45, false, Wall(At(2026, 11, 1, 5, 30)));
        check(Wall(At(2026, 11, 1, 5, 30)) == At(2026, 11, 1, 1, 30) && Wall(At(2026, 11, 1, 6, 14)) == At(2026, 11, 1, 1, 14)
              && clocks.Due(Wall(At(2026, 11, 1, 6, 14, 59))).Count == 0 && clocks.Due(Wall(At(2026, 11, 1, 6, 15))) is [{ Start: var rings }]
              && rings == At(2026, 11, 1, 1, 15) && clocks.Occurrences(At(2026, 11, 1), At(2026, 11, 2)) is [{ Start: var shown }] && shown == rings,
            "a timer takes its minutes even across a change of the clocks");

        // A date that happens once is said however late.
        string callMum = book.AddDate("Call mum", At(2026, 12, 5, 18), "none", saturday).Id;
        check(book.Due(At(2026, 12, 5, 17, 59, 59)).Count == 0 && DueNames(book, At(2026, 12, 5, 18)) == "Call mum@18:00" && DueNames(book, At(2026, 12, 7, 8)) == "Call mum@18:00",
            "a date that happens once is said at its time, or the next time the program can");
        book.Snooze(book.Due(At(2026, 12, 7, 8))[0], At(2026, 12, 7, 8));
        check(book.Due(At(2026, 12, 7, 8, 9)).Count == 0 && book.Due(At(2026, 12, 7, 8, 10)).Count == 1 && book.NextDue(At(2026, 12, 7, 8), 3600) == At(2026, 12, 7, 8, 10),
            "put off, it comes back after the book's ten minutes");
        book.Done(book.Due(At(2026, 12, 7, 8, 10))[0], At(2026, 12, 7, 8, 10));
        check(book.Find(callMum) == null && book.Snoozed.Count == 0, "and answered, it is finished");

        // A date that repeats.
        string pills = book.AddDate("Pills", At(2026, 12, 5, 9), "daily", saturday).Id;
        check(book.Due(saturday).Count == 0 && book.Due(At(2026, 12, 6, 8, 59)).Count == 0 && DueNames(book, At(2026, 12, 6, 9)) == "Pills@09:00"
              && book.Due(At(2026, 12, 6, 9, 59)).Count == 1 && book.Due(At(2026, 12, 6, 10, 0, 1)).Count == 0,
            "a date that repeats is not said for a time before it was made, and not more than an hour late");
        book.Done(book.Due(At(2026, 12, 6, 9))[0], At(2026, 12, 6, 9, 1));
        check(book.Due(At(2026, 12, 6, 9, 30)).Count == 0 && book.Due(At(2026, 12, 7, 9)).Count == 1 && book.Find(pills) != null, "answered, it is quiet until the next day");
        book.Snooze(book.Due(At(2026, 12, 7, 9))[0], At(2026, 12, 7, 9), 60);
        check(book.Due(At(2026, 12, 7, 9, 59)).Count == 0 && book.Due(At(2026, 12, 7, 10)).Count == 1 && book.Due(At(2026, 12, 7, 12)).Count == 1,
            "put off for an hour, it still comes back, and waits to be answered");
        book.SetOn(pills, false, At(2026, 12, 7, 12));
        check(book.Due(At(2026, 12, 8, 9)).Count == 0 && book.Snoozed.Count == 0 && book.Upcoming(At(2026, 12, 8)).Count == 0, "switched off, a reminder says nothing and shows nowhere");
        book.SetOn(pills, true, At(2026, 12, 8, 9, 30));
        check(book.Due(At(2026, 12, 8, 9, 31)).Count == 0 && book.Due(At(2026, 12, 9, 9)).Count == 1, "switched on again, it does not say what went by meanwhile");
        book.Remove(pills);
        book.AddDate("Timesheet", At(2026, 12, 4, 16), "weekdays", saturday);
        string days = string.Join(" ", book.Occurrences(At(2026, 12, 5), At(2026, 12, 13)).Select(one => IcsReader.DateOfDay(IcsReader.DayOf(one.Start)).Day));
        check(days == "7 8 9 10 11", "every weekday means Monday to Friday: " + days);
        check(new Reminder { Repeat = "monthly" }.AsEvent().Rule is { Freq: "monthly" } && new Reminder().AsEvent().Rule == null
              && ReminderBook.Repeats.All(repeat => repeat == "none" || new Reminder { Repeat = repeat }.AsEvent().Rule is { Known: true }), "each way of repeating is a rule");

        // A calendar. The computer is in New York; it is Saturday 5 December 2026, noon.
        book = ScratchBook(NewYork, saturday + 5 * 3600);
        var added = book.AddCalendar(CalendarFile, "work", false, "/somewhere/work.ics", saturday);
        var calendar = book.FindCalendar(added.Id)!;
        check(added is { Problem: "", Events: 9 } && calendar.Name == "Work, mostly" && calendar.Since == saturday && book.CalendarText(added.Id) == CalendarFile,
            "a calendar file is added, under its own name");
        var week = book.Occurrences(At(2026, 12, 7), At(2026, 12, 14));
        string seen = string.Join(" | ", week.Select(one =>
            $"{IcsReader.DateOfDay(IcsReader.DayOf(one.Start)).Day} {ReminderWords.Clock(one.Start)} {(one.Title.Length > 9 ? one.Title[..9] : one.Title)}"));
        check(seen == "7 09:30 Stand-up  | 8 08:00 Every hou | 8 09:00 Call Lond | 8 12:30 Lunch | 9 07:00 Somewhere | 9 11:00 Stand-up  | 10 10:00 Launch",
            "what happens in a week, in order, each at this computer's time: " + seen);
        var call = week[2];
        check(call.End == At(2026, 12, 8, 10) && call.Due == At(2026, 12, 8, 8, 50) && call is { Link: "https://example.com/call", Calendar: "Work, mostly", Kind: "event", Repeats: false }
              && week[0].Repeats, "an event is said ten minutes before it starts");
        check(book.Due(At(2026, 12, 8, 8, 49, 59)) is [{ Title: "Every hour" }] && DueNames(book, At(2026, 12, 8, 8, 50)).Contains("Call London@09:00"), "and is due from then");
        book.Done(book.Due(At(2026, 12, 8, 8))[0], At(2026, 12, 8, 8));
        check(book.Due(At(2026, 12, 8, 8, 50)) is [{ Title: "Call London" }], "one event at a time, as each is answered");
        check(book.Due(At(2026, 12, 8, 9, 59)).Count == 1 && book.Due(At(2026, 12, 8, 10, 0, 1)).Count == 0,
            "an event nobody answered is still said while it goes on, or for an hour, and then let go");
        book.SetOptions(lead: 30, snooze: 7, allDayAt: 8 * 60, weekStart: 0);
        check(book is { Lead: 30, AllDayAt: 480, SnoozeMinutes: 10, WeekStart: 0 } && book.Due(At(2026, 12, 8, 8, 30)).Count == 1,
            "how long before is the user's choice (and only the choices offered are taken)");
        book.SetOptions(lead: 10, allDayAt: 9 * 60, weekStart: 1);
        // Which mate holds up the note, and what it does to catch the eye.
        check(book is { Teller: "", Alert: ReminderBook.AlertHop }, "a new book has the first mate out hold the note, with a hop");
        book.SetOptions(teller: "kori", alert: "kori/dance_spin");
        check(book is { Teller: "kori", Alert: "kori/dance_spin", Lead: 10, WeekStart: 1 }, "which mate, and what it does, are the user's choice");
        book.SetOptions(teller: "two\nlines", alert: new string('x', ReminderBook.MostChoice + 1));
        book.SetOptions(teller: " padded ", alert: "tab\there");
        book.SetOptions();
        check(book is { Teller: "kori", Alert: "kori/dance_spin" }, "(a choice that is no short line of text is not taken, and one left out stays)");
        book.SetOptions(teller: "", alert: "");
        check(book is { Teller: "", Alert: ReminderBook.AlertHop }, "and both go back to what they were: no choice of what it does is a hop");
        var holidayDue = book.Due(At(2026, 12, 24, 9));
        check(book.Due(At(2026, 12, 24, 8, 59)).Count == 0 && holidayDue is [{ AllDay: true }] && holidayDue[0].End == At(2026, 12, 27)
              && book.Due(At(2026, 12, 24, 23, 59)).Count == 1 && book.Due(At(2026, 12, 25)).Count == 0, "an all-day event is said at nine on its first day, and only that day");
        var counts = book.CountsByDay(IcsReader.DayNumber(2026, 12, 21), IcsReader.DayNumber(2026, 12, 28));
        check(counts.Count == 3 && counts.GetValueOrDefault(IcsReader.DayNumber(2026, 12, 24)) == 1 && counts.GetValueOrDefault(IcsReader.DayNumber(2026, 12, 25)) == 1
              && counts.GetValueOrDefault(IcsReader.DayNumber(2026, 12, 26)) == 1, "an event of several days counts on each of them, and not on the day after");
        check(book.Upcoming(At(2026, 12, 8, 9, 30), 1) is [{ Title: "Call London" }, _, _] && book.Upcoming(At(2026, 12, 8, 10), 1)[0].Title == "Lunch",
            "what is going on now is still \"coming up\"; what is over is not");
        // In summer the same computer is four hours behind UTC, and the book knows: the launch
        // at 15:00 UTC on 10 July is at 11:00 there.
        check(book.Occurrences(At(2027, 7, 10), At(2027, 7, 11)) is [{ Title: "Summer launch", Start: var launch }] && launch == At(2027, 7, 10, 11),
            "an event in the other half of the year is at the time the clock will show then");
        // Nothing from before the calendar was added is ever rung.
        var late = ScratchBook(NewYork, At(2026, 12, 8, 14, 10));
        string lateId = late.AddCalendar(CalendarFile, "work", false, "", At(2026, 12, 8, 9, 10)).Id;
        check(late.Due(At(2026, 12, 8, 9, 10)).Count == 0 && DueNames(late, At(2026, 12, 8, 12, 20)) == "Lunch@12:30", "a calendar says nothing that was due before it was added");
        late.SetCalendarOn(lateId, false, At(2026, 12, 8, 12));
        check(late.Due(At(2026, 12, 8, 12, 20)).Count == 0 && late.Occurrences(0, At(2030, 1, 1)).Count == 0, "nor anything while it is switched off");
        // The computer is taken to Tokyo while the app runs. Monday's stand-up, at 09:30 in New
        // York, is late in the evening there; lunch, which names no zone, is at 12:30 anywhere.
        late.SetCalendarOn(lateId, true, At(2026, 12, 8, 12));
        int versionBefore = late.Version, told = 0;
        late.Changed += () => told++;
        bool moved = late.UseZone(Tokyo), movedTwice = late.UseZone(Tokyo);
        check(moved && !movedTwice && told == 1 && late.Version == versionBefore + 1
              && late.Occurrences(At(2026, 12, 7, 23), At(2026, 12, 8)) is [{ Start: var evening }] && evening == At(2026, 12, 7, 23, 30)
              && late.Occurrences(At(2026, 12, 8, 12), At(2026, 12, 8, 13)) is [{ Title: "Lunch", Start: var noZone }] && noZone == At(2026, 12, 8, 12, 30),
            "a change of the computer's time zone is followed");
        // Read again: what was answered stays answered, and a file that is no calendar changes nothing.
        var again = book.ReadAgain(added.Id, CalendarFile.Replace("SUMMARY:Lunch", "SUMMARY:Long lunch"), At(2026, 12, 8, 9));
        check(again.Problem == "" && DueNames(book, At(2026, 12, 8, 12, 20)) == "Long lunch@12:30" && book.ReadAgain(added.Id, "nonsense", saturday).Problem == "not_a_calendar"
              && calendar.Content.Events.Count == 9 && book.ReadAgain("c99", CalendarFile, saturday).Problem == "no_calendar", "a calendar can be read again");
        check(book.AddCalendar("BEGIN:VCALENDAR\nEND:VCALENDAR", "x", false, "", saturday).Problem == "no_events"
              && book.AddCalendar("", "x", false, "", saturday).Problem == "empty" && book.Calendars.Count == 1, "a file with nothing in it is not added");

        // Saved and read back.
        string file = Path.Combine(folder, "reminders-check", "reminders.json");
        if (Directory.Exists(Path.GetDirectoryName(file))) Directory.Delete(Path.GetDirectoryName(file)!, true);
        var kept = new ReminderBook { FilePath = file, CalendarsFolder = Path.Combine(folder, "reminders-check", "calendars"), Zone = TimeZoneInfo.Utc, ClockBias = 0 };
        string keptTimer = kept.AddTimer("Stretch", 30, true, saturday).Id;
        kept.AddDate("Dentist", At(2027, 1, 14, 15, 30), "none", saturday, "https://example.com/dentist");
        string keptCalendar = kept.AddCalendar(CalendarFile, "work", true, "https://example.com/work.ics", saturday).Id;
        kept.SetOptions(lead: 15, weekStart: 0, teller: "blue", alert: ReminderBook.AlertDance);
        var lunch = kept.Occurrences(At(2026, 12, 8), At(2026, 12, 9)).First(one => one.Title == "Lunch");
        kept.Snooze(lunch, At(2026, 12, 8, 12, 15));
        kept.Done(kept.Occurrences(At(2026, 12, 8), At(2026, 12, 9)).First(one => one.Title == "Every hour"), At(2026, 12, 8, 12, 15));
        check(kept.Save() && File.Exists(file) && File.ReadAllText(kept.CalendarFile(keptCalendar)) == CalendarFile && !File.Exists(file + ".tmp"),
            "the book is saved, and each calendar's file kept beside it");
        var back = ReminderBook.Load(path: file);
        check(back.Reminders.Count == 2 && back.Find(keptTimer) is { Minutes: 30, Again: true, IsTimer: true } && back.Reminders[1] is { Link: "https://example.com/dentist", IsTimer: false }
              && back.Reminders[1].At == At(2027, 1, 14, 15, 30) && back.Calendars is [{ FromWeb: true, Source: "https://example.com/work.ics", Content.Events.Count: 9 }]
              && back is { Lead: 15, WeekStart: 0, Teller: "blue", Alert: ReminderBook.AlertDance } && back.Snoozed.Count == 1 && back.Snoozed.Values.First().What == lunch && back.Handled.Count == 1
              && back.ToJson() == kept.ToJson(), "and read back whole");
        string next = back.AddTimer("Another", 5, false, saturday).Id;
        check(next != keptTimer && back.Find(next) is { Title: "Another" } && back.Reminders.Count == 3 && next != keptCalendar.Replace('c', 'r'),
            "a new reminder never takes an old one's place");
        var unread = ReminderBook.Load(readCalendars: false, path: file);
        check(unread.Calendars is [{ Content.Events.Count: 0 }] && unread.TakeRead(unread.Calendars[0], IcsReader.Read(unread.CalendarText(keptCalendar))) == ""
              && unread.Calendars[0].Content.Events.Count == 9, "the calendars can be read after the book itself (the program does that in the background)");
        back.RemoveCalendar(keptCalendar);
        check(!File.Exists(back.CalendarFile(keptCalendar)) && back.Calendars.Count == 0 && back.Snoozed.Count == 0 && back.Handled.Count == 0,
            "a calendar that is removed takes its file, and what was put off or answered for it, with it");
        var junk = ScratchBook();
        junk.Apply((JsonObject)JsonNode.Parse("""
            {"next_id": "x", "options": {"lead": 7, "snooze": "soon", "teller": 5, "alert": "a\nb"},
             "reminders": [5, {"id": "r1"}, {"id": "r3", "kind": "timer", "title": "ok", "minutes": 5, "due": 9}, {"id": "r3", "kind": "timer", "title": "twin", "minutes": 5, "due": 9},
                           {"id": "r4", "kind": "timer", "title": "x", "minutes": "5", "due": 1}, {"id": "../x", "kind": "timer", "title": "x", "minutes": 5, "due": 1},
                           {"id": "r5", "kind": "song", "title": "x"}, {"id": "r6", "kind": "date", "title": " A\nB ", "at": 5.0, "repeat": "hourly", "link": "file:///x", "on": "no"}],
             "calendars": [{"id": "c7", "name": 5, "on": "yes"}, {"id": "zz"}, "c8", {"id": "c../../x", "name": "out"}],
             "handled": {"a": "b", "c@1": 5}, "snoozed": {"k": {"until": 5}, "j": 7}}
            """)!);
        check(junk.Reminders is [{ Title: "ok" }, { Id: "r6", Title: "A B", On: true, Link: "", At: 5, Repeat: "none", Made: 5, IsTimer: false }]
              && junk.Calendars is [{ Id: "c7", Name: "", On: true }] && junk.Handled is { Count: 1 } && junk.Handled["c@1"] == 5 && junk.Snoozed.Count == 0 && junk.Lead == 10
              && junk is { Teller: "", Alert: ReminderBook.AlertHop }
              && junk.AddTimer("new", 1, false, 0).Id == "r8", "a file written by hand is taken as far as it makes sense, and made safe");
        var older = ScratchBook();
        older.Apply((JsonObject)JsonNode.Parse("""{"options": {"lead": 15, "all_day": 480, "snooze": 5, "week_start": 0}}""")!);
        check(older is { Lead: 15, SnoozeMinutes: 5, Teller: "", Alert: ReminderBook.AlertHop },
            "a book saved before there was a choice of mate has the first mate out hold the note, with a hop, as it did then");
        File.WriteAllText(file, "{ this is not json");
        var complaints = new List<string>();
        var fresh = ReminderBook.Load(path: file, complain: complaints.Add);
        check(fresh.Reminders.Count == 0 && File.Exists(file + ".unreadable") && File.ReadAllText(file + ".unreadable") == "{ this is not json"
              && complaints is [var said] && said.Contains("reminders.json.unreadable"), "a book that cannot be read is kept, not written over, and the log says so");
        File.WriteAllText(file, "[1, 2, 3]");
        check(ReminderBook.Load(path: file, complain: complaints.Add).Reminders.Count == 0 && File.ReadAllText(file + ".unreadable") == "[1, 2, 3]" && complaints.Count == 2,
            "nor one that is something else altogether");

        // Where the note goes: above the mate; beside it when there is no room above; always whole on the screen.
        var screen = new PixelRect(0, 0, 1920, 1040);
        var note = new PixelSize(300, 200);
        check(ReminderNote.PlaceFor(new PixelRect(900, 800, 120, 200), note, screen, 8) == new PixelPoint(810, 592)
              && ReminderNote.PlaceFor(new PixelRect(900, 100, 120, 200), note, screen, 8) == new PixelPoint(1028, 100)
              && ReminderNote.PlaceFor(new PixelRect(1700, 100, 120, 200), note, screen, 8) == new PixelPoint(1392, 100)
              && ReminderNote.PlaceFor(new PixelRect(10, 800, 120, 200), note, screen, 8) == new PixelPoint(0, 592)
              && ReminderNote.PlaceFor(new PixelRect(1850, 800, 120, 200), note, screen, 8) == new PixelPoint(1620, 592)
              && ReminderNote.PlaceFor(new PixelRect(-1500, 300, 120, 200), note, new PixelRect(-1920, 0, 1920, 1080), 8) == new PixelPoint(-1590, 92)
              && ReminderNote.PlaceFor(new PixelRect(50, 50, 120, 200), note, new PixelRect(0, 0, 200, 150), 8) == new PixelPoint(0, 0),
            "the note goes above the mate, beside it when there is no room above, and is always whole on the screen the mate is on");
        check(ReminderKeeper.WebAddress(" webcal://example.com/a.ics ") == "https://example.com/a.ics" && ReminderKeeper.WebAddress("WEBCALS://example.com/a") == "https://example.com/a"
              && ReminderKeeper.WebAddress("https://example.com/a.ics?key=1") == "https://example.com/a.ics?key=1" && ReminderKeeper.WebAddress("example.com/a.ics") == ""
              && ReminderKeeper.WebAddress("file:///etc/passwd") == "" && ReminderKeeper.WebAddress("https://example.com/a b") == "" && ReminderKeeper.WebAddress(null) == "",
            "a calendar's address is a web address, or what calendar apps call one");
    }

    static void Words(Action<bool, string> check)
    {
        long now = At(2026, 12, 5, 12);
        check(ReminderWords.Day(now, now) == "Today" && ReminderWords.Day(now + 86400, now) == "Tomorrow" && ReminderWords.Day(now - 86400, now) == "Yesterday"
              && ReminderWords.Day(At(2026, 12, 14, 9), now) == "Mon 14 December" && ReminderWords.Day(At(2027, 1, 14, 9), now) == "Thu 14 January 2027"
              && ReminderWords.Month(2026, 12) == "December 2026" && ReminderWords.Clock(At(2026, 12, 5, 9, 5)) == "09:05" && ReminderWords.Clock(-60) == "23:59",
            "days, dates and times in words");
        check(ReminderWords.HowSoon(now + 20, now) == "now" && ReminderWords.HowSoon(now + 600, now) == "in 10 min" && ReminderWords.HowSoon(now - 1500, now) == "25 min ago"
              && ReminderWords.HowSoon(now + 7200, now) == "in 2 h" && ReminderWords.HowSoon(now + 7500, now) == "in 2 h 5 min" && ReminderWords.HowSoon(now + 3 * 86400, now) == "",
            "how soon, in words");
        Occurrence Timed(long start, long end, bool allDay = false) => new("k", "c1", "event", "x", start, end, allDay, start, "", "", "", "", false);
        check(ReminderWords.When(Timed(now + 1800, now + 5400), now) == "Today 12:30 - 13:30" && ReminderWords.When(Timed(now + 1800, now + 1800), now) == "Today 12:30"
              && ReminderWords.When(Timed(At(2026, 12, 6), At(2026, 12, 7), true), now) == "Tomorrow, all day"
              && ReminderWords.When(Timed(At(2026, 12, 24), At(2026, 12, 27), true), now) == "Thu 24 December to Sat 26 December, all day"
              && ReminderWords.When(Timed(At(2026, 12, 5, 23), At(2026, 12, 6, 1)), now) == "Today 23:00 - Tomorrow 01:00", "when something happens, in words");
        var book = ScratchBook();
        check(ReminderWords.Summary(new Reminder { IsTimer = true, Minutes = 45, Again = true, Due = now + 600 }, now, book) == "every 45 min (next: Today 12:10)"
              && ReminderWords.Summary(new Reminder { IsTimer = true, Minutes = 90, Due = now + 86400 }, now, book) == "once, Tomorrow 12:00"
              && ReminderWords.Summary(new Reminder { At = At(2026, 12, 14, 9, 30), Repeat = "weekly" }, now, book) == "Every week at 09:30, from Mon 14 December"
              && ReminderWords.Summary(new Reminder { At = At(2026, 12, 14, 9, 30) }, now, book) == "Mon 14 December 09:30"
              && ReminderWords.LeadName(0) == "When it starts" && ReminderWords.LeadName(60) == "1 h before" && ReminderWords.Length(125) == "2 h 5 min",
            "a reminder in a line");
        check(new[] { "no_title", "bad_minutes", "in_the_past", "too_many", "bad_link", "empty", "not_a_calendar", "no_events", "too_big", "not_saved", "no_file", "bad_address",
                "not_fetched", "no_calendar" }.Select(ReminderWords.Problem).Distinct().Count() == 14 && ReminderWords.Problem("anything else") == "That did not work.",
            "every problem has words of its own");
    }

    // ---- Sounds and colours ----

    /// <summary>
    /// The bytes of a .wav file holding <paramref name="samples"/> (from -1 to 1, a channel
    /// after the other for each moment) as whole numbers of <paramref name="bits"/> bits, or,
    /// with <paramref name="floating"/>, as floating point. <paramref name="longHeader"/>
    /// writes the longer header newer programs write (WAVE_FORMAT_EXTENSIBLE),
    /// <paramref name="extraPiece"/> puts a piece of something else (of an odd length) before
    /// the samples, and <paramref name="saidLength"/> is what the file says the length of its
    /// samples is, when that is not the truth.
    /// </summary>
    public static byte[] MakeWav(float[] samples, int rate, int channels, int bits, bool floating = false, bool longHeader = false,
        bool extraPiece = false, long saidLength = -1, int saidFormat = -1)
    {
        int width = bits / 8;
        var data = new byte[samples.Length * width];
        for (int i = 0; i < samples.Length; i++)
        {
            double value = samples[i];
            var one = data.AsSpan(i * width, width);
            if (floating && bits == 32) BitConverter.TryWriteBytes(one, (float)value);
            else if (floating) BitConverter.TryWriteBytes(one, value);
            else if (bits == 8) one[0] = (byte)Math.Clamp(Math.Round(value * 127 + 128), 0, 255);
            else
            {
                // (Whole numbers, the lowest byte first.)
                long whole = (long)Math.Round(value * ((1L << (bits - 1)) - 1));
                for (int b = 0; b < width; b++) one[b] = (byte)(whole >> (8 * b));
            }
        }
        using var stream = new MemoryStream();
        using var file = new BinaryWriter(stream);
        file.Write("RIFF"u8);
        file.Write(0u);
        file.Write("WAVE"u8);
        file.Write("fmt "u8);
        file.Write(longHeader ? 40u : 16u);
        int format = saidFormat >= 0 ? saidFormat : floating ? 3 : 1;
        file.Write((ushort)(longHeader ? 0xFFFE : format));
        file.Write((ushort)channels);
        file.Write((uint)rate);
        file.Write((uint)(rate * channels * width));
        file.Write((ushort)(channels * width));
        file.Write((ushort)bits);
        if (longHeader)
        {
            file.Write((ushort)22);
            file.Write((ushort)bits);
            file.Write(channels == 1 ? 4u : 3u);
            file.Write((ushort)format);
            file.Write(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71 });
        }
        if (extraPiece)
        {
            file.Write("LIST"u8);
            file.Write(5u);
            file.Write(new byte[] { 1, 2, 3, 4, 5, 0 });
        }
        file.Write("data"u8);
        file.Write((uint)(saidLength >= 0 ? saidLength : data.Length));
        file.Write(data);
        if (data.Length % 2 == 1) file.Write((byte)0);
        file.Flush();
        byte[] bytes = stream.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), (uint)(bytes.Length - 8));
        return bytes;
    }

    /// <summary>A tone for the checks: so many moments of a wave that rises and falls, the second channel of a stereo one upside down and half as loud.</summary>
    public static float[] Tone(int frames, int channels, double loud = 0.8)
    {
        var samples = new float[frames * channels];
        for (int frame = 0; frame < frames; frame++)
        {
            double value = loud * Math.Sin(frame * 0.05) * Math.Min(1.0, frame / 50.0);
            samples[frame * channels] = (float)value;
            if (channels == 2) samples[frame * channels + 1] = (float)(-0.5 * value);
        }
        return samples;
    }

    static bool Close(float[] got, float[] want, double within)
    {
        if (got.Length != want.Length) return false;
        for (int i = 0; i < got.Length; i++)
            if (Math.Abs(got[i] - want[i]) > within) return false;
        return true;
    }

    static float Peak(float[] samples) => samples.Length == 0 ? 0 : samples.Max(Math.Abs);

    /// <summary>Reading .wav files of every kind there is to read, and writing them out to be played.</summary>
    static void WavFiles(Action<bool, string> check)
    {
        const int rate = 22050, frames = 2000;
        var kinds = new (string Name, int Bits, bool Floating, bool LongHeader, int Channels, bool ExtraPiece)[]
        {
            ("8 bits", 8, false, false, 1, false), ("16 bits", 16, false, false, 1, false), ("16 bits in stereo", 16, false, false, 2, false),
            ("24 bits, with something else before the samples", 24, false, false, 2, true), ("32 bits", 32, false, false, 1, false),
            ("32-bit floating point", 32, true, false, 2, false), ("64-bit floating point", 64, true, false, 1, false),
            ("16 bits with the longer header", 16, false, true, 2, false), ("24 bits with the longer header", 24, false, true, 1, false),
            ("floating point with the longer header", 32, true, true, 1, true),
        };
        foreach (var kind in kinds)
        {
            var tone = Tone(frames, kind.Channels);
            // (Eight bits are 256 steps: a step and a half is as near as it gets.)
            double within = kind.Bits == 8 ? 0.012 : 0.0001;
            var read = WavSound.Read(MakeWav(tone, rate, kind.Channels, kind.Bits, kind.Floating, kind.LongHeader, kind.ExtraPiece));
            bool readRight = read is { Rate: rate } && read.Channels == kind.Channels && read.Frames == frames && Close(read.Samples, tone, within)
                             && Math.Abs(read.Seconds - frames / (double)rate) < 1e-9;
            var again = readRight ? WavSound.Read(read!.Write(100)) : null;
            check(readRight && again is { Rate: rate } && again.Channels == kind.Channels && again.Frames == frames && Close(again.Samples, tone, within + 0.0001),
                $"a .wav file of {kind.Name} is read, and written out again as the same sound");
        }

        // What is written is the plainest .wav there is: 16 bits, with the short header.
        var stereo = new WavSound(rate, 2, Tone(frames, 2));
        byte[] written = stereo.Write(100);
        uint U32(int at) => BitConverter.ToUInt32(written, at);
        int U16(int at) => BitConverter.ToUInt16(written, at);
        check(written.Length == 44 + frames * 4 && written.AsSpan(0, 4).SequenceEqual("RIFF"u8) && U32(4) == written.Length - 8 && written.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8)
              && U32(16) == 16 && U16(20) == 1 && U16(22) == 2 && U32(24) == rate && U32(28) == rate * 4 && U16(32) == 4 && U16(34) == 16
              && written.AsSpan(36, 4).SequenceEqual("data"u8) && U32(40) == frames * 4 && WavSound.LooksLikeWav(written),
            "what is written is a 16-bit .wav file with the plain header, which every player takes");
        byte[] sixteen = MakeWav(Tone(frames, 1), rate, 1, 16);
        check(WavSound.Read(sixteen)!.Write(100).AsSpan().SequenceEqual(sixteen), "a plain 16-bit file at full volume comes out as it went in, to the byte");

        // How loud: the square of the volume.
        var mono = new WavSound(rate, 1, Tone(frames, 1));
        float full = Peak(WavSound.Read(mono.Write(100))!.Samples), half = Peak(WavSound.Read(mono.Write(50))!.Samples), seventy = Peak(WavSound.Read(mono.Write(70))!.Samples);
        check(WavSound.Gain(100) == 1 && WavSound.Gain(50) == 0.25 && WavSound.Gain(0) == 0 && WavSound.Gain(-5) == 0 && WavSound.Gain(400) == 1 && Math.Abs(WavSound.Gain(70) - 0.49) < 1e-9
              && Math.Abs(full - 0.8) < 0.001 && Math.Abs(half - 0.25 * full) < 0.0002 && Math.Abs(seventy - 0.49 * full) < 0.0002
              && Peak(WavSound.Read(mono.Write(0))!.Samples) == 0 && WavSound.Read(mono.Write(50))!.Frames == frames,
            "the volume makes a sound quieter: a quarter of the numbers at 50, nothing at 0, and it is as long as it was");
        var tooLoud = WavSound.Read(MakeWav([0.5f, 2.5f, -3f, float.NaN, 0.25f], rate, 1, 32, floating: true));
        check(tooLoud is { Frames: 5 } && tooLoud.Samples is [0.5f, 1f, -1f, 0f, 0.25f] && WavSound.Read(tooLoud.Write(100))!.Samples is [0.5f, > 0.9999f, -1f, 0f, 0.25f],
            "numbers too big for a sound are kept at the loudest there is, and never come out as something else");

        // A long sound is cut at 30 seconds, and fades out where it is cut.
        const int slow = 8000;
        int most = (int)(WavSound.MostSeconds * slow), fade = (int)(WavSound.FadeSeconds * slow);
        var longSound = new float[31 * slow];
        Array.Fill(longSound, 0.5f);
        var cut = WavSound.Read(new WavSound(slow, 1, longSound).Write(100));
        check(cut is { Rate: slow } && cut.Frames == most && Math.Abs(cut.Seconds - WavSound.MostSeconds) < 1e-9 && Math.Abs(cut.Samples[29 * slow] - 0.5f) < 0.0001
              && Math.Abs(cut.Samples[most - fade - 1] - 0.5f) < 0.0001 && Math.Abs(cut.Samples[most - fade / 2] - 0.25f) < 0.01 && cut.Samples[most - 1] == 0
              && cut.Samples[most - 10] < 0.01f, "a sound longer than 30 seconds is cut there, and fades out over its last quarter of a second");
        var longStereo = new float[31 * slow * 2];
        Array.Fill(longStereo, -0.5f);
        var cutStereo = WavSound.Read(new WavSound(slow, 2, longStereo).Write(100));
        check(cutStereo is { Channels: 2 } && cutStereo.Frames == most && cutStereo.Samples[^1] == 0 && cutStereo.Samples[^2] == 0
              && Math.Abs(cutStereo.Samples[2 * (most - fade - 1)] + 0.5f) < 0.0001 && Math.Abs(cutStereo.Samples[2 * (most - fade - 1) + 1] + 0.5f) < 0.0001,
            "both channels of a stereo sound are cut and faded together");
        var justFits = new float[most];
        Array.Fill(justFits, 0.5f);
        var whole = WavSound.Read(new WavSound(slow, 1, justFits).Write(100));
        check(whole is { } kept && kept.Frames == most && Math.Abs(kept.Samples[^1] - 0.5f) < 0.0001 && Math.Abs(Tone(frames, 1)[^1] - WavSound.Read(mono.Write(100))!.Samples[^1]) < 0.0001,
            "a sound that is not too long is left as long as it is, and does not fade");

        // What is no sound.
        byte[] good = MakeWav(Tone(frames, 1), rate, 1, 16);
        var tone16 = Tone(frames, 1);
        check(WavSound.Read([]) == null && WavSound.Read(new byte[100]) == null && WavSound.Read("RIFF\0\0\0\0WAVE"u8.ToArray()) == null && WavSound.Read(good[..36]) == null
              && WavSound.Read(good[..20]) == null && !WavSound.LooksLikeWav("this is no sound at all"u8) && !WavSound.LooksLikeWav(good.AsSpan(0, 11))
              && WavSound.LooksLikeWav(good) && WavSound.Read(System.Text.Encoding.UTF8.GetBytes("RIFF, they said, and WAVE, but it is a letter")) == null,
            "what is not a .wav file, or stops before its samples, is no sound");
        check(WavSound.Read(MakeWav(new float[300], rate, 3, 16)) == null && WavSound.Read(MakeWav(tone16, rate, 1, 16, saidFormat: 2)) == null
              && WavSound.Read(MakeWav(tone16, rate, 1, 16, saidFormat: 85)) == null && WavSound.Read(MakeWav(tone16, 0, 1, 16)) == null
              && WavSound.Read(MakeWav(tone16, 900, 1, 16)) == null && WavSound.Read(MakeWav(tone16, rate, 0, 16)) == null
              && WavSound.Read(MakeWav(tone16, rate, 1, 64)) == null && WavSound.Read(MakeWav(tone16, rate, 1, 16, floating: true)) == null,
            "a .wav file of a kind that is not understood (compressed, more than two channels, a rate that makes no sense) is no sound either");
        check(WavSound.Read(MakeWav(tone16, rate, 1, 16, saidLength: 0)) is { Frames: frames } && WavSound.Read(MakeWav(tone16, rate, 1, 16, saidLength: 4_000_000_000)) is { Frames: frames }
              && WavSound.Read(good[..(44 + 1000)]) is { Frames: 500 } && WavSound.Read(MakeWav(tone16, rate, 1, 16, saidLength: 600)) is { Frames: 300 },
            "a file that says nothing of its length, or more than there is, is read as far as it goes");
        bool threw = false;
        try
        {
            for (int length = 0; length < good.Length; length += 7) WavSound.Read(good[..length]);
            var dice = new Random(7);
            byte[] longHeader = MakeWav(Tone(200, 2), rate, 2, 24, longHeader: true, extraPiece: true);
            for (int round = 0; round < 600; round++)
            {
                byte[] spoilt = (byte[])(round % 2 == 0 ? good : longHeader).Clone();
                for (int flips = 0; flips < 4; flips++) spoilt[dice.Next(90)] = (byte)dice.Next(256);
                WavSound.Read(spoilt)?.Write(dice.Next(101));
            }
        }
        catch (Exception)
        {
            threw = true;
        }
        check(!threw, "a file that is cut short or spoilt is read without anything going wrong: it is a sound, or it is none");
    }

    /// <summary>The sounds that come with the program, the user's own, and what plays them.</summary>
    static void SoundsThereAre(Action<bool, string> check, string folder)
    {
        string scratch = Path.Combine(folder, "sounds-check");
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        Directory.CreateDirectory(scratch);
        var library = new SoundLibrary { UsualFolder = Path.Combine(scratch, "sounds") };

        // The four that come with the program are inside it, and are sounds. (The sounds the
        // mates' clips ask for are inside it too, but they are not the reminders' to choose from.)
        var inside = typeof(SoundLibrary).Assembly.GetManifestResourceNames();
        check(SoundLibrary.BuiltIn.SequenceEqual([("chime", "Chime"), ("alarm", "Alarm"), ("eating", "Eating"), ("sleeping", "Sleeping")]) && SoundLibrary.Default == "chime"
              && SoundLibrary.BuiltIn.All(sound => inside.Contains($"DeskDancer.Sounds.{sound.Id}.wav")),
            "the sounds that come with the program are a chime, an alarm, eating and sleeping, and each is inside the program");
        foreach (var (id, name) in SoundLibrary.BuiltIn)
        {
            byte[]? bytes = library.Bytes(id);
            var sound = bytes == null ? null : WavSound.Read(bytes);
            check(library.Has(id) && sound is { Rate: 44100, Channels: 1, Seconds: >= 0.5 and <= 6 } && Peak(sound.Samples) is >= 0.3f and < 1f
                  && Math.Abs(sound.Samples[^1]) < 0.02f && sound.Samples.Count(sample => Math.Abs(sample) > 0.01f) > sound.Rate / 4
                  && WavSound.Read(sound.Write(70)) is { } quieter && Math.Abs(Peak(quieter.Samples) - 0.49f * Peak(sound.Samples)) < 0.001f && SoundLibrary.NameOf(id) == name,
                $"the {name} sound that comes with the program is a sound: {(sound == null ? "it could not be read" : $"{sound.Seconds:0.00} s")}");
        }

        // What a choice of sound can be.
        check(SoundLibrary.Clean(null) == "" && SoundLibrary.Clean("") == "" && SoundLibrary.Clean("none") == "none" && SoundLibrary.Clean("alarm") == "alarm"
              && SoundLibrary.Clean("file:Gong.wav") == "file:Gong.wav" && SoundLibrary.Clean("file:my gong 2.WAV") == "file:my gong 2.WAV" && SoundLibrary.Clean("Alarm") == ""
              && SoundLibrary.Clean("bell") == "" && SoundLibrary.Clean("file:") == "" && SoundLibrary.Clean("file:gong.mp3") == "" && SoundLibrary.Clean("file:../gong.wav") == ""
              && SoundLibrary.Clean("file:a/b.wav") == "" && SoundLibrary.Clean("file:a\\b.wav") == "" && SoundLibrary.Clean("file:.hidden.wav") == "" && SoundLibrary.Clean("file:C:gong.wav") == ""
              && SoundLibrary.Clean("file:" + new string('a', 200) + ".wav") == "" && SoundLibrary.Clean("file:go\nng.wav") == "" && SoundLibrary.Clean("/etc/passwd") == ""
              && SoundLibrary.CleanUsual("") == "chime" && SoundLibrary.CleanUsual(null) == "chime" && SoundLibrary.CleanUsual("nonsense") == "chime"
              && SoundLibrary.CleanUsual("none") == "none" && SoundLibrary.CleanUsual("eating") == "eating" && SoundLibrary.CleanUsual("file:Gong.wav") == "file:Gong.wav",
            "a choice of sound is the usual one, none, one that comes with the program, or a .wav file of the user's by its plain name; anything else is the usual one");

        // The user's own: .wav files in the sounds folder.
        string gong = Path.Combine(scratch, "Gong.wav"), letter = Path.Combine(scratch, "letter.txt"), fake = Path.Combine(scratch, "fake.wav"), huge = Path.Combine(scratch, "huge.wav");
        byte[] gongBytes = MakeWav(Tone(3000, 2), 22050, 2, 24, longHeader: true);
        File.WriteAllBytes(gong, gongBytes);
        File.WriteAllText(letter, "Dear mate");
        File.WriteAllText(fake, "Dear mate, this is no sound");
        using (var big = new FileStream(huge, FileMode.Create))
        {
            big.Write(gongBytes);
            big.SetLength(SoundLibrary.MostFileBytes + 1);
        }
        check(library.OwnFiles().Count == 0 && !Directory.Exists(library.Folder) && library.Add(Path.Combine(scratch, "nothing.wav")) == ("no_file", "")
              && library.Add(letter) == ("not_wav", "") && library.Add(fake) == ("not_wav", "") && library.Add(huge) == ("too_big", "") && library.Add(scratch) == ("no_file", "")
              && library.OwnFiles().Count == 0, "what is not there, is no .wav file, or is bigger than 10 MB is not taken as a sound");
        check(new[] { "no_file", "not_wav", "too_big", "too_many", "already_there", "not_saved" }.Select(SoundLibrary.Problem).Distinct().Count() == 6 && SoundLibrary.Problem("x") == "That did not work.",
            "and each of those has words of its own");
        check(library.Add(gong) == ("", "file:Gong.wav") && library.OwnFiles() is ["Gong.wav"] && library.Has("file:Gong.wav") && !library.Has("file:gong2.wav") && !library.Has("")
              && !library.Has("none") && library.Bytes("file:Gong.wav") is { } kept && kept.AsSpan().SequenceEqual(gongBytes) && File.Exists(gong)
              && library.Add(gong) == ("", "file:Gong.wav") && library.OwnFiles().Count == 1 && library.Add(Path.Combine(library.Folder, "Gong.wav")) == ("", "file:Gong.wav")
              && library.Bytes("file:Gong.wav")!.Length == gongBytes.Length && SoundLibrary.NameOf("file:Gong.wav") == "Gong",
            "a .wav file is copied into the sounds folder, where it is one of the user's own sounds; added again, it takes its own place");
        check(library.Choices(true).SequenceEqual([("", "The usual sound"), ("none", "No sound"), ("chime", "Chime"), ("alarm", "Alarm"), ("eating", "Eating"), ("sleeping", "Sleeping"), ("file:Gong.wav", "Gong")])
              && library.Choices(false).Select(choice => choice.Key).SequenceEqual(["none", "chime", "alarm", "eating", "sleeping", "file:Gong.wav"])
              && library.Choices(true, "file:Gong.wav").Count == 7 && library.Choices(true, "alarm").Count == 7,
            "the sounds to choose from are the usual one, none, the four that come with the program, and the user's own");
        File.WriteAllText(Path.Combine(library.Folder, "notes.txt"), "not a sound");
        File.WriteAllBytes(Path.Combine(library.Folder, "apple.WAV"), gongBytes);
        check(library.OwnFiles() is ["apple.WAV", "Gong.wav"] && library.Has("file:apple.WAV"), "a .wav file put into the sounds folder by hand is one of them too, and nothing else in the folder is");

        // What is really played.
        check(library.Resolve("", "alarm") == "alarm" && library.Resolve(null, "alarm") == "alarm" && library.Resolve("eating", "alarm") == "eating" && library.Resolve("none", "alarm") == "none"
              && library.Resolve("", "none") == "none" && library.Resolve("file:Gong.wav", "alarm") == "file:Gong.wav" && library.Resolve("", "file:Gong.wav") == "file:Gong.wav"
              && library.Resolve("nonsense", "sleeping") == "sleeping" && library.Resolve("", "") == "chime" && library.Resolve("", null) == "chime" && library.Resolve("", "nonsense") == "chime",
            "a reminder plays its own sound, or the usual one; none is none; and the usual one is the chime unless another was chosen");
        check(!library.Remove("../Gong.wav") && !library.Remove("nothing.wav") && !library.Remove("notes.txt") && library.Remove("Gong.wav") && !library.Remove("Gong.wav")
              && library.OwnFiles() is ["apple.WAV"] && !library.Has("file:Gong.wav") && library.Bytes("file:Gong.wav") == null && File.Exists(gong)
              && File.Exists(Path.Combine(library.Folder, "notes.txt")), "one of the user's sounds can be removed (and nothing else can): its file goes from the sounds folder, the one it was copied from stays");
        check(library.Resolve("file:Gong.wav", "alarm") == "alarm" && library.Resolve("file:Gong.wav", "none") == "none" && library.Resolve("file:Gong.wav", "file:Gong.wav") == "chime"
              && library.Resolve("", "file:Gong.wav") == "chime" && library.Resolve("file:Gong.wav", "file:apple.WAV") == "file:apple.WAV",
            "a reminder whose sound has gone plays the usual one, and the chime when the usual one has gone too");
        check(library.Choices(true, "file:Gong.wav")[^1] == ("file:Gong.wav", "Gong (gone: the usual sound instead)") && library.Choices(false, "file:Gong.wav")[^1] == ("file:Gong.wav", "Gong (gone: the chime instead)")
              && library.Choices(true).Count == 7 && library.Choices(true, "nonsense").Count == 7, "a sound that has gone is still listed where it was chosen, as gone");
        if (!OperatingSystem.IsWindows())
        {
            // (Windows has no such names to begin with.)
            string odd = Path.Combine(scratch, "odd: \"name\"?.wav");
            File.WriteAllBytes(odd, gongBytes);
            check(library.Add(odd) == ("", "file:odd name.wav") && library.Has("file:odd name.wav") && library.Remove("odd name.wav"), "a file with a name the folder could not keep safely is kept under one it can");
        }

        // A folder of the user's own choosing: its sounds are the ones to choose from, and nothing in it is deleted or written over.
        string mine = Path.Combine(scratch, "my sounds"), deeper = Path.Combine(mine, "more");
        Directory.CreateDirectory(deeper);
        byte[] bellBytes = MakeWav(Tone(900, 1), 22050, 1, 16);
        File.WriteAllBytes(Path.Combine(mine, "Bell.wav"), bellBytes);
        File.WriteAllBytes(Path.Combine(mine, "zebra.WAV"), gongBytes);
        File.WriteAllBytes(Path.Combine(deeper, "Deep.wav"), gongBytes);
        File.WriteAllText(Path.Combine(mine, "readme.txt"), "not a sound");
        check(library.Chosen == "" && !library.UsesChosen && !library.ChosenGone && library.CanRemove && library.Folder == library.UsualFolder && library.CleanFolder(null) == ""
              && library.CleanFolder("  ") == "" && library.CleanFolder(library.UsualFolder) == "" && library.CleanFolder(library.UsualFolder + Path.DirectorySeparatorChar) == ""
              && library.CleanFolder(mine + Path.DirectorySeparatorChar) == Path.GetFullPath(mine) && library.CleanFolder("bad\0name") == "",
            "the sounds folder is the usual one unless another is chosen; choosing the usual one is choosing none");
        library.Chosen = library.CleanFolder(mine);
        check(library.UsesChosen && !library.ChosenGone && !library.CanRemove && library.Folder == Path.GetFullPath(mine) && library.OwnFiles() is ["Bell.wav", "zebra.WAV"]
              && library.Scan() is { Found: 2, Files.Count: 2 } && library.Has("file:Bell.wav") && !library.Has("file:Deep.wav") && !library.Has("file:apple.WAV")
              && library.Bytes("file:Bell.wav") is { } bell && bell.AsSpan().SequenceEqual(bellBytes) && library.Resolve("file:Bell.wav", "alarm") == "file:Bell.wav"
              && library.Resolve("file:apple.WAV", "alarm") == "alarm" && library.Choices(true).Select(choice => choice.Key).SequenceEqual(["", "none", "chime", "alarm", "eating", "sleeping", "file:Bell.wav", "file:zebra.WAV"]),
            "in a folder the user chose, the sounds are its .wav files: not those of the folders inside it, and not those of the usual folder");
        check(!library.Remove("Bell.wav") && !library.Remove("zebra.WAV") && File.Exists(Path.Combine(mine, "Bell.wav")) && File.Exists(Path.Combine(mine, "zebra.WAV")) && library.OwnFiles().Count == 2,
            "nothing is deleted from a folder the user chose");
        string otherBell = Path.Combine(scratch, "elsewhere", "Bell.wav"), sameBell = Path.Combine(scratch, "elsewhere", "same", "Bell.wav"), drum = Path.Combine(scratch, "elsewhere", "Drum.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(sameBell)!);
        File.WriteAllBytes(otherBell, gongBytes);
        File.WriteAllBytes(sameBell, bellBytes);
        File.WriteAllBytes(drum, gongBytes);
        check(library.Add(otherBell) == ("already_there", "") && File.ReadAllBytes(Path.Combine(mine, "Bell.wav")).AsSpan().SequenceEqual(bellBytes) && library.Add(sameBell) == ("", "file:Bell.wav")
              && library.Add(Path.Combine(mine, "Bell.wav")) == ("", "file:Bell.wav") && File.ReadAllBytes(Path.Combine(mine, "Bell.wav")).AsSpan().SequenceEqual(bellBytes)
              && SoundLibrary.Problem("already_there") == "There is already a sound of that name in the folder: it was left as it is.",
            "nor is a file there written over: another sound of the same name is not added, and the same sound again is no trouble");
        check(library.Add(drum) == ("", "file:Drum.wav") && File.ReadAllBytes(Path.Combine(mine, "Drum.wav")).AsSpan().SequenceEqual(gongBytes) && library.OwnFiles() is ["Bell.wav", "Drum.wav", "zebra.WAV"]
              && !File.Exists(Path.Combine(library.UsualFolder, "Drum.wav")) && File.Exists(drum), "a sound that is added is copied into the folder the user chose");
        for (int i = 0; i < SoundLibrary.MostFiles; i++) File.WriteAllBytes(Path.Combine(mine, $"many {i:00}.wav"), bellBytes);
        check(library.Scan() is { Found: SoundLibrary.MostFiles + 3, Files.Count: SoundLibrary.MostFiles } && library.OwnFiles().Count == SoundLibrary.MostFiles
              && library.Add(Path.Combine(scratch, "Gong.wav")) == ("too_many", "") && !File.Exists(Path.Combine(mine, "Gong.wav")),
            "of a folder with a great many sounds the first fifty are listed, and how many there are is known");
        string away = mine + " (away)";
        Directory.Move(mine, away);
        check(!library.UsesChosen && library.ChosenGone && library.CanRemove && library.Chosen == Path.GetFullPath(mine) && library.Folder == library.UsualFolder && library.OwnFiles() is ["apple.WAV"]
              && !library.Has("file:Bell.wav") && library.Resolve("file:Bell.wav", "alarm") == "alarm", "while the folder the user chose is not there, the usual one stands in for it");
        Directory.Move(away, mine);
        check(library.UsesChosen && !library.ChosenGone && library.Has("file:Bell.wav") && library.OwnFiles().Count == SoundLibrary.MostFiles, "and when it is back, its sounds are too");
        library.Chosen = "";
        check(library.Folder == library.UsualFolder && library.OwnFiles() is ["apple.WAV"] && library.CanRemove && File.Exists(Path.Combine(mine, "Bell.wav")), "the usual folder can be gone back to; the chosen one is left as it is");

        // What plays them. (Nothing is heard here: the file that would be played is looked at instead.)
        var player = new SoundPlayer { Folder = Path.Combine(scratch, "played") };
        var handed = new List<(string Path, byte[] Bytes)>();
        player.Hand = path =>
        {
            handed.Add((path, File.ReadAllBytes(path)));
            return true;
        };
        byte[] chime = library.Bytes("chime")!;
        bool began = player is { Played: 0, Started: false } && player.Play(chime, 50) && player is { Played: 1, Started: true } && handed.Count == 1;
        check(began && File.Exists(handed[0].Path) && Path.GetFullPath(Path.GetDirectoryName(handed[0].Path)!) == Path.GetFullPath(player.Folder) && handed[0].Bytes.AsSpan().SequenceEqual(WavSound.Read(chime)!.Write(50))
              && Math.Abs(Peak(WavSound.Read(handed[0].Bytes)!.Samples) - 0.25f * Peak(WavSound.Read(chime)!.Samples)) < 0.001f,
            "a sound is played from a file of its own, made at the volume asked for");
        bool next = began && player.Play(gongBytes, 100) && player.Played == 2 && handed.Count == 2;
        check(next && handed[1].Path != handed[0].Path && !File.Exists(handed[0].Path) && File.Exists(handed[1].Path)
              && WavSound.Read(handed[1].Bytes) is { Channels: 2, Rate: 22050, Frames: 3000 }, "the next sound takes the place of the one before, whose file goes");
        player.Stop();
        check(next && player is { Started: false, Stopped: 1, Played: 2 } && !File.Exists(handed[1].Path) && Directory.GetFiles(player.Folder).Length == 0, "stopping a sound takes its file away");
        player.Stop();
        check(!player.Play(null, 70) && !player.Play([], 70) && !player.Play(chime, 0) && !player.Play(chime, -3) && player is { Played: 2, Started: false, Stopped: 1 } && handed.Count == 2,
            "nothing is played without a sound, or with the volume at nothing");
        byte[] strange = MakeWav(Tone(500, 1), 22050, 1, 16, saidFormat: 85);
        check(WavSound.Read(strange) == null && player.Play(strange, 30) && handed.Count == 3 && handed[2].Bytes.AsSpan().SequenceEqual(strange) && player.Played == 3,
            "a .wav file of a kind that cannot be read here is handed to the player as it is");
        player.Stop();

        // What was made here is taken away again. The folder is where the smoke test keeps its
        // results, and what stores those afterwards cannot hold a name like the odd one above.
        try
        {
            Directory.Delete(scratch, true);
        }
        catch (Exception)
        {
            // (Left behind: nothing depends on it.)
        }
    }

    /// <summary>Which colour and which sound a reminder has: chosen, saved, read back, and looked up when its note is shown.</summary>
    static void SoundsAndColours(Action<bool, string> check, string folder)
    {
        long saturday = At(2026, 12, 5, 12);
        check(ReminderColours.All.SequenceEqual([("gold", "Gold", "#ffd166"), ("red", "Red", "#ff6b6b"), ("orange", "Orange", "#ff9f43"), ("green", "Green", "#5fd38d"),
                  ("teal", "Teal", "#3fd6c8"), ("blue", "Blue", "#6ea8ff"), ("purple", "Purple", "#b794f6"), ("pink", "Pink", "#ff8fc7")])
              && ReminderColours.Clean("gold") == "" && ReminderColours.Clean("") == "" && ReminderColours.Clean(null) == "" && ReminderColours.Clean("teal") == "teal"
              && ReminderColours.Clean("Teal") == "" && ReminderColours.Clean("ff0000") == "" && ReminderColours.HexOf("") == "#ffd166" && ReminderColours.HexOf("gold") == "#ffd166"
              && ReminderColours.HexOf("pink") == "#ff8fc7" && ReminderColours.HexOf("ultraviolet") == "#ffd166" && ReminderColours.NameOf("") == "Gold" && ReminderColours.NameOf("blue") == "Blue"
              && ReminderColours.Choices().Select(choice => choice.Key).SequenceEqual(["", "red", "orange", "green", "teal", "blue", "purple", "pink"])
              && ReminderColours.Choices()[0].Name == "Gold",
            "a reminder can be gold (which it is unless told otherwise), red, orange, green, teal, blue, purple or pink");

        // Or any colour at all: one of the user's own, kept as "#rrggbb".
        check(ReminderColours.IsCustom("#12abef") && ReminderColours.IsCustom("#12ABEF") && !ReminderColours.IsCustom("#12abe") && !ReminderColours.IsCustom("#12abeff") && !ReminderColours.IsCustom("12abeff")
              && !ReminderColours.IsCustom("#12abeg") && !ReminderColours.IsCustom("#12 bef") && !ReminderColours.IsCustom("") && !ReminderColours.IsCustom(null) && !ReminderColours.IsCustom("teal")
              && ReminderColours.Clean("#12ABEF") == "#12abef" && ReminderColours.Clean("#12abef") == "#12abef" && ReminderColours.Clean("#12abef80") == "" && ReminderColours.Clean("#fff") == ""
              && ReminderColours.Clean(" #12abef") == "" && ReminderColours.Clean("#FFD166") == "#ffd166" && ReminderColours.Clean("#ff6b6b") == "#ff6b6b",
            "a colour of the user's own is kept as #rrggbb in small letters, and stays their own even where it is the same as one of the eight");
        check(ReminderColours.HexOf("#12ABEF") == "#12abef" && ReminderColours.NameOf("#12ABEF") == "Custom (#12abef)" && ReminderColours.Choices("#12ABEF") is { Count: 9 } nine
              && nine[^1] == ("#12abef", "Custom (#12abef)") && nine.Take(8).SequenceEqual(ReminderColours.Choices()) && ReminderColours.Choices("teal").Count == 8
              && ReminderColours.Choices("").Count == 8 && ReminderColours.Choices("mauve").Count == 8, "it is called Custom, with what it is, and is listed after the eight where it is the one chosen");
        static double Luma(string hex) => 0.299 * Convert.ToInt32(hex[1..3], 16) + 0.587 * Convert.ToInt32(hex[3..5], 16) + 0.114 * Convert.ToInt32(hex[5..7], 16);
        string navy = ReminderColours.TextHexOf("#102040"), black = ReminderColours.TextHexOf("#000000");
        check(ReminderColours.LegibleLuma == 140 && ReminderColours.All.All(one => ReminderColours.TextHexOf(one.Id) == one.Hex && Luma(one.Hex) >= ReminderColours.LegibleLuma)
              && ReminderColours.TextHexOf("") == "#ffd166" && ReminderColours.TextHexOf("#FFFFFF") == "#ffffff" && ReminderColours.TextHexOf("#7FE0FF") == "#7fe0ff" && black == "#8c8c8c"
              && ReminderColours.IsCustom(navy) && navy != "#102040" && Math.Abs(Luma(navy) - ReminderColours.LegibleLuma) <= 1
              && Convert.ToInt32(navy[5..7], 16) > Convert.ToInt32(navy[3..5], 16) && Convert.ToInt32(navy[3..5], 16) > Convert.ToInt32(navy[1..3], 16)
              && new[] { "#000000", "#0000ff", "#ff0000", "#3a0050", "#102040", "#8b8b8b", "#006400" }.All(dark => Luma(ReminderColours.TextHexOf(dark)) >= ReminderColours.LegibleLuma - 1),
            $"words on the note in a dark colour are made light enough to read, and no lighter (navy #102040 is read as {navy}); a colour that is light enough is left as it is");

        // A reminder is made with a sound and a colour, or given them later.
        var book = ScratchBook();
        string tea = book.AddTimer("Tea", 4, false, saturday, "", "alarm", "red").Id;
        string walk = book.AddDate("Walk", saturday + 600, "daily", saturday, "", "file:Gong.wav", "teal").Id;
        string plain = book.AddTimer("Plain", 9, true, saturday).Id;
        string odd = book.AddDate("Odd", saturday + 900, "none", saturday, "", "a song", "ultraviolet").Id;
        check(book.Find(tea) is { Sound: "alarm", Colour: "red" } && book.Find(walk) is { Sound: "file:Gong.wav", Colour: "teal" } && book.Find(plain) is { Sound: "", Colour: "" }
              && book.Find(odd) is { Sound: "", Colour: "" }, "a reminder is made with a sound and a colour of its own; without them, or with what is neither, it has the usual sound and is gold");
        int version = book.Version;
        check(book.SetLook(tea, colour: "blue") && book.Find(tea) is { Colour: "blue", Sound: "alarm" } && book.Version > version && !book.SetLook(tea, colour: "blue")
              && book.SetLook(tea, sound: "none") && book.Find(tea) is { Colour: "blue", Sound: "none" } && book.SetLook(tea, "pink", "eating") && book.Find(tea) is { Colour: "pink", Sound: "eating" }
              && !book.SetLook(tea) && !book.SetLook(tea, "pink", "eating"), "its colour and its sound can be changed, each by itself or both at once");
        check(!book.SetLook(tea, colour: "ultraviolet") && !book.SetLook(tea, sound: "a song") && !book.SetLook(tea, sound: "file:../x.wav") && !book.SetLook("r999", "red", "alarm")
              && !book.SetLook("", "red") && book.Find(tea) is { Colour: "pink", Sound: "eating" }, "what is no colour or no sound changes nothing, nor does a reminder that is not there");
        check(book.SetLook(tea, colour: "gold") && book.Find(tea)!.Colour == "" && book.SetLook(tea, colour: "green") && book.SetLook(tea, colour: "") && book.Find(tea)!.Colour == ""
              && book.SetLook(tea, sound: "") && book.Find(tea)!.Sound == "" && book.SetLook(tea, "red", "alarm"), "gold and the usual sound can be chosen again");
        string own = book.AddTimer("Own", 7, false, saturday, "", "", "#12ABEF").Id;
        check(book.Find(own)!.Colour == "#12abef" && book.ColourOf(own) == "#12abef" && book.ColourOf(tea) == "red" && book.ColourOf("r999") == "" && !book.SetLook(own, colour: "#12ABEF")
              && book.SetLook(own, colour: "#00FF7f") && book.Find(own)!.Colour == "#00ff7f" && !book.SetLook(own, colour: "#00ff7") && !book.SetLook(own, colour: "#00ff7f00")
              && book.Find(own)!.Colour == "#00ff7f" && book.SetLook(own, colour: "teal") && book.SetLook(own, colour: "#ffd166") && book.Find(own)!.Colour == "#ffd166"
              && book.ToJson().Contains("\"colour\": \"#ffd166\"") && book.Remove(own),
            "a reminder can be made in a colour of the user's own, or given one later; what is not quite a colour changes nothing");

        // What a note is given when it is shown: its reminder's colour and sound as they are then.
        var teaDue = book.Due(saturday + 240)[0];
        var walkDue = book.Due(saturday + 600).First(one => one.Id == walk);
        check(teaDue is { Title: "Tea", Kind: "timer" } && book.ColourOf(teaDue) == "red" && book.SoundOf(teaDue) == "alarm" && walkDue.Kind == "date" && book.ColourOf(walkDue) == "teal"
              && book.SoundOf(walkDue) == "file:Gong.wav" && book.Due(saturday + 540).First(one => one.Id == plain) is { } plainDue && book.ColourOf(plainDue) == ""
              && book.SoundOf(plainDue) == "", "a note has its reminder's colour and sound");
        book.SetLook(tea, "purple", "sleeping");
        check(book.ColourOf(teaDue) == "purple" && book.SoundOf(teaDue) == "sleeping", "as they are when it is shown, not as they were when it came due");
        book.Snooze(walkDue, saturday + 600, 5);
        var snoozedJson = (JsonObject)JsonNode.Parse(book.ToJson())!["snoozed"]![walkDue.Key]!["what"]!;
        book.SetLook(walk, "orange", "eating");
        var walkBack = book.Due(saturday + 900).First(one => one.Key == walkDue.Key);
        check(!snoozedJson.ContainsKey("colour") && !snoozedJson.ContainsKey("sound") && snoozedJson.ContainsKey("title") && book.ColourOf(walkBack) == "orange" && book.SoundOf(walkBack) == "eating",
            "a reminder that was put off comes back in the colour and with the sound it has by then: neither is kept with what was put off");
        book.Remove(tea);
        check(book.ColourOf(teaDue) == "" && book.SoundOf(teaDue) == "", "a reminder that is gone has none of its own");

        // A calendar's are those of all its events.
        string work = book.AddCalendar(CalendarFile, "work", false, "", At(2026, 12, 1)).Id;
        // (The stand-up on Monday 7 December, 09:30 in New York, of which a mate says so ten minutes before.)
        var standUp = book.Occurrences(At(2026, 12, 7), At(2026, 12, 8)).First(one => one.Id == work && !one.AllDay);
        long monday = standUp.Due;
        check(book.Due(monday).Any(one => one.Key == standUp.Key) && book.FindCalendar(work) is { Colour: "", Sound: "" } && book.ColourOf(standUp) == "" && book.SoundOf(standUp) == "" && book.SetLook(work, "blue", "sleeping")
              && book.FindCalendar(work) is { Colour: "blue", Sound: "sleeping" } && book.ColourOf(standUp) == "blue" && book.SoundOf(standUp) == "sleeping"
              && book.Occurrences(At(2026, 12, 7), At(2027, 2, 1)).Where(one => one.Kind == "event").All(one => book.ColourOf(one) == "blue" && book.SoundOf(one) == "sleeping")
              && book.ColourOf(book.Due(monday).First(one => one.Id == plain)) == "" && !book.SetLook(work, colour: "mauve") && book.SetLook(work, sound: "none")
              && book.SoundOf(standUp) == "none", "a calendar has a colour and a sound too, which all its events take");

        // Saved and read back.
        string file = Path.Combine(folder, "reminders-check-look", "reminders.json");
        if (Directory.Exists(Path.GetDirectoryName(file))) Directory.Delete(Path.GetDirectoryName(file)!, true);
        var kept = new ReminderBook { FilePath = file, CalendarsFolder = Path.Combine(folder, "reminders-check-look", "calendars"), Zone = TimeZoneInfo.Utc, ClockBias = 0 };
        string keptTimer = kept.AddTimer("Stretch", 30, true, saturday, "", "eating", "green").Id;
        string keptDate = kept.AddDate("Dentist", At(2027, 1, 14, 15, 30), "none", saturday, "https://example.com/dentist", "file:Gong.wav", "pink").Id;
        string keptPlain = kept.AddTimer("Plain", 5, false, saturday).Id;
        string keptOwn = kept.AddTimer("Own", 6, false, saturday, "", "", "#12ABEF").Id;
        string keptCalendar = kept.AddCalendar(CalendarFile, "work", true, "https://example.com/work.ics", saturday).Id;
        kept.SetLook(keptCalendar, "purple", "none");
        var back = ReminderBook.Load(path: file);
        check(back.Find(keptTimer) is { Sound: "eating", Colour: "green", Minutes: 30 } && back.Find(keptDate) is { Sound: "file:Gong.wav", Colour: "pink", Link: "https://example.com/dentist" }
              && back.Find(keptPlain) is { Sound: "", Colour: "" } && back.Find(keptOwn) is { Colour: "#12abef" } && File.ReadAllText(file).Contains("\"colour\": \"#12abef\"")
              && back.FindCalendar(keptCalendar) is { Colour: "purple", Sound: "none", Content.Events.Count: 9 }
              && back.ToJson() == kept.ToJson() && File.ReadAllText(file).Contains("\"colour\": \"green\"") && File.ReadAllText(file).Contains("\"sound\": \"file:Gong.wav\""),
            "colours and sounds are saved with the book, and read back");

        // A book saved before there were colours and sounds: everything in it is gold, with the usual sound.
        var older = ScratchBook();
        older.Apply((JsonObject)JsonNode.Parse("""
            {"version": 1, "next_id": 4, "options": {"lead": 15, "all_day": 480, "snooze": 5, "week_start": 0, "teller": "", "alert": "hop"},
             "reminders": [{"id": "r1", "kind": "timer", "title": "Stretch", "on": true, "link": "", "minutes": 30, "repeat": true, "due": 1796472000},
                           {"id": "r2", "kind": "date", "title": "Dentist", "on": false, "link": "https://example.com/dentist", "at": 1799940600, "repeat": "none", "made": 1796472000}],
             "calendars": [{"id": "c3", "name": "Work", "from": "web", "source": "https://example.com/work.ics", "on": true, "since": 1796472000, "read": 1796472000, "stamp": 0}],
             "handled": {}, "snoozed": {}}
            """)!);
        check(older.Reminders is [{ Id: "r1", Title: "Stretch", Minutes: 30, Again: true, Sound: "", Colour: "" }, { Id: "r2", Title: "Dentist", On: false, Sound: "", Colour: "", Link: "https://example.com/dentist" }]
              && older.Calendars is [{ Id: "c3", Name: "Work", FromWeb: true, Colour: "", Sound: "" }] && older.Lead == 15
              && older.AddTimer("New", 5, false, saturday, "", "alarm", "red").Id == "r4" && older.ToJson().Contains("\"colour\": \"red\""),
            "a book saved before there were colours and sounds is read as it was: every reminder gold, with the usual sound");
        var junk = ScratchBook();
        junk.Apply((JsonObject)JsonNode.Parse("""
            {"reminders": [{"id": "r1", "kind": "timer", "title": "a", "minutes": 5, "due": 9, "colour": "ultraviolet", "sound": "file:../../etc/passwd"},
                           {"id": "r2", "kind": "timer", "title": "b", "minutes": 5, "due": 9, "colour": 5, "sound": ["alarm"]},
                           {"id": "r3", "kind": "date", "title": "c", "at": 5, "colour": "gold", "sound": "none"},
                           {"id": "r4", "kind": "date", "title": "d", "at": 5, "colour": "pink", "sound": "file:My gong.wav"}],
             "calendars": [{"id": "c5", "name": "e", "colour": "RED", "sound": "bell"}, {"id": "c6", "name": "f", "colour": "red", "sound": "sleeping"}]}
            """)!);
        check(junk.Reminders is [{ Colour: "", Sound: "" }, { Colour: "", Sound: "" }, { Colour: "", Sound: "none" }, { Colour: "pink", Sound: "file:My gong.wav" }]
              && junk.Calendars is [{ Colour: "", Sound: "" }, { Colour: "red", Sound: "sleeping" }], "a colour or a sound written by hand that is neither is the usual one");

        // The three settings.
        string settingsFile = Path.Combine(folder, "reminders-check-look", "settings.json");
        var settings = new Settings { Persist = false };
        bool fresh = settings is { Sounds: true, SoundVolume: 70, ReminderSound: "chime" };
        settings.Sounds = false;
        settings.SoundVolume = 30;
        settings.ReminderSound = "file:Gong.wav";
        bool saved = settings.SaveTo(settingsFile) && Settings.LoadFrom(settingsFile) is { Sounds: false, SoundVolume: 30, ReminderSound: "file:Gong.wav" };
        settings.ResetToDefaults();
        File.WriteAllText(settingsFile, """{"Bpm": 100, "Reminders": false}""");
        var before = Settings.LoadFrom(settingsFile);
        File.WriteAllText(settingsFile, """{"SoundVolume": 500, "ReminderSound": "  ", "Sounds": false}""");
        var loud = Settings.LoadFrom(settingsFile);
        File.WriteAllText(settingsFile, """{"SoundVolume": -20, "ReminderSound": null}""");
        var quiet = Settings.LoadFrom(settingsFile);
        check(fresh && saved && settings is { Sounds: true, SoundVolume: 70, ReminderSound: "chime" } && before is { Bpm: 100, Reminders: false, Sounds: true, SoundVolume: 70, ReminderSound: "chime" }
              && loud is { SoundVolume: 100, ReminderSound: "chime", Sounds: false } && quiet is { SoundVolume: 0, ReminderSound: "chime", Sounds: true },
            "sounds are on, at 70, with the chime, in a new copy and in settings saved before there were sounds; the settings keep what was chosen, and the volume stays between 0 and 100");
    }
}
