using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Android.App;
using Android.Provider;
using Android.Views;
using Android.Widget;
using AndroidUri = Android.Net.Uri;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Android;

public partial class MainActivity
{
    ProgressBar? importProgressBar;
    TextView? importProgressDetails;
    readonly Stopwatch importPhaseClock = new();
    string progressPhase = string.Empty;
    long lastProgressUpdate;
    sealed record ImportSource(AndroidUri Uri, string Name, long Size);
    sealed record ResumeSource(string Uri, string Name, long Size);
    static int importBusy;
    CancellationTokenSource? importCancellation;
    string ResumeRecipe => Path.Combine(FilesDir!.AbsolutePath, "import-resume.json");
    string ImportIntake => Path.Combine(FilesDir!.AbsolutePath, "import-intake");

    void ResumeFileImport()
    {
        try
        {
            var recipe = JsonSerializer.Deserialize<ResumeSource[]>(File.ReadAllText(ResumeRecipe)) ?? throw new IOException("Resume record is empty.");
            BeginImport(staging => CopyImportSources(recipe.Select(x => new ImportSource(AndroidUri.Parse(x.Uri)!, x.Name, x.Size)), staging), resumable: true);
        }
        catch (Exception e) { ShowImportFailure((StartupCopy.IsChinese ? "无法恢复，请重新选择原文件夹：" : "Cannot resume; reselect the original folder: ") + e.Message, CaptureImportFailure(e, "resume recipe")); }
    }

