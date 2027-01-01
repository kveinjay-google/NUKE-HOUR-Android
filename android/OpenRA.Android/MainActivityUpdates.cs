using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using OpenRA.Mods.RA2.Content;
using ALog = Android.Util.Log;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    bool updateCheckRunning;
    volatile bool updateActivityResumed;
    volatile bool updateSafeMenu;
    long updateMenuNextCheck;
    AlertDialog? updateNotice;
    AlertDialog? updateStatusDialog;

    global::Android.Widget.TextView? launcherUpdateStatus;
    string launcherUpdateResult = "";

    void ShowLauncherUpdates()
    {
        RefreshNativeLanguage();
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("检查更新", "Check for updates"), "updates");
        var body = AddShellScroll(panel, out _);
        launcherUpdateStatus = NoticeText(UpdateStatusText(launcherUpdateResult), 17, ShellText);
        body.AddView(launcherUpdateStatus);
        AddShellActions(panel,
            NativeButton(ShellCopy("手动检查更新", "Check now"), () => { _ = CheckForOfficialUpdateAsync(true); }),
            NativeButton(ShellCopy("前往官网更新", "Official downloads"), () => OpenOfficialPage(AndroidUpdatePolicy.WebsiteUrl)),
            NativeButton(ShellCopy("返回资源管理", "Back to resources"), ShowImporterHome));
        PresentNativePage(page);
        refreshNativePage = ShowLauncherUpdates;
    }

    void SetUpdateStatus(string result)
    {
        launcherUpdateResult = result;
        if (launcherUpdateStatus?.IsAttachedToWindow == true)
            launcherUpdateStatus.Text = UpdateStatusText(result);
        if (updateStatusDialog?.IsShowing == true)
            updateStatusDialog.SetMessage(UpdateStatusText(result));
    }

    int? firstMenuFrame;
    int menuReadyPosted;
    long nextMenuReadyProbe;

    // SwitchMenu can report true while constructing the widgets. Require a later
    // engine tick after a render, plus the live launcher button and a clear UI.
    // Never transfer engine widget references to the native thread.
    void ObserveStartupMenu(bool safe, bool changed, long now)
    {
        if (!safe) { firstMenuFrame = null; return; }
        if (changed) Startup.Detail("menu_signal");
        if (!updateActivityResumed || Game.Renderer == null || Game.Renderer.WindowIsSuspended ||
            Game.OrderManager?.World?.Type != WorldType.Shellmap)
        {
            firstMenuFrame = null;
            return;
        }
        if (firstMenuFrame == null) { firstMenuFrame = Game.RenderFrame; return; }
        if (Game.RenderFrame == firstMenuFrame || now < nextMenuReadyProbe ||
            Volatile.Read(ref menuReadyPosted) != 0) return;

        nextMenuReadyProbe = now + 200;
        var window = global::OpenRA.Widgets.Ui.CurrentWindow();
        if (window != null && window.Id != "MAINMENU") return;
        var root = global::OpenRA.Widgets.Ui.Root.GetOrNull("MAINMENU");
        if (root == null || !root.IsVisible()) return;
        var front = root.GetOrNull("SOVIET_FRONT");
        var soviet = front != null && front.IsVisible();
        var menu = soviet ? front?.GetOrNull("FRONT_ACTIONS") : root.GetOrNull("MAIN_MENU");
        if (menu == null || !menu.IsVisible()) return;
        // The first page opens single-player. Load lives on the next page.
        var route = soviet ? menu.GetOrNull("FRONT_SINGLEPLAYER") : menu.GetOrNull("SINGLEPLAYER_BUTTON");
        if (route is not global::OpenRA.Widgets.InputWidget button ||
            !button.IsVisible() || button.IsDisabled() || button.Bounds.Width <= 0 || button.Bounds.Height <= 0)
            return;

        Volatile.Write(ref menuReadyPosted, 1);
        RunOnUiThread(() =>
        {
            try
            {
                if (IsDestroyed || IsFinishing || !updateActivityResumed || !HasWindowFocus || !updateSafeMenu ||
                    engineFailed || !hostStarted || gameStartupVisible || startupOverlay != null ||
                    nativeDetailPage != null || importDialog?.IsShowing == true || updateNotice?.IsShowing == true ||
                    updateStatusDialog?.IsShowing == true) return;
                Startup.Ready();
            }
            finally { Volatile.Write(ref menuReadyPosted, 0); }
        });
    }

    // Called on the engine thread. Only state transitions need to dismiss the overlay.
    internal void ReportUpdateMenuState(bool safe)
    {
        var changed = updateSafeMenu != safe;
        updateSafeMenu = safe;
        if (changed || !AndroidStartupMetrics.Optimized)
        {
            if (safe) RunOnUiThread(FinishGameStartupProgress);
        }
        var now = Environment.TickCount64;
        if (!Startup.Complete) ObserveStartupMenu(safe, changed, now);
        if (!changed && (!safe || now < updateMenuNextCheck)) return;
        updateMenuNextCheck = now + 60000;
        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed) return;
            if (!updateSafeMenu) { updateNotice?.Dismiss(); return; }
            _ = CheckForOfficialUpdateAsync();
        });
    }

    internal long InstalledUpdateBuild()
    {
        var info = PackageManager!.GetPackageInfo(PackageName!, 0)!;
        return global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.P
            ? info.LongVersionCode : info.VersionCode;
    }

    internal void ShowUpdateStatus()
    {
        RefreshNativeLanguage();
        if (updateStatusDialog?.IsShowing == true) return;
        var chinese = StartupCopy.IsChinese;
        updateStatusDialog = new AlertDialog.Builder(this)
            .SetTitle(chinese ? "版本更新" : "App updates")
            .SetMessage(UpdateStatusText(chinese ? "正在检查…" : "Checking…"))
            .SetPositiveButton(chinese ? "前往官网下载" : "Official downloads", (_, _) => OpenOfficialPage(AndroidUpdatePolicy.WebsiteUrl))
            .SetNegativeButton(chinese ? "关闭" : "Close", (_, _) => { })
            .Show();
        _ = CheckForOfficialUpdateAsync(true);
    }

    string UpdateStatusText(string result)
    {
        var chinese = StartupCopy.IsChinese;
        var p = GetSharedPreferences("official-version-check", FileCreationMode.Private)!;
        var last = p.GetLong("success", 0);
        string checkedAt;
        try { checkedAt = last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).ToLocalTime().ToString("g") : (chinese ? "尚未成功检查" : "Not checked yet"); }
        catch (ArgumentOutOfRangeException) { checkedAt = chinese ? "未知" : "Unknown"; }
        var info = PackageManager!.GetPackageInfo(PackageName!, 0)!;
        return (chinese ? "当前版本：" : "Installed: ") + $"{info.VersionName} / Build {InstalledUpdateBuild()}\n" +
            (chinese ? "上次成功检查：" : "Last successful check: ") + checkedAt + "\n\n" + result + "\n\n" +
            (chinese ? "每 7 天自动检查；连接失败后次日重试。更新请前往官网安装，游戏资源会保留。" : "Checks automatically every 7 days. Failed checks retry the next day. Install updates from the official website; imported resources are kept.");
    }

    async Task CheckForOfficialUpdateAsync(bool manual = false)
    {
        if (IsFinishing || IsDestroyed || !updateActivityResumed) return;
        if (updateCheckRunning)
        {
            if (manual) SetUpdateStatus(StartupCopy.IsChinese ? "正在检查，请稍候。" : "A check is already in progress.");
            return;
        }
        if (!manual && !AndroidUpdatePolicy.CanNotify(hostStarted, updateActivityResumed, updateSafeMenu)) return;
        updateCheckRunning = true;
        if (manual) SetUpdateStatus(ShellCopy("正在检查…", "Checking…"));
        try
        {
            var preferences = GetSharedPreferences("official-version-check", FileCreationMode.Private)!;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (manual || AndroidUpdatePolicy.IsDue(now, preferences.GetLong("success", 0), preferences.GetLong("attempt", 0)))
            {
                preferences.Edit()!.PutLong("attempt", now)!.Apply();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
                client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                using var response = await client.GetAsync(AndroidUpdatePolicy.FeedUrl + "?check=" + now, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 16384) throw new InvalidDataException("Update metadata too large");
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var buffer = new MemoryStream();
                var bytes = new byte[4096];
                int read;
                while ((read = await stream.ReadAsync(bytes, timeout.Token)) > 0)
                {
                    if (buffer.Length + read > 16384) throw new InvalidDataException("Update metadata too large");
                    buffer.Write(bytes, 0, read);
                }
                var json = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
                if (AndroidUpdatePolicy.Parse(json, 0) == null) throw new InvalidDataException("Invalid update metadata");
                preferences.Edit()!.PutString("release", json)!.PutLong("success", DateTimeOffset.UtcNow.ToUnixTimeSeconds())!.Apply();
                ALog.Info(Tag, "Official update check completed");
            }
            if (IsFinishing || IsDestroyed) return;
            var chinese = StartupCopy.IsChinese;
            var release = AndroidUpdatePolicy.Parse(preferences.GetString("release", "")!, 0, !chinese);
            if (release == null) return;
            var newer = release.Build > InstalledUpdateBuild();
            var result = (chinese ? "官网版本：" : "Official version: ") + $"{release.Version} / Build {release.Build}\n" +
                (newer ? (chinese ? "发现新版本。" : "An update is available.") : (chinese ? "当前已是最新版本（或更新的测试版本）。" : "You have the latest release or a newer test build."));
            if (release.Notes.Length > 0) result += "\n\n" + release.Notes;
            SetUpdateStatus(result);
            if (manual || !newer || preferences.GetLong("prompted", 0) >= preferences.GetLong("success", 0)) return;
            // Completion may race with entering a match or starting an import. Cache and defer instead.
            if (!AndroidUpdatePolicy.CanNotify(hostStarted, updateActivityResumed, updateSafeMenu) || engineFailed ||
                Volatile.Read(ref importBusy) != 0 || importDialog?.IsShowing == true || updateNotice?.IsShowing == true ||
                updateStatusDialog?.IsShowing == true || launcherChecking || gameStartupVisible || (hostStarted && startupOverlay != null)) return;
            updateNotice = new AlertDialog.Builder(this)
                .SetTitle(chinese ? "发现新版本" : "Update available")
                .SetMessage($"NUKE HOUR {release.Version} (Build {release.Build})\n\n{release.Notes}")
                .SetPositiveButton(chinese ? "前往官网更新" : "Open official website", (_, _) => OpenOfficialPage(AndroidUpdatePolicy.WebsiteUrl))
                .SetNegativeButton(chinese ? "稍后" : "Later", (_, _) => { })
                .Show();
            preferences.Edit()!.PutLong("prompted", preferences.GetLong("success", 0))!.Apply();
        }
        catch (Exception e) when (e is HttpRequestException || e is IOException || e is OperationCanceledException)
        {
            ALog.Info(Tag, "Official update check deferred: " + e.GetType().Name);
            if (!IsFinishing && !IsDestroyed)
                SetUpdateStatus(StartupCopy.IsChinese
                    ? "本次检查未成功，无法确认最新版本。请稍后重试，或前往官网查看。不影响继续游戏。"
                    : "Unable to confirm the latest version. Try again later or visit the official website. You can keep playing.");
        }
        finally { updateCheckRunning = false; }
    }
}
