using System.Diagnostics;
using System.Threading;
using ALog = Android.Util.Log;

namespace OpenRA.Android;

// Per activity. Only fixed phase names, monotonic intervals and counts enter this channel.
// Never log a file name, path, credential, user content, exception message or device id.
internal sealed class AndroidStartupMetrics
{
#if NUKEHOUR_STARTUP_TIMING_ONLY
    internal static bool Optimized => false;
#else
    internal static bool Optimized => true;
#endif

    internal enum Route { None, Home, Published, PendingMaps }
    const string Tag = "NHStartup";
    readonly long created = Stopwatch.GetTimestamp();
    long entry;
    int inspections;
    int beforeEntry;
    int complete;
    int progressEvents;
    int progressPosts;
    Route route;

    internal bool Complete => Volatile.Read(ref complete) != 0;

    internal void Begin(Route source)
    {
        if (Complete) return;
        route = source;
        beforeEntry = Volatile.Read(ref inspections);
        Volatile.Write(ref entry, Stopwatch.GetTimestamp());
        Mark("entry");
    }

    internal void Inspected(long since, bool uiThread)
    {
        if (Complete) return;
        Interlocked.Increment(ref inspections);
        Detail(uiThread ? "inspect_ui" : "inspect_worker", since);
    }

    [Conditional("NUKEHOUR_STARTUP_TRACE")]
    internal void Detail(string phase, long since = 0) => Mark(phase, since);

    internal void Mark(string phase, long since = 0)
    {
        if (Complete) return;
        Write(phase, since, "");
    }

    internal void Runtime(long since, int copied, int skipped, int lists, bool indexed, bool refresh)
    {
        Write("runtime", since, $" copied={copied} existing={skipped} lists={lists} indexed={(indexed ? 1 : 0)} refresh={(refresh ? 1 : 0)}");
    }

    internal void Progress(bool posted)
    {
        Interlocked.Increment(ref progressEvents);
        if (posted) Interlocked.Increment(ref progressPosts);
    }

    internal void Ready()
    {
        if (Interlocked.Exchange(ref complete, 1) == 0)
            Write("menu_usable", 0, $" progress={progressEvents} posts={progressPosts}");
    }

    void Write(string phase, long since, string counts)
    {
        var now = Stopwatch.GetTimestamp();
        long Ms(long start) => start == 0 ? -1L : (long)Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
        var entryStart = Volatile.Read(ref entry);
        var count = Volatile.Read(ref inspections);
        ALog.Info(Tag, $"phase={phase} mode={(Optimized ? "B" : "A")} route={route}" +
            $" total_ms={Ms(created)} entry_ms={Ms(entryStart)} elapsed_ms={Ms(since)}" +
            $" inspect={count} entry_inspect={(entryStart == 0 ? 0 : count - beforeEntry)}{counts}");
    }
}
