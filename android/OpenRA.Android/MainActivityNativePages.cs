using System;
using System.Linq;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Widgets;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    static readonly Color Gold = Color.Rgb(240, 235, 223);
    static readonly Color Muted = Color.Rgb(154, 166, 178);
    View? nativeDetailPage;
    Action? refreshNativePage;
    bool engineFailed;
    bool IsNativeTablet => (Resources?.Configuration?.SmallestScreenWidthDp ?? 0) >= 600;

    GradientDrawable PanelBackground(int alpha = 255, float radius = 2, float border = 1)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(Color.Argb(alpha, 16, 23, 25));
        drawable.SetCornerRadius(Dp(radius));
        drawable.SetStroke(Dp(border), Color.Rgb(108, 115, 113));
        return drawable;
    }

    void ApplySafeMargins(View view, int outerDp)
    {
        if (rootLayout == null || rootLayout.Width <= 0 || rootLayout.Height <= 0) return;
        var safe = IosScreenMetrics.SnapshotFor(new OpenRA.Primitives.Size(rootLayout.Width, rootLayout.Height)).SafeBounds;
        var outer = Dp(outerDp);
        if (view.LayoutParameters is FrameLayout.LayoutParams frame)
        {
            var left = safe.Left + outer;
            var top = safe.Top + outer;
            var right = rootLayout.Width - safe.Right + outer;
            var bottom = rootLayout.Height - safe.Bottom + outer;
            if (frame.LeftMargin != left || frame.TopMargin != top || frame.RightMargin != right || frame.BottomMargin != bottom)
            {
                frame.SetMargins(left, top, right, bottom);
                view.LayoutParameters = frame;
            }
        }
    }

    Button NativeButton(string title, Action action, bool translucent = false)
    {
        var button = new Button(this) { Text = title, Gravity = GravityFlags.Center };
        button.SetAllCaps(false);
        button.SetTextColor(Color.White);
        button.SetTextSize(ComplexUnitType.Sp, IsNativeTablet ? 17 : 14);
        button.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        button.SetMaxLines(2);
        button.SetPadding(Dp(8), 0, Dp(8), 0);
        button.SetMinHeight(Dp(44));
        button.SetMinimumHeight(Dp(44));
        button.Background = ImporterButtonBackground(translucent);
        button.BackgroundTintList = null;
        button.StateListAnimator = null;
        button.Click += (_, _) => action();
        return button;
    }

    void CloseNativePage()
    {
        if (engineFailed)
            return;
        if (nativeDetailPage != null)
            rootLayout?.RemoveView(nativeDetailPage);
        nativeDetailPage = null;
        refreshNativePage = null;
    }

    void RebuildVisibleNativePages()
    {
        // A configuration change must not replace a running launch with the home page.
        if (launcherChecking) { rebuildAfterCheck = true; return; }
        if (gameStartupVisible) return;
        // Recreate native TextViews so the current scaledDensity, locale and
        // tablet/phone resource configuration are applied. The SDL surface and
        // running engine remain attached and are never restarted here.
        var rebuildDetails = refreshNativePage;
        if (nativeDetailPage != null)
            rootLayout?.RemoveView(nativeDetailPage);
        nativeDetailPage = null;
        refreshNativePage = null;
        if (startupOverlay != null)
        {
            rootLayout?.RemoveView(startupOverlay);
            startupOverlay = null;
            if (importManagementVisible) ShowImportManagement();
            else ShowStartupNotice();
        }
        rebuildDetails?.Invoke();
    }

    void PresentNativePage(View page)
    {
        CloseNativePage();
        nativeDetailPage = page;
        rootLayout?.AddView(page, new FrameLayout.LayoutParams(-1, -1));
    }

    LinearLayout AddDocumentPanel(FrameLayout page, string title, out ScrollView scroll, string selected = "resources")
    {
        var panel = AddImporterShell(page, title, selected);
        scroll = new ScrollView(this) { FillViewport = true };
        panel.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1) { TopMargin = Dp(4), BottomMargin = Dp(8) });
        return panel;
    }

    void ShowLicensePage() => ShowLicenseSection(0);

    void ShowLicenseSection(int section)
    {
        RefreshNativeLanguage();
        var page = NewImporterPage();
        var panel = AddImporterShell(page, ShellCopy("许可证", "License"), "license");
        var titles = new[] { ShellCopy("项目许可", "Project license"), ShellCopy("第三方组件", "Components"), ShellCopy("资源说明", "Resource notice") };
        AddShellTabs(panel, titles.Select((title, index) =>
        {
            var button = NativeButton(title, () => ShowLicenseSection(index));
            button.Selected = index == section;
            return button;
        }).ToArray());
        var body = AddShellScroll(panel, out _);
        var text = section == 0 ? ReadLicenseAsset("licenses/NUKE-HOUR.txt") + "\n\nOpenRA\n\n" + ReadLicenseAsset("licenses/OpenRA.txt")
            : section == 1 ? "NanoHTTPD\n\n" + ReadLicenseAsset("licenses/NanoHTTPD.txt") + "\n\nSDL2\n\n" + ReadLicenseAsset("licenses/SDL2.txt")
            : StartupCopy.Current.Body;
        var label = NoticeText(text, IsNativeTablet ? 17 : 15, ShellText);
        label.SetTextIsSelectable(true);
        body.AddView(label);
        AddShellFooter(panel, NativeButton(StartupCopy.Current.OfficialWebsite, OpenBrandWebsite),
            NativeButton(ShellCopy("返回资源管理", "Back to resources"), ShowImporterHome));
        PresentNativePage(page);
        refreshNativePage = () => ShowLicenseSection(section);
    }

    string ReadLicenseAsset(string path)
    {
        try { using var reader = new System.IO.StreamReader(Assets!.Open(path)); return reader.ReadToEnd(); }
        catch (Exception error) when (error is not OutOfMemoryException) { return ShellCopy("许可文件不可用，请访问官方网站查看。", "License file unavailable. Please visit the official website."); }
    }

    void ShowContentDetails()
    {
        var page = NewImporterPage();
        var panel = AddDocumentPanel(page, StartupCopy.IsChinese ? "查看资源详情" : "View resource details", out var scroll);
        var rows = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foreach (var file in InspectInstalledContent().Files)
        {
            var row = NoticeText($"●  {file.FileName} — {FilePurpose(file.FileName)} · " +
                (file.Imported ? StartupCopy.Current.Imported : StartupCopy.Current.NotImported), 17,
                file.Imported ? Color.Rgb(91, 201, 126) : Muted);
            row.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));
            row.SetMinHeight(Dp(IsNativeTablet ? 48 : 42));
            rows.AddView(row, new LinearLayout.LayoutParams(-1, -2));
        }
        scroll.AddView(rows, new FrameLayout.LayoutParams(-1, -2));
        AddShellFooter(panel, NativeButton(StartupCopy.Current.Close, CloseNativePage));
        PresentNativePage(page);
        refreshNativePage = ShowContentDetails;
    }

    void ShowThanksPage(double rowPosition = 0, bool paused = false)
    {
        RefreshNativeLanguage();
        var chinese = StartupCopy.IsChinese;
        var page = NewImporterPage();
        var panel = AddImporterShell(page, chinese ? "特别鸣谢" : "Special Thanks", "thanks");
        var plaque = new LinearLayout(this) { Orientation = Orientation.Vertical };
        plaque.Background = ImporterSupporterBackground();
        plaque.SetPadding(Dp(IsNativeTablet ? 16 : 8), Dp(IsNativeTablet ? 12 : 8), Dp(IsNativeTablet ? 16 : 8), Dp(IsNativeTablet ? 12 : 8));
        panel.AddView(plaque, new LinearLayout.LayoutParams(-1, 0, 1));
        var title = NoticeText(chinese ? "支持者" : "Supporters", IsNativeTablet ? 28 : 22, ShellText);
        title.Gravity = GravityFlags.Center;
        plaque.AddView(title);
        var approvedNames = new[] { "装殓殇", "麦麦", "Imply-", "Imply_", "dick", "咕咕嘎嘎", "H", "幸福门窗", "驴兄", "djh", "Ralnw", "VELPROO", "小易", "风月", "抽象男", "红色大长嘴", "平原", "江衍", "我热爱的", "cwx", "Zhc", "yanbing2017", "铲子888", "Yolo", "Boris", "Yuyuyu", "1111", "哇哒西蛙", "寺贰七", "滑雪侯🏂🏻", "贺儿", "山月", "游械师", "GGGGGLK", "ellHam", "奶龙", "Axuan", "平安", "nne007", "Lonely", "Juveniless", "姜堰刘华强", "80后族", "zh c", "G", "深秋", "海阔天空", "zc", "xm", "灯火楼台", "雨季小水", "大哥", "Lucky譚", "入戏太深", "舒克", "Yung", "Freedoom", "💰峰轻云淡", "艾力哥", "萌新", "Zsn", "美食", "北海", "小杰", "美食4", "姜", "龙华力宏", "许", "Zzz77zzZ" };
        // Two names per row, retaining the complete roster and the established
        // wrap/resize/touch-accessibility lifecycle in SupporterScrollView.
        var columns = IsNativeTablet ? 4 : 3;
        var pairCount = (approvedNames.Length + columns - 1) / columns;
        var scroll = new SupporterScrollView(this, pairCount, rowPosition) { Paused = paused };
        scroll.SetClipChildren(true);
        scroll.SetClipToPadding(true);
        var names = new LinearLayout(this) { Orientation = Orientation.Vertical };
        for (var i = 0; i < pairCount; i++)
        {
            var pair = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            for (var column = 0; column < columns; column++)
            {
                var nameIndex = i * columns + column;
                var label = NoticeText(nameIndex < approvedNames.Length ? approvedNames[nameIndex] : string.Empty, IsNativeTablet ? 23 : 17, ShellText);
                label.Gravity = GravityFlags.Center;
                label.SetSingleLine(true);
                label.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
                pair.AddView(label, new LinearLayout.LayoutParams(0, -1, 1));
            }
            names.AddView(pair, new LinearLayout.LayoutParams(-1, Dp(44)));
        }
        scroll.AddView(names);
        plaque.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        scroll.LayoutChange += (_, _) =>
        {
            // Keep the complete roster readable as the available height changes.
            var visiblePairs = IsNativeTablet && scroll.Height >= Dp(8 * 30) ? 8 : scroll.Height < Dp(4 * 24) ? 2 : 4;
            var rowHeight = Math.Max(1, (int)Math.Ceiling(scroll.Height / (double)visiblePairs));
            for (var i = 0; i < names.ChildCount; i++)
            {
                var pair = (LinearLayout)names.GetChildAt(i)!;
                if (pair.LayoutParameters!.Height != rowHeight)
                    pair.LayoutParameters = new LinearLayout.LayoutParams(-1, rowHeight);
                for (var column = 0; column < pair.ChildCount; column++)
                    ((TextView)pair.GetChildAt(column)!).SetTextSize(ComplexUnitType.Px,
                        (float)Math.Max(1, Math.Min(TypedValue.ApplyDimension(ComplexUnitType.Sp, IsNativeTablet ? 23 : 17, Resources!.DisplayMetrics), rowHeight * .68)));
            }
            // Leave a viewport of space after the final row before the roll restarts.
            names.SetPadding(0, 0, 0, scroll.Height);
            scroll.SetRowHeight(rowHeight);
        };
        plaque.ContentDescription = chinese ? "仅在支持者本人许可后公开展示名称。" : "Display names are published only with the supporter's permission.";
        var support = NativeButton(chinese ? "支持一下" : "Support", () => OpenOfficialPage("https://nukehour.com/supporters#support"));
        var thanksFooter = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        thanksFooter.SetPadding(Dp(IsNativeTablet ? 24 : 0), 0, Dp(IsNativeTablet ? 24 : 0), 0);
        foreach (var button in new[] { support })
            thanksFooter.AddView(button, new LinearLayout.LayoutParams(0, -1, 1) { LeftMargin = button == support ? 0 : Dp(8) });
        support.Background = LauncherControlBackground(1);
        panel.AddView(thanksFooter, new LinearLayout.LayoutParams(Dp(IsNativeTablet ? 320 : 240), Dp(ShellActionHeight))
            { Gravity = GravityFlags.CenterHorizontal, TopMargin = Dp(12) });
        PresentNativePage(page);
        refreshNativePage = () => ShowThanksPage(scroll.RowPosition, scroll.Paused);
    }

    // The view owns exactly one callback and removes it when detached or hidden.
    sealed class SupporterScrollView : ScrollView
    {
        readonly int count;
        readonly double initialRowPosition;
        readonly Action advance;
        readonly global::Android.Views.Accessibility.AccessibilityManager? accessibility;
        double offset;
        int rowHeight;
        long lastFrame;
        long resumeAfter;
        bool automaticScroll;
        bool touching;
        public bool Paused { get; set; }

        public double RowPosition => rowHeight > 0 ? offset / rowHeight : initialRowPosition;

        public SupporterScrollView(Context context, int count, double rowPosition) : base(context)
        {
            this.count = count;
            initialRowPosition = rowPosition;
            VerticalScrollBarEnabled = true;
            accessibility = context.GetSystemService(Context.AccessibilityService)
                as global::Android.Views.Accessibility.AccessibilityManager;
            advance = Advance;
            resumeAfter = SystemClock.UptimeMillis() + 2000;
        }

        public void SetRowHeight(int height)
        {
            if (height <= 0 || height == rowHeight) return;
            var position = RowPosition;
            rowHeight = height;
            offset = WrapOffset(position * height);
            SetAutomaticOffset();
        }

        double WrapOffset(double value)
        {
            var cycle = (double)count * rowHeight;
            return cycle > 0 && double.IsFinite(value) ? (value % cycle + cycle) % cycle : 0;
        }

        void SetAutomaticOffset()
        {
            automaticScroll = true;
            try { ScrollTo(0, (int)Math.Round(offset)); }
            finally { automaticScroll = false; }
        }

        void Advance()
        {
            if (!IsAttachedToWindow || WindowVisibility != ViewStates.Visible) return;
            var now = SystemClock.UptimeMillis();
            var elapsed = lastFrame == 0 ? 0 : (now - lastFrame) / 1000d;
            lastFrame = now;
            if (IsShown && !Paused && !touching && now >= resumeAfter && accessibility?.IsTouchExplorationEnabled != true)
            {
                offset = WrapOffset(offset + 18 * Math.Clamp(elapsed, 0, .1));
                SetAutomaticOffset();
            }
            PostDelayed(advance, 16);
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e != null)
            {
                touching = e.ActionMasked != MotionEventActions.Up && e.ActionMasked != MotionEventActions.Cancel;
                resumeAfter = SystemClock.UptimeMillis() + 8000;
            }
            return base.OnTouchEvent(e);
        }

        protected override void OnScrollChanged(int left, int top, int oldLeft, int oldTop)
        {
            base.OnScrollChanged(left, top, oldLeft, oldTop);
            if (automaticScroll) return;
            offset = top;
            // Includes fling/deceleration and accessibility-initiated scrolling.
            resumeAfter = SystemClock.UptimeMillis() + 8000;
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            Restart();
        }

        protected override void OnWindowVisibilityChanged(ViewStates visibility)
        {
            base.OnWindowVisibilityChanged(visibility);
            if (advance == null) return;
            RemoveCallbacks(advance);
            lastFrame = 0;
            if (visibility == ViewStates.Visible && IsAttachedToWindow) PostDelayed(advance, 16);
        }

        void Restart()
        {
            RemoveCallbacks(advance);
            lastFrame = 0;
            PostDelayed(advance, 16);
        }

        protected override void OnDetachedFromWindow()
        {
            RemoveCallbacks(advance);
            touching = false;
            lastFrame = 0;
            base.OnDetachedFromWindow();
        }
    }

    internal void ShowEngineFailure(Exception error, AndroidFailureReport? report = null)
    {
        FinishGameStartupProgress();
        ReleaseLanDiscoveryLock();
        var chinese = StartupCopy.IsChinese;
        var page = NewImporterPage();
        var panel = AddDocumentPanel(page, chinese ? "需要重新启动游戏" : "Game restart required", out var scroll);
        var message = chinese ? "游戏已停止，无法安全继续当前会话。下方列出已记录的故障原因。请先导出诊断日志文件，再关闭并重新打开应用。" :
            "The game stopped and this session cannot safely continue. The recorded cause is shown below. Export the diagnostic log file, then close and reopen the app.";
        report ??= AndroidFailureReport.Capture(error, new AndroidFailureReportContext(Build: ProductVersionText(),
            GraphicsLog: OpenRA.Support.GraphicsFailureDiagnostics.GetSnapshot()));
        scroll.AddView(NoticeText(message + "\n\n" + report.Failure.Code + " · " + report.Id + "\n" + report.Reason, 17, Color.Rgb(224, 229, 234)));
        panel.AddView(NativeButton(chinese ? "导出日志文件…" : "Export report file…", () => ExportFailureReport(report)),
            new LinearLayout.LayoutParams(-1, Dp(48)) { BottomMargin = Dp(12) });
        panel.AddView(NativeButton(chinese ? "关闭游戏" : "Close game", () =>
        {
            FinishAndRemoveTask();
            global::Android.OS.Process.KillProcess(global::Android.OS.Process.MyPid());
        }), new LinearLayout.LayoutParams(-1, Dp(48)));
        PresentNativePage(page);
        refreshNativePage = () => ShowEngineFailure(error, report);
        engineFailed = true;
    }
}
