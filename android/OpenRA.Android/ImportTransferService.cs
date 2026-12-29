using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace OpenRA.Android;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class ImportTransferService : Service
{
    const string Channel = "nukehour-import";
    const int NotificationId = 7301;
    PowerManager.WakeLock? wakeLock;
    internal static Action? CancelTransfer;

    public override void OnCreate()
    {
        base.OnCreate();
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            manager.CreateNotificationChannel(new NotificationChannel(Channel, "Game resource import", NotificationImportance.Low));
        StartForeground(NotificationId, Build(this, StartupCopy.IsChinese ? "正在导入游戏资源" : "Importing game resources", 0, 0));
        wakeLock = ((PowerManager)GetSystemService(PowerService)!).NewWakeLock(WakeLockFlags.Partial, "NUKEHOUR:Import");
        wakeLock.Acquire(30 * 60 * 1000L);
    }

    static Notification Build(Context context, string text, long done, long total)
    {
        var builder = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(context, Channel) : new Notification.Builder(context);
        var intent = new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        return builder.SetContentTitle("NUKE HOUR").SetContentText(text)
            .SetSmallIcon(global::Android.Resource.Drawable.StatSysDownload)
            .SetContentIntent(PendingIntent.GetActivity(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent))
            .SetOngoing(true).SetOnlyAlertOnce(true)
            .SetProgress(1000, total > 0 ? (int)Math.Clamp(done * 1000d / total, 0, 1000) : 0, total <= 0).Build();
    }

    internal static void Update(Context context, string text, long done, long total) =>
        ((NotificationManager)context.GetSystemService(NotificationService)!).Notify(NotificationId, Build(context, text, done, total));

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId) => StartCommandResult.NotSticky;
    public override IBinder? OnBind(Intent? intent) => null;
    public override void OnDestroy()
    {
        CancelTransfer?.Invoke();
        if (wakeLock?.IsHeld == true) wakeLock.Release();
        wakeLock?.Dispose();
        base.OnDestroy();
    }
}
