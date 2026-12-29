using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using OpenRA.Mods.RA2.Content;
using Android.Widget;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    const int MaximumImportReportCharacters = 2 * 1024 * 1024;
    readonly StringBuilder importFileEvents = new();
    void ImportFileEvent(string detail)
    {
        lock (importFileEvents)
        {
            if (importFileEvents.Length < 512 * 1024)
                importFileEvents.Append(DateTimeOffset.UtcNow.ToString("O")).Append(' ').AppendLine(AndroidFailureReport.Sanitize(detail, 2048));
            else if (importFileEvents.Length < 513 * 1024)
                importFileEvents.AppendLine("[event history truncated: 512 KiB limit]" + new string(' ', 1024));
        }
    }
    string importDiagnosticInventory = "not scanned";
    string importDiagnosticProgress = "not started";
    string importDiagnosticMode = "selection";
    string ImportReportPath => Path.Combine(FilesDir!.AbsolutePath, "last-import-diagnostic.txt");

    void CaptureImportInventory(string staging)
    {
        var text = new StringBuilder();
        try
        {
            var count = 0;
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var file in new DirectoryInfo(staging).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (++count > 4096 || text.Length > 1024 * 1024)
                {
                    text.AppendLine("[inventory truncated: 4096 files / 1 MiB]");
                    break;
                }
                present.Add(file.Name);
                var verdict = clock.Elapsed.TotalSeconds < 20 ? RetailImportFileDiagnostics.Check(file.FullName) : "NOT_CHECKED: diagnostic time budget exceeded";
                text.Append("#").Append(count).Append(' ').Append(AndroidFailureReport.Sanitize(file.Name, 512))
                    .Append("; actualBytes=").Append(file.Length).Append("; ").AppendLine(AndroidFailureReport.Sanitize(verdict, 4096));
            }
            text.Append("Listed entries: ").Append(Math.Min(count, 4096)).AppendLine();
            foreach (var required in new[] { "ra2.mix", "language.mix", "ra2md.mix", "langmd.mix" })
                text.Append("Required archive presence: ").Append(required).Append(" = ").AppendLine(present.Contains(required) ? "PRESENT (see per-file validation)" : "ABSENT from this intake");
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            text.AppendLine("Inventory read failure: " + AndroidFailureReport.Sanitize(e.ToString()));
        }
        importDiagnosticInventory = text.ToString();
    }

    AndroidFailureReport CaptureImportFailure(Exception error, string phase)
    {
        string free;
        try { free = new global::Android.OS.StatFs(FilesDir!.AbsolutePath).AvailableBytes.ToString(); }
        catch (Exception e) { free = "unavailable: " + e.GetType().Name; }
        string installed;
        try
        {
            var status = InspectInstalledContent();
            installed = "profile=" + status.Profile + "; base=" + status.Base + "; yuri=" + status.Yuri +
                "; maps=" + status.Maps + "; missingBase=" + string.Join(",", status.MissingBaseFiles) +
                "; missingYuri=" + string.Join(",", status.MissingYuriFiles);
        }
        catch (Exception e) { installed = "unavailable: " + e.GetType().Name; }
        var report = AndroidFailureReport.Capture(error, new AndroidFailureReportContext(
            Build: ProductVersionText(),
            Device: global::Android.OS.Build.Manufacturer + " " + global::Android.OS.Build.Model,
            System: "Android " + global::Android.OS.Build.VERSION.Release,
            Phase: "import: " + phase));
        string events;
        lock (importFileEvents) events = importFileEvents.ToString();
        var extra = "\nImport diagnostics\nMode: " + importDiagnosticMode + "\nFree bytes: " + free +
            "\nInstalled content before import: " + installed + "\nProgress: " + AndroidFailureReport.Sanitize(importDiagnosticProgress) +
            "\nSource selection / copy event history:\n" + events +
            "\nPer-file intake validation:\n" + importDiagnosticInventory +
            "\nSource locations are relative to the selected folder. No source file contents, absolute URIs or pairing credentials are included.\n";
        // Keep exception details and inventory within the same export size bound.
        var room = MaximumImportReportCharacters - extra.Length;
        var body = report.Text.Length <= room ? report.Text : report.Text[..Math.Max(0, room - 40)] + "\n[exception report truncated]\n";
        report = report with { Text = body + extra };
        try { File.WriteAllText(ImportReportPath, report.Text); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            var note = "\nReport persistence failed: " + e.GetType().Name;
            report = report with { Text = report.Text[..Math.Min(report.Text.Length, MaximumImportReportCharacters - note.Length)] + note };
        }
        return report;
    }

    void SaveSuccessfulImportReport(string staging, RetailImportResult result)
    {
        // Record skipped ancillary ZIPs before deleting intake. Logging must never
        // turn an already committed import into a failure.
        try
        {
            CaptureImportInventory(staging);
            string events;
            lock (importFileEvents) events = importFileEvents.ToString();
            var report = "Import report version: 1\nOutcome: " + (result.Files.Any(file => file.State == RetailImportFileState.Failed) ? "PARTIAL_SUCCESS" : "SUCCESS") + "\nCaptured UTC: " + DateTimeOffset.UtcNow.ToString("O") +
                "\nBuild: " + ProductVersionText() + "\nMode: " + importDiagnosticMode +
                "\nSource selection / copy event history:\n" + events +
                "\nPer-file intake validation (SKIPPED entries were not published):\n" + importDiagnosticInventory +
                "\nFinal publication results:\n" + string.Join("\n", result.Files.Select(file =>
                    file.State + " " + Path.GetFileName(file.FileName) + ": " + AndroidFailureReport.Sanitize(file.Message)));
            if (report.Length > MaximumImportReportCharacters)
                report = report[..(MaximumImportReportCharacters - 40)] + "\n[import report truncated]\n";
            File.WriteAllText(ImportReportPath, report);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn(Tag, "Import succeeded; report persistence failed: " + e.GetType().Name);
        }
    }

    void ExportLastImportReport()
    {
        try
        {
            if (!File.Exists(ImportReportPath))
            {
                Toast.MakeText(this, StartupCopy.IsChinese ? "暂无导入日志。" : "No import report yet.", ToastLength.Long)?.Show();
                return;
            }
            ExportDiagnosticText(File.ReadAllText(ImportReportPath), "nukehour-import-diagnostic.txt");
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Toast.MakeText(this, StartupCopy.IsChinese ? "无法读取导入日志。" : "Cannot read the import report.", ToastLength.Long)?.Show();
        }
    }
}
