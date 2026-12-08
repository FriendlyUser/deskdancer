using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Media;
using DeskDancer.Reminders;
using DeskDancer.Sounds;
using AColor = Android.Graphics.Color;

namespace DeskDancer.Droid;

/// <summary>
/// REMINDERS ON THE PHONE: the desktop's reminder book (<see cref="ReminderBook"/>, the same
/// timers and dates, kept in reminders.json beside the settings), with Android's alarms and
/// notifications doing what the desktop's ReminderKeeper does.
/// <para>
/// <b>When something is due</b> (<see cref="Check"/>), Android puts up a notification for it,
/// with <b>Done</b> and <b>In 10 min</b> (the book's own "remind me again"), in the reminder's
/// colour and with its sound. While a mate is on the screen it also catches the eye and holds
/// up a note saying the same, with the same buttons (see <see cref="MateOverlay.ShowNote"/>).
/// Answering either answers both. A notification stays up until it is answered, or until its
/// reminder is removed or switched off.
/// </para>
/// <para>
/// <b>Waking up for it.</b> A phone does not keep an app running for it, so the book cannot be
/// looked at once a second as on the desktop. After every look, Android is asked to wake the
/// app when the next thing is due (<see cref="Plan"/>, an alarm that goes to
/// <see cref="ReminderAlarmReceiver"/>), and the alarm is set again when the phone starts, the
/// app is updated, or the clock or the time zone changes (<see cref="ReminderStartReceiver"/>).
/// The alarm is exact when Android lets DeskDancer set exact alarms (the Reminders screen asks
/// for that), and otherwise Android may be a few minutes late with it, later on a phone that has
/// lain idle. While the mate is on the screen its service also looks every half minute, and at
/// the moment the next thing is due (<see cref="MateService"/>), so a reminder is then on time.
/// </para>
/// <para>
/// <b>Sounds.</b> Android plays a notification's sound, and lets each kind of notification (a
/// channel) have one sound, which the user can change in Android's settings. So there is a
/// channel for each sound that comes with DeskDancer, and one with none (<see cref="SoundFor"/>).
/// The user's own sound files are the desktop's: on the phone a reminder that has one plays the
/// usual sound. With sounds switched off on the Reminders screen, every reminder is silent.
/// </para>
/// <para>
/// Everything here runs on the app's main thread (the activities, the service's handler and
/// the receivers all do), so the book needs no lock.
/// </para>
/// </summary>
public static class PhoneReminders
{
    public const string ActionCheck = "io.github.friendlyuser.deskdancer.REMINDERS";
    public const string ActionDone = "io.github.friendlyuser.deskdancer.REMINDER_DONE";
    public const string ActionSnooze = "io.github.friendlyuser.deskdancer.REMINDER_SNOOZE";
    public const string ExtraKey = "key";

    /// <summary>How far ahead the alarm looks for what comes next, in seconds.</summary>
    const long LookAhead = 8 * IcsReader.Day;
    /// <summary>How long a notification that was never answered stays up once nothing is due for it any more, in seconds.</summary>
    const long KeepShown = 2 * IcsReader.Day;
    const string ChannelGroup = "reminders";
    /// <summary>The notification numbers reminders use start here (the mate's own notification is 1).</summary>
    const int FirstId = 1000;

    static ReminderBook? _book;
    static string _told = "";

    /// <summary>What is due or the book changed: the Reminders screen fills itself in again.</summary>
    public static event Action? Changed;

    /// <summary>The user's reminders, read from reminders.json the first time they are asked for.</summary>
    public static ReminderBook Book => _book ??= ReminderBook.Load();

    /// <summary>What is due now and not answered, the longest overdue first, as of the last <see cref="Check"/>.</summary>
    public static List<Occurrence> Due { get; private set; } = [];

    /// <summary>The time on the phone's clock now, with the book's idea of the time zone brought up to date.</summary>
    public static long Now()
    {
        var book = Book;
        book.ClockBias = book.Bias(ReminderBook.UtcNow());
        return book.Now();
    }

    // What has a notification up: the key of each, and when it was due, kept so that one is not
    // put up twice (the app may have been closed and started again in between).
    static ISharedPreferences Shown(Context app) => app.GetSharedPreferences("reminders-shown", FileCreationMode.Private)!;

