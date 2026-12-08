using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using DeskDancer.Reminders;

namespace DeskDancer.Droid;

/// <summary>
/// Keeps the mate on the screen while other apps are in front. Android only lets that go on
/// for a service that shows a notification, which doubles as its remote: tap it for the
/// settings, or use its Dance and Put away buttons.
/// <para>
/// While it runs it also looks at the reminders (<see cref="PhoneReminders.Check"/>) every
/// half minute, and at the moment the next one is due, so the mate holds up its note on time
/// whatever Android does with the alarm.
/// </para>
/// </summary>
[Service(Name = "io.github.friendlyuser.deskdancer.MateService", Exported = false,
         ForegroundServiceType = ForegroundService.TypeSpecialUse)]
public sealed class MateService : Service
{
    public const string ActionShow = "io.github.friendlyuser.deskdancer.SHOW";
    public const string ActionDance = "io.github.friendlyuser.deskdancer.DANCE";
    public const string ActionStop = "io.github.friendlyuser.deskdancer.STOP";
    public const string ActionRest = "io.github.friendlyuser.deskdancer.REST";
    /// <summary>Reads the mate's character afresh, after the characters were scanned again.</summary>
    public const string ActionReload = "io.github.friendlyuser.deskdancer.RELOAD";
    /// <summary>Does one of the character's actions, such as Domo's Bubble Tea, named by <see cref="ExtraAction"/>.</summary>
    public const string ActionAct = "io.github.friendlyuser.deskdancer.ACT";
    public const string ExtraCharacter = "character";
    public const string ExtraAction = "action";

    const int NotificationId = 1;
    const string ChannelId = "mate";

    /// <summary>How often, at the most, the reminders are looked at while the mate is out, in seconds.</summary>
    const long LookSeconds = 30;

    MateOverlay? _overlay;
    readonly Handler _handler = new(Looper.MainLooper!);
    Action? _look;

    public static bool Running { get; private set; }
    /// <summary>The service while it runs: the reminders hand the mate its note through it.</summary>
    public static MateService? Current { get; private set; }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string action = intent?.Action ?? ActionShow;
        if (action == ActionStop)
        {
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        // Started with startForegroundService, this has to happen within a few seconds.
        GoForeground();
        Running = true;
        Current = this;
        try
        {
            Stage.EnsureReady(this);
            string? character = intent?.GetStringExtra(ExtraCharacter);
            if (character != null) Stage.CharacterId = character;
            if (_overlay == null)
                _overlay = new MateOverlay(this, Stage.CharacterId);
            else if (action == ActionReload)
                _overlay.SetCharacter(Stage.CharacterId);
            else if (character != null && !character.Equals(_overlay.Character.Id, StringComparison.OrdinalIgnoreCase))
                _overlay.SetCharacter(character);
            _overlay.Refresh();
            if (action == ActionDance) _overlay.ToggleDance();
            else if (action == ActionRest) _overlay.Rest();
            else if (action == ActionAct && intent?.GetStringExtra(ExtraAction) is { } id) _overlay.DoAction(id);
            LookSoon();
        }
        catch (Exception ex)
        {
            Log.Error("Could not put the mate on the screen", ex);
            Android.Util.Log.Error(MateOverlay.Tag, ex.ToString());
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        if (_look != null) _handler.RemoveCallbacks(_look);
        _overlay?.Close();
        _overlay = null;
        Running = false;
        if (Current == this) Current = null;
        base.OnDestroy();
    }

    /// <summary>Has the mate hold up a note for what is due, or put its note away (null).</summary>
    public void ShowReminder(Occurrence? what, int more) => _overlay?.ShowNote(what, more);

    /// <summary>Looks at the reminders now, and from then on as often as <see cref="Look"/> says.</summary>
    void LookSoon()
    {
        _look ??= Look;
        _handler.RemoveCallbacks(_look);
        _handler.Post(_look);
    }

    void Look()
    {
        try
        {
            PhoneReminders.Check(this);
        }
        catch (Exception ex)
        {
            Log.Error("Could not look at the reminders", ex);
            Android.Util.Log.Error(MateOverlay.Tag, ex.ToString());
        }
        LookAgainSoon();
    }

    /// <summary>
    /// Works out again when to look at the reminders next: when the next one is due, or in
    /// <see cref="LookSeconds"/> at the most. (The book has changed: one was added, say.)
    /// </summary>
    public void LookAgainSoon()
    {
        if (_look == null || !Running) return;
        long wait = LookSeconds;
        try
        {
            long now = PhoneReminders.Now();
            long next = PhoneReminders.Book.NextDue(now, LookSeconds);
            if (next > now) wait = Math.Clamp(next - now, 1, LookSeconds);
        }
        catch (Exception ex)
        {
            Log.Error("Could not work out when the next reminder is due", ex);
        }
        _handler.RemoveCallbacks(_look);
        _handler.PostDelayed(_look, wait * 1000);
    }

    void GoForeground()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        if (manager.GetNotificationChannel(ChannelId) == null)
        {
            manager.CreateNotificationChannel(new NotificationChannel(ChannelId, "Mate on screen", NotificationImportance.Low)
            {
                Description = "Shown while a mate is on the screen. Android needs it to keep the mate there.",
            });
        }

        var openSettings = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var dance = PendingIntent.GetService(this, 1, new Intent(this, typeof(MateService)).SetAction(ActionDance),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var stop = PendingIntent.GetService(this, 2, new Intent(this, typeof(MateService)).SetAction(ActionStop),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var icon = Icon.CreateWithResource(this, Android.Resource.Drawable.IcMediaPlay);

        var notification = new Notification.Builder(this, ChannelId)
            .SetSmallIcon(Android.Resource.Drawable.IcMediaPlay)
            .SetContentTitle("DeskDancer")
            .SetContentText("Your mate is on the screen. Tap for settings.")
            .SetContentIntent(openSettings)
            .SetOngoing(true)
            // A group of its own, as the reminders have: otherwise Android bundles it with a
            // reminder's notification under a heading of its own making, which stays behind.
            .SetGroup("mate")
            .AddAction(new Notification.Action.Builder(icon, "Dance", dance).Build())
            .AddAction(new Notification.Action.Builder(icon, "Put away", stop).Build())
            .Build();

        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
        else
            StartForeground(NotificationId, notification);
    }
}
