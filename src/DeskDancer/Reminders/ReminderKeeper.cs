using Avalonia.Threading;
using DeskDancer.Ui;

namespace DeskDancer.Reminders;

/// <summary>
/// REMINDERS: when a timer runs out or a date comes up, a mate catches the eye (with a hop,
/// unless the user chose a dance or an action for it), holds up a note saying what it is, and
/// waits for an answer.
/// <para>
/// What there is to be reminded of is kept in the <see cref="ReminderBook"/>
/// (<see cref="Book"/>): the user's own timers and dates, and the events of the calendars
/// (.ics files) they added. The keeper looks at it once a second (<see cref="Tick"/>) and
/// shows what is due, one thing at a time, in a <see cref="ReminderNote"/> above a mate. The
/// note stays until it is answered (<see cref="Answer(string)"/>): done, again in a few minutes, open
/// the link, or switch reminders off.
/// </para>
/// <para>
/// When a note opens: only when reminders are switched on (<see cref="Settings.Reminders"/>;
/// they are switched off from a mate's menu, the Settings window, the Reminders window, or the
/// note itself); something is due (see <see cref="ReminderBook.Due"/> for what is, and what is
/// too old); and no other note is open: the next one opens when this one is answered. (A
/// note whose reminder or calendar is removed or switched off meanwhile is put away.) A link
/// is only ever opened when the user presses "Open the link", and only a web address (http or
/// https): a calendar file from elsewhere cannot start a program.
/// </para>
/// <para>
/// Which mate, and what it does: the first mate out, with a hop, unless the user chose
/// otherwise on the Reminders window (<see cref="ReminderBook.Teller"/> and
/// <see cref="ReminderBook.Alert"/>; see <see cref="Teller"/>, <see cref="TellerChoices"/> and
/// <see cref="AlertChoices"/>). The mate does it when the note opens. A dance or an action
/// that was chosen it then does again and again, starting afresh each time it is done, until
/// the note is answered; the hop it does again every <see cref="NudgeSeconds"/>, as does a
/// mate that cannot do what was chosen (it hops instead).
/// </para>
/// <para>
/// What is heard: when the note opens, its sound is played (the reminder's or the calendar's
/// own, <see cref="ReminderBook.SoundOf"/>, or the usual one), and again every
/// <see cref="NudgeSeconds"/> while the note is left unanswered, <see cref="MostSounds"/>
/// times in all for one note, whatever the mate does meanwhile. A note that only moves to
/// another mate is the same note still. The sound stops when the note is answered or put
/// away. Nothing is heard while sounds are switched off (<see cref="Settings.Sounds"/>), with
/// the volume at nothing, or for a reminder whose sound is "none"; see <see cref="App.PlaySound"/>.
/// The note's edge is the reminder's or the calendar's colour (<see cref="ReminderBook.ColourOf"/>).
/// </para>
/// <para>
/// Calendars from the web are fetched again every <see cref="RefreshSeconds"/>, and a
/// calendar file that changed on disk is read again when the program starts.
/// </para>
/// </summary>
public sealed class ReminderKeeper
{
    /// <summary>The note opened or closed, or what is waiting changed.</summary>
    public event Action? NoteChanged;

    /// <summary>
    /// How often, at the least, the book is asked what is due, in seconds. (It is asked at
    /// once when the book changes, and at the moment the next thing is known to be due.)
    /// </summary>
    public const long LookSeconds = 30;
    /// <summary>How often a calendar from the web is fetched again, and how long after a fetch that failed it is tried again, in seconds.</summary>
    public const long RefreshSeconds = 6 * 3600, RetrySeconds = 30 * 60;
    /// <summary>How often the computer's time zone is looked at again, in seconds.</summary>
    public const long ZoneSeconds = 300;
    /// <summary>
    /// How often the mate hops again while its note is left unanswered, in seconds. (A dance
    /// or an action that was chosen is not left that long: see <see cref="Repeats"/>.)
    /// </summary>
    public const long NudgeSeconds = 180;
    /// <summary>
    /// The most times the sound of one note is played: when it opens, and then every
    /// <see cref="NudgeSeconds"/> while it is left unanswered.
    /// </summary>
    public const int MostSounds = 5;

