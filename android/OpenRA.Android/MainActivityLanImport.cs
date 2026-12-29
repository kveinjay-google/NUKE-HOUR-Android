using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Android.App;
using Android.Runtime;
using Android.Views;
using Android.Widget;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    Dialog? lanImportDialog;
    string? lanIntakeDirectory;
    bool lanImportRunning;
    int lanGeneration;

    static string LanString(string method, params string[] values)
    {
        var cls = JNIEnv.FindClass("org/nukehour/LanImportServer");
        var signature = "(" + string.Concat(values.Select(_ => "Ljava/lang/String;")) + ")Ljava/lang/String;";
        var handles = values.Select(JNIEnv.NewString).ToArray();
        try
        {
            var id = JNIEnv.GetStaticMethodID(cls, method, signature);
            var value = JNIEnv.CallStaticObjectMethod(cls, id, handles.Select(h => new JValue(h)).ToArray());
            return JNIEnv.GetString(value, JniHandleOwnership.TransferLocalRef) ?? "";
        }
        finally { foreach (var handle in handles) JNIEnv.DeleteLocalRef(handle); }
    }

    static void LanComplete(string? error)
    {
        var cls = JNIEnv.FindClass("org/nukehour/LanImportServer");
        var value = JNIEnv.NewString(error ?? "");
        try { JNIEnv.CallStaticVoidMethod(cls, JNIEnv.GetStaticMethodID(cls, "complete", "(Ljava/lang/String;)V"), new JValue(value)); }
        finally { JNIEnv.DeleteLocalRef(value); }
    }

    void StopLanImport()
    {
        lanGeneration++;
        var cls = JNIEnv.FindClass("org/nukehour/LanImportServer");
        JNIEnv.CallStaticVoidMethod(cls, JNIEnv.GetStaticMethodID(cls, "stopServer", "()V"));
        if (!lanImportRunning && lanIntakeDirectory is { } path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (IOException) { }
        }
        lanIntakeDirectory = null;
    }

    void ShowLanTransferHelp()
    {
        var help = new Dialog(this);
        help.RequestWindowFeature((int)WindowFeatures.NoTitle);
        var page = NewImporterPage();
        var content = AddImporterShell(page, ShellCopy("查看帮助", "View help"), "help",
            () => help.Dismiss(), transferHelp: () => { });
        var body = AddShellScroll(content, out _);
        body.AddView(NoticeText(ShellCopy(
            "电脑与设备连接同一 Wi-Fi。在电脑浏览器打开完整网址，选择文件上传，再点击开始导入。发送网址后请返回接收页面，保持应用在前台、屏幕亮起。返回不会中断正在进行的导入。",
            "Connect both devices to the same Wi-Fi. Open the complete link on your computer, upload files, then select Import. Return to the receiving page and keep this app in the foreground with the screen awake. Returning from help does not interrupt the transfer."), 17, ShellText));
        help.SetContentView(page);
        help.Show();
        help.Window?.SetBackgroundDrawableResource(global::Android.Resource.Color.Black);
        help.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        FillLauncherDialogDisplay(help.Window);
    }

    void FillLauncherDialogDisplay(Window? window)
    {
        if (window == null) return;
        var attributes = window.Attributes;
        if (attributes != null && global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.P)
        {
            attributes.LayoutInDisplayCutoutMode = global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.R
                ? LayoutInDisplayCutoutMode.Always : LayoutInDisplayCutoutMode.ShortEdges;
            window.Attributes = attributes;
        }
        window.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.LayoutNoLimits);
        if (Window?.DecorView != null) window.DecorView.SystemUiFlags = Window.DecorView.SystemUiFlags;
    }

    void ShowLanImport()
    {
        importDiagnosticInventory = "not scanned";
        importDiagnosticProgress = "LAN setup";
        importDiagnosticMode = "LAN";
        StopLanImport();
        var chinese = StartupCopy.IsChinese;
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                (n.Name.StartsWith("wlan", StringComparison.OrdinalIgnoreCase) || n.Name.StartsWith("wifi", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (address == null)
        {
            Toast.MakeText(this, chinese ? "请先连接与电脑相同的 Wi-Fi。" : "Connect to the same Wi-Fi as your computer first.", ToastLength.Long)?.Show();
            return;
        }
        try
        {
            lanIntakeDirectory = Path.Combine(CacheDir!.AbsolutePath, "lan-import-" + Guid.NewGuid().ToString("N"));
            using var reader = new StreamReader(Assets!.Open("lan-import.html"));
            var connection = LanString("startServer", address.ToString(), lanIntakeDirectory, reader.ReadToEnd());
            var page = NewImporterPage();
            var content = AddImporterShell(page, ShellCopy("从电脑导入", "Import from computer"), "transfer", () => lanImportDialog?.Dismiss(), transferHelp: ShowLanTransferHelp);
            var body = AddShellScroll(content, out _);
            body.AddView(NoticeText(ShellCopy("● 接收已开启 · 电脑与设备连接同一 Wi-Fi", "● Receiving · Connect both devices to the same Wi-Fi"), 17, global::Android.Graphics.Color.Rgb(112, 219, 129)));
            var addressLabel = NoticeText(connection, IsNativeTablet ? 22 : 17, ShellText);
            addressLabel.SetTextIsSelectable(true);
            addressLabel.SetPadding(Dp(8), Dp(10), Dp(8), Dp(10));
            addressLabel.Background = PanelBackground();
            body.AddView(addressLabel, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Dp(8) });
            var details = NoticeText(chinese
                ? "复制完整网址发到电脑，在浏览器打开。选择文件夹并上传，然后在网页点击“开始导入”。\n\n保持应用在前台，屏幕常亮；空闲 15 分钟后关闭接收。发送链接后请返回本页面再开始上传。"
                : "Copy the complete link to your computer and open it in a browser. Upload files, then select Import on the webpage.\n\nKeep this app in the foreground with the screen awake. Receiving expires after 15 idle minutes. After sending the link, return here before uploading.", 16, ShellText);
            details.SetPadding(0, Dp(10), 0, Dp(10));
            body.AddView(details);
            var receivedLabel = NoticeText(ShellCopy("等待电脑上传文件…", "Waiting for files from your computer…"), 17, ShellText);
            body.AddView(receivedLabel);
            var transferProgress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
                { Max = 1000, Indeterminate = true };
            body.AddView(transferProgress, new LinearLayout.LayoutParams(-1, Dp(18)));
            var progressDetails = NoticeText(ShellCopy("当前文件和大小尚未确定；剩余时间待估算。", "Current file and size are not known yet; time remaining is unavailable."), 15, ShellMuted);
            body.AddView(progressDetails);
            string progressFile = string.Empty;
            long progressStart = 0, progressBase = 0, previousBytes = 0, lastAdvance = 0;
            var copy = NativeButton(ShellCopy("复制网址", "Copy link"), () =>
            {
                if (GetSystemService(ClipboardService) is global::Android.Content.ClipboardManager clipboard)
                {
                    clipboard.PrimaryClip = global::Android.Content.ClipData.NewPlainText("NUKE HOUR LAN import", connection);
                    Toast.MakeText(this, chinese ? "网址已复制。通过微信发送后，请返回此页面，保持游戏在前台。" : "Link copied. After sending via WeChat, return here and keep the game in the foreground.", ToastLength.Short)?.Show();
                }
            });
            var close = NativeButton(ShellCopy("关闭接收", "Stop receiving"), () => lanImportDialog?.Dismiss());
            AddShellFooter(content, copy, close);
            Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
            lanImportDialog = new Dialog(this);
            lanImportDialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
            lanImportDialog.SetContentView(page);
            lanImportDialog.SetCanceledOnTouchOutside(false);
            lanImportDialog.Show();
            var dialogWindow = lanImportDialog.Window;
            FillLauncherDialogDisplay(dialogWindow);
            dialogWindow?.SetBackgroundDrawableResource(global::Android.Resource.Color.Black);
            dialogWindow?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            dialogWindow?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);
            if (dialogWindow != null && Window?.DecorView != null)
                dialogWindow.DecorView.SystemUiFlags = Window.DecorView.SystemUiFlags;
            lanImportDialog!.DismissEvent += (_, _) => { if (!lanImportRunning) StopLanImport(); };
            var generation = lanGeneration;
            Action? poll = null;
            poll = () =>
            {
                if (generation != lanGeneration || IsFinishing) return;
                var intake = LanString("takeImport");
                if (intake == "expired") { lanImportDialog?.Dismiss(); return; }
                if (intake.Length > 0)
                {
                    lanImportRunning = true;
                    lanImportDialog?.Dismiss();
                    BeginImport(staging =>
                    {
                        foreach (var file in Directory.EnumerateFiles(intake))
                        {
                            ImportFileEvent("LAN_RECEIVED name=" + Path.GetFileName(file) + "; actualBytes=" + new FileInfo(file).Length);
                            File.Move(file, Path.Combine(staging, Path.GetFileName(file)));
                        }
                    }, error =>
                    {
                        LanComplete(error);
                        lanImportRunning = false;
                        rootLayout?.PostDelayed(() => { if (generation == lanGeneration) StopLanImport(); }, 15000);
                    });
                    return;
                }
                try
                {
                    using var snapshot = System.Text.Json.JsonDocument.Parse(LanString("progress"));
                    var value = snapshot.RootElement;
                    if (value.TryGetProperty("name", out var name))
                    {
                        var fileName = name.GetString() ?? string.Empty;
                        var done = value.GetProperty("current").GetInt64();
                        var size = value.GetProperty("size").GetInt64();
                        var received = value.GetProperty("received").GetInt64();
                        var now = global::Android.OS.SystemClock.ElapsedRealtime();
                        if (fileName != progressFile || done < previousBytes)
                        {
                            progressFile = fileName;
                            progressStart = now;
                            progressBase = done;
                            lastAdvance = now;
                        }
                        if (done != previousBytes) lastAdvance = now;
                        previousBytes = done;
                        var elapsed = (now - progressStart) / 1000d;
                        var rate = elapsed >= 1 ? (done - progressBase) / elapsed : 0;
                        var eta = rate > 0 && now - lastAdvance < 5000 && size > done
                            ? ShellCopy($"当前文件预计剩余 {Math.Ceiling((size - done) / rate):0} 秒", $"Estimated file remaining: {Math.Ceiling((size - done) / rate):0} s")
                            : size > 0 && done >= size ? ShellCopy("当前文件已接收；等待后续文件或电脑确认导入。", "File received; waiting for more files or import confirmation.")
                            : ShellCopy("剩余时间：正在估算或等待传输…", "Time remaining: estimating or waiting for transfer…");
                        transferProgress.Indeterminate = size <= 0;
                        transferProgress.Progress = size > 0 ? (int)(1000 * Math.Clamp(done / (double)size, 0, 1)) : 0;
                        receivedLabel.Text = ShellCopy($"累计已接收 {received / 1048576d:F1} MiB", $"Total received: {received / 1048576d:F1} MiB");
                        progressDetails.Text = fileName + "\n" +
                            (size > 0 ? $"{100 * Math.Clamp(done / (double)size, 0, 1):F0}% · {done / 1048576d:F1} / {size / 1048576d:F1} MiB" : ShellCopy("文件大小未知", "File size unknown")) +
                            "\n" + eta + "\n" + ShellCopy("进度仅针对当前文件；电脑尚未提供整批文件总量。", "Progress describes the current file; the full batch size is not available.");
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                    transferProgress.Indeterminate = true;
                    progressDetails.Text = ShellCopy("正在等待传输状态…", "Waiting for transfer status…");
                }
                rootLayout?.PostDelayed(poll!, 500);
            };
            rootLayout?.PostDelayed(poll, 500);
        }
        catch (Exception e)
        {
            StopLanImport();
            ShowImportFailure("LAN: " + e.Message, CaptureImportFailure(e, "LAN setup"));
        }
    }
}
