using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeskDancer.Reminders;

namespace DeskDancer.Ui;

/// <summary>
/// The Reminders window: the calendar, what is coming up, and everything a mate reminds the
/// user of. Right-click a mate and choose "Reminders and calendar..." to open it. The cards:
/// <list type="bullet">
/// <item>Reminders: the switch for every reminder at once.</item>
/// <item>Calendar: a month, with a dot on each day that has something on it. Clicking a day
/// shows that day, and makes it the day of a new date.</item>
/// <item>Coming up: what happens in the next <see cref="ComingDays"/> days, or on the day
/// that was clicked: the user's own timers and dates, and the events of their calendars.</item>
/// <item>Your reminders: the timers and dates the user made, each with a switch and a Remove
/// button, and the form that makes a new one: once in so many minutes, again and again every
/// so many minutes, or on a day at a time (once, or every day, weekday, week, month or year).</item>
/// <item>Calendars: calendar files (.ics) and web addresses of calendars, each with a
/// switch, "Read again" and Remove.</item>
/// <item>When to say it: how long before a calendar event, when on the day for an all-day
/// event, how long "remind me again" waits, and the day weeks start on.</item>
/// <item>Who tells you: which mate holds up the note, and what it does to catch the eye (a
/// hop, a dance, or one of its own actions), with "Show me" to see it done.</item>
/// </list>
/// Everything takes effect straight away, and is kept in the <see cref="ReminderBook"/>.
/// </summary>
public sealed class RemindersWindow : Window
{
    /// <summary>How many days ahead "Coming up" looks, and the most it lists.</summary>
    public const int ComingDays = 30, MostListed = 50;

    static readonly IBrush Page = ReminderLook.Page, CardFill = ReminderLook.CardFill, CardEdge = ReminderLook.CardEdge,
        Field = ReminderLook.Field, Accent = ReminderLook.Accent, Ink = ReminderLook.Ink, Muted = ReminderLook.Muted,
        Warning = ReminderLook.Warning, Gold = ReminderLook.Gold;

    readonly App _app;
    readonly ReminderKeeper _keeper;
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly TextBlock _comingTitle, _dayNote, _formStatus, _calendarStatus, _alertStatus;
    readonly Button _everything, _addFromAddress;
    readonly DockPanel _minutesRow, _dayRow, _timeRow, _repeatRow;
    readonly UniformGrid _dayNames = new() { Columns = 7 };
    bool _loading, _refreshWaiting, _closed;
    long? _formDay;

    ReminderBook Book => _keeper.Book;

    /// <summary>The month on show.</summary>
    public int ShownYear { get; private set; }
    public int ShownMonth { get; private set; }
    /// <summary>The day that was clicked (its day number, see <see cref="IcsReader.DayNumber"/>), or null for none.</summary>
    public long? SelectedDay { get; private set; }
    /// <summary>What "Coming up" lists just now.</summary>
    public List<Occurrence> Listed { get; private set; } = [];
    /// <summary>The heading over that list: "Coming up", or the day that was clicked.</summary>
    public string ComingHeading => _comingTitle.Text ?? "";

