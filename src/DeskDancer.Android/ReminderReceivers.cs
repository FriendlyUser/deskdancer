using Android.App;
using Android.Content;

namespace DeskDancer.Droid;

/// <summary>
/// What Android hands the app for its reminders (see <see cref="PhoneReminders"/>): the alarm
/// for the next thing that is due, and the Done and "In 10 min" buttons of a reminder's
/// notification. Only Android and the app itself can send it these.
/// </summary>
[BroadcastReceiver(Name = "io.github.friendlyuser.deskdancer.ReminderAlarmReceiver", Exported = false)]
public sealed class ReminderAlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null) return;
        try
        {
            string key = intent?.GetStringExtra(PhoneReminders.ExtraKey) ?? "";
            switch (intent?.Action)
            {
                case PhoneReminders.ActionDone:
                    PhoneReminders.Answer(context, key, "done", "notification");
                    break;
                case PhoneReminders.ActionSnooze:
                    PhoneReminders.Answer(context, key, "snooze", "notification");
                    break;
                default:
                    Android.Util.Log.Info(MateOverlay.Tag, "reminder alarm went off");
                    PhoneReminders.Check(context);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Could not deal with a reminder", ex);
            Android.Util.Log.Error(MateOverlay.Tag, ex.ToString());
        }
    }
}

/// <summary>
/// Sets the reminders' alarm again when Android has forgotten it or it may be wrong: the phone
/// was started, the app was updated, the clock or the time zone was changed, or the user let
/// DeskDancer set exact alarms. Android alone sends these.
/// </summary>
[BroadcastReceiver(Name = "io.github.friendlyuser.deskdancer.ReminderStartReceiver", Exported = true)]
[IntentFilter(["android.intent.action.BOOT_COMPLETED", "android.intent.action.MY_PACKAGE_REPLACED",
               "android.intent.action.TIME_SET", "android.intent.action.TIMEZONE_CHANGED",
               "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED"])]
public sealed class ReminderStartReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null) return;
        try
        {
            if (intent?.Action == "android.intent.action.TIMEZONE_CHANGED")
            {
                // A date is kept as the clock shows it, so it now falls at another moment.
                TimeZoneInfo.ClearCachedData();
                PhoneReminders.Book.UseZone(TimeZoneInfo.Local);
            }
            Android.Util.Log.Info(MateOverlay.Tag, $"reminders looked at again: {intent?.Action}");
            PhoneReminders.Check(context);
        }
        catch (Exception ex)
        {
            Log.Error("Could not set the reminders' alarm", ex);
            Android.Util.Log.Error(MateOverlay.Tag, ex.ToString());
        }
    }
}
