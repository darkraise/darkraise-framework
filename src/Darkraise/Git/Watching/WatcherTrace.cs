using Darkraise.Git.Execution;

namespace Darkraise.Git.Watching;

// A watcher's warnings come in storms (an overflow per burst, a failed batch per event), so each kind writes at most one
// line every Interval and the next line says how many notes it stands for. The source names the repository, because a
// host watches several at once.
internal sealed class WatcherTrace(TimeProvider time, string? source = null)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, KindState> _kinds = new(StringComparer.Ordinal);

    // Returns whether a line was written. A note whose text carries its own count passes count 0.
    public bool Note(string kind, string text, int count = 1)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(text);
        string line;
        lock (_gate)
        {
            if (!_kinds.TryGetValue(kind, out var state))
                _kinds[kind] = state = new KindState();
            state.Count += count;
            var now = time.GetTimestamp();
            if (state.LastLine is { } last && time.GetElapsedTime(last, now) < Interval)
                return false;
            line = state.Count > 1 ? $"{text} ({state.Count} since the last line)" : text;
            state.LastLine = now;
            state.Count = 0;
        }
        GitTrace.Warning(source is null ? $"RepositoryWatcher: {line}" : $"RepositoryWatcher: {source}: {line}");
        return true;
    }

    private sealed class KindState
    {
        public long? LastLine;
        public int Count;
    }
}
