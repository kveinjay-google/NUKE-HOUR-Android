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
    }

    TextView? gameStartupStatus;
    bool gameStartupVisible;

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

    void ShowGameStartupProgress()
    {
        if (gameStartupVisible) return;
        if (startupOverlay != null) rootLayout?.RemoveView(startupOverlay);
        var page = new FrameLayout(this) { Background = LauncherArtworkBackground() };
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(Dp(32), Dp(20), Dp(32), Dp(20));
        gameStartupStatus = new TextView(this) { Text = ShellCopy("正在准备游戏", "Preparing game"), Gravity = GravityFlags.Center };
        gameStartupStatus.SetTextColor(Color.White);
        gameStartupStatus.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 22);
        content.AddView(gameStartupStatus, new LinearLayout.LayoutParams(-1, -2));
        var progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Indeterminate = true };
        RoundResourceProgress(progress);
        content.AddView(progress, new LinearLayout.LayoutParams(-1, Dp(20)) { TopMargin = Dp(16) });
        page.AddView(content, new FrameLayout.LayoutParams(Dp(480), -2, GravityFlags.Center));
        startupOverlay = page;
        gameStartupVisible = true;
        rootLayout?.AddView(page, new FrameLayout.LayoutParams(-1, -1));
        OpenRA.Mods.RA2.LoadScreens.BrandSplashLoadScreen.ImportProgressChanged += ReportStartupImportProgress;
    }

    void ReportStartupImportProgress(string stage, string notice) => ReportGameStartupProgress(stage);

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
        if (startupOverlay != null) rootLayout?.RemoveView(startupOverlay);
        startupOverlay = null;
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
