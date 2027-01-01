using System.Diagnostics;
using System.Threading;
using Android.App;
using System.Threading.Tasks;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    internal AndroidStartupMetrics Startup { get; } = new();
    readonly CancellationTokenSource launcherCancellation = new();
    readonly record struct LauncherState(RetailContentStatus Status, bool Pending);
    enum LauncherCheck { HomeLabel, Enter, Published, PendingMaps }
    bool launcherChecking;
    bool rebuildAfterCheck;
    bool migrateOnCheck = true;
    int pausedGeneration;
    Action? resumeLauncherCheck;

    // One worker per action. Neither an earlier launcher visit nor a cached filesystem
    // fingerprint can authorize a launch. UI updates and navigation stay on main.
    void CheckLauncher(LauncherCheck reason)
    {
        if (launcherChecking || IsDestroyed || IsFinishing || engineFailed) return;
        if ((reason is LauncherCheck.Enter or LauncherCheck.PendingMaps) && Volatile.Read(ref importBusy) != 0)
            return;

        launcherChecking = true;
        var labelOnly = reason == LauncherCheck.HomeLabel;
        if (labelOnly && enterGameButton != null)
        {
            enterGameButton.Enabled = false;
            enterGameButton.Text = ShellCopy("检查资源中", "Checking files");
        }
        else if (!labelOnly)
        {
            // Retain the previous page underneath until admission succeeds.
            ShowGameStartupProgress(keepLauncher: true);
            ReportGameStartupProgress(ShellCopy("正在检查游戏资源", "Checking game resources"));
        }

        var support = SupportPath;
        var epoch = pausedGeneration;
        var token = launcherCancellation.Token;
        var migrate = migrateOnCheck;
        var start = Stopwatch.GetTimestamp();
        _ = Task.Run(() =>
        {
            LauncherState? result = null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (migrate) NormalizeStartupContent(support);
                token.ThrowIfCancellationRequested();
                var status = InspectInstalledContent(support, token);
                token.ThrowIfCancellationRequested();
                result = new LauncherState(status,
                    status.CanLaunchBaseGame && ThirdPartyMapImporter.HasPending(support));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Startup.Mark("inspect_failed", start);
            }

            if (token.IsCancellationRequested) return;
            RunOnUiThread(() =>
            {
                if (token.IsCancellationRequested || IsFinishing || IsDestroyed) return;
                launcherChecking = false;
                if (engineFailed) { FinishGameStartupProgress(); return; }
                if (!updateActivityResumed && !labelOnly)
                {
                    // Never bring up the engine in the background. Re-inspect on resume.
                    launcherChecking = true;
                    resumeLauncherCheck = () => { launcherChecking = false; CheckLauncher(reason); };
                    return;
                }
                if (epoch != pausedGeneration)
                {
                    CheckLauncher(reason);
                    return;
                }
                if (result is not { } state)
                {
                    FinishGameStartupProgress();
                    ShowLauncherReadError(reason);
                    return;
                }

                migrateOnCheck = false;
                Startup.Detail("inspection_to_ui", start);
                if (labelOnly)
                {
                    RefreshStartupNotice(known: state);
                    Startup.Mark("launcher_ready", start);
                }
                else
                    AdmitLauncher(reason, state);

                if (rebuildAfterCheck && !gameStartupVisible)
                {
                    rebuildAfterCheck = false;
                    RebuildVisibleNativePages();
                }
            });
        });
    }

    void AdmitLauncher(LauncherCheck reason, LauncherState state)
    {
        // Only the explicit map-admission flow and normal Enter button may start
        // with pending candidates. Publishing resources still requires CanEnterGame.
        if (!state.Status.CanEnterGame && (reason == LauncherCheck.Published || !state.Pending))
        {
            FinishGameStartupProgress();
            if (reason == LauncherCheck.PendingMaps) ShowMissingBaseForMaps();
            else if (reason == LauncherCheck.Enter && launcherHomeVisible) ShowLauncherResources(state);
            else RefreshStartupNotice(known: state);
            return;
        }

        CloseContentManagement();
        if (hostStarted)
        {
            FinishGameStartupProgress();
            openRaHost?.ReloadImportedContent();
            return;
        }

        StartHost();
    }

    void ShowLauncherReadError(LauncherCheck reason)
    {
        // Never substitute a successful or stale status. Keep manual re-import reachable.
        new AlertDialog.Builder(this)
            .SetMessage(ShellCopy("无法检查已导入的资源。请重试或重新导入。", "Cannot check imported resources. Retry or import again."))
            .SetCancelable(false)
            .SetPositiveButton(ShellCopy("重试", "Retry"), (_, _) => CheckLauncher(reason))
            .SetNegativeButton(ShellCopy("资源管理", "Resources"), (_, _) =>
            {
                ShowLauncherResources(new LauncherState(retailCatalog.Inspect(Array.Empty<string>()), false));
                if (gameImportTitle != null) gameImportTitle.Text = ShellCopy("资源待检查", "Check files");
            })
            .Show();
    }

    void NormalizeStartupContent(string support)
    {
        var start = Stopwatch.GetTimestamp();
        MigrateLegacyImportRoot(support);
        RetailContentImporter.NormalizeInstalledContent(Path.Combine(support, "Content"));
        Startup.Detail("normalize", start);
    }
}
