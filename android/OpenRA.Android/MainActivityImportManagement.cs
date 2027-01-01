using System;
using System.Linq;
using System.Threading;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    bool importManagementVisible;

    void ShowImportManagement()
    {
        CloseNativePage();
        BuildImportManagement(null);
    }

    void BuildImportManagement(LauncherState? known)
    {
        RefreshNativeLanguage();
        if (startupOverlay != null)
            rootLayout?.RemoveView(startupOverlay);
        importManagementVisible = true;
        returnToGame = hostStarted;
        resourceStatusList = null;
        enterGameButton = null;
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("资源管理", "Resources"), "resources");
        PopulateResourceHome(panel, true);
        startupOverlay = page;
        rootLayout?.AddView(page, new FrameLayout.LayoutParams(-1, -1));
        RefreshImportManagement(known: known);
    }

    void RefreshImportManagement(string? message = null, LauncherState? known = null)
    {
        var status = known?.Status ?? InspectInstalledContent();
        var pending = known?.Pending ?? CanValidatePendingMaps(status);
        var chinese = StartupCopy.IsChinese;
        RefreshResourceRows(status);
        if (enterGameButton != null) enterGameButton.Enabled = returnToGame || status.CanEnterGame || pending;
        var missing = string.Join(", ", status.MissingBaseFiles.Concat(status.MissingAudioFiles).Distinct());
        if (importStatusLabel != null)
            importStatusLabel.Text = message ?? (status.CanEnterGame
                ? (chinese ? "资源已就绪" : "Resources ready")
                : pending
                ? (chinese ? "基础资源已就绪，地图待引擎验证。请进入游戏完成地图检查。" : "Base resources are ready; enter the game to complete map validation.")
                : (chinese ? "仍需补充资源：" : "Additional resources required: ") + (missing.Length > 0 ? missing : StartupCopy.Current.MissingMaps));
    }

    void LeaveImportManagement()
    {
        CloseContentManagement();
        if (!hostStarted) ShowStartupNotice();
    }
}
