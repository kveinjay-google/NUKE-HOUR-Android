using System;
using System.Diagnostics;

namespace OpenRA.Support
{
	internal static class MobileStartup
	{
		// Map still checks for an empty Shellmap before enabling lazy sprite loading.
		internal static bool CanDefer(PlatformType host)
		{
#if NUKEHOUR_STARTUP_TIMING_ONLY
			return host == PlatformType.iOS;
#else
			return host == PlatformType.iOS || host == PlatformType.Android;
#endif
		}

		internal readonly struct Phase : IDisposable
		{
#if NUKEHOUR_STARTUP_TRACE
			readonly string name;
			readonly long start;
			readonly long bytes;
			readonly int collections;
#endif
			public Phase(string name)
			{
#if NUKEHOUR_STARTUP_TRACE
				this.name = name;
				bytes = GC.GetAllocatedBytesForCurrentThread();
				collections = GC.CollectionCount(0);
				start = Stopwatch.GetTimestamp();
#endif
			}

			public void Dispose()
			{
#if NUKEHOUR_STARTUP_TRACE
				var ticks = Stopwatch.GetTimestamp() - start;
				var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
				var gc = GC.CollectionCount(0) - collections;
				var ms = ticks * 1000L / Stopwatch.Frequency;
				Console.WriteLine($"NHStartup phase={name} duration_ms={ms} thread_bytes={allocated} gc0={gc}");
#endif
			}
		}
	}
}