    readonly App _app;
    /// <summary>What there is to be reminded of.</summary>
    public ReminderBook Book { get; }
    /// <summary>What the note that is open is about (one of <see cref="ReminderBook.Due"/>); null when none is.</summary>
    public Occurrence? Showing { get; private set; }
    /// <summary>The note that is open, or null, and the mate holding it.</summary>
    public ReminderNote? Note { get; private set; }
    public MateWindow? Holder { get; private set; }
    /// <summary>What the mate holding the note last did to catch the eye: "hop", "dance" or "action"; "" before the first note.</summary>
    public string LastAlert { get; private set; } = "";
    /// <summary>How many times the mate has been asked to catch the eye for the note that is open (see <see cref="Repeats"/>).</summary>
    public int TimesAsked { get; private set; }
    /// <summary>
    /// How many times the sound of the note that is open has come round (at most
    /// <see cref="MostSounds"/>): heard or not, since none is heard while sounds are off.
    /// </summary>
    public int SoundTimes { get; private set; }
    /// <summary>For the checks: called instead of fetching from the web, with the address; answers with the problem ("" for none) and the text.</summary>
    public Func<string, Task<(string Problem, string Text)>>? Fetcher;
    /// <summary>For the checks: called with the link instead of opening it in the browser.</summary>
    public Action<string>? Opener;

