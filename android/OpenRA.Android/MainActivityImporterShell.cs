using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using OpenRA.Mods.RA2.Content;
using Color = Android.Graphics.Color;
using Path = System.IO.Path;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    bool TacticalImporter
    {
        get
        {
            if (Game.Settings != null) return Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded;
            try
            {
                var root = new MiniYaml(string.Empty, MiniYaml.FromFile(Path.Combine(SupportPath, "settings.yaml")));
                return root.NodeWithKeyOrDefault("Game")?.Value.NodeWithKeyOrDefault("MenuTheme")?.Value.Value == "TacticalRounded";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is YamlException) { return false; }
        }
    }

    static readonly Color ShellText = Color.Rgb(240, 235, 223);
    static readonly Color ShellMuted = Color.Rgb(178, 185, 185);
    Bitmap? importerHeaderBitmap;
    Bitmap? importerBodyBitmap;
    bool importerHeaderLoaded;
    int ShellActionHeight => IsNativeTablet ? 52 : 48;
    static string ShellCopy(string chinese, string english) => StartupCopy.IsChinese ? chinese : english;

    FrameLayout NewImporterPage() => new(this) { Clickable = true, Focusable = true };

    // Layout is in Android dp, using the actual resource configuration for device
    // class. Render resolution and the engine's UI scale never select phone mode.
    LinearLayout AddImporterShell(FrameLayout page, string title, string selected, Action? beforeNavigation = null, bool allowNavigation = true, Action? transferHelp = null)
    {
        page.SetBackgroundColor(Color.Rgb(7, 10, 11));
        var shell = new LauncherShellLayout(this, LauncherArtworkBackground(), Dp(6), Dp(24), Dp(IsNativeTablet ? 84 : 72)) { Orientation = Orientation.Vertical };
        shell.Background = LauncherArtworkBackground();
        page.AddView(shell, new FrameLayout.LayoutParams(-1, -1));
        if (!importerHeaderLoaded)
        {
            importerHeaderLoaded = true;
            // LauncherArtworkBackground already decoded the same bitmap above.
            // Only the fallback decode is owned by this scope.
            using var decoded = AndroidStartupMetrics.Optimized && launcherShellArtwork != null
                ? null : DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-v4/shell.png");
            var source = decoded ?? launcherShellArtwork;
            if (source != null)
            {
                var headerHeight = Math.Max(1, source.Height * 94 / 1000);
                importerHeaderBitmap = Bitmap.CreateBitmap(source, 0, 0, source.Width, headerHeight);
            }
        }
        var headerRatio = importerHeaderBitmap == null ? 143d / 1536 : importerHeaderBitmap.Height / (double)importerHeaderBitmap.Width;
        var header = new ImporterHeaderFrame(this, headerRatio);
        header.SetBackgroundColor(TacticalImporter ? Color.Rgb(5, 24, 43) : Color.Rgb(105, 13, 17));
        var headerImage = new ImageView(this);
        // Exact measured source aspect ratio: fills the complete width without
        // letterbox margins, including during the first native layout pass.
        headerImage.SetScaleType(ImageView.ScaleType.FitXy);
        if (importerHeaderBitmap != null)
        {
            headerImage.SetImageBitmap(importerHeaderBitmap);
            headerImage.ContentDescription = "NUKE HOUR";
            header.AddView(headerImage, new FrameLayout.LayoutParams(-1, -1));
        }
        else
        {
            var brand = NoticeText("★  NUKE HOUR", IsNativeTablet ? 34 : 25, ShellText);
            brand.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
            brand.Gravity = GravityFlags.CenterVertical;
            brand.SetPadding(Dp(18), 0, 0, 0);
            header.AddView(brand, new FrameLayout.LayoutParams(-1, -1));
        }
        var version = NoticeText(ProductVersionText().Replace("NUKE HOUR ", ""), IsNativeTablet ? 12 : 10, ShellText);
        version.Gravity = GravityFlags.CenterVertical | GravityFlags.End;
        void AlignVersion()
        {
            version.SetPadding(0, 0, Dp(IsNativeTablet ? 28 : 24), 0);
        }
        header.LayoutChange += (_, _) => AlignVersion();
        AlignVersion();
        header.AddView(version, new FrameLayout.LayoutParams(-1, -1));
        shell.AddView(header, new LinearLayout.LayoutParams(-1, -2));

        var lowerFrame = new FrameLayout(this);
        shell.AddView(lowerFrame, new LinearLayout.LayoutParams(-1, 0, 1));
        if (importerBodyBitmap != null)
        {
            var bodyArtwork = new ImageView(this);
            bodyArtwork.SetScaleType(ImageView.ScaleType.FitXy);
            bodyArtwork.SetImageBitmap(importerBodyBitmap);
            lowerFrame.AddView(bodyArtwork, new FrameLayout.LayoutParams(-1, -1));
        }
        var lower = new LinearLayout(this) { Orientation = Orientation.Vertical };
        lowerFrame.AddView(lower, new FrameLayout.LayoutParams(-1, -1));
        // Match the six-dp inner rail inset. Corner clipping supplies the curve.
        lower.SetPadding(Dp(6), Dp(4), Dp(6), Dp(6));
        var navigation = new LauncherNavigationLayout(this, Dp(18)) { Orientation = Orientation.Horizontal };
        navigation.SetBackgroundColor(Color.Transparent);
        navigation.SetPadding(0, 0, 0, 0);
        void Nav(string key, string label, Action action)
        {
            var button = NativeButton(label, () =>
            {
                if (engineFailed || launcherChecking || !allowNavigation) return;
                if (transferHelp == null) beforeNavigation?.Invoke();
                action();
            });
            button.Background = LauncherNavigationBackground(key == selected, key == "home", key == "about");
            button.Foreground = null;
            button.TranslationY = 0;
            button.TranslationZ = 0;
            button.Elevation = 0;
            button.Enabled = allowNavigation && !engineFailed;
            button.Selected = key == selected;
            button.Gravity = GravityFlags.Center;
            button.SetIncludeFontPadding(false);
            button.SetTextSize(global::Android.Util.ComplexUnitType.Sp, IsNativeTablet ? 22 : 19);
            button.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
            var iconEnd = label.IndexOf("  ", StringComparison.Ordinal);
            if (iconEnd > 0)
            {
                var navigationLabel = new global::Android.Text.SpannableString(label);
                navigationLabel.SetSpan(new global::Android.Text.Style.RelativeSizeSpan(1.4f),
                    0, iconEnd, global::Android.Text.SpanTypes.ExclusiveExclusive);
                button.TextFormatted = navigationLabel;
            }
            SetLauncherNavigationIcon(button, key, label);
            button.SetPadding(Dp(8), 0, Dp(8), 0);
            button.SetMinimumHeight(Dp(44));
            navigation.AddView(button, new LinearLayout.LayoutParams(0, -1, 1));
        }
        if (transferHelp != null)
        {
            Nav("help", ShellCopy("▥  查看帮助", "▥  View help"), transferHelp);
            Nav("back", ShellCopy("‹  返回", "‹  Back"), () => beforeNavigation?.Invoke());
        }
        else
        {
            Nav("home", ShellCopy("首页", "Home"), ShowLauncherHome);
            Nav("resources", ShellCopy("资源管理", "Resources"), ShowLauncherResources);
            Nav("thanks", ShellCopy("特别鸣谢", "Thanks"), () => ShowThanksPage());
            Nav("about", ShellCopy("关于程序", "About"), ShowLauncherAbout);
        }

        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(Dp(IsNativeTablet ? 24 : 16), Dp(12), Dp(IsNativeTablet ? 24 : 16), Dp(12));
        lower.AddView(panel, new LinearLayout.LayoutParams(-1, 0, 1));
        lower.AddView(navigation, new LinearLayout.LayoutParams(-1, Dp(IsNativeTablet ? 72 : 60))
            { TopMargin = Dp(6) });
        return panel;
    }

    void AddShellRule(LinearLayout panel)
    {
        var rule = new View(this);
        rule.SetBackgroundColor(Color.Rgb(82, 91, 91));
        panel.AddView(rule, new LinearLayout.LayoutParams(-1, Dp(1)) { BottomMargin = Dp(8) });
    }

    LinearLayout AddShellScroll(LinearLayout panel, out ScrollView scroll)
    {
        scroll = new ScrollView(this) { FillViewport = true };
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(body, new FrameLayout.LayoutParams(-1, -2));
        panel.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        return body;
    }

    void AddShellTabs(LinearLayout panel, params Button[] buttons)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var button in buttons)
        {
            var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };
            button.SetBackgroundColor(Color.Transparent);
            button.SetTextColor(button.Selected ? Color.Rgb(242, 213, 160) : ShellMuted);
            tab.AddView(button, new LinearLayout.LayoutParams(-1, 0, 1));
            var indicator = new View(this);
            indicator.SetBackgroundColor(button.Selected ? Color.Rgb(242, 213, 160) : Color.Rgb(72, 78, 77));
            tab.AddView(indicator, new LinearLayout.LayoutParams(-1, Dp(3)));
            row.AddView(tab, new LinearLayout.LayoutParams(0, -1, 1));
        }
        panel.AddView(row, new LinearLayout.LayoutParams(-1, Dp(ShellActionHeight)) { BottomMargin = Dp(12) });
    }

    void AddShellActions(LinearLayout panel, params Button[] buttons)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (var i = 0; i < buttons.Length; i++)
            row.AddView(buttons[i], new LinearLayout.LayoutParams(0, -1, 1) { LeftMargin = i == 0 ? 0 : Dp(8) });
        panel.AddView(row, new LinearLayout.LayoutParams(-1, Dp(ShellActionHeight)) { TopMargin = Dp(8), BottomMargin = Dp(4) });
    }

    void AddShellFooter(LinearLayout panel, params Button[] buttons) => AddCompactShellActions(panel, buttons);

    void AddCompactShellActions(LinearLayout panel, params Button[] buttons)
    {
        var footer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        // This is a sibling AFTER the weighted scroll/plaque, so only the body
        // scrolls. The shell owns the safe inset from the painted metal frame.
        panel.AddView(footer, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Dp(8) });
        void Arrange(int availableWidth)
        {
            foreach (var button in buttons)
                (button.Parent as ViewGroup)?.RemoveView(button);
            footer.RemoveAllViews();
            var columns = Math.Clamp(availableWidth / Dp(96), 1, Math.Max(1, buttons.Length));
            var width = Math.Min(Dp(IsNativeTablet ? 188 : 160), Math.Max(Dp(44), (availableWidth - Dp(8) * (columns - 1)) / columns));
            for (var first = 0; first < buttons.Length; first += columns)
            {
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.End | GravityFlags.Bottom);
                row.AddView(new View(this), new LinearLayout.LayoutParams(0, -1, 1));
                for (var i = first; i < Math.Min(buttons.Length, first + columns); i++)
                    row.AddView(buttons[i], new LinearLayout.LayoutParams(width, -1) { LeftMargin = i == first ? 0 : Dp(8) });
                footer.AddView(row, new LinearLayout.LayoutParams(-1, Dp(ShellActionHeight)) { TopMargin = first == 0 ? 0 : Dp(8) });
            }
        }
        Arrange(Dp(IsNativeTablet ? 188 : 160) * Math.Max(1, buttons.Length));
        var previousWidth = 0;
        footer.LayoutChange += (_, _) =>
        {
            if (footer.Width <= 0 || footer.Width == previousWidth) return;
            previousWidth = footer.Width;
            Arrange(previousWidth);
        };
    }

    sealed class ImporterHeaderFrame : FrameLayout
    {
        readonly double aspectRatio;
        public ImporterHeaderFrame(global::Android.Content.Context context, double aspectRatio) : base(context) => this.aspectRatio = aspectRatio;
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            var width = MeasureSpec.GetSize(widthMeasureSpec);
            var height = Math.Max(1, (int)Math.Round(width * aspectRatio));
            base.OnMeasure(widthMeasureSpec, MeasureSpec.MakeMeasureSpec(height, MeasureSpecMode.Exactly));
        }
    }

    Button ImportAction(string title, Action action) => NativeButton(title, () =>
    {
        if (Volatile.Read(ref importBusy) == 0) action();
        else Toast.MakeText(this, ShellCopy("正在导入，请稍候。", "Import in progress. Please wait."), ToastLength.Short)?.Show();
    });

    void ShowImporterHome() => ShowLauncherResources();

    void ShowLauncherResources() => ShowLauncherResources(null);

    void ShowLauncherResources(LauncherState? known)
    {
        CloseNativePage();
        launcherHomeVisible = false;
        if (hostStarted) BuildImportManagement(known);
        else BuildStartupNotice(known);
    }

    int resourceHomeTab;

    void PopulateResourceHome(LinearLayout panel, bool management)
    {
        enterGameButton = null;
        resourceStatusList = null;
        resourceStatusScroll = null;
        var cards = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        panel.AddView(cards, new LinearLayout.LayoutParams(-1, -1));
        importStatusLabel = null;
        gameImportTitle = AddResourceImportTile(cards, 0, ShellCopy("游戏导入", "Game import"), ShowGameImportSources);
        AddResourceImportTile(cards, 1, ShellCopy("地图导入", "Map import"), LaunchMapImportPicker);
        AddResourceImportTile(cards, 2, ShellCopy("存档导入", "Save import"), () => LaunchImportPicker(false, savesOnly: true));
        AddResourceImportTile(cards, 3, ShellCopy("导入帮助", "Import help"), ShowResourceImportHelp);
    }

    TextView? gameImportTitle;

    TextView AddResourceImportTile(LinearLayout row, int icon, string title, Action action)
    {
        var tile = AddLauncherCard(row, icon, title);
        var states = new StateListDrawable();
        states.AddState(new[] { global::Android.Resource.Attribute.StatePressed }, LauncherControlBackground(1));
        states.AddState(new[] { global::Android.Resource.Attribute.StateFocused }, LauncherControlBackground(1));
        states.AddState(Array.Empty<int>(), LauncherControlBackground(0));
        tile.Background = states;
        tile.Clickable = true;
        tile.Focusable = true;
        tile.ContentDescription = title;
        tile.Click += (_, _) => { if (!launcherChecking && Volatile.Read(ref importBusy) == 0) action(); };
        return (TextView)tile.GetChildAt(1)!;
    }

    void ShowGameImportSources()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("游戏导入", "Game import"), "resources");
        var choices = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        panel.AddView(choices, new LinearLayout.LayoutParams(-1, -1));
        AddResourceImportTile(choices, 0, ShellCopy("从手机导入", "Import from phone"), () => LaunchImportPicker(false));
        AddResourceImportTile(choices, 1, ShellCopy("从电脑导入", "Import from computer"), ShowLanImport);
        PresentNativePage(page);
        refreshNativePage = ShowGameImportSources;
    }

    void ShowResourceImportHelp()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, string.Empty, "resources");
        var body = AddShellScroll(panel, out _);
        void Section(string title, string content)
        {
            var heading = NoticeText(title, IsNativeTablet ? 22 : 19, ShellText);
            heading.SetTypeface(Typeface.Default, TypefaceStyle.Bold);
            heading.SetPadding(0, Dp(12), 0, Dp(6));
            body.AddView(heading);
            body.AddView(NoticeText(content, IsNativeTablet ? 18 : 16, ShellMuted));
        }
        Section(ShellCopy("游戏资源", "Game resources"), ShellCopy(
            "请使用自己合法拥有的《红色警戒2》或《尤里的复仇》完整原版游戏文件。支持直接导入完整游戏目录打包成的 ZIP，无需事先解压；也可以导入实际游戏资源文件。\n基础游戏需要 ra2.mix、language.mix；尤里的复仇还需要 ra2md.mix、langmd.mix。地图来源包括 multi.mix、multimd.mix，战役来源包括 maps01.mix、maps02.mix 等原版资源。请尽量选择完整游戏文件夹，避免遗漏音频、地图和战役文件。",
            "Use a complete original copy of Red Alert 2 or Yuri's Revenge that you legally own. Import a ZIP containing the complete installed game directory directly, without extracting it first, or select the actual game resource files.\nThe base game requires ra2.mix and language.mix. Yuri's Revenge additionally requires ra2md.mix and langmd.mix. Map sources include multi.mix and multimd.mix; campaign sources include maps01.mix and maps02.mix. Choose the complete game folder to avoid missing audio, maps or campaigns."));
        Section(ShellCopy("正确的导入方法", "How to import"), ShellCopy(
            "从手机导入：点击“游戏导入 → 从手机导入”，在系统文件选择器中选择完整游戏目录的 ZIP，或多选游戏资源文件。ZIP 可直接导入，无需解压。\n从电脑导入：手机与电脑连接同一网络，点击“从电脑导入”，按页面提供的网址和说明上传游戏资源，并在网页中开始导入。导入期间保持应用运行，等待完成。",
            "From phone: choose Game import → Import from phone, select a ZIP of the complete game directory or select multiple game resource files. ZIP files can be imported directly without extraction.\nFrom computer: connect both devices to the same network, choose Import from computer, follow the displayed address and upload instructions, then start importing on the web page. Keep the app running until completion."));
        Section(ShellCopy("不支持的资源与错误做法", "Unsupported sources and common mistakes"), ShellCopy(
            "不要导入精简版、魔改版或第三方 MOD 版作为基础游戏资源。这些版本可能删减、替换或修改原版文件，导致资源缺失、规则不兼容或无法运行。\n不要直接导入安装包，例如 .exe、.msi、.iso、.apk、.ipa，或只包含这些安装程序的压缩包（完整游戏目录的 ZIP 支持直接导入）。安装程序、磁盘镜像和其他平台的客户端不能代替游戏资源目录。\n不要只导入快捷方式、启动程序、截图、预览图片，或随意修改文件扩展名。不要混用不同修改版的资源。",
            "Do not use stripped-down, modified or third-party MOD editions as base game resources. Removed or replaced original files can cause missing assets, incompatible rules or startup failures.\nDo not import installers such as .exe or .msi, disk images such as .iso, app packages such as .apk or .ipa, or archives containing only installers (ZIPs of complete game directories are supported directly). Installers and clients for other platforms cannot replace the actual game resource folder.\nShortcuts, launch executables, screenshots and preview images are not game resources. Renaming extensions does not convert files. Do not mix resources from modified editions."));
        Section(ShellCopy("地图与存档", "Maps and saves"), ShellCopy(
            "地图导入支持 .map、.mpr、.yrm、.oramap 和地图 ZIP 包。地图必须通过兼容性检查后才能使用；包含额外 MOD 规则或缺失素材的地图可能不受支持。地图图片不能作为地图导入。\n存档请使用本程序导出的存档文件或含地图的分享包。其他引擎或原版游戏的存档不能直接读取。建议分享包含原地图的存档包；单独的旧存档仍可能需要另外导入完全对应的地图。",
            "Map import supports .map, .mpr, .yrm, .oramap and ZIP map bundles. Maps must pass compatibility checks. Maps requiring additional MOD rules or unavailable assets may be unsupported. Preview images are not playable maps.\nUse saves exported by this app or its map-inclusive save sharing packages. Saves from the original game or other engines cannot be loaded directly. Prefer sharing a save package containing its map; standalone older saves may still require their exact map to be imported separately."));
        PresentNativePage(page);
        refreshNativePage = ShowResourceImportHelp;
    }

    void RefreshResourceRows(RetailContentStatus status)
    {
        if (gameImportTitle != null)
            gameImportTitle.Text = status.CanLaunchBaseGame
                ? ShellCopy("游戏已导入", "Game imported") : ShellCopy("游戏导入", "Game import");
        if (resourceStatusList == null) return;
        resourceStatusList.RemoveAllViews();
        void Row(string title, string sources, ContentState state)
        {
            var ready = state == ContentState.Ready;
            var row = NoticeText((ready ? "●  " : "○  ") + title + "    " + (ready ? StartupCopy.Current.Imported : StartupCopy.Current.NotImported) + "\n     " + sources,
                IsNativeTablet ? 16 : 14, ready ? Color.Rgb(112, 219, 129) : ShellMuted);
            row.SetPadding(Dp(6), Dp(7), Dp(6), Dp(7));
            resourceStatusList.AddView(row, new LinearLayout.LayoutParams(-1, -2));
            AddShellRule(resourceStatusList);
        }
        Row(ShellCopy("基础游戏资源", "Base game assets"), "ra2.mix · language.mix", status.Base);
        Row(ShellCopy("尤里的复仇资源", "Yuri's Revenge assets"), "ra2md.mix · langmd.mix", status.Yuri);
        Row(ShellCopy("遭遇战地图", "Skirmish maps"), "multi.mix · multimd.mix", status.Maps);
        Row(ShellCopy("战役资源", "Campaign sources"), "maps01.mix · maps02.mix", status.CampaignSources);
    }

    void ShowFileImportOptions()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("选择游戏文件", "Choose game files"), "resources");
        var body = AddShellScroll(panel, out _);
        body.AddView(NoticeText(ShellCopy("从合法拥有的游戏副本选择文件夹或多份资源文件。成功后自动刷新资源。", "Choose a folder or multiple resource files from your legally owned copy. Resources refresh after a successful import."), 16, ShellMuted));
        AddShellActions(body, ImportAction(ShellCopy("选择游戏文件夹", "Choose game folder"), () => LaunchImportPicker(true)),
            ImportAction(ShellCopy("选择资源文件（多选）", "Choose multiple files"), () => LaunchImportPicker(false)));
        AddShellActions(body, ImportAction(ShellCopy("继续上次文件导入", "Resume previous import"), ResumeFileImport),
            NativeButton(ShellCopy("导出上次导入日志", "Export last import report"), ExportLastImportReport));
        AddShellFooter(panel, NativeButton(ShellCopy("返回资源管理", "Back to resources"), ShowImporterHome));
        PresentNativePage(page);
        refreshNativePage = ShowFileImportOptions;
    }

    void ShowImportHelp(int tab = 0)
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("导入帮助", "Import Help"), "help");
        var tabs = new[] { ShellCopy("资源文件", "Resource files"), ShellCopy("导入步骤", "Import steps"), ShellCopy("常见问题", "FAQ") };
        var buttons = tabs.Select((title, index) => { var b = NativeButton(title, () => ShowImportHelp(index)); b.Selected = tab == index; return b; }).ToArray();
        AddShellTabs(panel, buttons);
        var body = AddShellScroll(panel, out _);
        if (tab == 0)
        {
            body.AddView(NoticeText(ShellCopy("基础游戏需要 ra2.mix 和 language.mix；尤里扩展还需 ra2md.mix 和 langmd.mix。音频随语言资源导入。", "The base game needs ra2.mix and language.mix; Yuri's expansion additionally uses ra2md.mix and langmd.mix. Audio is included in the language archives."), 16, ShellText));
            foreach (var file in RetailContentCatalog.KnownFiles)
            {
                var requirement = file is "ra2.mix" or "language.mix" ? ShellCopy("基础必需", "Base required")
                    : file is "ra2md.mix" or "langmd.mix" ? ShellCopy("尤里扩展", "Yuri expansion")
                    : file is "multi.mix" or "multimd.mix" ? ShellCopy("地图来源", "Map source") : ShellCopy("可选", "Optional");
                var row = NoticeText(file + "  ·  " + requirement + "\n" + FilePurpose(file), 16, ShellText);
                row.SetPadding(Dp(6), Dp(8), Dp(6), Dp(8));
                body.AddView(row);
                AddShellRule(body);
            }
        }
        else body.AddView(NoticeText(tab == 1
            ? ShellCopy("1  从合法拥有的游戏副本选择游戏文件夹，也可多选资源文件。\n\n2  电脑导入：连接同一 Wi-Fi，打开完整网址，上传后点击网页中的开始导入。保持应用在前台。\n\n3  等待复制与检查完成。成功后资源自动刷新。地图需通过引擎验证后才会加入游戏列表。\n\n中断的本地文件导入可在“选择游戏文件”中继续。", "1  Choose your legally owned game folder or select multiple resource files.\n\n2  Computer import: use the same Wi-Fi, open the full link, upload and start import in the browser. Keep this app in the foreground.\n\n3  Wait for copying and checks. Resources refresh automatically. Maps join the game list only after engine validation.\n\nResume interrupted local imports from Choose game files.")
            : ShellCopy("资源不完整：在资源检查中查看缺少的文件，不同版本的文件大小可能不同，以实际内容检查为准。\n\n地图未出现：进入游戏查看地图列表；若仍缺失，可在导出日志中查看或分享地图诊断。\n\n导入中断：继续上次导入；若权限已失效，请重新选择原文件。\n\n排查问题：在导出日志页面保存导入或地图报告。", "Incomplete resources: review missing files in Resource check. File sizes differ by edition; content validation is authoritative.\n\nMissing maps: enter the game to check the map list. Review or share map diagnostics from Export Logs if maps are still missing.\n\nInterrupted import: resume the previous import; reselect the original files if access expired.\n\nTroubleshooting: export the import or map report from Export Logs."), 17, ShellText));
        PresentNativePage(page);
        refreshNativePage = () => ShowImportHelp(tab);
    }

    void ShowImportDiagnosticsPage()
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("导出日志", "Export Logs"), "diagnostics");
        var body = AddShellScroll(panel, out _);
        body.AddView(NoticeText(ShellCopy(
            "日志仅记录本程序的运行、导入与错误诊断数据，不读取个人照片、通讯录或聊天记录。分享前可查看全文，文件路径和敏感凭据会自动隐藏。",
            "Logs contain this app’s runtime, import and error diagnostics. Personal photos, contacts and chats are not read. Review the full text before sharing. File paths and sensitive credentials are redacted."), 17, ShellMuted));
        AddShellActions(body,
            NativeButton(ShellCopy("查看日志", "View log"), () => ShowDiagnosticLog(BuildImporterDiagnostics())),
            NativeButton(ShellCopy("导出日志", "Export log"), ShowDiagnosticExport));
        AddShellFooter(panel, NativeButton(ShellCopy("返回资源管理", "Back to resources"), ShowImporterHome));
        PresentNativePage(page);
        refreshNativePage = ShowImportDiagnosticsPage;
    }

    void ShowDiagnosticLog(string text)
    {
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("查看日志", "View log"), "diagnostics");
        var body = AddShellScroll(panel, out _);
        var content = NoticeText(text, IsNativeTablet ? 16 : 14, ShellText);
        content.SetTextIsSelectable(true);
        body.AddView(content);
        AddShellFooter(panel,
            NativeButton(ShellCopy("返回", "Back"), ShowImportDiagnosticsPage),
            NativeButton(ShellCopy("复制全文", "Copy all"), () => CopyDiagnosticLog(text)),
            NativeButton(ShellCopy("分享日志", "Share log"), () => ShareDiagnosticLog(text)));
        PresentNativePage(page);
        refreshNativePage = () => ShowDiagnosticLog(text);
    }

    void CopyDiagnosticLog(string text)
    {
        if (GetSystemService(ClipboardService) is global::Android.Content.ClipboardManager clipboard)
        {
            clipboard.PrimaryClip = global::Android.Content.ClipData.NewPlainText("NUKE HOUR diagnostics", text);
            Toast.MakeText(this, ShellCopy("已复制完整日志", "Full log copied"), ToastLength.Short)?.Show();
        }
    }

    void ShowDiagnosticExport()
    {
        var text = BuildImporterDiagnostics();
        new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(ShellCopy("导出日志", "Export log"))
            .SetItems(new[] { ShellCopy("保存文件", "Save file"), ShellCopy("分享日志", "Share log") }, (_, args) =>
            {
                if (args.Which == 0) ExportDiagnosticText(text, "nukehour-diagnostics.txt");
                else ShareDiagnosticLog(text);
            }).Show();
    }

    void ShareDiagnosticLog(string text)
    {
        try
        {
            var directory = new Java.IO.File(CacheDir, "shared-diagnostics");
            directory.Mkdirs();
            File.WriteAllText(Path.Combine(directory.AbsolutePath, "nukehour-diagnostics.txt"), text);
            var uri = global::Android.Net.Uri.Parse("content://" + PackageName + ".diagnostics/nukehour-diagnostics.txt")!;
            var intent = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
            intent.SetType("text/plain");
            intent.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
            intent.ClipData = global::Android.Content.ClipData.NewRawUri("NUKE HOUR diagnostics", uri);
            intent.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
            StartActivity(global::Android.Content.Intent.CreateChooser(intent, ShellCopy("分享日志", "Share log")));
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is global::Android.Content.ActivityNotFoundException)
        {
            Toast.MakeText(this, ShellCopy("无法分享，请查看日志并复制全文。", "Unable to share. View the log and copy its full text."), ToastLength.Long)?.Show();
        }
    }

    internal static string ReadNativeTouchDiagnostics()
    {
        try
        {
            var cls = global::Android.Runtime.JNIEnv.FindClass("org/libsdl/app/AndroidHostBridge");
            var method = global::Android.Runtime.JNIEnv.GetStaticMethodID(cls, "touchSnapshot", "()Ljava/lang/String;");
            var result = global::Android.Runtime.JNIEnv.CallStaticObjectMethod(cls, method);
            return Java.Lang.Object.GetObject<Java.Lang.String>(result, global::Android.Runtime.JniHandleOwnership.TransferLocalRef)?.ToString() ?? "unavailable";
        }
        catch (Exception error) { return "unavailable: " + error.GetType().Name; }
    }

    string BuildImporterDiagnostics()
    {
        var text = new StringBuilder(ProductVersionText()).AppendLine().AppendLine(DateTimeOffset.UtcNow.ToString("O"));
        text.AppendLine("\nRuntime log");
        try
        {
            var logDirectory = Path.Combine(SupportPath, "Logs");
            if (Directory.Exists(logDirectory))
            {
                foreach (var log in Directory.EnumerateFiles(logDirectory, "debug.log*")
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(2))
                {
                    using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (stream.Length > 128 * 1024)
                    {
                        stream.Seek(-128 * 1024, SeekOrigin.End);
                        text.AppendLine("[earlier runtime log omitted]");
                    }
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    text.AppendLine(reader.ReadToEnd());
                }
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            text.AppendLine(error.GetType().Name);
        }
        text.AppendLine("\nResource inventory");
        foreach (var file in InspectInstalledContent().Files) text.Append(file.FileName).Append(" = ").AppendLine(file.Imported ? "imported" : "missing");
        text.AppendLine("\nImport report");
        try { text.AppendLine(File.Exists(ImportReportPath) ? File.ReadAllText(ImportReportPath) : "No saved import report."); }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { text.AppendLine(error.GetType().Name); }
        text.AppendLine("\nMap report").AppendLine(ReadMapImportReport());
        text.AppendLine("\nGraphics diagnostics").AppendLine(OpenRA.Support.GraphicsFailureDiagnostics.GetSnapshot());
        text.AppendLine("\nTouch diagnostics").AppendLine(ReadNativeTouchDiagnostics());
        return AndroidFailureReport.Sanitize(text.ToString(), MaximumImportReportCharacters);
    }
}