    /// <summary>
    /// Looks at what is due: puts up a notification for what has none yet, takes down the ones
    /// whose reminder has gone, has the mate on the screen hold up a note for the first of them,
    /// and asks Android to wake the app when the next thing is due. With reminders switched off
    /// it takes everything down and sets no alarm.
    /// </summary>
    public static void Check(Context context)
    {
        var app = context.ApplicationContext ?? context;
        var book = Book;
        long now = Now();
        var shown = Shown(app);
        var editor = shown.Edit()!;
        if (!Stage.Settings.Reminders)
        {
            Due = [];
            foreach (string key in shown.All!.Keys) Cancel(app, key);
            editor.Clear()!.Apply();
            CancelAlarm(app);
            MateService.Current?.ShowReminder(null, 0);
            Tell(book);
            return;
        }

        Due = book.Due(now);
        foreach (var what in Due)
            if (!shown.Contains(what.Key))
            {
                Notify(app, what, now);
                editor.PutString(what.Key, what.Due.ToString(System.Globalization.CultureInfo.InvariantCulture));
                // (What it says is the user's own business: only the kind goes in the log.)
                Android.Util.Log.Info(MateOverlay.Tag, $"reminder due ({what.Kind}): notification put up");
            }
        foreach (var (key, value) in shown.All!)
        {
            if (Due.Any(what => what.Key == key)) continue;
            string id = key.Contains('@') ? key[..key.IndexOf('@')] : key;
            bool wanted = book.Find(id) is { On: true } || book.FindCalendar(id) is { On: true };
            long.TryParse(value?.ToString(), out long due);
            if (wanted && due > now - KeepShown) continue;
            Cancel(app, key);
            editor.Remove(key);
        }
        editor.Apply();

        MateService.Current?.ShowReminder(Due.Count > 0 ? Due[0] : null, Due.Count - 1);
        Plan(app, now);
        Tell(book);
    }

    /// <summary>
    /// Tells the Reminders screen, and the mate's service (which works out again when to look
    /// next), when what is due or the book has changed since they were last told.
    /// </summary>
    static void Tell(ReminderBook book)
    {
        string state = $"{book.Version}|{Stage.Settings.Reminders}|{string.Join(",", Due.Select(what => what.Key))}";
        if (state == _told) return;
        _told = state;
        MateService.Current?.LookAgainSoon();
        Changed?.Invoke();
    }

    /// <summary>
    /// The user's answer to what is due with this key: "done", "snooze" (again in the book's few
    /// minutes), or "open" (opens its link, and is done). <paramref name="from"/> says where it
    /// was answered, for the log: "notification", "note" (the mate's) or "screen" (Reminders).
    /// </summary>
    public static void Answer(Context context, string key, string how, string from)
    {
        var app = context.ApplicationContext ?? context;
        var book = Book;
        long now = Now();
        var what = book.Due(now).FirstOrDefault(due => due.Key == key) ?? Overdue(app, key);
        if (what != null)
        {
            if (how == "open") OpenLink(app, what.Link);
            if (how == "snooze") book.Snooze(what, now);
            else book.Done(what, now);
        }
        Cancel(app, key);
        Shown(app).Edit()!.Remove(key)!.Apply();
        Android.Util.Log.Info(MateOverlay.Tag, $"reminder answered from the {from}: {how}{(what == null ? " (it was no longer due)" : "")}");
        Check(app);
    }

    /// <summary>
    /// What a notification that is still up was about, when the book no longer says it is due
    /// (a date that repeats, more than an hour gone): found again from when it was due.
    /// </summary>
    static Occurrence? Overdue(Context app, string key)
    {
        if (!long.TryParse(Shown(app).GetString(key, null), out long due)) return null;
        return Book.Occurrences(due - 60, due + 61).FirstOrDefault(what => what.Key == key);
    }

