using System.Diagnostics;

namespace OpenRA.Android;

// Android posts warnings on the UI thread. Only the engine may consume them
// and walk the world. Never block that UI thread on the report or world lock.
internal sealed class AndroidDiagnosticWarnings : IDisposable
{
    readonly object gate = new();
    readonly Action<Action> enqueue;
    readonly Action observe;
    long count;
    long? pending;
    bool disposed;

    internal AndroidDiagnosticWarnings(Action<Action> enqueue, Action observe)
    {
        this.enqueue = enqueue;
        this.observe = observe;
    }

    internal long Count { get { lock (gate) return count; } }

    internal void Record()
    {
        lock (gate)
        {
            if (disposed) return;
            count++;
            if (pending.HasValue) return;
            pending = count;
            Post(count);
        }
    }

    // Allocate a callback only for the first warning in a burst. A queued
    // callback must not consume a newer warning after a scene change.
    void Post(long ticket)
    {
        try { enqueue(() => { if (TakePending(ticket)) observe(); }); }
        catch { pending = null; } // A diagnostic failure must not disable future samples.
    }

    // InitializeMod replaces the action queue. An engine sample (including the
    // first in the new scene) can take over even when that callback was lost.
    internal bool TakePending(long? ticket = null)
    {
        lock (gate)
        {
            if (!pending.HasValue || (ticket.HasValue && ticket != pending)) return false;
            pending = null;
            return true;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            pending = null;
        }
    }
}

// Use the report's lock to publish a complete reading, never to probe the OS or GC.
// A slow read drops redundant periodic requests and retains only the newest warning.
internal sealed class AndroidDiagnosticMemory : IDisposable
{
    internal readonly record struct Reading(long? Resident, long? Managed, long? Allocated);

    readonly object sync;
    readonly Func<Reading> read;
    readonly Func<Action, bool> queue;
    Action<Reading>? warning;
    bool busy;
    bool disposed;

    internal AndroidDiagnosticMemory(object sync, Func<Reading>? read = null, Func<Action, bool>? queue = null)
    {
        this.sync = sync;
        this.read = read ?? ReadMemory;
        this.queue = queue ?? (work => ThreadPool.QueueUserWorkItem<Action>(static action => action(), work, preferLocal: false));
    }

    static Reading ReadMemory()
    {
        // No JNI, World, graphics, or CPU-time queries on the diagnostic worker.
        long? resident = null, managed = null, allocated = null;
        try { using var process = Process.GetCurrentProcess(); resident = process.WorkingSet64; }
        catch { }
        try { managed = GC.GetTotalMemory(false); }
        catch { }
        try { allocated = GC.GetTotalAllocatedBytes(false); }
        catch { }
        return new Reading(resident, managed, allocated);
    }

    internal void Request(bool force, Action<Reading> publish)
    {
        lock (sync)
        {
            if (disposed) return;
            if (busy)
            {
                if (force) warning = publish;
                return;
            }

            busy = true;
            try { if (queue(() => Run(publish))) return; }
            catch { }
            busy = false;
        }
    }

    void Run(Action<Reading> publish)
    {
        lock (sync) if (disposed) return;
        Reading sample;
        try { sample = read(); }
        catch { sample = default; }
        lock (sync)
        {
            if (disposed) return;
            try { publish(sample); }
            catch { /* A missing diagnostic must not crash the game. */ }
            busy = false;
            var next = warning;
            warning = null;
            if (next != null) Request(true, next);
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            warning = null;
        }
    }
}
