using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using DeskDancer.Reminders;
using DeskDancer.Sounds;

namespace DeskDancer.Droid;

/// <summary>
/// The Reminders screen: the phone's side of the desktop's Reminders window. Reminders on or
/// off; what is due now, with Done and "In 10 min"; a form for a new timer ("in 25 minutes",
/// once or again and again) or a date (a day and a time, once or repeating), with its colour
/// and its sound; the reminders there are, each with a switch and Remove; and the options:
/// how long "remind me again" waits, the usual sound, sounds on or off, and what the mate does
/// to catch the eye. The calendars (.ics files and web addresses) are the desktop's alone.
/// <para>
/// Where Android would keep a reminder from being seen or heard on time it says so, with a
/// button that asks: leave to show notifications (Android 13 and later asks the user), and
/// leave to set exact alarms (Android 12 and later; without it a reminder can be a few minutes
/// late while the mate is not on the screen). See <see cref="PhoneReminders"/> for how a
/// reminder is said.
/// </para>
/// </summary>
[Activity(Name = "io.github.friendlyuser.deskdancer.RemindersActivity", Label = "Reminders", Exported = false,
          LaunchMode = LaunchMode.SingleTop)]
public sealed class RemindersActivity : Activity
{
    const int AskNotifications = 2;

    TextView _status = null!, _notifyNote = null!, _exactNote = null!, _formNote = null!;
    CheckBox _on = null!, _again = null!, _sounds = null!;
    Button _allowNotify = null!, _allowExact = null!, _dateButton = null!, _timeButton = null!;
    LinearLayout _dueList = null!, _list = null!, _timerPanel = null!, _datePanel = null!, _swatches = null!;
    TextView _dueTitle = null!;
    EditText _title = null!, _minutes = null!;
    RadioButton _isTimer = null!;
    Spinner _repeat = null!, _sound = null!, _snooze = null!, _usual = null!, _alert = null!;
    string _formColour = "";
    long _formDay;
    int _formMinute;
    bool _filling;
    readonly List<(string Key, string Name)> _soundChoices = [];
    static readonly (string Key, string Name)[] AlertChoices =
    [
        (ReminderBook.AlertHop, "Hops"),
        (ReminderBook.AlertDance, "Dances"),
        (ReminderBook.AlertAction, "Does one of its actions"),
    ];

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // (A process started by a reminder's notification has not read the characters yet.)
        Stage.EnsureReady(this);
        SetContentView(BuildUi());
        StartForm();
    }

    protected override void OnResume()
    {
        base.OnResume();
        PhoneReminders.Changed += Fill;
        PhoneReminders.Check(this);
        Fill();
    }

    protected override void OnPause()
    {
        PhoneReminders.Changed -= Fill;
        base.OnPause();
    }

    ReminderBook Book => PhoneReminders.Book;

    int Dp(double v) => (int)Math.Round(v * Resources!.DisplayMetrics!.Density);

    View BuildUi()
    {
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetPadding(Dp(24), Dp(32), Dp(24), Dp(24));

        TextView Text(string text, float size, ViewGroup? into = null)
        {
            var view = new TextView(this) { Text = text };
            view.SetTextSize(Android.Util.ComplexUnitType.Sp, size);
            view.SetPadding(0, Dp(8), 0, Dp(8));
            (into ?? column).AddView(view);
            return view;
        }
        Button Action(string text, Action onClick, ViewGroup? into = null)
        {
            var button = new Button(this) { Text = text };
            button.Click += (_, _) => onClick();
            (into ?? column).AddView(button);
            return button;
        }
        Spinner Choice(string label, IEnumerable<string> names, Action<int> chosen, ViewGroup? into = null)
        {
            Text(label, 14, into);
            var spinner = new Spinner(this);
            var adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem, names.ToList());
            adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
            spinner.Adapter = adapter;
            spinner.ItemSelected += (_, e) =>
            {
                if (!_filling) chosen(e.Position);
            };
            (into ?? column).AddView(spinner);
            return spinner;
        }

        Text("Reminders", 28);
        _status = Text("", 16);
        _on = new CheckBox(this) { Text = "Remind me: a timer or a date is said when it comes up" };
        _on.CheckedChange += (_, e) =>
        {
            if (_filling) return;
            Stage.Settings.Reminders = e.IsChecked;
            Stage.Settings.Save();
            Android.Util.Log.Info(MateOverlay.Tag, $"reminders switched {(e.IsChecked ? "on" : "off")}");
            PhoneReminders.Check(this);
            Fill();
        };
        column.AddView(_on);

        _notifyNote = Text("Android does not show DeskDancer's notifications, so a reminder is only seen while your " +
                           "mate is on the screen.", 14);
        _allowNotify = Action("Allow notifications", AllowNotifications);
        _exactNote = Text("Android may be a few minutes late with a reminder while your mate is not on the screen. " +
                          "Let DeskDancer set alarms to have reminders on time.", 14);
        _allowExact = Action("Allow alarms", AllowExact);

        _dueTitle = Text("Due now", 20);
        _dueList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.AddView(_dueList);

        // ---- A new reminder ----
        Text("New reminder", 20);
        _title = new EditText(this) { Hint = "What to remind you of, like \"Stand up and stretch\"" };
        _title.SetSingleLine(true);
        _title.SetFilters([new InputFilterLengthFilter(ReminderBook.MostTitle)]);
        column.AddView(_title);

        var kind = new RadioGroup(this) { Orientation = Orientation.Vertical };
        _isTimer = new RadioButton(this) { Text = "In a number of minutes (a timer)", Id = View.GenerateViewId() };
        var isDate = new RadioButton(this) { Text = "On a day, at a time", Id = View.GenerateViewId() };
        kind.AddView(_isTimer);
        kind.AddView(isDate);
        kind.CheckedChange += (_, _) => ShowKind();
        column.AddView(kind);

        _timerPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        Text("Minutes", 14, _timerPanel);
        _minutes = new EditText(this) { Text = "25", InputType = InputTypes.ClassNumber };
        _minutes.SetFilters([new InputFilterLengthFilter(5)]);
        _timerPanel.AddView(_minutes);
        _again = new CheckBox(this) { Text = "Again and again: start counting again once it is answered" };
        _timerPanel.AddView(_again);
        column.AddView(_timerPanel);

        _datePanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var when = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _dateButton = Action("", PickDate, when);
        _timeButton = Action("", PickTime, when);
        _datePanel.AddView(when);
        _repeat = Choice("Repeats", ReminderBook.Repeats.Select(ReminderWords.RepeatName), _ => { }, _datePanel);
        column.AddView(_datePanel);

        Text("Colour", 14);
        _swatches = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        column.AddView(new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false }.Also(scroll => scroll.AddView(_swatches)));

        _sound = Choice("Sound", [], _ => { });

        Action("Add the reminder", AddFromForm);
        _formNote = Text("", 14);

        // ---- What there is ----
        Text("Your reminders", 20);
        _list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.AddView(_list);

        // ---- Options ----
        Text("Options", 20);
        // (A spinner says what is selected when it is laid out, after it was filled in: only a
        // real change is taken.)
        _snooze = Choice("\"In a few minutes\" waits", ReminderBook.Snoozes.Select(m => ReminderWords.Length(m)), i =>
        {
            if (ReminderBook.Snoozes[i] == Book.SnoozeMinutes) return;
            Book.SetOptions(snooze: ReminderBook.Snoozes[i]);
            Book.Save();
            PhoneReminders.Check(this);
        });
        _usual = Choice("The usual sound", SoundLibrary.BuiltIn.Select(s => s.Name).Append("No sound"), i =>
        {
            string usual = i < SoundLibrary.BuiltIn.Length ? SoundLibrary.BuiltIn[i].Id : SoundLibrary.None;
            if (usual == SoundLibrary.CleanUsual(Stage.Settings.ReminderSound)) return;
            Stage.Settings.ReminderSound = usual;
            Stage.Settings.Save();
            FillSoundChoices();
        });
        _sounds = new CheckBox(this) { Text = "Play sounds (Android's notification volume is the one that counts)" };
        _sounds.CheckedChange += (_, e) =>
        {
            if (_filling) return;
            Stage.Settings.Sounds = e.IsChecked;
            Stage.Settings.Save();
        };
        column.AddView(_sounds);
        _alert = Choice("When a reminder comes up, your mate", AlertChoices.Select(c => c.Name), i =>
        {
            if (AlertChoices[i].Key == Book.Alert) return;
            Book.SetOptions(alert: AlertChoices[i].Key);
            Book.Save();
        });
        Text("Android's own settings for DeskDancer's notifications can change each sound, or switch one kind off.", 13);
        Action("Android's notification settings", () =>
        {
            var intent = new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(Android.Provider.Settings.ExtraAppPackage, PackageName);
            try { StartActivity(intent); }
            catch (ActivityNotFoundException) { Toast.MakeText(this, "This phone has no such settings page.", ToastLength.Short)!.Show(); }
        });

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(column);
        return scroll;
    }

    // ---- Filling in ----

    /// <summary>Fills in everything from the book and the settings as they are now.</summary>
    void Fill()
    {
        if (IsDestroyed) return;
        _filling = true;
        long now = PhoneReminders.Now();
        bool on = Stage.Settings.Reminders;
        _on.Checked = on;
        var next = Book.Upcoming(now, 30, 1).FirstOrDefault();
        _status.Text = !on ? "Reminders are off: nothing is said until you switch them back on."
            : Book.Reminders.Count == 0 ? "No reminders yet. Add one below."
            : next == null ? $"Reminders: {Book.Reminders.Count}. Nothing comes up in the next 30 days."
            : $"Reminders: {Book.Reminders.Count}. Next: {ReminderWords.Title(next)}, {ReminderWords.When(next, now)}.";

        bool notify = PhoneReminders.NotificationsAllowed(this), exact = PhoneReminders.ExactAllowed(this);
        _notifyNote.Visibility = _allowNotify.Visibility = on && !notify ? ViewStates.Visible : ViewStates.Gone;
        _exactNote.Visibility = _allowExact.Visibility = on && !exact ? ViewStates.Visible : ViewStates.Gone;

        FillDue(now);
        FillList(now);
        FillSwatches();
        FillSoundChoices();
        _snooze.SetSelection(Math.Max(0, Array.IndexOf(ReminderBook.Snoozes, Book.SnoozeMinutes)));
        int usual = Array.FindIndex(SoundLibrary.BuiltIn, s => s.Id == SoundLibrary.CleanUsual(Stage.Settings.ReminderSound));
        _usual.SetSelection(SoundLibrary.CleanUsual(Stage.Settings.ReminderSound) == SoundLibrary.None ? SoundLibrary.BuiltIn.Length : Math.Max(0, usual));
        _sounds.Checked = Stage.Settings.Sounds;
        _alert.SetSelection(Math.Max(0, Array.FindIndex(AlertChoices, c => c.Key == Book.Alert)));
        _filling = false;
    }

    /// <summary>A coloured strip for a reminder's colour, at the start of a row.</summary>
    View Strip(string colour)
    {
        var strip = new View(this);
        strip.SetBackgroundColor(new Android.Graphics.Color(PhoneReminders.ColourOf(colour)));
        var place = new LinearLayout.LayoutParams(Dp(6), ViewGroup.LayoutParams.MatchParent);
        place.SetMargins(0, Dp(4), Dp(10), Dp(4));
        strip.LayoutParameters = place;
        return strip;
    }

    LinearLayout Row(string colour, string title, string line, out LinearLayout words)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding(0, Dp(6), 0, Dp(6));
        row.AddView(Strip(colour));
        words = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var first = new TextView(this) { Text = title };
        first.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
        first.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
        words.AddView(first);
        var second = new TextView(this) { Text = line };
        second.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
        words.AddView(second);
        row.AddView(words, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        return row;
    }

    void FillDue(long now)
    {
        _dueList.RemoveAllViews();
        var due = Stage.Settings.Reminders ? PhoneReminders.Due : [];
        _dueTitle.Visibility = due.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        foreach (var what in due)
        {
            var row = Row(Book.ColourOf(what), ReminderWords.Title(what), ReminderWords.NoteLine(what, now), out var words);
            var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            string key = what.Key;
            var done = new Button(this) { Text = "Done" };
            done.Click += (_, _) => PhoneReminders.Answer(this, key, "done", "screen");
            buttons.AddView(done);
            var snooze = new Button(this) { Text = $"In {Book.SnoozeMinutes} min" };
            snooze.Click += (_, _) => PhoneReminders.Answer(this, key, "snooze", "screen");
            buttons.AddView(snooze);
            if (what.Link != "")
            {
                var open = new Button(this) { Text = "Open the link" };
                open.Click += (_, _) => PhoneReminders.Answer(this, key, "open", "screen");
                buttons.AddView(open);
            }
            words.AddView(buttons);
            _dueList.AddView(row);
        }
    }

    void FillList(long now)
    {
        _list.RemoveAllViews();
        if (Book.Reminders.Count == 0)
        {
            _list.AddView(new TextView(this) { Text = "None yet." });
            return;
        }
        foreach (var reminder in Book.Reminders)
        {
            var row = Row(reminder.Colour, reminder.Title, ReminderWords.Summary(reminder, now, Book)
                + (reminder.Sound == SoundLibrary.Usual ? "" : $" · {SoundLibrary.NameOf(PhoneReminders.Playable(reminder.Sound))}"), out var words);
            string id = reminder.Id;
            var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            var on = new CheckBox(this) { Text = "On", Checked = reminder.On };
            on.CheckedChange += (_, e) =>
            {
                if (_filling) return;
                Book.SetOn(id, e.IsChecked, PhoneReminders.Now());
                PhoneReminders.Check(this);
                Fill();
            };
            buttons.AddView(on);
            var remove = new Button(this) { Text = "Remove" };
            remove.Click += (_, _) => Remove(id);
            buttons.AddView(remove);
            words.AddView(buttons);
            _list.AddView(row);
        }
    }

    void Remove(string id)
    {
        if (Book.Find(id) is not { } reminder) return;
        new AlertDialog.Builder(this)
            .SetMessage($"Remove \"{reminder.Title}\"?")!
            .SetPositiveButton("Remove", (_, _) =>
            {
                Book.Remove(id);
                Android.Util.Log.Info(MateOverlay.Tag, "reminder removed");
                PhoneReminders.Check(this);
                Fill();
            })!
            .SetNegativeButton("Keep it", (_, _) => { })!
            .Show();
    }

    // ---- The form ----

    /// <summary>A fresh form: a timer of 25 minutes; for a date, the next whole hour.</summary>
    void StartForm()
    {
        _isTimer.Checked = true;
        long now = PhoneReminders.Now();
        long hour = (now / 3600 + 1) * 3600;
        _formDay = IcsReader.DayOf(hour);
        _formMinute = (int)((hour - _formDay * IcsReader.Day) / 60);
        _formColour = "";
        ShowKind();
        ShowWhen();
    }

    void ShowKind()
    {
        bool timer = _isTimer.Checked;
        _timerPanel.Visibility = timer ? ViewStates.Visible : ViewStates.Gone;
        _datePanel.Visibility = timer ? ViewStates.Gone : ViewStates.Visible;
    }

    void ShowWhen()
    {
        _dateButton.Text = ReminderWords.Date(_formDay * IcsReader.Day, withYear: true);
        _timeButton.Text = ReminderWords.Clock(_formDay * IcsReader.Day + _formMinute * 60L);
    }

    void PickDate()
    {
        var (year, month, day) = IcsReader.DateOfDay(_formDay);
        new DatePickerDialog(this, (_, e) =>
        {
            _formDay = IcsReader.DayNumber(e.Year, e.Month + 1, e.DayOfMonth);
            ShowWhen();
        }, year, month - 1, day).Show();
    }

    void PickTime()
    {
        new TimePickerDialog(this, (_, e) =>
        {
            _formMinute = e.HourOfDay * 60 + e.Minute;
            ShowWhen();
        }, _formMinute / 60, _formMinute % 60, Android.Text.Format.DateFormat.Is24HourFormat(this)).Show();
    }

    /// <summary>A round button for each of the eight colours, the one chosen ringed.</summary>
    void FillSwatches()
    {
        _swatches.RemoveAllViews();
        foreach (var (id, name, hex) in ReminderColours.All)
        {
            string key = id == ReminderColours.All[0].Id ? "" : id;
            var swatch = new View(this) { ContentDescription = name, Clickable = true };
            var round = new GradientDrawable();
            round.SetShape(ShapeType.Oval);
            round.SetColor(Android.Graphics.Color.ParseColor(hex));
            if (key == _formColour) round.SetStroke(Dp(3), Android.Graphics.Color.ParseColor("#202020"));
            swatch.Background = round;
            swatch.Click += (_, _) =>
            {
                _formColour = key;
                FillSwatches();
            };
            var place = new LinearLayout.LayoutParams(Dp(36), Dp(36));
            place.SetMargins(0, Dp(4), Dp(10), Dp(4));
            _swatches.AddView(swatch, place);
        }
    }

    /// <summary>The sounds a reminder can have on the phone: the usual one, those that come with DeskDancer, and none.</summary>
    void FillSoundChoices()
    {
        int was = Math.Max(0, _sound.SelectedItemPosition);
        _soundChoices.Clear();
        _soundChoices.Add((SoundLibrary.Usual, $"The usual sound ({SoundLibrary.NameOf(SoundLibrary.CleanUsual(Stage.Settings.ReminderSound))})"));
        foreach (var (id, name) in SoundLibrary.BuiltIn) _soundChoices.Add((id, name));
        _soundChoices.Add((SoundLibrary.None, "No sound"));
        var adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem, _soundChoices.Select(c => c.Name).ToList());
        adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _sound.Adapter = adapter;
        _sound.SetSelection(Math.Min(was, _soundChoices.Count - 1));
    }

    void AddFromForm()
    {
        long now = PhoneReminders.Now();
        string title = _title.Text ?? "";
        string sound = _soundChoices.Count > 0 ? _soundChoices[Math.Max(0, _sound.SelectedItemPosition)].Key : SoundLibrary.Usual;
        string problem;
        if (_isTimer.Checked)
        {
            int minutes = int.TryParse(_minutes.Text, out int typed) ? typed : 0;
            problem = Book.AddTimer(title, minutes, _again.Checked, now, sound: sound, colour: _formColour).Problem;
        }
        else
        {
            long when = _formDay * IcsReader.Day + _formMinute * 60L;
            problem = Book.AddDate(title, when, ReminderBook.Repeats[Math.Max(0, _repeat.SelectedItemPosition)], now,
                sound: sound, colour: _formColour).Problem;
        }
        if (problem != "")
        {
            _formNote.Text = ReminderWords.Problem(problem);
            return;
        }
        Android.Util.Log.Info(MateOverlay.Tag, $"reminder added ({(_isTimer.Checked ? "timer" : "date")})");
        _formNote.Text = $"Added \"{ReminderBook.Line(title, ReminderBook.MostTitle)}\".";
        _title.Text = "";
        PhoneReminders.Check(this);
        Fill();
    }

    // ---- Android's leave ----

    void AllowNotifications()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions([Manifest.Permission.PostNotifications], AskNotifications);
            return;
        }
        var intent = new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
            .PutExtra(Android.Provider.Settings.ExtraAppPackage, PackageName);
        try { StartActivity(intent); }
        catch (ActivityNotFoundException) { Toast.MakeText(this, "Allow DeskDancer's notifications in Android's settings.", ToastLength.Long)!.Show(); }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        // Asked once and refused, Android does not ask again: its settings page is then the way.
        if (requestCode == AskNotifications && grantResults.Length > 0 && grantResults[0] != Permission.Granted
            && !ShouldShowRequestPermissionRationale(Manifest.Permission.PostNotifications))
        {
            var intent = new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(Android.Provider.Settings.ExtraAppPackage, PackageName);
            try { StartActivity(intent); } catch (ActivityNotFoundException) { }
        }
        Fill();
    }

    void AllowExact()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31)) return;
        try
        {
            StartActivity(new Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm,
                Android.Net.Uri.Parse("package:" + PackageName)));
        }
        catch (ActivityNotFoundException)
        {
            Toast.MakeText(this, "Allow DeskDancer to set alarms in Android's settings.", ToastLength.Long)!.Show();
        }
    }
}

static class ViewExtensions
{
    /// <summary>Does something to a view and hands it back, for building a screen in one go.</summary>
    public static T Also<T>(this T view, Action<T> action)
    {
        action(view);
        return view;
    }
}
