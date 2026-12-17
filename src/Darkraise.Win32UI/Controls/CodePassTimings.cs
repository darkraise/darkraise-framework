using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Controls;

internal readonly record struct CodePassStats(long Ticks, int Calls, long LinesVisited);

// What each whole-document pass of a CodeDisplay costs, by pass name, for the measurement tests. Recording allocates
// nothing once a pass has been seen, so it does not show in the bytes it reports.
internal sealed class CodePassTimings
{
    private readonly Dictionary<string, CodePassStats> _passes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _bytes = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, CodePassStats> Passes => _passes;

    internal Scope Measure(string pass) => new(this, pass);

    internal void Visited(string pass, int lines)
    {
        ref var stats = ref CollectionsMarshal.GetValueRefOrAddDefault(_passes, pass, out _);
        stats = stats with { LinesVisited = stats.LinesVisited + lines };
    }

    internal long AllocatedBytes(string pass) => _bytes.GetValueOrDefault(pass);

    internal void Reset()
    {
        _passes.Clear();
        _bytes.Clear();
    }

    private void Add(string pass, long ticks, long bytes)
    {
        ref var stats = ref CollectionsMarshal.GetValueRefOrAddDefault(_passes, pass, out _);
        stats = stats with { Ticks = stats.Ticks + ticks, Calls = stats.Calls + 1 };
        CollectionsMarshal.GetValueRefOrAddDefault(_bytes, pass, out _) += bytes;
    }

    internal readonly struct Scope(CodePassTimings owner, string pass) : IDisposable
    {
        private readonly long _allocated = GC.GetAllocatedBytesForCurrentThread();
        private readonly long _started = Stopwatch.GetTimestamp();

        public void Dispose()
        {
            long ticks = Stopwatch.GetTimestamp() - _started;
            owner.Add(pass, ticks, GC.GetAllocatedBytesForCurrentThread() - _allocated);
        }
    }
}
