using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    const int ModImportRequest = 1111;
    bool modOperationBusy;
    string modOperationStatus = "";
    ModManagement ModManager() => new(Path.Combine(SupportPath, "Mods"));

    void ShowModManagement()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("Mod 管理", "Mods"), "resources", allowNavigation: !modOperationBusy);
        var body = AddShellScroll(panel, out _);
        body.AddView(NoticeText(ShellCopy("导入《共和国之辉》等 Mod 的 ZIP。资源保存在应用私有目录，Windows EXE / DLL 不会运行。", "Import a Mod ZIP, including Republic of China. Resources stay in private storage; Windows EXE / DLL files never run."), 16, ShellText));
        body.AddView(NoticeText(ShellCopy("模式切换需要退出并重新打开应用，当前对局不受影响。兼容性为实验性，部分玩法与原版美术可能不同。", "Quit and reopen the app to switch modes; the current match is unaffected. Compatibility is experimental; some gameplay and original artwork may differ."), 16, ShellMuted));
        var import = NativeButton(ShellCopy("导入 Mod ZIP", "Import Mod ZIP"), LaunchModPicker);
        var original = NativeButton(ShellCopy("使用原版模式", "Use Base Mode"), () => _ = RunModOperation(() => ModManager().Deactivate()));
        import.Enabled = original.Enabled = !modOperationBusy;
        AddShellActions(body, import, original);
        var refresh = NativeButton(ShellCopy("刷新列表", "Refresh List"), ShowModManagement);
        refresh.Enabled = !modOperationBusy; AddShellActions(body, refresh);
        body.AddView(NoticeText(modOperationBusy ? ShellCopy("正在处理，请稍候…", "Working, please wait…") : modOperationStatus, 16, ShellText));
        if (!modOperationBusy)
        {
            var loading = NoticeText(ShellCopy("正在读取 Mod…", "Loading Mods…"), 16, ShellMuted);
            body.AddView(loading);
            _ = Task.Run(() =>
            {
                try
                {
                    var manager = ModManager(); var mods = manager.List(); var active = manager.Active?.Id; var catalogErrors = manager.CatalogErrors.ToArray();
                    var packages = ModPackageLibrary.Open(SupportPath).ReadCatalog();
                    RunOnUiThread(() =>
                    {
                        if (modOperationBusy || page.Parent == null) return;
                        loading.Visibility = global::Android.Views.ViewStates.Gone;
                        body.AddView(NoticeText(active == null ? ShellCopy("已选择：原版模式", "Selected: Base Mode") : ShellCopy("所选 Mod 将在重启后应用。", "Selected Mod applies after restart."), 16, ShellText));
                        foreach (var error in catalogErrors) body.AddView(NoticeText(error, 16, ShellText));
                        foreach (var package in packages)
                        {
                            AddShellRule(body);
                            var name = package.Name.TryGetValue("zh-Hans", out var zh) && ShellCopy("中", "en") == "中" ? zh :
                                package.Name.TryGetValue("en", out var en) ? en : package.Name.OrderBy(p => p.Key, StringComparer.Ordinal).First().Value;
                            body.AddView(NoticeText(name + " · " + package.Version, 20, ShellText));
                            body.AddView(NoticeText(package.Author + " · " + (package.InstalledBytes / 1048576d).ToString("0.0") + " MB", 16, ShellMuted));
                            var description = package.Description.TryGetValue(ShellCopy("zh-Hans", "en"), out var text) ? text : package.Description.Values.FirstOrDefault();
                            if (!string.IsNullOrWhiteSpace(description)) body.AddView(NoticeText(description, 16, ShellText));
                            body.AddView(NoticeText(ShellCopy("在遭遇战或自定义联机房间选择此 Mod。", "Select this Mod in skirmish or a custom multiplayer room."), 16, ShellMuted));
                        }
                        foreach (var mod in mods)
                        {
                            var disabledAfterCheck = mod.Reports?.Any(r => r?.StartsWith("Disabled after compatibility validation failure:", StringComparison.Ordinal) == true) == true;
                            AddShellRule(body);
                            body.AddView(NoticeText(mod.Name + (mod.Id == active ? ShellCopy(" · 已选择", " · Selected") : ""), 20, ShellText));
                            body.AddView(NoticeText(ShellCopy($"规则：{(mod.Rules?.Length ?? 0)} · 地图：{(mod.Maps?.Length ?? 0)}\n兼容性：待引擎检查", $"Rules: {(mod.Rules?.Length ?? 0)} · Maps: {(mod.Maps?.Length ?? 0)}\nCompatibility: pending engine checks"), 16, ShellMuted));
                            if (disabledAfterCheck) body.AddView(NoticeText(ShellCopy("已停用：兼容性检查失败。详见下方报告。", "Disabled: compatibility validation failed. See the report below."), 16, ShellText));
                            var select = NativeButton(disabledAfterCheck ? ShellCopy("重试此模式", "Retry Mode") : ShellCopy("选择此模式", "Select Mode"), () => _ = RunModOperation(() => ModManager().Activate(mod.Id)));
                            select.Enabled = (mod.Rules?.Length ?? 0) > 0; AddShellActions(body, select);
                            body.AddView(NoticeText(ShellCopy("导入报告\n", "Import Report\n") + ((mod.Reports?.Length ?? 0) == 0 ? ShellCopy("无导入警告，运行兼容性仍待检查。", "No import warnings; runtime compatibility still needs checking.") : string.Join("\n", mod.Reports ?? Array.Empty<string>())), 15, ShellText));
                        }
                        if (mods.Count == 0 && packages.Count == 0) body.AddView(NoticeText(ShellCopy("尚未导入 Mod。", "No Mods imported yet."), 16, ShellText));
                    });
                }
                catch (Exception e) { RunOnUiThread(() => { if (page.Parent != null) { loading.Visibility = global::Android.Views.ViewStates.Gone; body.AddView(NoticeText(ShellCopy("读取失败，可刷新重试：", "Load failed; refresh to retry: ") + e.Message, 16, ShellText)); } }); }
            });
        }
        PresentNativePage(page);
        refreshNativePage = ShowModManagement;
    }

    void LaunchModPicker()
    {
        if (modOperationBusy) return;
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument); intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*"); intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            externalActivityInProgress = true; StartDocumentPicker(intent, ModImportRequest);
        }
        catch (ActivityNotFoundException e) { externalActivityInProgress = false; modOperationStatus = e.Message; ShowModManagement(); }
    }

    void HandleModImportSelection(Result result, Intent? data)
    {
        if (result != Result.Ok || data?.Data is not { } uri) return;
        _ = RunModOperation(() =>
        {
            var path = Path.Combine(CacheDir!.AbsolutePath, "mod-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (var input = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Unable to read Mod ZIP."))
                using (var output = File.Create(path))
                {
                    var buffer = new byte[65536]; long total = 0; int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                    { total += read; if (total > 2L * 1024 * 1024 * 1024) throw new IOException("Mod ZIP exceeds 2 GiB."); output.Write(buffer, 0, read); }
                }
                using var metadata = ContentResolver.Query(uri, new[] { global::Android.Provider.OpenableColumns.DisplayName }, null, null, null);
                var name = metadata?.MoveToFirst() == true ? Path.GetFileNameWithoutExtension(metadata.GetString(0)) : "Imported Mod";
                if (ModPackageLibrary.IsStandardArchive(path)) ModPackageLibrary.Import(SupportPath, path);
                else ModManager().Import(path, name ?? "Imported Mod");
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        });
    }

    async Task RunModOperation(Action action)
    {
        if (modOperationBusy) return;
        modOperationBusy = true; modOperationStatus = ""; ShowModManagement();
        try { await Task.Run(action); modOperationStatus = ShellCopy("已保存。标准 Mod 可在遭遇战或联机房间中选择；旧版 Mod 切换需重启。", "Saved. Select standard Mods in skirmish or a multiplayer room; legacy Mod switching requires restart."); }
        catch (Exception e) { modOperationStatus = ShellCopy("操作失败，可重试：", "Operation failed; retry: ") + e.Message; }
        finally { modOperationBusy = false; RunOnUiThread(ShowModManagement); }
    }
}