    public ToggleSwitch MasterSwitch { get; } = new() { OnContent = null, OffContent = null, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
    public TextBlock MonthLabel { get; } = new() { Foreground = ReminderLook.Ink, FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>The 42 days of the month grid, a week to a row.</summary>
    public List<Button> DayButtons { get; } = [];
    public StackPanel ComingList { get; } = new() { Spacing = 6 };
    public StackPanel OwnList { get; } = new() { Spacing = 6 };
    public StackPanel CalendarList { get; } = new() { Spacing = 6 };
    public TextBox TitleBox { get; } = new() { PlaceholderText = "Drink some water" };
    public TextBox LinkBox { get; } = new() { PlaceholderText = "https://" };
    public TextBox AddressBox { get; } = new() { PlaceholderText = "https:// or webcal://" };
    public ComboBox KindBox { get; } = Choice();
    public NumericUpDown MinutesBox { get; } = new() { Minimum = 1, Maximum = ReminderBook.MostMinutes, Increment = 5, Value = 25, FormatString = "0", MinWidth = 150, HorizontalAlignment = HorizontalAlignment.Right };
    public ComboBox HourBox { get; } = Choice(74);
    public ComboBox MinuteBox { get; } = Choice(74);
    public ComboBox RepeatBox { get; } = Choice();
    public ComboBox LeadBox { get; } = Choice();
    public ComboBox AllDayBox { get; } = Choice();
    public ComboBox SnoozeBox { get; } = Choice();
    public ComboBox WeekBox { get; } = Choice();
    /// <summary>Which mate holds up the note, and what it does to catch the eye.</summary>
    public ComboBox TellerBox { get; } = Choice(230);
    public ComboBox AlertBox { get; } = Choice(230);
    /// <summary>What those two list, in the order they list it: the mates by the id of their character ("" for the first mate out), and what a mate does by the word it is saved as.</summary>
    public List<string> TellerIds { get; private set; } = [];
    public List<string> AlertKeys { get; private set; } = [];

    public RemindersWindow(App app, ReminderKeeper keeper)
    {
        _app = app;
        _keeper = keeper;

        Title = "DeskDancer - Reminders and calendar";
        Width = 960;
        Height = 720;
        MinWidth = 680;
        MinHeight = 420;
        Background = Page;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ReminderLook.Restyle(this);

        long now = Book.Now();
        (ShownYear, ShownMonth, _) = IcsReader.DateOfDay(IcsReader.DayOf(now));

        var left = new StackPanel { Spacing = 12 };
        var right = new StackPanel { Spacing = 12 };

        // Reminders: the switch for all of them.
        var master = Card(left, "Reminders");
        master.Children.Add(Row("Reminders", MasterSwitch));
        master.Children.Add(Note("A mate hops and holds up a note when one of your timers or dates is due, or an event of a calendar you added. " +
                                 "Switched off, nothing is said until you switch it on again. " +
                                 "Which mate it is, and what it does to catch your eye, is yours to choose under \"Who tells you\", further down."));
        MasterSwitch.IsCheckedChanged += (_, _) =>
        {
            if (!_loading) _app.SetReminders(MasterSwitch.IsChecked == true);
        };

        // The calendar.
        var calendar = Card(left, "Calendar");
        var earlier = Press("<", () => ShowMonth(ShownMonth == 1 ? ShownYear - 1 : ShownYear, ShownMonth == 1 ? 12 : ShownMonth - 1));
        var later = Press(">", () => ShowMonth(ShownMonth == 12 ? ShownYear + 1 : ShownYear, ShownMonth == 12 ? 1 : ShownMonth + 1));
        var today = Press("Today", ShowToday);
        ToolTip.SetTip(earlier, "The month before");
        ToolTip.SetTip(later, "The month after");
        later.Margin = new Thickness(0, 0, 6, 0);
        today.Margin = new Thickness(0);
        var monthBar = new DockPanel();
        DockPanel.SetDock(earlier, Dock.Left);
        DockPanel.SetDock(today, Dock.Right);
        DockPanel.SetDock(later, Dock.Right);
        monthBar.Children.Add(earlier);
        monthBar.Children.Add(today);
        monthBar.Children.Add(later);
        monthBar.Children.Add(MonthLabel);
        calendar.Children.Add(monthBar);
        for (int i = 0; i < 7; i++)
            _dayNames.Children.Add(new TextBlock { Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        calendar.Children.Add(_dayNames);
        var grid = new UniformGrid { Columns = 7, Rows = 6 };
        for (int i = 0; i < 42; i++)
        {
            var number = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center };
            var dot = new Ellipse { Width = 5, Height = 5, Fill = Ink, HorizontalAlignment = HorizontalAlignment.Center };
            var button = new Button
            {
                Content = new StackPanel { Spacing = 3, Children = { number, dot } },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(1),
                Padding = new Thickness(0, 5, 0, 6),
                CornerRadius = new CornerRadius(8),
            };
            button.Click += (_, _) =>
            {
                if (button.Tag is long day) SelectDay(SelectedDay == day ? null : day);
            };
            DayButtons.Add(button);
            grid.Children.Add(button);
        }
        calendar.Children.Add(grid);
        calendar.Children.Add(Note("A dot marks a day with something on it. Click a day to see it, and to put a new date on it."));

        // What is coming up, or what is on the day that was clicked.
        var coming = Card(left, "Coming up", out _comingTitle);
        coming.Children.Add(ComingList);
        _everything = Press("Everything coming up", () => SelectDay(null));
        coming.Children.Add(Buttons(_everything));

        // The user's own reminders, and the form for a new one.
        var own = Card(right, "Your reminders");
        own.Children.Add(OwnList);
        own.Children.Add(new TextBlock { Text = "New reminder", Foreground = Accent, FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        own.Children.Add(Stacked("Remind me to", TitleBox));
        foreach (string kind in new[] { "Once, in so many minutes", "Again and again, every so many minutes", "On a day, at a time" }) KindBox.Items.Add(kind);
        KindBox.SelectedIndex = 0;
        own.Children.Add(Row("When", KindBox));
        _minutesRow = Row("Minutes", MinutesBox);
        own.Children.Add(_minutesRow);
        _dayNote = new TextBlock { Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap };
        _dayRow = Row("Day", _dayNote);
        own.Children.Add(_dayRow);
        for (int hour = 0; hour < 24; hour++) HourBox.Items.Add($"{hour:00}");
        for (int minute = 0; minute < 60; minute++) MinuteBox.Items.Add($"{minute:00}");
        HourBox.SelectedIndex = 9;
        MinuteBox.SelectedIndex = 0;
        var time = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { HourBox, new TextBlock { Text = ":", Foreground = Ink, VerticalAlignment = VerticalAlignment.Center }, MinuteBox } };
        _timeRow = Row("Time", time);
        own.Children.Add(_timeRow);
        foreach (string repeat in ReminderBook.Repeats) RepeatBox.Items.Add(ReminderWords.RepeatName(repeat));
        RepeatBox.SelectedIndex = 0;
        _repeatRow = Row("Repeat", RepeatBox);
        own.Children.Add(_repeatRow);
        own.Children.Add(Stacked("Link to open (if you like)", LinkBox));
        own.Children.Add(Buttons(Press("Add the reminder", () => AddFromForm())));
        _formStatus = Note("");
        own.Children.Add(_formStatus);
        KindBox.SelectionChanged += (_, _) => ShowForm();

        // Calendars.
        var calendars = Card(right, "Calendars");
        calendars.Children.Add(Note("Add a calendar file (.ics) saved from your calendar app, or the web address your calendar gives for subscribing to it. " +
                                    "Its events show in the calendar, and a mate reminds you of them."));
        calendars.Children.Add(CalendarList);
        calendars.Children.Add(Buttons(Press("Add a calendar file...", ChooseFiles)));
        calendars.Children.Add(Stacked("Or a calendar's web address", AddressBox));
        _addFromAddress = Press("Add from this address", () => _ = AddFromAddress());
        calendars.Children.Add(Buttons(_addFromAddress));
        _calendarStatus = Note("");
        calendars.Children.Add(_calendarStatus);

        // When to say it.
        var options = Card(right, "When to say it");
        foreach (int lead in ReminderBook.Leads) LeadBox.Items.Add(ReminderWords.LeadName(lead));
        for (int hour = 0; hour < 24; hour++) AllDayBox.Items.Add($"{hour:00}:00");
        foreach (int snooze in ReminderBook.Snoozes) SnoozeBox.Items.Add(ReminderWords.Length(snooze));
        foreach (string day in ReminderWords.LongDays) WeekBox.Items.Add(day);
        options.Children.Add(Row("A calendar event", LeadBox));
        options.Children.Add(Row("An all-day event, at", AllDayBox));
        options.Children.Add(Row("\"Remind me again\" waits", SnoozeBox));
        options.Children.Add(Row("Weeks start on", WeekBox));
        options.Children.Add(Note("Your own timers and dates are said at their own time. A note stays up until you answer it."));
        void Option(ComboBox box, Action<int> set) => box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedIndex < 0) return;
            set(box.SelectedIndex);
            Book.Save();
        };
        Option(LeadBox, i => Book.SetOptions(lead: ReminderBook.Leads[i]));
        Option(AllDayBox, i => Book.SetOptions(allDayAt: i * 60));
        Option(SnoozeBox, i => Book.SetOptions(snooze: ReminderBook.Snoozes[i]));
        Option(WeekBox, i => Book.SetOptions(weekStart: i));

        // Who tells you: which mate holds up the note, and what it does to catch the eye.
        var teller = Card(right, "Who tells you");
        teller.Children.Add(Row("Which mate", TellerBox));
        teller.Children.Add(Row("What it does", AlertBox));
        teller.Children.Add(Buttons(Press("Show me", () => ShowAlert())));
        _alertStatus = Note("");
        teller.Children.Add(_alertStatus);
        teller.Children.Add(Note("The mate you choose holds up the note, and does this to catch your eye. A dance or an action it does " +
                                 "over and over until you answer the note; a hop it does when the note opens, and again " +
                                 $"every {ReminderKeeper.NudgeSeconds / 60} minutes. While that mate is not out, the first mate holds the note. " +
                                 "A mate that cannot do what you chose hops instead."));
        TellerBox.SelectionChanged += (_, _) =>
        {
            if (_loading || TellerBox.SelectedIndex < 0 || TellerBox.SelectedIndex >= TellerIds.Count) return;
            Book.SetOptions(teller: TellerIds[TellerBox.SelectedIndex]);
            Say(_alertStatus, "", false);       // (what "Show me" said was about the choice before)
            Book.Save();
        };
        AlertBox.SelectionChanged += (_, _) =>
        {
            if (_loading || AlertBox.SelectedIndex < 0 || AlertBox.SelectedIndex >= AlertKeys.Count) return;
            Book.SetOptions(alert: AlertKeys[AlertBox.SelectedIndex]);
            Say(_alertStatus, "", false);
            Book.Save();
        };

        // The page: a title over two columns of cards, as on the Settings window.
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*"), Margin = new Thickness(0, 0, 14, 0) };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        columns.Children.Add(left);
        columns.Children.Add(right);
        var title = new TextBlock { Text = Title, Foreground = Accent, FontSize = 22, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        var page = new DockPanel { Margin = new Thickness(14, 10, 0, 14) };
        DockPanel.SetDock(title, Dock.Top);
        page.Children.Add(title);
        page.Children.Add(new ScrollViewer { Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = new Border { Background = Page, Child = page };

        Refresh();
        // The book changes from elsewhere too: a note is answered, a calendar is read again.
        // (Looked at a moment later, not in the middle of whatever changed it.)
        Book.Changed += RefreshSoon;
        _keeper.NoteChanged += RefreshSoon;
        _clock.Tick += (_, _) => Refresh();
        _clock.Start();
        Activated += (_, _) => Refresh();
        Closed += (_, _) =>
        {
            _closed = true;
            _clock.Stop();
            Book.Changed -= RefreshSoon;
            _keeper.NoteChanged -= RefreshSoon;
        };
    }

    void RefreshSoon()
    {
        if (_refreshWaiting || _closed) return;
        _refreshWaiting = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshWaiting = false;
            if (!_closed) Refresh();
        });
    }

    // ---- What is shown ----

    /// <summary>Shows another month.</summary>
    public void ShowMonth(int year, int month)
    {
        if (year < 1 || year > 9998 || month < 1 || month > 12) return;
        ShownYear = year;
        ShownMonth = month;
        Refresh();
    }

    /// <summary>Goes back to this month, and to everything that is coming up.</summary>
    public void ShowToday()
    {
        (ShownYear, ShownMonth, _) = IcsReader.DateOfDay(IcsReader.DayOf(Book.Now()));
        SelectedDay = null;
        _formDay = null;
        Refresh();
    }

    /// <summary>
    /// Picks a day (its day number): "Coming up" then lists that day, and a new date is put
    /// on it. Null for none: everything that is coming up.
    /// </summary>
    public void SelectDay(long? day)
    {
        SelectedDay = day;
        if (day != null) _formDay = day;
        Refresh();
    }

    /// <summary>The day a new date would be put on: the day that was last clicked, or today.</summary>
    public long FormDay => _formDay ?? IcsReader.DayOf(Book.Now());

    /// <summary>Fills everything in from the book as it is now.</summary>
    public void Refresh()
    {
        if (_closed) return;
        long now = Book.Now(), todayDay = IcsReader.DayOf(now);
        _loading = true;
        try
        {
            MasterSwitch.IsChecked = _keeper.IsOn;
            LeadBox.SelectedIndex = Array.IndexOf(ReminderBook.Leads, Book.Lead);
            AllDayBox.SelectedIndex = Math.Clamp(Book.AllDayAt / 60, 0, 23);
            SnoozeBox.SelectedIndex = Array.IndexOf(ReminderBook.Snoozes, Book.SnoozeMinutes);
            WeekBox.SelectedIndex = Book.WeekStart;
            // (The mate first: what it can do depends on which mate it is.)
            TellerIds = Fill(TellerBox, _keeper.TellerChoices(), Book.Teller);
            AlertKeys = Fill(AlertBox, _keeper.AlertChoices(), Book.Alert);
        }
        finally
        {
            _loading = false;
        }

        // The month: six weeks from the start of the week its first day is in.
        MonthLabel.Text = ReminderWords.Month(ShownYear, ShownMonth);
        for (int i = 0; i < 7; i++) ((TextBlock)_dayNames.Children[i]).Text = ReminderWords.Days[(Book.WeekStart + i) % 7];
        long first = IcsReader.DayNumber(ShownYear, ShownMonth, 1);
        long firstShown = first - IcsReader.Mod(IcsReader.WeekdayOfDay(first) - Book.WeekStart, 7);
        var counts = Book.CountsByDay(firstShown, firstShown + 41);
        for (int i = 0; i < 42; i++)
        {
            long day = firstShown + i;
            var (_, month, dayOfMonth) = IcsReader.DateOfDay(day);
            int count = counts.GetValueOrDefault(day);
            var button = DayButtons[i];
            var parts = (StackPanel)button.Content!;
            var number = (TextBlock)parts.Children[0];
            button.Tag = day;
            number.Text = $"{dayOfMonth}";
            number.Foreground = day == todayDay ? Accent : Ink;
            number.FontWeight = day == todayDay ? FontWeight.Bold : FontWeight.Normal;
            parts.Children[1].Opacity = count > 0 ? 1 : 0;
            button.Opacity = month == ShownMonth ? 1 : 0.45;
            button.BorderBrush = day == SelectedDay ? Gold : ReminderLook.AccentDark;
            button.BorderThickness = new Thickness(day == SelectedDay ? 2 : 1);
            ToolTip.SetTip(button, count > 0 ? $"{ReminderWords.Date(day * IcsReader.Day, true)}: {count}" : ReminderWords.Date(day * IcsReader.Day, true));
        }

        // What is coming up, or what is on the day that was clicked.
        if (SelectedDay is { } picked)
        {
            _comingTitle.Text = ReminderWords.Day(picked * IcsReader.Day, now);
            Listed = Book.Occurrences(picked * IcsReader.Day, (picked + 1) * IcsReader.Day, MostListed);
        }
        else
        {
            _comingTitle.Text = "Coming up";
            Listed = Book.Upcoming(now, ComingDays, MostListed);
        }
        _everything.IsVisible = SelectedDay != null;
        ComingList.Children.Clear();
        foreach (var one in Listed) ComingList.Children.Add(ComingRow(one, now));
        if (Listed.Count == 0)
            ComingList.Children.Add(Note(SelectedDay != null ? "Nothing on this day." : $"Nothing is coming up in the next {ComingDays} days."));

        // The user's own reminders.
        OwnList.Children.Clear();
        foreach (var reminder in Book.Reminders)
        {
            string id = reminder.Id;
            OwnList.Children.Add(ListRow(reminder.Title, ReminderWords.Summary(reminder, now, Book), reminder.On,
                on => Book.SetOn(id, on, Book.Now()),
                Press("Remove", () => Book.Remove(id))));
        }
        if (Book.Reminders.Count == 0) OwnList.Children.Add(Note("None yet. Make one below."));

        // The calendars.
        CalendarList.Children.Clear();
        foreach (var calendar in Book.Calendars)
        {
            string id = calendar.Id;
            string name = calendar.Name != "" ? calendar.Name : "Calendar";
            CalendarList.Children.Add(ListRow(name, $"{(calendar.FromWeb ? "from the web" : "a file")}, events: {calendar.Content.Events.Count}", calendar.On,
                on => Book.SetCalendarOn(id, on, Book.Now()),
                Press("Read again", () => _ = ReadAgain(id)),
                Press("Remove", () => Book.RemoveCalendar(id))));
        }
        if (Book.Calendars.Count == 0) CalendarList.Children.Add(Note("None yet."));

        ShowForm();
    }

    /// <summary>
    /// Fills a list with these choices and picks the one saved as <paramref name="chosen"/>.
    /// A list that holds them already is left as it is: it may be open. Returns what each
    /// choice is saved as, in the order they are listed.
    /// </summary>
    static List<string> Fill(ComboBox box, List<(string Key, string Name)> choices, string chosen)
    {
        if (!box.Items.Select(item => item as string).SequenceEqual(choices.Select(choice => choice.Name)))
        {
            box.Items.Clear();
            foreach (var choice in choices) box.Items.Add(choice.Name);
        }
        int at = choices.FindIndex(choice => string.Equals(choice.Key, chosen, StringComparison.OrdinalIgnoreCase));
        if (box.SelectedIndex != at) box.SelectedIndex = at;
        return choices.Select(choice => choice.Key).ToList();
    }

    /// <summary>
    /// Has the mate that holds the notes do now what it does to catch the eye, as "Show me"
    /// does, and says underneath who did it. Returns what it did: "hop", "dance" or "action",
    /// or "" with no mate out.
    /// </summary>
    public string ShowAlert()
    {
        string did = _keeper.ShowAlert(), name = _keeper.Teller()?.Character.DisplayName ?? "";
        if (did == "") Say(_alertStatus, "No mate is out to show it.", true);
        else if (did == ReminderBook.AlertHop && Book.Alert != ReminderBook.AlertHop) Say(_alertStatus, $"{name} cannot do that just now, and hops instead.", true);
        else Say(_alertStatus, $"{name} shows you.", false);
        return did;
    }

    /// <summary>What is said under "Show me".</summary>
    public string AlertStatus => _alertStatus.Text ?? "";

    /// <summary>Shows the rows of the form that go with the kind of reminder chosen.</summary>
    void ShowForm()
    {
        bool date = KindBox.SelectedIndex == 2;
        _minutesRow.IsVisible = !date;
        _dayRow.IsVisible = _timeRow.IsVisible = _repeatRow.IsVisible = date;
        _dayNote.Text = $"{ReminderWords.Date(FormDay * IcsReader.Day, true)}\n(click a day in the calendar to change it)";
    }

    Control ComingRow(Occurrence one, long now)
    {
        string soon = one.AllDay ? "" : ReminderWords.HowSoon(one.Start, now);
        string when = ReminderWords.When(one, now) + (soon != "" && one.Start > now ? $" ({soon})" : "");
        string where = string.Join(" · ", new[] { one.Kind == "timer" ? "timer" : "", one.Place, one.Calendar }.Where(part => part != ""));
        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock { Text = ReminderWords.Title(one), Foreground = Ink, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = when, Foreground = Muted, TextWrapping = TextWrapping.Wrap });
        if (where != "") words.Children.Add(new TextBlock { Text = where, Foreground = Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        var row = new DockPanel();
        if (one.Link != "")
        {
            var open = Press("Open the link", () => _keeper.OpenLink(one.Link));
            open.Margin = new Thickness(8, 0, 0, 0);
            open.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(open, one.Link);
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
        }
        row.Children.Add(words);
        return Boxed(row);
    }

    /// <summary>A row of a list: a name over a line about it, with a switch and buttons on the right.</summary>
    Control ListRow(string name, string about, bool on, Action<bool> switched, params Button[] buttons)
    {
        var row = new DockPanel();
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var box = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0, IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        ToolTip.SetTip(box, "Switch on or off");
        box.IsCheckedChanged += (_, _) => switched(box.IsChecked == true);
        controls.Children.Add(box);
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i].Margin = new Thickness(0, 0, i == buttons.Length - 1 ? 0 : 6, 0);
            controls.Children.Add(buttons[i]);
        }
        DockPanel.SetDock(controls, Dock.Right);
        row.Children.Add(controls);
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Opacity = on ? 1 : 0.55 };
        words.Children.Add(new TextBlock { Text = name, Foreground = Ink, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = on ? about : $"(off) {about}", Foreground = Muted, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(words);
        return Boxed(row);
    }

    // ---- What the buttons do ----

    /// <summary>
    /// Makes the reminder the form describes, as "Add the reminder" does. Returns "" or the
    /// problem (see <see cref="ReminderBook.AddTimer"/> and <see cref="ReminderBook.AddDate"/>).
    /// </summary>
    public string AddFromForm()
    {
        long now = Book.Now();
        string title = TitleBox.Text ?? "", link = LinkBox.Text ?? "";
        string problem;
        if (KindBox.SelectedIndex == 2)
        {
            long when = FormDay * IcsReader.Day + Math.Max(0, HourBox.SelectedIndex) * 3600L + Math.Max(0, MinuteBox.SelectedIndex) * 60L;
            problem = Book.AddDate(title, when, ReminderBook.Repeats[Math.Max(0, RepeatBox.SelectedIndex)], now, link).Problem;
        }
        else if (MinutesBox.Value is not { } minutes || minutes != Math.Floor(minutes)) problem = "bad_minutes";
        else problem = Book.AddTimer(title, (int)Math.Clamp(minutes, 0, 1000000), KindBox.SelectedIndex == 1, now, link).Problem;
        Say(_formStatus, problem == "" ? "Added." : ReminderWords.Problem(problem), problem != "");
        if (problem == "")
        {
            TitleBox.Text = "";
            LinkBox.Text = "";
        }
        return problem;
    }

    async void ChooseFiles()
    {
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add a calendar file",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Calendar files") { Patterns = ["*.ics", "*.ical", "*.icalendar"] }, FilePickerFileTypes.All],
            });
            var paths = picked.Select(file => file.TryGetLocalPath()).Where(path => path != null).Select(path => path!).ToList();
            if (paths.Count > 0) AddFiles(paths);
            else if (picked.Count > 0) Say(_calendarStatus, ReminderWords.Problem("no_file"), true);
        }
        catch (Exception ex)
        {
            Log.Error("Could not choose a calendar file", ex);
            Say(_calendarStatus, ReminderWords.Problem("no_file"), true);
        }
    }

    /// <summary>Adds calendar files to the book, as picking them with "Add a calendar file..." does, and says how it went.</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        var said = new List<string>();
        bool anyProblem = false;
        foreach (string path in paths)
        {
            var (problem, id, _) = _keeper.AddFile(path);
            anyProblem |= problem != "";
            said.Add(problem == "" && Book.FindCalendar(id) is { } added ? ReminderWords.ReadReport(added) : $"{System.IO.Path.GetFileName(path)}: {ReminderWords.Problem(problem)}");
        }
        Say(_calendarStatus, string.Join(" ", said), anyProblem);
    }

    /// <summary>Fetches the calendar at the address in <see cref="AddressBox"/> and adds it, as "Add from this address" does. Returns "" or the problem.</summary>
    public async Task<string> AddFromAddress()
    {
        Say(_calendarStatus, "Reading the calendar...", false);
        _addFromAddress.IsEnabled = false;
        try
        {
            var (problem, id, _) = await _keeper.AddWeb(AddressBox.Text ?? "");
            if (_closed) return problem;
            SayRead(problem, id);
            if (problem == "") AddressBox.Text = "";
            return problem;
        }
        finally
        {
            _addFromAddress.IsEnabled = true;
        }
    }

    async Task ReadAgain(string id)
    {
        Say(_calendarStatus, "Reading the calendar...", false);
        var (problem, _, _) = await _keeper.ReadAgain(id);
        if (_closed) return;
        SayRead(problem, id);
    }

    /// <summary>Says under the calendars how reading the calendar <paramref name="id"/> went: what was read, or the problem.</summary>
    void SayRead(string problem, string id) =>
        Say(_calendarStatus, problem == "" && Book.FindCalendar(id) is { } read ? ReminderWords.ReadReport(read) : ReminderWords.Problem(problem), problem != "");

    /// <summary>Saves what this window looks like to a PNG.</summary>
    public void Snapshot(string path) => ReminderLook.Snapshot(this, path);

    /// <summary>What the Calendars card and the form last said.</summary>
    public string CalendarStatus => _calendarStatus.Text ?? "";
    public string FormStatus => _formStatus.Text ?? "";

    static void Say(TextBlock line, string message, bool problem)
    {
        line.Text = message;
        line.Foreground = problem ? Warning : Muted;
    }

    // ---- Building blocks (the Settings window's, in the same colours) ----

    static StackPanel Card(Panel parent, string title) => Card(parent, title, out _);

    static StackPanel Card(Panel parent, string title, out TextBlock heading)
    {
        var rows = new StackPanel { Spacing = 8 };
        heading = new TextBlock { Text = title, Foreground = Accent, FontSize = 18, FontWeight = FontWeight.SemiBold };
        rows.Children.Add(heading);
        parent.Children.Add(new Border
        {
            Background = CardFill,
            BorderBrush = CardEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 14),
            Child = rows,
        });
        return rows;
    }

    static TextBlock Note(string text) => new() { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap };

    static ComboBox Choice(double width = 190) => new() { MinWidth = width, HorizontalAlignment = HorizontalAlignment.Right };

    static Border Boxed(Control inside) => new() { Background = Field, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = inside };

    static DockPanel Row(string caption, Control control)
    {
        var row = new DockPanel { MinHeight = 34 };
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        row.Children.Add(new TextBlock { Text = caption, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        return row;
    }

    /// <summary>A caption with a box to type in under it.</summary>
    static StackPanel Stacked(string caption, Control control) =>
        new() { Spacing = 4, Children = { new TextBlock { Text = caption, Foreground = Ink }, control } };

    static Button Press(string text, Action pressed)
    {
        var button = new Button { Content = text, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => pressed();
        return button;
    }

    static WrapPanel Buttons(params Button[] buttons)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, LineSpacing = 8 };
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }
}
