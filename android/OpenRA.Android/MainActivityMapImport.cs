using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Android.App;
using Android.Content;
using Android.Provider;
using Android.Views;
using Android.Widget;
using OpenRA.Mods.RA2.Content;
using AndroidUri = Android.Net.Uri;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    const int MapImportRequest = 1110;
    const int MaximumMapSelectionFiles = 128;
    const long MaximumMapFileBytes = 64L * 1024 * 1024;
    const long MaximumMapBatchBytes = 256L * 1024 * 1024;
    string MapTransferReportPath => Path.Combine(FilesDir!.AbsolutePath, "last-map-transfer-report.txt");
    string? mapTransferReportFallback;

    void LaunchMapImportPicker()
    {
        if (Volatile.Read(ref importBusy) != 0) return;
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*"); // Map providers do not consistently advertise a map MIME type.
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            intent.PutExtra(Intent.ExtraAllowMultiple, true);
            externalActivityInProgress = true;
            StartDocumentPicker(intent, MapImportRequest);
        }
        catch (ActivityNotFoundException)
        {
            externalActivityInProgress = false;
            ShowMapImportMessage(StartupCopy.IsChinese ? "无法打开系统文件选择器。" : "Unable to open the system file picker.");
        }
    }

    void HandleMapImportSelection(Result resultCode, Intent? data)
    {
        if (resultCode != Result.Ok || data == null) return;
        var selection = new List<AndroidUri>();
        if (data.ClipData is { } clips)
        {
            if (clips.ItemCount > MaximumMapSelectionFiles)
            {
                ShowMapImportMessage(StartupCopy.IsChinese ? "一次最多选择 128 个地图或 ZIP 文件。" : "Select at most 128 map or ZIP files per import.");
                return;
            }
            for (var i = 0; i < clips.ItemCount; i++)
                if (clips.GetItemAt(i)?.Uri is { } uri) selection.Add(uri);
        }
        if (selection.Count == 0 && data.Data is { } file) selection.Add(file);
        if (selection.Count > 0) BeginMapImport(selection);
    }

    void BeginMapImport(IReadOnlyList<AndroidUri> selection)
    {
        if (Interlocked.CompareExchange(ref importBusy, 1, 0) != 0) return;
        importCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var cancellation = importCancellation;
        ImportTransferService.CancelTransfer = cancellation.Cancel;
        try
        {
            var service = new Intent(this, typeof(ImportTransferService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) StartForegroundService(service); else StartService(service);
        }
        catch (Exception error)
        {
            ImportTransferService.CancelTransfer = null;
            cancellation.Dispose();
            importCancellation = null;
            Interlocked.Exchange(ref importBusy, 0);
            ShowMapImportMessage(error.Message);
            return;
        }

        CloseNativePage();
        ShowImportProgress();
        importDialog?.SetTitle(StartupCopy.IsChinese ? "导入自定义地图" : "Import Custom Maps");
        ReportImportProgress(StartupCopy.IsChinese ? "准备读取自定义地图" : "Preparing custom map intake", 0, 0);
        var supportPath = SupportPath;
        var staging = Path.Combine(CacheDir!.AbsolutePath, "map-intake-" + Guid.NewGuid().ToString("N"));
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var transferReport = new StringBuilder("Android map transfer report\nCaptured UTC: ")
                .AppendLine(DateTimeOffset.UtcNow.ToString("O"));
            try
            {
                Directory.CreateDirectory(staging);
                var paths = CopySelectedMaps(selection, staging, transferReport, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                ReportImportProgress(StartupCopy.IsChinese ? "检查地图格式，等待引擎验证" : "Checking map format; engine validation follows", 0, 0);
                ThirdPartyMapImporter.Stage(paths, supportPath);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                transferReport.AppendLine("Intake stopped: " + AndroidFailureReport.Sanitize(error.Message, 4096));
            }
            finally
            {
                mapTransferReportFallback = transferReport.ToString();
                try { File.WriteAllText(MapTransferReportPath, mapTransferReportFallback); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    mapTransferReportFallback += "\nReport persistence failed: " + error.GetType().Name;
                }
                // Only this operation's private SAF copies are removed. Shared pending maps remain isolated.
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                ImportTransferService.CancelTransfer = null;
                try { StopService(new Intent(this, typeof(ImportTransferService))); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    global::Android.Util.Log.Warn(Tag, "Map transfer service shutdown: " + error.GetType().Name);
                }
                finally
                {
                    cancellation.Dispose();
                    importCancellation = null;
                    Interlocked.Exchange(ref importBusy, 0);
                }
                RunOnUiThread(() =>
                {
                    if (IsDestroyed) return;
                    importDialog?.Dismiss();
                    RefreshStartupNotice();
                    resourceHomeTab = 1;
                    if (importManagementVisible) ShowImportManagement();
                    else ShowStartupNotice();
                });
            }
        });
    }

    List<string> CopySelectedMaps(IReadOnlyList<AndroidUri> selection, string staging, StringBuilder transferReport, CancellationToken token)
    {
        var paths = new List<string>();
        long batchBytes = 0;
        var buffer = new byte[64 * 1024];
        for (var index = 0; index < selection.Count; index++)
        {
            var name = "selection-" + (index + 1);
            long copied = 0;
            try
            {
                token.ThrowIfCancellationRequested();
                var source = ReadSelectedMapSource(selection[index]);
                name = source.Name;
                if (source.Size > MaximumMapFileBytes) throw new IOException("Selected file exceeds 64 MiB.");
                if (source.Size > MaximumMapBatchBytes - batchBytes) throw new IOException("Selection exceeds the 256 MiB transfer limit.");
                var available = new global::Android.OS.StatFs(staging).AvailableBytes;
                if (available < 2 * Math.Max(source.Size, MaximumMapFileBytes) + 64L * 1024 * 1024)
                    throw new IOException("Insufficient free space for map intake and validation.");
                // Each selected URI gets its own directory: equal basenames never overwrite one another.
                var slot = Path.Combine(staging, index.ToString("D4"));
                Directory.CreateDirectory(slot);
                var destination = Path.Combine(slot, name);
                using (var input = ContentResolver?.OpenInputStream(source.Uri) ?? throw new IOException("Selected file is unavailable or permission expired."))
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                {
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        var read = input.ReadAsync(buffer.AsMemory(), token).AsTask().GetAwaiter().GetResult();
                        if (read == 0) break;
                        if (read > MaximumMapFileBytes - copied || read > MaximumMapBatchBytes - batchBytes)
                            throw new IOException("Actual file data exceeds the map transfer size limit.");
                        output.Write(buffer, 0, read);
                        copied += read;
                        batchBytes += read;
                        ReportImportProgress(StartupCopy.IsChinese ? $"读取地图 {index + 1}/{selection.Count}" : $"Reading map {index + 1}/{selection.Count}", copied, Math.Max(0, source.Size), name);
                    }
                }
                if (source.Size >= 0 && source.Size != copied) throw new IOException("Actual size does not match the selected file metadata.");
                paths.Add(destination);
                transferReport.Append(name).Append(" | format=").Append(Path.GetExtension(name)).Append(" | bytes=").Append(copied)
                    .AppendLine(" | stage=SAF transfer | transferred for format checks (not yet admitted)");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // A broken URI must not discard the other selected maps. Only completed copies reach Stage.
                transferReport.Append(AndroidFailureReport.Sanitize(name, 512)).Append(" | format=").Append(Path.GetExtension(name))
                    .Append(" | bytes=").Append(copied).Append(" | stage=SAF transfer")
                    .Append(" | REJECTED / 未接收 | ").AppendLine(AndroidFailureReport.Sanitize(error.Message, 2048));
            }
        }
        return paths;
    }

    ImportSource ReadSelectedMapSource(AndroidUri uri)
    {
        using var cursor = ContentResolver?.Query(uri, new[] { OpenableColumns.DisplayName, OpenableColumns.Size }, null, null, null);
        if (cursor == null || !cursor.MoveToFirst()) throw new IOException("Unable to read selected file metadata.");
        var name = Path.GetFileName((cursor.GetString(0) ?? string.Empty).Replace('\\', '/'));
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) ||
            (extension != ".map" && extension != ".mpr" && extension != ".yrm" && extension != ".oramap" && extension != ".zip"))
            throw new IOException("Unsupported map file: " + AndroidFailureReport.Sanitize(name, 512));
        return new ImportSource(uri, name, cursor.IsNull(1) ? -1 : cursor.GetLong(1));
    }

    string ReadMapImportReport()
    {
        var chinese = StartupCopy.IsChinese;
        var text = new StringBuilder(chinese
            ? "支持 .map、.mpr、.yrm、.oramap 和地图 ZIP 包。\n地图先在独立区域检查；只有通过引擎验证的地图才会出现在列表中。待验证地图不会出现在列表中。选择“进入游戏并检查地图”后，在这里查看最终结果。\n\n"
            : "Supports .map, .mpr, .yrm, .oramap and ZIP map bundles.\nOnly accepted maps appear in the map list. Pending maps stay outside the list until engine validation. Choose Enter Game & Check Maps, then return here for final results.\n\n");
        try
        {
            var report = ThirdPartyMapImporter.ReadLatestReport(SupportPath);
            if (report == null) text.AppendLine(chinese ? "尚无地图验证报告。" : "No map validation report yet.");
            else
            {
                text.AppendLine(chinese ? "最近的地图检查结果：" : "Latest map validation results:");
                foreach (var file in report.Files)
                {
                    var status = file.Status switch
                    {
                        ThirdPartyMapStatus.Pending => chinese ? "待引擎验证" : "Pending engine validation",
                        ThirdPartyMapStatus.Accepted => chinese ? "已通过" : "Accepted",
                        ThirdPartyMapStatus.Duplicate => chinese ? "重复地图" : "Duplicate",
                        _ => chinese ? "已拒绝" : "Rejected",
                    };
                    text.Append(file.SourceName).Append(" | ").Append(status).Append("\n")
                        .Append(file.Format).Append(" | bytes=").Append(file.Size).Append(" | ").AppendLine(file.Stage)
                        .AppendLine(file.Reason).Append("SHA-256: ").AppendLine(file.Sha256).AppendLine();
                    foreach (var change in file.CompatibilityChanges) text.AppendLine("• " + change);
                }
            }
            var transfer = mapTransferReportFallback ?? (File.Exists(MapTransferReportPath) ? File.ReadAllText(MapTransferReportPath) : null);
            if (transfer != null) text.AppendLine().AppendLine(transfer);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            text.AppendLine(chinese ? "无法读取完整报告：" : "Unable to read the complete report:").AppendLine(error.Message);
        }
        return text.ToString();
    }

    void ShowMapImportResults() => ShowMapManagement(0);

    CancellationTokenSource? nativeMapCatalogCancellation;

    void ShowMapManagement(int tab, int mapPage = 0)
    {
        if (Volatile.Read(ref importBusy) != 0) return;
        nativeMapCatalogCancellation?.Cancel();
        nativeMapCatalogCancellation?.Dispose();
        nativeMapCatalogCancellation = new CancellationTokenSource();
        var catalogCancellation = nativeMapCatalogCancellation.Token;
        var chinese = StartupCopy.IsChinese;
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("地图检查结果", "Map check results"), "resources");
        var available = NativeButton(ShellCopy("已安装地图", "Installed maps"), () => ShowMapManagement(0));
        available.Selected = tab == 0;
        var results = NativeButton(ShellCopy("检查结果", "Check results"), () => ShowMapManagement(1));
        results.Selected = tab == 1;
        AddShellActions(panel, available, results, ImportAction(ShellCopy("导入第三方地图", "Import custom maps"), LaunchMapImportPicker));
        var body = AddShellScroll(panel, out _);
        body.AddView(NoticeText(tab == 0
            ? ShellCopy("实际已安装的遭遇战和战役地图；待检查的文件不计入此列表。", "Installed skirmish and campaign maps. Pending candidates are excluded.")
            : ShellCopy("只有通过引擎检查的地图会显示在游戏列表中。以下为最近一次导入的检查结果。", "Only maps accepted by engine validation appear in the game list. Results below describe the latest import."), 15, ShellMuted));
        var installedList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        if (tab == 0)
        {
            body.AddView(installedList);
            installedList.AddView(NoticeText(ShellCopy("正在读取已安装地图…", "Reading installed maps…"), 17, ShellMuted));
        }
        else try
        {
            var report = ThirdPartyMapImporter.ReadLatestReport(SupportPath);
            var files = report?.Files.ToArray();
            if (files == null || files.Length == 0)
                body.AddView(NoticeText(ShellCopy("尚无地图验证报告。", "No map validation report yet."), 17, ShellMuted));
            else foreach (var file in files)
            {
                var state = file.Status switch
                {
                    ThirdPartyMapStatus.Accepted => ShellCopy("● 已通过", "● Accepted"),
                    ThirdPartyMapStatus.Pending => ShellCopy("○ 待引擎验证", "○ Pending engine validation"),
                    ThirdPartyMapStatus.Duplicate => ShellCopy("○ 重复地图", "○ Duplicate"),
                    _ => ShellCopy("○ 未通过", "○ Rejected")
                };
                var text = NoticeText(file.SourceName + "    " + state + "\n" + file.Reason, 16,
                    file.Status == ThirdPartyMapStatus.Accepted ? Color.Rgb(112, 219, 129) : ShellText);
                text.SetPadding(Dp(6), Dp(10), Dp(6), Dp(10));
                body.AddView(text);
                AddShellRule(body);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            body.AddView(NoticeText(ShellCopy("无法读取完整报告：", "Unable to read the complete report: ") + error.Message, 16, ShellText));
        }
        AddShellActions(body, NativeButton(ShellCopy("查看详细报告", "View detailed report"), ShowMapReportDetails),
            NativeButton(ShellCopy("导出地图报告", "Export map report"), () => ExportDiagnosticText(ReadMapImportReport(), "nukehour-map-import-report.txt")));
        AddShellFooter(panel, NativeButton(ShellCopy("进入游戏并检查地图", "Enter Game & Check Maps"), ValidatePendingMaps),
            NativeButton(ShellCopy("返回资源管理", "Back to resources"), ShowImporterHome));
        PresentNativePage(page);
        refreshNativePage = () => ShowMapManagement(tab, mapPage);
        if (tab == 0)
        {
            var support = SupportPath;
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var installed = AndroidInstalledMapCatalog.Read(support, catalogCancellation);
                    RunOnUiThread(() =>
                    {
                        if (IsDestroyed || nativeDetailPage != page || catalogCancellation.IsCancellationRequested) return;
                        installedList.RemoveAllViews();
                        const int pageSize = 64;
                        var lastPage = Math.Max(0, (installed.Count - 1) / pageSize);
                        var currentPage = Math.Clamp(mapPage, 0, lastPage);
                        installedList.AddView(NoticeText(ShellCopy($"已安装 {installed.Count} 张地图", $"{installed.Count} installed maps"), 17, ShellText));
                        foreach (var entry in installed.Skip(currentPage * pageSize).Take(pageSize))
                        {
                            var category = entry.Campaign ? ShellCopy("战役", "Campaign") : ShellCopy("遭遇战", "Skirmish");
                            var state = entry.Readable ? ShellCopy("已安装", "Installed") : ShellCopy("元数据无法读取", "Metadata unreadable");
                            var row = NoticeText(entry.Title + "    " + category + " · " + state + "\n" + entry.FileName, 16, entry.Readable ? ShellText : ShellMuted);
                            row.SetPadding(Dp(6), Dp(10), Dp(6), Dp(10));
                            installedList.AddView(row);
                            AddShellRule(installedList);
                        }
                        if (lastPage > 0)
                        {
                            var previous = NativeButton(ShellCopy("上一页", "Previous"), () => ShowMapManagement(0, currentPage - 1));
                            previous.Enabled = currentPage > 0;
                            var next = NativeButton(ShellCopy("下一页", "Next"), () => ShowMapManagement(0, currentPage + 1));
                            next.Enabled = currentPage < lastPage;
                            AddShellActions(installedList, previous, next);
                        }
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    RunOnUiThread(() =>
                    {
                        if (IsDestroyed || nativeDetailPage != page || catalogCancellation.IsCancellationRequested) return;
                        installedList.RemoveAllViews();
                        installedList.AddView(NoticeText(ShellCopy("无法读取地图清单：", "Cannot read map inventory: ") + error.Message, 16, ShellMuted));
                    });
                }
            }, catalogCancellation);
        }
    }

    void ShowMapReportDetails()
    {
        var report = ReadMapImportReport();
        var page = NewImporterPage();
        var panel = AddDocumentPanel(page, ShellCopy("地图检查结果", "Map check results"), out var scroll, "maps");
        // The exported report remains complete when the on-screen excerpt is bounded.
        var excerpt = report.Length <= 48000 ? report : report[..48000] + ShellCopy("\n请导出报告查看全部结果。", "\nExport the report to view all results.");
        var text = NoticeText(excerpt, 16, ShellText);
        text.SetTextIsSelectable(true);
        scroll.AddView(text);
        AddShellFooter(panel, NativeButton(ShellCopy("导出地图报告", "Export map report"), () => ExportDiagnosticText(ReadMapImportReport(), "nukehour-map-import-report.txt")),
            NativeButton(ShellCopy("返回地图管理", "Back to maps"), ShowMapImportResults));
        PresentNativePage(page);
        refreshNativePage = ShowMapReportDetails;
    }

    bool CanValidatePendingMaps(RetailContentStatus status) =>
        status.CanLaunchBaseGame && ThirdPartyMapImporter.HasPending(SupportPath);

    void ShowMissingBaseForMaps() => ShowMapImportMessage(StartupCopy.IsChinese
        ? "请先补齐游戏资源；地图会保持待验证状态。" : "Complete game resource setup first. Maps remain pending until engine validation.");

    void ValidatePendingMaps()
    {
        if (!hostStarted) Startup.Begin(AndroidStartupMetrics.Route.PendingMaps);
        if (AndroidStartupMetrics.Optimized)
        {
            CheckLauncher(LauncherCheck.PendingMaps);
            return;
        }
        var status = InspectInstalledContent();
        if ((!status.CanEnterGame && !CanValidatePendingMaps(status)) || engineFailed)
        {
            ShowMissingBaseForMaps();
            return;
        }
        CloseNativePage();
        if (hostStarted)
        {
            CloseContentManagement();
            openRaHost?.ReloadImportedContent(); // The engine owns reinitialization and admission.
        }
        else EnterGame();
    }

    void ShowMapImportMessage(string message) => new AlertDialog.Builder(this)
        .SetTitle(StartupCopy.IsChinese ? "自定义地图导入" : "Custom Map Import")
        .SetMessage(message).SetPositiveButton("OK", (_, _) => { }).Show();
}
