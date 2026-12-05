using System.Text.Json.Nodes;
using Avalonia;
using DeskDancer.Reminders;
using DeskDancer.Ui;

namespace DeskDancer.Tools;

/// <summary>
/// The checks of the reminders that need no window: reading calendar files (.ics), working
/// out when things repeat, time zones and the nights the clocks change, the reminder book
/// (what is due and when, what was answered, saving and reading back) and putting it all
/// into words. The smoke test runs them (<see cref="Run"/>), so they run on Windows, Linux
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
}
