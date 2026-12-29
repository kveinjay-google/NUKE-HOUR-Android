using Android.App;
using Android.Content;
using Android.Content.PM;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    const string OrientationPreference = "landscape-direction";
    int cachedOrientationMode = -1;

    internal int SavedOrientationMode()
    {
        if (cachedOrientationMode >= 0) return cachedOrientationMode;
        var value = GetSharedPreferences("display", FileCreationMode.Private)?.GetInt(OrientationPreference, 0) ?? 0;
        return cachedOrientationMode = value is >= 0 and <= 2 ? value : 0;
    }

    void ApplyScreenOrientation()
    {
        var desired = SavedOrientationMode() switch
        {
            1 => ScreenOrientation.Landscape,
            2 => ScreenOrientation.ReverseLandscape,
            _ => ScreenOrientation.SensorLandscape,
        };
        if (RequestedOrientation != desired)
            RequestedOrientation = desired;
    }

    internal void ShowScreenOrientation()
    {
        var chinese = StartupCopy.IsChinese;
        var choices = chinese
            ? new[] { "自动横屏（随握持方向）", "固定横屏", "反向横屏（旋转 180°）" }
            : new[] { "Automatic landscape (sensor)", "Fixed landscape", "Reverse landscape (180°)" };
        new AlertDialog.Builder(this)
            .SetTitle(chinese ? "屏幕方向" : "Screen orientation")
            .SetSingleChoiceItems(choices, SavedOrientationMode(), (sender, args) =>
            {
                if (args.Which is < 0 or > 2) return;
                cachedOrientationMode = args.Which;
                GetSharedPreferences("display", FileCreationMode.Private)?.Edit()?.PutInt(OrientationPreference, args.Which)?.Apply();
                (sender as AlertDialog)?.Dismiss();
                ApplyScreenOrientation();
            })
            .SetNegativeButton(chinese ? "关闭" : "Close", (_, _) => { })
            .Show();
    }
}
