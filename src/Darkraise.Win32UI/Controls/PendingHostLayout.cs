namespace Darkraise.Win32UI.Controls;

using System.Diagnostics;
using System.Text;
using Darkraise.Win32UI.Core;

/// <summary>
/// The pending host layout request: a per-thread set of hosts awaiting one layout pass, flushed by one
/// posted message and by each paint entry before it reads its update region. A request finds its host by
/// the walk of <see cref="Control.RequestHostLayout"/>, records it at most once, and schedules a flush only
/// when the set goes from empty to non-empty. Nothing is recorded on a thread with no running or promised
/// message pump unless a test scheduler is installed there, so no host is retained by a thread that never
/// flushes.
/// </summary>
internal static class PendingHostLayout
{
    [ThreadStatic]
    private static List<ContainerControl>? _pending;

    [ThreadStatic]
    private static List<ContainerControl>? _buffer;

    [ThreadStatic]
    private static TestScope? _testScope;

    [ThreadStatic]
    private static bool _scheduled;

    [ThreadStatic]
    private static bool _flushing;

    [ThreadStatic]
    private static int _recorded;

    [ThreadStatic]
    private static int _droppedNoHost;

    [ThreadStatic]
    private static int _droppedNoScheduler;

    [ThreadStatic]
    private static int _droppedResolving;

    [ThreadStatic]
    private static int _droppedSecondRound;

    [ThreadStatic]
    private static int _flushed;

    [ThreadStatic]
    private static int _posted;

    [ThreadStatic]
    private static int _clearChecks;

    private static readonly Action FlushAction = Flush;

    /// <summary>The calling thread's counters, for tests.</summary>
    internal readonly record struct Counters(
        int Recorded,
        int DroppedNoHost,
        int DroppedNoScheduler,
        int DroppedResolving,
        int DroppedSecondRound,
        int Flushed,
        int Posted,
        int ClearChecks
    );

    /// <summary>The calling thread's counters.</summary>
    internal static Counters CountersForTest =>
        new(
            _recorded,
            _droppedNoHost,
            _droppedNoScheduler,
            _droppedResolving,
            _droppedSecondRound,
            _flushed,
            _posted,
            _clearChecks
        );

    /// <summary>Zeroes the calling thread's counters.</summary>
    internal static void ResetCountersForTest()
    {
        _recorded = 0;
        _droppedNoHost = 0;
        _droppedNoScheduler = 0;
        _droppedResolving = 0;
        _droppedSecondRound = 0;
        _flushed = 0;
        _posted = 0;
        _clearChecks = 0;
    }

    /// <summary>
    /// Records the host of <paramref name="source"/> for one layout pass before the next paint. Dropped while
    /// the responsive engine resolves, when the walk finds no attached host other than
    /// <paramref name="source"/> itself, and when the calling thread has no scheduler.
    /// </summary>
    internal static void Request(Control source)
    {
        if (Control.IsResolvingResponsive)
        {
            _droppedResolving++;
            return;
        }

        var host = FindHost(source);
        if (host is null || ReferenceEquals(host, source) || !IsAttached(host))
        {
            _droppedNoHost++;
            return;
        }

        if (_testScope is null && !(MessageLoop.CheckAccess() && (MessageLoop.IsRunning || MessageLoop.IsPumpPending)))
        {
            _droppedNoScheduler++;
            return;
        }

        _recorded++;
        var pending = _pending ??= [];
        if (pending.Contains(host))
            return;
        pending.Add(host);

        // A flush already queued, or one running now (whose further round takes the host), covers it.
        if (_scheduled || _flushing)
            return;
        _scheduled = true;
        if (_testScope is { } scope)
        {
            scope.ScheduledFlushes++;
            return;
        }
        _posted++;
        MessageLoop.BeginInvoke(FlushAction);
    }

    /// <summary>The host the walk of <see cref="Control.RequestHostLayout"/> lays out, or null when it stops at a non-container.</summary>
    private static ContainerControl? FindHost(Control source)
    {
        Control? current = source.Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
                return current as ContainerControl;
            current = current.Parent;
        }
        return source.OwnerWindow;
    }

    private static bool IsAttached(ContainerControl host) =>
        host is Window || host.Handle != IntPtr.Zero || host.OwnerWindow is not null;

    /// <summary>Removes <paramref name="host"/> from the calling thread's set: a pass of it has just run.</summary>
    internal static void Clear(ContainerControl host)
    {
        if (host.IsVisualNode)
            return;
        _clearChecks++;
        _pending?.Remove(host);
    }

    /// <summary>The posted flush: lays out every recorded host once, in request order, in at most two rounds.</summary>
    internal static void Flush()
    {
        if (_flushing)
            return;
        _flushing = true;
        try
        {
            RunRound();
            if (_pending is { Count: > 0 })
            {
                RunRound();
                if (_pending is { Count: > 0 } late)
                {
                    _droppedSecondRound += late.Count;
                    Debug.WriteLine(DescribeLate(late));
                    late.Clear();
                }
            }
        }
        finally
        {
            _pending?.Clear();
            _buffer?.Clear();
            _flushing = false;
            _scheduled = false;
        }
    }

    private static void RunRound()
    {
        var recorded = _pending;
        if (recorded is not { Count: > 0 })
            return;

        // Swap so the set is empty before the first pass; hosts recorded during the round land in it.
        _pending = _buffer ??= [];
        _buffer = recorded;
        try
        {
            for (int i = 0; i < recorded.Count; i++)
            {
                var host = recorded[i];
                if (host.IsDisposed)
                    continue;
                Control.LayoutHost(host);
                _flushed++;
            }
        }
        finally
        {
            recorded.Clear();
        }
    }

    private static string DescribeLate(List<ContainerControl> late)
    {
        var text = new StringBuilder("PendingHostLayout: dropped hosts recorded during the second flush round:");
        foreach (var host in late)
            text.Append(' ').Append(host.GetType().Name);
        return text.ToString();
    }

    /// <summary>The paint-entry flush: lays <paramref name="host"/> out now when it is recorded.</summary>
    internal static void FlushFor(ContainerControl host)
    {
        if (_pending is not { Count: > 0 } pending || !pending.Remove(host))
            return;
        Control.LayoutHost(host);
        _flushed++;
    }

    /// <summary>Installs a scheduler on the calling thread that records without posting.</summary>
    internal static TestScope InstallTestScheduler()
    {
        if (_testScope is not null)
            throw new InvalidOperationException("A pending host layout test scheduler is already installed on this thread.");
        Reset();
        _testScope = new TestScope();
        return _testScope;
    }

    private static void Reset()
    {
        _pending?.Clear();
        _buffer?.Clear();
        _scheduled = false;
        ResetCountersForTest();
    }

    /// <summary>The test scheduler: the only way a test reaches the calling thread's set.</summary>
    internal sealed class TestScope : IDisposable
    {
        private bool _disposed;

        /// <summary>Hosts awaiting layout.</summary>
        public int PendingCount
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _pending?.Count ?? 0;
            }
        }

        /// <summary>Empty to non-empty transitions since the scope was installed.</summary>
        public int ScheduledFlushes { get; internal set; }

        public bool IsPending(ContainerControl host)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _pending?.Contains(host) ?? false;
        }

        /// <summary>Runs the flush a posted message would run.</summary>
        public void Flush()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            PendingHostLayout.Flush();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (ReferenceEquals(_testScope, this))
                _testScope = null;
            Reset();
            ScheduledFlushes = 0;
        }
    }
}
