using System;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using OpenRA.Mods.RA2.Content;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    bool launcherHomeVisible = true;
    Bitmap? launcherHomeBitmap;
    Bitmap? launcherBrandBitmap;

    void ShowLauncherHome()
    {
        CloseNativePage();
        launcherHomeVisible = true;
        importManagementVisible = false;
        if (startupOverlay != null) rootLayout?.RemoveView(startupOverlay);
        var page = NewImporterPage();
        var panel = AddImporterShell(page, string.Empty, "home");
        launcherHomeBitmap ??= DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/wallpaper.png");
        var stage = new FrameLayout(this);
        panel.SetPadding(0, 0, 0, 0);
        panel.AddView(stage, new LinearLayout.LayoutParams(-1, -1));
        var wallpaper = new ImageView(this);
        wallpaper.SetScaleType(ImageView.ScaleType.CenterCrop);
        wallpaper.SetImageBitmap(launcherHomeBitmap);
        stage.AddView(wallpaper, new FrameLayout.LayoutParams(-1, -1));
        enterGameButton = NativeButton(ShellCopy("进入游戏", "Enter game"), () =>
        {
            if (launcherChecking) return;
            if (!hostStarted) Startup.Begin(AndroidStartupMetrics.Route.Home);
            if (AndroidStartupMetrics.Optimized)
            {
                EnterGame();
                return;
            }
            var status = InspectInstalledContent();
            if (returnToGame || status.CanEnterGame || CanValidatePendingMaps(status)) EnterGame();
            else ShowLauncherResources();
        });
        enterGameButton.Background = LauncherControlBackground(2);
        enterGameButton.SetTextSize(global::Android.Util.ComplexUnitType.Sp, IsNativeTablet ? 30 : 24);
        stage.AddView(enterGameButton, new FrameLayout.LayoutParams(Dp(IsNativeTablet ? 300 : 230), Dp(64), GravityFlags.CenterVertical | GravityFlags.Left)
            { LeftMargin = Dp(IsNativeTablet ? 80 : 48) });
        importStatusLabel = null;
        resourceStatusList = null;
        resourceStatusScroll = null;
        startupOverlay = page;
        rootLayout?.AddView(page, new FrameLayout.LayoutParams(-1, -1));
        RefreshStartupNotice();
        if (!AndroidStartupMetrics.Optimized) Startup.Mark("launcher_ready");
    }

    // One cosmetic draw per admitted engine start. Read directly from the
    // signed APK, independently of first-run copying into the writable runtime.
    static readonly string[] StartupPosters =
    {
        "runtime/mods/ra2/uibits/NUCLEAR-CRISIS-BG-03.png",
        "runtime/mods/ra2/uibits/NUCLEAR-CRISIS-BG-07.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-10.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-11.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-12.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-13.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-14.png",
        "runtime/mods/ra2/uibits/startup-wallpapers/wallpaper-15.png",
    };

    ImageView? startupPosterView;
    Bitmap? startupPoster;

    static bool OptionalPosterFailure(Exception error) =>
        error is System.IO.IOException or Java.IO.IOException or Java.Lang.RuntimeException
            or Java.Lang.OutOfMemoryError or OutOfMemoryException or ObjectDisposedException;

    void BeginNativeStartupPoster()
    {
        if (!gameStartupVisible || gameStartupOverlay is not FrameLayout page || rootLayout == null)
            return;

        var assets = Assets;
        if (assets == null) return;
        var token = launcherCancellation.Token;
        var sample = IosMemoryPolicy.Current.LowMemory ? 2 : 1;
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            Bitmap? decoded = null;
            try
            {
                if (token.IsCancellationRequested) return;
                var prefs = global::Android.App.Application.Context.GetSharedPreferences(
                    "startup-posters", global::Android.Content.FileCreationMode.Private);
                const string key = "pool-v2";
                var previous = prefs?.GetInt(key, -1) ?? -1;
                var index = OpenRA.Mods.Common.LoadScreens.SplashWallpaperSelection.SelectIndex(
                    StartupPosters.Length, previous, System.Random.Shared.Next);
                using var stream = assets.Open(StartupPosters[index]);
                using var options = new BitmapFactory.Options { InSampleSize = sample, InScaled = false };
                decoded = BitmapFactory.DecodeStream(stream, null, options);
                if (decoded == null || token.IsCancellationRequested) return;

                var ready = decoded;
                RunOnUiThread(() =>
                {
                    // Pause keeps this page. Never add a second page on resume
                    // or let late work obscure a live game, error or new activity.
                    try
                    {
                        if (token.IsCancellationRequested || IsDestroyed || IsFinishing || engineFailed ||
                            !gameStartupVisible || !ReferenceEquals(gameStartupOverlay, page))
                            return;
                        var poster = new ImageView(this);
                        poster.SetScaleType(ImageView.ScaleType.CenterCrop);
                        poster.SetImageBitmap(ready);
                        page.AddView(poster, 0, new FrameLayout.LayoutParams(-1, -1));
                        startupPoster = ready;
                        startupPosterView = poster;
                        prefs?.Edit()?.PutInt(key, index)?.Apply();
                    }
                    catch (Exception error) when (OptionalPosterFailure(error))
                    {
                        global::Android.Util.Log.Warn(Tag, "Startup poster presentation unavailable");
                    }
                    finally
                    {
                        if (!ReferenceEquals(startupPoster, ready)) ready.Dispose();
                    }
                });
                decoded = null; // The UI callback owns it now.
            }
            catch (Exception error) when (OptionalPosterFailure(error))
            {
                // Artwork is optional. Keep the shell, real progress and entry timing.
                global::Android.Util.Log.Warn(Tag, "Startup poster unavailable");
            }
            finally { decoded?.Dispose(); }
        });
    }

    TextView? gameStartupStatus;
    bool gameStartupVisible;
    View? gameStartupOverlay;
    string? lastImportStage;

    void RoundResourceProgress(ProgressBar progress)
    {
        var outline = new global::Android.Graphics.Drawables.GradientDrawable();
        outline.SetColor(Color.Transparent);
        outline.SetCornerRadius(Dp(6));
        progress.Background = outline;
        progress.OutlineProvider = ViewOutlineProvider.Background;
        progress.ClipToOutline = true;
        progress.SetPadding(0, 0, 0, 0);
    }

    void ShowGameStartupProgress(bool keepLauncher = false)
    {
        if (gameStartupVisible) return;
        if (!keepLauncher && startupOverlay != null)
        {
            rootLayout?.RemoveView(startupOverlay);
            startupOverlay = null;
        }
        var page = new FrameLayout(this) { Background = LauncherArtworkBackground(), Clickable = keepLauncher };
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(Dp(32), Dp(20), Dp(32), Dp(20));
        gameStartupStatus = new TextView(this) { Text = ShellCopy("正在准备游戏", "Preparing game"), Gravity = GravityFlags.Center };
        gameStartupStatus.SetTextColor(Color.White);
        gameStartupStatus.SetShadowLayer(Dp(4), 0, Dp(1), Color.Black);
        gameStartupStatus.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 22);
        content.AddView(gameStartupStatus, new LinearLayout.LayoutParams(-1, -2));
        var progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Indeterminate = true };
        RoundResourceProgress(progress);
        content.AddView(progress, new LinearLayout.LayoutParams(-1, Dp(20)) { TopMargin = Dp(16) });
        page.AddView(content, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom | GravityFlags.CenterHorizontal));
        gameStartupOverlay = page;
        lastImportStage = null;
        gameStartupVisible = true;
        rootLayout?.AddView(page, new FrameLayout.LayoutParams(-1, -1));
        OpenRA.Mods.RA2.LoadScreens.BrandSplashLoadScreen.ImportProgressChanged += ReportStartupImportProgress;
    }

    void ReportStartupImportProgress(string stage, string notice)
    {
        // The previous item ending and the next one starting emit identical labels.
        // Preserve every distinct progress value, including first, last and stage changes.
        var post = !AndroidStartupMetrics.Optimized || !string.Equals(lastImportStage, stage, StringComparison.Ordinal);
        Startup.Progress(post);
        lastImportStage = stage;
        if (post) ReportGameStartupProgress(stage);
    }

    internal void ReportGameStartupProgress(string stage) => RunOnUiThread(() =>
    {
        if (gameStartupVisible && gameStartupStatus != null) gameStartupStatus.Text = stage;
    });

    void FinishGameStartupProgress()
    {
        if (!gameStartupVisible) return;
        OpenRA.Mods.RA2.LoadScreens.BrandSplashLoadScreen.ImportProgressChanged -= ReportStartupImportProgress;
        gameStartupVisible = false;
        gameStartupStatus = null;
        if (gameStartupOverlay != null) rootLayout?.RemoveView(gameStartupOverlay);
        gameStartupOverlay = null;
        startupPosterView?.SetImageDrawable(null);
        startupPosterView = null;
        startupPoster?.Dispose();
        startupPoster = null;
    }

    void ShowLauncherAbout()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("关于程序", "About"), "about");
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        panel.AddView(row, new LinearLayout.LayoutParams(-1, -1));
        AddLauncherTile(row, 3, ShellCopy("许可证", "License"), ShowLicensePage);
        AddLauncherTile(row, 4, ShellCopy("导出日志", "Logs"), ShowImportDiagnosticsPage);
        AddLauncherTile(row, 5, ShellCopy("检查更新", "Updates"), ShowLauncherUpdates);
        AddLauncherTile(row, 6, ShellCopy("访问官网", "Visit website"), () => OpenOfficialPage(AndroidUpdatePolicy.WebsiteUrl));
        PresentNativePage(page);
    }
}