    List<Occurrence> _due = [];
    /// <summary>The character the holder was when its note opened: the note names it.</summary>
    string _holderIs = "";
    int _seenVersion = -1;
    long _lookAt, _nudgeAt;
    /// <summary>The note (by what it is about) whose sound is being counted, and when its sound next comes round.</summary>
    string _soundFor = "";
    long _soundAt;
    /// <summary>What the holder was last asked to do for its note, and whether it turned out it cannot (it hopped, though it was on the floor).</summary>
    string _asked = "";
    bool _cannot;
    /// <summary>The book goes by the computer's own time zone (not one a test gave it), so a change to it is followed.</summary>
    readonly bool _followsZone;
    long _zoneLookAt;
    bool _wasOn;
    readonly HashSet<string> _fetching = [];
    readonly Dictionary<string, long> _tried = [];     // calendar id -> when it was last fetched or tried (UTC)
    DispatcherTimer? _timer;
    static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = ReminderBook.MostFileBytes };

    /// <summary>
    /// Opens the saved book, or, for a throwaway run that must not touch it, an empty one
    /// that is never written. The calendars' files are read in the background: a big one
    /// takes a moment.
    /// </summary>
    public ReminderKeeper(App app, bool persist)
    {
        _app = app;
        Book = persist ? ReminderBook.Load(readCalendars: false) : new ReminderBook { Persist = false };
        _followsZone = persist;
        foreach (var calendar in Book.Calendars.ToList()) _ = ReadInBackground(calendar.Id);
    }

    async Task ReadInBackground(string id)
    {
        try
        {
            string text = Book.CalendarText(id);
            var read = await Task.Run(() => IcsReader.Read(text));
            if (Book.FindCalendar(id) is not { } calendar) return;
            Book.TakeRead(calendar, read);
            // A calendar file that changed since it was read (the user saved it again from
            // their calendar app) is read again.
            if (!calendar.FromWeb && File.Exists(calendar.Source) && StampOf(calendar.Source) != calendar.Stamp) await ReadAgain(id);
        }
        catch (Exception ex)
        {
            Log.Error("Could not read a calendar", ex);
        }
    }

    static long StampOf(string path) => new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds();

    /// <summary>Starts looking at the book once a second.</summary>
    public void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                Log.Error("Looking at the reminders failed", ex);
            }
        };
        _timer.Start();
    }

    /// <summary>True while reminders are switched on.</summary>
    public bool IsOn => _app.Settings.Reminders;

    /// <summary>Switches every reminder on or off, and remembers it.</summary>
    public void SetOn(bool on)
    {
        if (_app.Settings.Reminders == on) return;
        _app.Settings.Reminders = on;
        _app.Settings.Save();
        Tick();
        _app.SettingsWindow?.Refresh();
        NoteChanged?.Invoke();
    }

    /// <summary>How many things are due and not answered yet (the one on the note among them).</summary>
    public int Waiting => _due.Count;

    /// <summary>
    /// Looks at what is due at <paramref name="atTime"/> (now, when left out), and shows it.
    /// Called once a second; the checks call it by hand.
    /// </summary>
    public void Tick(long atTime = -1)
    {
        if (atTime < 0)
        {
            long utc = ReminderBook.UtcNow();
            if (_followsZone && utc >= _zoneLookAt)
            {
                // .NET reads the computer's time zone once and keeps it. A mate can be left on
                // the desktop for weeks, and the computer taken to another zone meanwhile.
                _zoneLookAt = utc + ZoneSeconds;
                try
                {
                    TimeZoneInfo.ClearCachedData();
                    Book.UseZone(TimeZoneInfo.Local);
                }
                catch (Exception ex)
                {
                    Log.Error("Could not read the computer's time zone", ex);
                }
            }
            Book.ClockBias = Book.Bias(utc);
        }
        long now = atTime >= 0 ? atTime : Book.Now();
        bool on = IsOn;
        if (on != _wasOn)
        {
            _wasOn = on;
            if (on)
            {
                // (Just started, or switched on again: a new start for the timers that repeat.)
                Book.Wake(now);
                _seenVersion = -1;
            }
            else
            {
                _due = [];
                CloseNote();
            }
        }
        if (!on) return;
        FetchWhatIsOld(now - Book.ClockBias);
        if (Showing != null)
        {
            if (!Book.StillWanted(Showing))
            {
                // What the note is about was removed or switched off meanwhile: nothing to answer.
                CloseNote();
                _seenVersion = -1;
            }
            else if (Holder != null && Holder == Teller() && Holder.Character.Id == _holderIs)
            {
                // Left unanswered: a dance or an action that was chosen is done again as soon as
                // the mate is through with it; a hop every few minutes (the user may be away).
                if (Repeats ? !Holder.Brain.CatchingTheEye && !Holder.Brain.InHandOrAir : now >= _nudgeAt) CatchTheEye(Holder, now);
                // (Its colour may have been changed meanwhile, on the Reminders window.)
                Note?.SetColour(Book.ColourOf(Showing));
                if (now >= _soundAt) PlaySound(Showing, now);
                return;
            }
            // The mate holding the note was removed or became another character, or another
            // mate was chosen to hold the notes: the note comes back with the one that holds them now.
            else CloseNote(moving: true);
        }
        if (Book.Version != _seenVersion || now >= _lookAt)
        {
            _seenVersion = Book.Version;
            _due = Book.Due(now);
            long next = Book.NextDue(now, LookSeconds);
            _lookAt = next >= 0 ? next : now + LookSeconds;
        }
        if (_due.Count > 0 && Teller() is { } mate) OpenNote(_due[0], mate, now);
    }

    // ---- Which mate, and what it does ----

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The mate that holds up the notes: the first one out that is the character the user
    /// chose (<see cref="ReminderBook.Teller"/>), and the first mate out when none was chosen
    /// or that character is not out. Null with no mate out.
    /// </summary>
    public MateWindow? Teller() =>
        (Book.Teller == "" ? null : _app.Mates.FirstOrDefault(mate => Same(mate.Character.Id, Book.Teller))) ?? _app.Mates.FirstOrDefault();

    /// <summary>
    /// The mates to choose from, as the Reminders window lists them: "" for the first mate
    /// out (what a new book has), then each character that is out, once, by its id and name;
    /// and the character that was chosen, when it is not out just now.
    /// </summary>
    public List<(string Id, string Name)> TellerChoices()
    {
        var choices = new List<(string Id, string Name)> { ("", "The first mate out") };
        foreach (var mate in _app.Mates)
            if (!choices.Any(choice => Same(choice.Id, mate.Character.Id))) choices.Add((mate.Character.Id, mate.Character.DisplayName));
        if (!choices.Any(choice => Same(choice.Id, Book.Teller)))
        {
            string name = _app.Library.Available.FirstOrDefault(known => Same(known.Id, Book.Teller))?.Name ?? Book.Teller;
            choices.Add((Book.Teller, $"{name} (not out just now)"));
        }
        return choices;
    }

    /// <summary>
    /// What the mate can do to catch the eye, as the Reminders window lists it, each with the
    /// word it is saved as: a hop (what a new book has), a dance picked at random, one of its
    /// own actions (if it has any), and then each action and each dance of the mate that
    /// holds the notes, by name. What was chosen is always among them, even when this mate
    /// cannot do it (it hops instead).
    /// </summary>
    public List<(string Key, string Name)> AlertChoices()
    {
        var choices = new List<(string Key, string Name)> { (ReminderBook.AlertHop, "A little hop"), (ReminderBook.AlertDance, "A dance, picked at random") };
        if (Teller() is { } mate)
        {
            if (mate.Brain.AllActions().Count > 0) choices.Add((ReminderBook.AlertAction, "One of its own actions"));
            foreach (var action in mate.Brain.AllActions()) choices.Add((mate.Brain.KeyOf(action), $"Action: {action.Name}"));
            foreach (var move in mate.Brain.AllMoves()) choices.Add((mate.Brain.KeyOf(move), $"Dance: {move.Name}"));
        }
        if (!choices.Any(choice => Same(choice.Key, Book.Alert)))
            choices.Add((Book.Alert, Book.Alert == ReminderBook.AlertAction ? "One of its own actions (it has none: a hop instead)" : "Another mate's own (a hop instead)"));
        return choices;
    }

    /// <summary>
    /// Has the mate that holds the notes do now what it does to catch the eye, as the
    /// Reminders window's "Show me" asks. Returns what it did ("hop", "dance" or "action"),
    /// or "" with no mate out.
    /// </summary>
    public string ShowAlert() => Teller() is { } mate ? LastAlert = mate.Brain.Alert(Book.Alert) : "";

    /// <summary>
    /// True while the mate holding the note does what was chosen over and over until the note
    /// is answered: a dance or an action was chosen (at random, or one by name), and the mate
    /// can do it. With a hop chosen, or a mate that can only hop, it is every
    /// <see cref="NudgeSeconds"/> instead.
    /// </summary>
    public bool Repeats => Showing != null && Book.Alert is not ("" or ReminderBook.AlertHop) && !(_cannot && _asked == Book.Alert);

    /// <summary>Has the mate holding the note do what was chosen, and notes whether it could.</summary>
    void CatchTheEye(MateWindow mate, long now)
    {
        // (In the hand or in the air every mate hops: that says nothing of what it can do.)
        bool couldTry = !mate.Brain.InHandOrAir;
        _nudgeAt = now + NudgeSeconds;
        _asked = Book.Alert;
        TimesAsked++;
        LastAlert = mate.Brain.Alert(Book.Alert);
        _cannot = couldTry && LastAlert == ReminderBook.AlertHop;
    }

    /// <summary>
    /// The sound of a note comes round: it is played, unless it has been often enough for this
    /// note (<see cref="MostSounds"/>), and comes round again in <see cref="NudgeSeconds"/>.
    /// </summary>
    void PlaySound(Occurrence what, long now)
    {
        _soundAt = now + NudgeSeconds;
        if (SoundTimes >= MostSounds) return;
        SoundTimes++;
        _app.PlaySound(Book.SoundOf(what));
    }

    // ---- The note ----

    void OpenNote(Occurrence what, MateWindow mate, long now)
    {
        CloseNote(tell: false, moving: true);
        Showing = what;
        Holder = mate;
        _holderIs = mate.Character.Id;
        Note = new ReminderNote(mate, Answer);
        Note.Fill(what, mate.Character.DisplayName, now, _due.Count - 1, Book.SnoozeMinutes, Book.ColourOf(what));
        // The note belongs to the window of the mate that holds it, so the system keeps it in
        // front of that window. The mate's window is far taller than the mate: it reaches up
        // past where the note floats, and while the mate hops or dances to catch the eye all
        // of it takes clicks. Left to itself the note could end up behind it, with the mate
        // drawn over the note and its buttons out of reach. (At rest the note is clear of the
        // part that takes clicks in any case: see ReminderNote.Place.)
        if (mate.IsVisible) Note.Show(mate);
        else Note.Show();
        TimesAsked = 0;
        CatchTheEye(mate, now);
        // A new note is heard at once. (One that only came back with another mate is the same
        // note: its sound goes on coming round as it did.)
        if (_soundFor != what.Key)
        {
            _soundFor = what.Key;
            SoundTimes = 0;
            PlaySound(what, now);
        }
        // (What it says is the user's own business: only the kind goes in the log.)
        Log.Info($"A reminder is showing ({what.Kind})");
        NoteChanged?.Invoke();
    }

    /// <summary>
    /// Puts the note away. With <paramref name="moving"/> it is about to come back, with the
    /// mate that holds the notes now: otherwise that is the end of the note, and of its sound.
    /// </summary>
    void CloseNote(bool tell = true, bool moving = false)
    {
        bool wasOpen = Showing != null;
        Showing = null;
        Holder = null;
        var note = Note;
        Note = null;
        note?.Close();
        if (!moving && _soundFor != "")
        {
            _soundFor = "";
            SoundTimes = 0;
            _app.StopSound();
        }
        if (wasOpen && tell) NoteChanged?.Invoke();
    }

    /// <summary>Closes the note without answering it, as when the program quits.</summary>
    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        CloseNote(tell: false);
    }

    /// <summary>
    /// The user's answer to the note that is open: "done", "snooze", "open" (opens the link,
    /// and is done) or "off" (switches every reminder off; this one comes back when they are
    /// on again).
    /// </summary>
    public void Answer(string what) => Answer(what, -1);

    /// <summary>The same, at <paramref name="atTime"/> (now, when below zero): the checks give the time.</summary>
    public void Answer(string what, long atTime)
    {
        if (Showing is not { } about) return;
        long now = atTime >= 0 ? atTime : Book.Now();
        CloseNote(tell: false);
        switch (what)
        {
            case "open":
                OpenLink(about.Link);
                Book.Done(about, now);
                break;
            case "done":
                Book.Done(about, now);
                break;
            case "snooze":
                Book.Snooze(about, now);
                break;
            case "off":
                SetOn(false);
                break;
            default:
                return;
        }
        _due = [];
        _seenVersion = -1;
        Log.Info($"A reminder was answered: {what}");
        NoteChanged?.Invoke();
        if (what != "off") Tick(atTime);    // (the next one that is waiting, straight away)
    }

    /// <summary>
    /// Opens a web address in the browser. Anything that is not one (http or https) is not
    /// opened. Returns true if it was handed to the system.
    /// </summary>
    public bool OpenLink(string link)
    {
        string safe = IcsReader.WebLink(link);
        if (safe == "" || safe != link.Trim() || !Uri.TryCreate(safe, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            return false;
        if (Opener != null)
        {
            Opener(safe);
            return true;
        }
        return _app.OpenPage(address.AbsoluteUri) == null;
    }

    // ---- Calendars ----

    /// <summary>
    /// Adds the calendar file at <paramref name="path"/> to the book. Returns what
    /// <see cref="ReminderBook.AddCalendar"/> does; the problem can also be "no_file".
    /// </summary>
    public (string Problem, string Id, int Events) AddFile(string path, long atTime = -1)
    {
        string text;
        long stamp;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return ("no_file", "", 0);
            if (file.Length > ReminderBook.MostFileBytes) return ("too_big", "", 0);
            text = File.ReadAllText(path);
            stamp = StampOf(path);
        }
        catch (Exception ex)
        {
            Log.Error("Could not read a calendar file", ex);
            return ("no_file", "", 0);
        }
        var result = Book.AddCalendar(text, Path.GetFileNameWithoutExtension(path), false, Path.GetFullPath(path), atTime >= 0 ? atTime : Book.Now());
        if (result.Problem == "" && Book.FindCalendar(result.Id) is { } calendar)
        {
            calendar.Stamp = stamp;
            Book.Save();
        }
        return result;
    }

    /// <summary>
    /// A web address a calendar can be fetched from, made from what the user typed
    /// ("webcal://" is what calendar apps call "https://"), or "" if it is not one.
    /// </summary>
    public static string WebAddress(string? typed)
    {
        string text = (typed ?? "").Trim();
        if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[9..];
        else if (text.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[10..];
        return text != "" && IcsReader.WebLink(text) == text && Uri.TryCreate(text, UriKind.Absolute, out _) ? text : "";
    }

    /// <summary>
    /// Fetches the calendar at the web address <paramref name="typed"/> and adds it to the
    /// book. The problem can also be "bad_address" or "not_fetched".
    /// </summary>
    public async Task<(string Problem, string Id, int Events)> AddWeb(string typed, long atTime = -1)
    {
        string address = WebAddress(typed);
        if (address == "") return ("bad_address", "", 0);
        var (problem, text) = await Fetch(address);
        if (problem != "") return (problem, "", 0);
        long now = atTime >= 0 ? atTime : Book.Now();
        var result = Book.AddCalendar(text, "Web calendar", true, address, now);
        if (result.Problem == "") _tried[result.Id] = now - Book.ClockBias;
        return result;
    }

    /// <summary>
    /// Reads a calendar again from where it came from: its file, or its web address. The
    /// problem can also be "no_calendar", "no_file" or "not_fetched".
    /// </summary>
    public async Task<(string Problem, string Id, int Events)> ReadAgain(string id, long atTime = -1)
    {
        if (Book.FindCalendar(id) is not { } calendar) return ("no_calendar", id, 0);
        long now = atTime >= 0 ? atTime : Book.Now();
        if (!calendar.FromWeb)
        {
            try
            {
                var file = new FileInfo(calendar.Source);
                if (!file.Exists) return ("no_file", id, calendar.Content.Events.Count);
                if (file.Length > ReminderBook.MostFileBytes) return ("too_big", id, calendar.Content.Events.Count);
                long stamp = StampOf(calendar.Source);
                var result = Book.ReadAgain(id, File.ReadAllText(calendar.Source), now);
                if (result.Problem == "")
                {
                    calendar.Stamp = stamp;
                    Book.Save();
                }
                return result;
            }
            catch (Exception ex)
            {
                Log.Error("Could not read a calendar file again", ex);
                return ("no_file", id, calendar.Content.Events.Count);
            }
        }
        if (!_fetching.Add(id)) return ("", id, calendar.Content.Events.Count);    // (it is being fetched already)
        _tried[id] = now - Book.ClockBias;
        (string Problem, string Id, int Events) fetched;
        try
        {
            var (problem, text) = await Fetch(calendar.Source);
            fetched = problem != "" ? (problem, id, 0) : Book.ReadAgain(id, text, now);
        }
        finally
        {
            _fetching.Remove(id);
        }
        if (fetched.Problem != "") Log.Info($"A calendar could not be read again ({fetched.Problem})");
        return fetched;
    }

    /// <summary>Fetches the calendars from the web that were last read long enough ago, one at a time.</summary>
    void FetchWhatIsOld(long utc)
    {
        if (_fetching.Count > 0) return;
        foreach (var calendar in Book.Calendars)
        {
            if (!calendar.FromWeb || !calendar.On) continue;
            if (utc - calendar.Read >= RefreshSeconds && utc - _tried.GetValueOrDefault(calendar.Id, -RefreshSeconds) >= RetrySeconds)
            {
                _ = ReadAgain(calendar.Id, utc + Book.ClockBias);
                return;
            }
        }
    }

    /// <summary>Fetches the text at a web address: the problem is "" or "not_fetched".</summary>
    async Task<(string Problem, string Text)> Fetch(string address)
    {
        if (Fetcher != null) return await Fetcher(address);
        try
        {
            using var response = await Web.GetAsync(address);
            if (!response.IsSuccessStatusCode) return ("not_fetched", "");
            return ("", await response.Content.ReadAsStringAsync());
        }
        catch (Exception ex)
        {
            // (The address can hold a private key, so it is kept out of the log.)
            Log.Info($"A calendar could not be fetched: {ex.GetType().Name}");
            return ("not_fetched", "");
        }
    }
}
