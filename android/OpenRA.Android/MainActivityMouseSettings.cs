using System;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Input;
using Android.OS;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    MouseConnectionListener? mouseConnectionListener;
    InputManager? mouseInputManager;

    void StartMouseConnectionMonitor()
    {
        mouseInputManager = GetSystemService(Context.InputService) as InputManager;
        mouseConnectionListener = new MouseConnectionListener();
        mouseInputManager?.RegisterInputDeviceListener(mouseConnectionListener, new Handler(Looper.MainLooper!));
        MouseConnectionListener.Refresh();
    }

    void StopMouseConnectionMonitor()
    {
        if (mouseConnectionListener != null)
        {
            mouseInputManager?.UnregisterInputDeviceListener(mouseConnectionListener);
            mouseConnectionListener.Dispose();
            mouseConnectionListener = null;
        }
        mouseInputManager = null;
        ExternalMousePolicy.Connected = false;
        Game.OpenMouseSettings = () => { };
    }

    sealed class MouseConnectionListener : Java.Lang.Object, InputManager.IInputDeviceListener
    {
        public static void Refresh()
        {
            var connected = false;
            foreach (var id in InputDevice.GetDeviceIds())
            {
                using var device = InputDevice.GetDevice(id);
                if (device != null && (device.Sources & InputSourceType.Mouse) == InputSourceType.Mouse)
                {
                    connected = true;
                    break;
                }
            }
            ExternalMousePolicy.Connected = connected;
        }

        public void OnInputDeviceAdded(int deviceId) => Refresh();
        public void OnInputDeviceChanged(int deviceId) => Refresh();
        public void OnInputDeviceRemoved(int deviceId) => Refresh();
    }

    internal void ShowMouseSettings()
    {
        RefreshNativeLanguage();
        var settings = Game.Settings?.Game;
        if (settings == null) return;
        var page = new FrameLayout(this);
        page.SetBackgroundColor(Color.Rgb(25, 29, 33));
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(Dp(20), Dp(12), Dp(20), Dp(12));
        page.AddView(panel, new FrameLayout.LayoutParams(-1, -1));
        page.Post(() => ApplySafeMargins(panel, 0));
        panel.AddView(NoticeText(ShellCopy("键鼠 · 鼠标设置", "Keyboard & Mouse · Mouse settings"), 23, Gold), new LinearLayout.LayoutParams(-1, Dp(46)));
        var scroll = new ScrollView(this) { FillViewport = true };
        panel.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(list);
        var labels = new System.Collections.Generic.List<(Button Button, Func<string> Label)>();
        LinearLayout? row = null;
        var count = 0;
        var columns = IsNativeTablet ? 3 : 2;
        void Add(Func<string> label, Action change)
        {
            if (count++ % columns == 0)
            {
                row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                list.AddView(row, new LinearLayout.LayoutParams(-1, -2));
            }
            var button = NativeButton(label(), () => Game.RunAfterTick(() =>
            {
                change();
                Game.Settings.Save();
                RunOnUiThread(() => { foreach (var entry in labels) entry.Button.Text = entry.Label(); });
            }));
            row!.AddView(button, new LinearLayout.LayoutParams(0, Dp(70), 1) { LeftMargin = Dp(4), RightMargin = Dp(4), BottomMargin = Dp(12) });
            labels.Add((button, label));
        }
        string ButtonName(int button) => button switch
        {
            2 => ShellCopy("中键功能", "Middle-click"),
            3 => ShellCopy("右键功能", "Right-click"),
            _ => ShellCopy("左键功能", "Left-click")
        };
        void CycleButton(int physical)
        {
            var values = new[] { settings.ExternalMouseLeft, settings.ExternalMouseMiddle, settings.ExternalMouseRight };
            var index = physical - 1;
            var previous = values[index];
            var next = Math.Clamp(previous, 1, 3) % 3 + 1;
            for (var i = 0; i < values.Length; i++)
                if (i != index && values[i] == next) values[i] = previous;
            values[index] = next;
            settings.ExternalMouseLeft = values[0];
            settings.ExternalMouseMiddle = values[1];
            settings.ExternalMouseRight = values[2];
        }
        Add(() => ShellCopy("操作模式：", "Input mode: ") + new[] { ShellCopy("自动检测", "Automatic"), ShellCopy("触控", "Touch"), ShellCopy("鼠标", "Mouse") }[Math.Clamp(settings.ExternalMouseMode, 0, 2)], () => settings.ExternalMouseMode = (Math.Clamp(settings.ExternalMouseMode, 0, 2) + 1) % 3);
        Add(() => ShellCopy("左键：", "Left button: ") + ButtonName(settings.ExternalMouseLeft), () => CycleButton(1));
        Add(() => ShellCopy("右键：", "Right button: ") + ButtonName(settings.ExternalMouseRight), () => CycleButton(3));
        Add(() => ShellCopy("中键：", "Middle button: ") + ButtonName(settings.ExternalMouseMiddle), () => CycleButton(2));
        Add(() => ShellCopy("操作习惯：", "Control scheme: ") + (settings.UseClassicMouseStyle ? ShellCopy("经典左键操作", "Classic left-click") : ShellCopy("现代右键操作", "Modern right-click")), () => settings.UseClassicMouseStyle = !settings.UseClassicMouseStyle);
        Add(() => ShellCopy("滚轮方向：", "Wheel direction: ") + (settings.ExternalMouseInvertWheel ? ShellCopy("反向", "Reversed") : ShellCopy("正常", "Normal")), () => settings.ExternalMouseInvertWheel = !settings.ExternalMouseInvertWheel);
        Add(() => ShellCopy("边缘卷屏：", "Edge scrolling: ") + (settings.ViewportEdgeScroll ? ShellCopy("开启", "On") : ShellCopy("关闭", "Off")), () => settings.ViewportEdgeScroll = !settings.ViewportEdgeScroll);
        Add(() => ShellCopy("卷屏速度：", "Scroll speed: ") + settings.ViewportEdgeScrollStep, () => settings.ViewportEdgeScrollStep = settings.ViewportEdgeScrollStep >= 40 ? 10 : settings.ViewportEdgeScrollStep + 10);
        Add(() => ShellCopy("重置按键与检测模式", "Reset buttons and detection"), () =>
        {
            settings.ExternalMouseMode = 0;
            settings.ExternalMouseLeft = 1;
            settings.ExternalMouseMiddle = 2;
            settings.ExternalMouseRight = 3;
            settings.ExternalMouseInvertWheel = false;
        });
        list.AddView(NoticeText(ShellCopy("侧键 4 / 5：返回快捷键列表，选择功能后按下侧键进行绑定。", "Side buttons 4 / 5: choose a command in the hotkey list, then press a side button."), 16, Gold));
        panel.AddView(NativeButton(ShellCopy("返回", "Back"), CloseNativePage), new LinearLayout.LayoutParams(-1, Dp(48)));
        PresentNativePage(page);
        refreshNativePage = ShowMouseSettings;
    }
}