    /// <summary>Opens a reminder's link in the browser: only a web address (http or https), as on the desktop.</summary>
    static void OpenLink(Context app, string link)
    {
        string safe = IcsReader.WebLink(link);
        if (safe == "" || safe != link.Trim() || !Uri.TryCreate(safe, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            return;
        try
        {
            app.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address.AbsoluteUri)).AddFlags(ActivityFlags.NewTask));
        }
        catch (ActivityNotFoundException)
        {
            Android.Util.Log.Info(MateOverlay.Tag, "no app could open a reminder's link");
        }
    }

    // ---- The alarm ----

    static PendingIntent AlarmIntent(Context app) =>
        PendingIntent.GetBroadcast(app, 0, new Intent(app, typeof(ReminderAlarmReceiver)).SetAction(ActionCheck),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    /// <summary>True when Android lets DeskDancer set an alarm for the very minute (always before Android 12).</summary>
    public static bool ExactAllowed(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31)) return true;
        return context.GetSystemService(Context.AlarmService) is AlarmManager alarms && alarms.CanScheduleExactAlarms();
    }

    /// <summary>Asks Android to wake the app when the next thing is due, looking <see cref="LookAhead"/> ahead; none if nothing is.</summary>
    static void Plan(Context app, long now)
    {
        if (app.GetSystemService(Context.AlarmService) is not AlarmManager alarms) return;
        var book = Book;
        long next = book.NextDue(now, LookAhead);
        if (next < 0)
        {
            alarms.Cancel(AlarmIntent(app));
            return;
        }
        // The book's times are as the phone's clock shows them; Android's are in UTC.
        long utc = next - book.Bias(next - book.ClockBias);
        long millis = utc * 1000;
        bool exact = ExactAllowed(app);
        try
        {
            if (exact) alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, millis, AlarmIntent(app));
            else alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, millis, AlarmIntent(app));
        }
        catch (Java.Lang.SecurityException)
        {
            // Leave to set exact alarms taken back in between.
            exact = false;
            alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, millis, AlarmIntent(app));
        }
        Android.Util.Log.Info(MateOverlay.Tag, $"reminder alarm set for {next - now} s from now ({(exact ? "exact" : "inexact")})");
    }

    static void CancelAlarm(Context app)
    {
        if (app.GetSystemService(Context.AlarmService) is AlarmManager alarms) alarms.Cancel(AlarmIntent(app));
    }

    // ---- Notifications ----

    /// <summary>True when Android would show DeskDancer's notifications: the user allowed them, and has not switched them off.</summary>
    public static bool NotificationsAllowed(Context context) =>
        context.GetSystemService(Context.NotificationService) is NotificationManager manager && manager.AreNotificationsEnabled();

    /// <summary>The number of the notification for what is due with this key: the same every time, and clear of the mate's own.</summary>
    public static int NotificationId(string key)
    {
        uint hash = 2166136261;
        foreach (char c in key) hash = (hash ^ c) * 16777619;
        return FirstId + (int)(hash % (int.MaxValue - FirstId));
    }

    static void Cancel(Context app, string key)
    {
        if (app.GetSystemService(Context.NotificationService) is NotificationManager manager) manager.Cancel(NotificationId(key));
    }

    static PendingIntent Answering(Context app, string action, string key)
    {
        // The key is in the intent's address as well, so each notification's buttons are their own to Android.
        var intent = new Intent(app, typeof(ReminderAlarmReceiver)).SetAction(action)
            .SetData(Android.Net.Uri.FromParts("reminder", key, null)).PutExtra(ExtraKey, key);
        return PendingIntent.GetBroadcast(app, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <summary>The colour of a reminder as Android takes it.</summary>
    public static int ColourOf(string? colour) => AColor.ParseColor(ReminderColours.HexOf(colour)).ToArgb();

    static void Notify(Context app, Occurrence what, long now)
    {
        if (app.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
        string channel = Channel(app, manager, SoundFor(what));
        var open = PendingIntent.GetActivity(app, 0, new Intent(app, typeof(RemindersActivity)).AddFlags(ActivityFlags.NewTask),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var icon = Icon.CreateWithResource(app, Android.Resource.Drawable.IcLockIdleAlarm);
        var builder = new Notification.Builder(app, channel)
            .SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)
            .SetContentTitle(ReminderWords.Title(what))
            .SetContentText(ReminderWords.NoteLine(what, now))
            .SetColor(ColourOf(Book.ColourOf(what)))
            .SetCategory(Notification.CategoryReminder)
            // Not bundled by Android with the mate's notification (see MateService): a group with
            // no summary is shown one by one.
            .SetGroup(ChannelGroup)
            .SetContentIntent(open)
            .SetOnlyAlertOnce(true)
            .AddAction(new Notification.Action.Builder(icon, "Done", Answering(app, ActionDone, what.Key)).Build())
            .AddAction(new Notification.Action.Builder(icon, $"In {Book.SnoozeMinutes} min", Answering(app, ActionSnooze, what.Key)).Build());
        manager.Notify(NotificationId(what.Key), builder.Build());
    }

    /// <summary>
    /// The sound a reminder plays on the phone: its own, or the usual one; one that comes with
    /// DeskDancer in place of one of the user's files (those are on the computer), and
    /// <see cref="SoundLibrary.None"/> while sounds are switched off.
    /// </summary>
    public static string SoundFor(Occurrence what) => Playable(Book.SoundOf(what));

    /// <summary>A choice of sound as the phone plays it: see <see cref="SoundFor"/>.</summary>
    public static string Playable(string? choice)
    {
        if (!Stage.Settings.Sounds) return SoundLibrary.None;
        string sound = SoundLibrary.Clean(choice);
        if (sound == SoundLibrary.Usual) sound = SoundLibrary.CleanUsual(Stage.Settings.ReminderSound);
        return sound == SoundLibrary.None || SoundLibrary.BuiltIn.Any(builtIn => builtIn.Id == sound) ? sound : SoundLibrary.Default;
    }

    /// <summary>The channel of reminders with this sound, made the first time it is needed.</summary>
    static string Channel(Context app, NotificationManager manager, string sound)
    {
        string id = "reminder-" + sound;
        if (manager.GetNotificationChannel(id) != null) return id;
        manager.CreateNotificationChannelGroup(new NotificationChannelGroup(ChannelGroup, "Reminders"));
        bool silent = sound == SoundLibrary.None;
        var channel = new NotificationChannel(id, silent ? "Reminders with no sound" : $"Reminders: {SoundLibrary.NameOf(sound)}",
            NotificationImportance.High)
        {
            Description = silent ? "Reminders that make no sound." : $"Reminders that play the {SoundLibrary.NameOf(sound).ToLowerInvariant()} sound.",
            Group = ChannelGroup,
        };
        if (silent) channel.SetSound(null, null);
        else
            channel.SetSound(Android.Net.Uri.Parse($"android.resource://{app.PackageName}/raw/{sound}"),
                new AudioAttributes.Builder().SetUsage(AudioUsageKind.Notification)!.SetContentType(AudioContentType.Sonification)!.Build());
        manager.CreateNotificationChannel(channel);
        return id;
    }
}