    void WriteImportJournal(string phase, string detail)
    {
        try { File.WriteAllText(Path.Combine(FilesDir!.AbsolutePath, "last-import.txt"),
            DateTimeOffset.UtcNow.ToString("O") + "\nPhase: " + phase + "\n" + detail); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void KeepReadGrant(AndroidUri uri)
    {
        try { ContentResolver?.TakePersistableUriPermission(uri, global::Android.Content.ActivityFlags.GrantReadUriPermission); }
        catch (Exception) { /* Some providers require re-selection after process exit. */ }
    }


    void ShowImportProgress()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, StartupCopy.Current.ImportingTitle, "resources", allowNavigation: false);
        importProgressBar = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
            { Max = 1000, Indeterminate = true };
        RoundResourceProgress(importProgressBar);
        importProgressDetails = NoticeText(StartupCopy.IsChinese ? "正在扫描资源文件…" : "Scanning resource files…", 16, Gold);
        panel.AddView(importProgressBar, new LinearLayout.LayoutParams(-1, Dp(24)));
        panel.AddView(importProgressDetails, new LinearLayout.LayoutParams(-1, -2));
        progressPhase = string.Empty;
        lastProgressUpdate = 0;
        importDialog = new Dialog(this);
        importDialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        importDialog.SetContentView(page);
        importDialog.SetCancelable(false);
        importDialog.SetCanceledOnTouchOutside(false);
        importDialog.Show();
        importDialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        importDialog.Window?.SetBackgroundDrawableResource(global::Android.Resource.Color.Black);
        importDialog.Window?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);
        if (importDialog.Window != null && Window?.DecorView != null)
            importDialog.Window.DecorView.SystemUiFlags = Window.DecorView.SystemUiFlags;

    }

    void ReportImportProgress(string phase, long done, long total, string file = "")
    {
        importDiagnosticProgress = phase + "; file=" + file + "; done=" + done + "; total=" + total;
        var changed = progressPhase != phase;
        if (changed)
        {
            progressPhase = phase;
            importPhaseClock.Restart();
            lastProgressUpdate = -250;
        }
        var elapsed = importPhaseClock.ElapsedMilliseconds;
        if (!changed && done != total && elapsed - lastProgressUpdate < 250)
            return;
        lastProgressUpdate = elapsed;
        var chinese = StartupCopy.IsChinese;
        var percent = total > 0 ? Math.Clamp(done / (double)total, 0, 1) : 0;
        var remaining = ImportProgressEstimate.RemainingSeconds(done, total, elapsed / 1000d);
        var eta = remaining.HasValue
            ? (chinese ? $"本阶段预计剩余 {Math.Ceiling(remaining.Value):0} 秒" : $"Estimated phase remaining: {Math.Ceiling(remaining.Value):0} s")
            : (chinese ? "本阶段剩余时间：正在估算…" : "Estimating phase time remaining…");
        var sizes = total > 0 ? $"{percent:P0}  ·  {done / 1048576d:F1} / {total / 1048576d:F1} MiB" : "";
        var text = phase + "\n" + sizes + "\n" + eta + (file.Length > 0 ? "\n" + file : "");
        ImportTransferService.Update(ApplicationContext!, phase + (file.Length > 0 ? " · " + file : ""), done, total);
        RunOnUiThread(() =>
        {
            if (IsDestroyed || importProgressBar == null || importProgressDetails == null) return;
            importProgressBar.Indeterminate = total <= 0;
            importProgressBar.Progress = (int)(percent * 1000);
            importProgressDetails.Text = text;
        });
    }

    IReadOnlyList<ImportSource> ReadSelectedImportSources(IEnumerable<AndroidUri> selection)
    {
        var sources = new List<ImportSource>();
        var errors = new List<Exception>();
        var index = 0;
        foreach (var uri in selection)
        {
            importCancellation?.Token.ThrowIfCancellationRequested();
            ImportFileEvent("SELECTED #" + (++index) + "; provider=" + uri.Authority);
            try { sources.Add(ReadImportSource(uri)); }
            catch (Exception e) when (e is not OperationCanceledException && e is not OutOfMemoryException)
            {
                ImportFileEvent("SELECTED #" + index + "; METADATA_OR_TYPE_FAILED: " + e.GetType().Name + ": " + e.Message);
                errors.Add(e);
            }
        }
        if (errors.Count != 0) throw new System.AggregateException("Selected files failed metadata/type checks", errors);
        return sources;
    }

    ImportSource ReadImportSource(AndroidUri uri)
    {
        using var cursor = ContentResolver?.Query(uri, new[] { OpenableColumns.DisplayName, OpenableColumns.Size }, null, null, null);
        if (cursor == null || !cursor.MoveToFirst()) throw new IOException("Unable to read selected file metadata.");
        var name = Path.GetFileName(cursor.GetString(0));
        ImportFileEvent("SELECTED_METADATA name=" + name + "; declaredBytes=" + (cursor.IsNull(1) ? -1 : cursor.GetLong(1)));
        if (string.IsNullOrEmpty(name) || !PublicContentSafetyPolicy.IsSupportedDataFileName(name))
            throw new IOException("Unsupported resource file: " + name);
        return new ImportSource(uri, name.ToLowerInvariant(), cursor.IsNull(1) ? -1 : cursor.GetLong(1));
    }

    void CopyImportSources(IEnumerable<ImportSource> sources, string staging)
    {
        var files = new List<ImportSource>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        var known = true;
        ReportImportProgress(StartupCopy.IsChinese ? "检查资源组合与重复文件" : "Checking resource layout and duplicates", 0, 0);
        var candidates = sources.ToArray();
        for (var index = 0; index < candidates.Length; index++)
            ImportFileEvent("SOURCE #" + (index + 1) + "; name=" + candidates[index].Name + "; declaredBytes=" + candidates[index].Size + "; provider=" + candidates[index].Uri.Authority + "; status=NOT_COPIED");
        var resolved = RetailImportSelection.Resolve(candidates, x => x.Name, x => x.Size,
            x => ContentResolver?.OpenInputStream(x.Uri) ?? throw new IOException("Source permission unavailable"),
            x => AndroidUri.Decode(x.Uri.ToString()), importCancellation!.Token);
        foreach (var candidate in candidates.Where(x => !resolved.Contains(x)))
            ImportFileEvent("DEDUPLICATED identical content: " + candidate.Name);
        foreach (var source in resolved)
        {
            if (!names.Add(source.Name)) throw new IOException("Duplicate resource filename: " + source.Name);
            files.Add(source);
            known &= source.Size >= 0;
            total = checked(total + Math.Max(0, source.Size));
        }
        if (files.Count == 0) throw new IOException(StartupCopy.IsChinese ? "所选目录没有支持的游戏资源文件。" : "No supported resource files were found.");
        var progressTotal = known ? total : 0;
        importCancellation!.Token.ThrowIfCancellationRequested();
        // Reserve both intake and publication space plus a small filesystem margin.
        long retained = Directory.Exists(RetailContentDir) ? Directory.EnumerateFiles(RetailContentDir)
            .Where(x => !names.Contains(Path.GetFileName(x))).Sum(x => new FileInfo(x).Length) : 0;
        long intakeRemaining = files.Sum(x => Math.Max(0, x.Size -
            (File.Exists(Path.Combine(staging, x.Name)) ? new FileInfo(Path.Combine(staging, x.Name)).Length :
             File.Exists(Path.Combine(staging, x.Name + ".partial")) ? new FileInfo(Path.Combine(staging, x.Name + ".partial")).Length : 0)));
        var required = checked(intakeRemaining + total + retained + 64L * 1024 * 1024);
        if (new global::Android.OS.StatFs(FilesDir!.AbsolutePath).AvailableBytes < required)
            throw new IOException(StartupCopy.IsChinese ? "空间不足：需要为临时文件和资源发布预留空间。" : "Insufficient space for intake and resource publication.");
        var recipe = files.Select(x => new ResumeSource(x.Uri.ToString(), x.Name, x.Size)).ToArray();
        File.WriteAllText(ResumeRecipe + ".tmp", JsonSerializer.Serialize(recipe));
        File.Move(ResumeRecipe + ".tmp", ResumeRecipe, true);
        // This directory belongs only to the pending import; never alter installed data here.
        foreach (var stale in Directory.EnumerateFiles(staging))
        {
            var name = Path.GetFileName(stale);
            if (name.EndsWith(".partial", StringComparison.Ordinal)) name = name[..^8];
            if (!names.Contains(name)) File.Delete(stale);
        }
        long copied = 0;
        var phase = StartupCopy.IsChinese ? "1/3  读取或恢复手机文件" : "1/3  Reading or resuming selected files";
        ReportImportProgress(phase, 0, progressTotal);
        foreach (var source in files)
        {
            importCancellation.Token.ThrowIfCancellationRequested();
            try
            {
                ImportFileEvent("COPY_START name=" + source.Name + "; expectedBytes=" + source.Size);
                ResumableImportCopy.Copy(() => ContentResolver?.OpenInputStream(source.Uri) ?? throw new IOException("Source permission unavailable"),
                    Path.Combine(staging, source.Name), source.Size, importCancellation.Token,
                    done => ReportImportProgress(phase, copied + done, progressTotal, source.Name));
                var actual = new FileInfo(Path.Combine(staging, source.Name)).Length;
                ImportFileEvent("COPY_COMPLETE name=" + source.Name + "; actualBytes=" + actual);
                copied += actual;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ImportFileEvent("COPY_FAILED name=" + source.Name + "; " + e.GetType().Name + ": " + e.Message);
                throw new IOException(source.Name + ": " + e.Message, e);
            }
        }
        ReportImportProgress(phase, copied, progressTotal);
    }
}
