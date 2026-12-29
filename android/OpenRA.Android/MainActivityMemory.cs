using System;
using Android.App;
using Android.Graphics;

namespace OpenRA.Android;

public sealed partial class MainActivity
{
    // Run before any native artwork or engine caches are created. TotalMem is
    // physical RAM, not storage capacity or the momentary available-memory value.
    void ConfigureStartupMemory()
    {
        IosMemoryPolicy.PhysicalMemoryBytes = 0;
        IosMemoryPolicy.SystemReportsLowMemoryDevice = false;
        try
        {
            if (GetSystemService(ActivityService) is ActivityManager manager)
            {
                IosMemoryPolicy.SystemReportsLowMemoryDevice = manager.IsLowRamDevice;
                using var info = new ActivityManager.MemoryInfo();
                manager.GetMemoryInfo(info);
                IosMemoryPolicy.PhysicalMemoryBytes = info.TotalMem > 0 ? (ulong)info.TotalMem : 0;
            }
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn(Tag, "Physical memory probe unavailable: " + error.GetType().Name);
        }
        IosMemoryPolicy.StartSession(true, IosMemoryMode.Automatic);
        global::Android.Util.Log.Info(Tag, $"Launcher memory: physicalBytes={IosMemoryPolicy.PhysicalMemoryBytes}; systemLowRam={IosMemoryPolicy.SystemReportsLowMemoryDevice}; automaticLow={IosMemoryPolicy.Current.LowMemory}");
    }

    Bitmap? DecodeImporterArtwork(string asset)
    {
        // Sampling during decoding avoids allocating the original full-size bitmap.
        try
        {
            using var stream = Assets!.Open(asset);
            using var options = new BitmapFactory.Options { InSampleSize = IosMemoryPolicy.Current.LowMemory ? 2 : 1 };
            return BitmapFactory.DecodeStream(stream, null, options);
        }
        catch (Java.IO.IOException error)
        {
            global::Android.Util.Log.Warn(Tag, "Artwork unavailable: " + asset + ": " + error.Message);
            return null;
        }
    }
}
