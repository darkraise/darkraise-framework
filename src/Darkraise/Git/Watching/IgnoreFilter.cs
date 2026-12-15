using System.Globalization;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Watching;

// Drops work-tree events under ignored paths before they reach the debouncer. Verdicts come from an ignore check in
// batches, one batch at a time; an event whose verdicts are not known yet waits (parks) for its batch, but never longer
// than HoldLimit. Nested repositories and links are never sent: git refuses or follows them, so their events are kept.
// keep is called with each kept event and the timestamp it was heard at, which for a parked event is when it parked.
internal sealed class IgnoreFilter : IDisposable
{
    internal static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan BatchTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan FailedPathRetry = TimeSpan.FromSeconds(60);
    internal const int FileVerdictCapacity = 4096;

    // SentForTest keeps only the latest batches, so a long-running filter does not hold every batch it sent.
    internal const int SentHistory = 256;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly object _gate = new();
    private readonly string _workTree;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> _check;
    private readonly TimeProvider _time;
    private readonly WatcherTrace _trace;
    private readonly Action<string, long> _keep;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ITimer _holdTimer;
    private readonly Dictionary<string, DirectoryVerdict> _directories = new(PathComparer);
    private readonly HashSet<string> _plainDirectories = new(PathComparer);
    private readonly Dictionary<string, (bool Dropped, LinkedListNode<string> Node)> _files = new(PathComparer);
    private readonly LinkedList<string> _fileOrder = new();
    private readonly List<Parked> _parked = [];
    private readonly List<string> _waiting = [];
    private readonly HashSet<string> _waitingSet = new(PathComparer);
    private readonly HashSet<string> _inFlight = new(PathComparer);
    private readonly Queue<IReadOnlyList<string>> _sent = new();
    private readonly Dictionary<string, int> _dropsByDirectory = new(PathComparer);

    // A failed path is kept at once and never sent until its retry time (null: until the next Clear).
    private readonly Dictionary<string, long?> _failed = new(PathComparer);
    private List<string>? _rerun;
    private Batch? _current;
    private DateTimeOffset? _failingSince;
    private int _failingBatches;
    private int _drops;
    private int _generation;
    private bool _disposed;
    private int _batches;

    public IgnoreFilter(
        string workTree,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> check,
        TimeProvider time,
        WatcherTrace trace,
        Action<string, long> keep
    )
    {
        ArgumentNullException.ThrowIfNull(workTree);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(keep);
        _workTree = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workTree));
        _check = check;
        _time = time;
        _trace = trace;
        _keep = keep;
        _holdTimer = time.CreateTimer(
            static state => ((IgnoreFilter)state!).OnHoldLimit(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan
        );
    }

    private enum DirectoryVerdict
    {
        Dropped,
        Checked,
        Opaque,
    }

    private enum Outcome
    {
        Keep,
        Drop,
        Unknown,
    }

    internal int BatchesForTest => Volatile.Read(ref _batches);

    internal IReadOnlyList<IReadOnlyList<string>> SentForTest
    {
        get
        {
            lock (_gate)
                return [.. _sent];
        }
    }

    internal async Task WhenIdleForTest()
    {
        while (true)
        {
            lock (_gate)
            {
                if (_current is null && _parked.Count == 0)
                    return;
            }
            await Task.Delay(1).ConfigureAwait(false);
        }
    }

    public void Offer(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var relative = Path.GetRelativePath(_workTree, fullPath).Replace('\\', '/');
        if (relative == "." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            _keep(fullPath, _time.GetTimestamp());
            return;
        }
        var outcome = Outcome.Keep;
        lock (_gate)
        {
            if (_disposed)
                return;
            var unknown = new List<string>();
            outcome = Evaluate(relative, unknown, answers: null);
            if (outcome == Outcome.Unknown)
            {
                _parked.Add(new Parked(fullPath, relative, _time.GetTimestamp()));
                foreach (var path in unknown)
                    Wait(path);
                ArmHoldTimer();
            }
            else if (outcome == Outcome.Drop)
            {
                NoteDrop(relative);
            }
        }
        if (outcome == Outcome.Keep)
            _keep(fullPath, _time.GetTimestamp());
        else if (outcome == Outcome.Drop)
            TraceDrops();
        StartBatch();
    }

    // git reads no .gitignore below an ignored directory, so an edit there changes no verdict. Only cached verdicts
    // answer: with none cached, the caller treats the file as a .gitignore edit.
    public bool IsUnderDroppedDirectory(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var relative = Path.GetRelativePath(_workTree, fullPath).Replace('\\', '/');
        lock (_gate)
        {
            var slash = -1;
            while ((slash = relative.IndexOf('/', slash + 1)) >= 0)
            {
                if (_directories.TryGetValue(relative[..(slash + 1)], out var verdict) && verdict == DirectoryVerdict.Dropped)
                    return true;
            }
        }
        return false;
    }

    public void Clear(string cause)
    {
        lock (_gate)
        {
            _directories.Clear();
            _plainDirectories.Clear();
            _files.Clear();
            _fileOrder.Clear();
            _failed.Clear();
            _generation++;
        }
        _trace.Note("clear", $"ignore cache cleared: {cause}");
    }

    public void Dispose()
    {
        Batch? current;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _parked.Clear();
            _waiting.Clear();
            _waitingSet.Clear();
            _inFlight.Clear();
            _rerun = null;
            current = _current;
            _current = null;
        }
        _lifetime.Cancel();
        current?.Timer?.Dispose();
        _holdTimer.Dispose();
    }

    // The ancestors from the top, then the path itself: an Opaque ancestor keeps the event, a Dropped one drops it.
    // Every path with no verdict yet goes into unknown, so one batch answers the whole chain.
    private Outcome Evaluate(string relative, List<string> unknown, Dictionary<string, bool>? answers)
    {
        var slash = -1;
        while ((slash = relative.IndexOf('/', slash + 1)) >= 0)
        {
            switch (DirectoryVerdictFor(relative[..(slash + 1)], answers))
            {
                case DirectoryVerdict.Opaque:
                    return Outcome.Keep;
                case DirectoryVerdict.Dropped:
                    return Outcome.Drop;
                case null:
                    if (IsFailed(relative[..(slash + 1)]))
                        return Outcome.Keep;
                    unknown.Add(relative[..(slash + 1)]);
                    break;
            }
        }
        if (unknown.Count > 0)
        {
            // The path itself is sent with its ancestors, so it is answered in the same batch.
            var self = IsKnownOrExistingDirectory(relative) ? relative + "/" : relative;
            if (IsFailed(self))
                return Outcome.Keep;
            unknown.Add(self);
            return Outcome.Unknown;
        }
        if (IsKnownOrExistingDirectory(relative))
        {
            return DirectoryVerdictFor(relative + "/", answers) switch
            {
                DirectoryVerdict.Dropped => Outcome.Drop,
                null => Unknown(unknown, relative + "/"),
                _ => Outcome.Keep,
            };
        }
        if (_files.TryGetValue(relative, out var file))
        {
            _fileOrder.Remove(file.Node);
            _fileOrder.AddFirst(file.Node);
            return file.Dropped ? Outcome.Drop : Outcome.Keep;
        }
        if (answers is not null && answers.TryGetValue(relative, out var dropped))
            return dropped ? Outcome.Drop : Outcome.Keep;
        return Unknown(unknown, relative);
    }

    private Outcome Unknown(List<string> unknown, string path)
    {
        if (IsFailed(path))
            return Outcome.Keep;
        unknown.Add(path);
        return Outcome.Unknown;
    }

    private bool IsFailed(string path)
    {
        if (!_failed.TryGetValue(path, out var retryAt))
            return false;
        if (retryAt is null || _time.GetTimestamp() < retryAt)
            return true;
        _failed.Remove(path);
        return false;
    }

    private bool IsKnownOrExistingDirectory(string relative) =>
        _directories.ContainsKey(relative + "/") || Directory.Exists(FullPath(relative));

    private DirectoryVerdict? DirectoryVerdictFor(string directory, Dictionary<string, bool>? answers)
    {
        if (_directories.TryGetValue(directory, out var verdict))
            return verdict;
        if (!_plainDirectories.Contains(directory))
        {
            if (IsNestedRepositoryOrLink(FullPath(directory)))
            {
                _directories[directory] = DirectoryVerdict.Opaque;
                return DirectoryVerdict.Opaque;
            }
            _plainDirectories.Add(directory);
        }
        if (answers is not null && answers.TryGetValue(directory, out var dropped))
            return dropped ? DirectoryVerdict.Dropped : DirectoryVerdict.Checked;
        return null;
    }

    private static bool IsNestedRepositoryOrLink(string directory)
    {
        try
        {
            var info = new DirectoryInfo(directory);
            if (!info.Exists)
                return false;
            var dotGit = Path.Combine(directory, ".git");
            return info.LinkTarget is not null || File.Exists(dotGit) || Directory.Exists(dotGit);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string FullPath(string relative) => Path.Combine(_workTree, relative.TrimEnd('/'));

    // A path the running batch carries is not queued again: its answer re-evaluates every parked event.
    private void Wait(string path)
    {
        if (!_inFlight.Contains(path) && _waitingSet.Add(path))
            _waiting.Add(path);
    }

    private void StartBatch()
    {
        Batch batch;
        lock (_gate)
        {
            if (_disposed || _current is not null)
                return;
            var rerun = _rerun is not null;
            if (!rerun && _waiting.Count == 0)
                return;
            IReadOnlyList<string> paths = rerun ? _rerun! : [.. _waiting];
            if (rerun)
            {
                _rerun = null;
            }
            else
            {
                _waiting.Clear();
                _waitingSet.Clear();
            }
            _inFlight.UnionWith(paths);
            batch = new Batch(this, paths, _generation, rerun, CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token));
            _current = batch;
            _batches++;
            if (_sent.Count == SentHistory)
                _sent.Dequeue();
            _sent.Enqueue(paths);
            batch.Timer = _time.CreateTimer(
                static state => ((Batch)state!).Filter.Finish((Batch)state!, null, null, timedOut: true),
                batch,
                BatchTimeout,
                Timeout.InfiniteTimeSpan
            );
        }
        _ = RunBatchAsync(batch);
    }

    private async Task RunBatchAsync(Batch batch)
    {
        try
        {
            IReadOnlyList<bool>? verdicts = null;
            Exception? error = null;
            try
            {
                verdicts = await _check(batch.Paths, batch.Cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                error = exception;
            }
            Finish(batch, verdicts, error, timedOut: false);
        }
        finally
        {
            lock (batch)
            {
                batch.Ended = true;
                batch.Cancellation.Dispose();
            }
        }
    }

    // Ends a batch once: by its answer, its failure or its timeout, whichever comes first. The others find it ended.
    private void Finish(Batch batch, IReadOnlyList<bool>? verdicts, Exception? error, bool timedOut)
    {
        var kept = new List<Parked>();
        var dropped = false;
        string? failure = null;
        string? failing = null;
        lock (_gate)
        {
            if (_current != batch)
                return;
            _current = null;
            _inFlight.Clear();
            batch.Timer?.Dispose();
            if (_disposed)
                return;
            failure =
                timedOut ? $"timed out after {BatchTimeout.TotalSeconds:0} s"
                : error is not null ? error.Message
                : verdicts!.Count != batch.Paths.Count ? $"answered {verdicts.Count} verdicts for {batch.Paths.Count} paths"
                : null;
            var current = batch.Generation == _generation;
            Dictionary<string, bool>? answers = null;
            var failedPaths = new HashSet<string>(PathComparer);
            if (failure is null)
            {
                _failingSince = null;
                _failingBatches = 0;
                if (current)
                {
                    answers = new Dictionary<string, bool>(PathComparer);
                    for (var i = 0; i < batch.Paths.Count; i++)
                    {
                        answers[batch.Paths[i]] = verdicts![i];
                        Cache(batch.Paths[i], verdicts[i]);
                    }
                }
            }
            else
            {
                _failingSince ??= _time.GetUtcNow();
                _failingBatches++;
                if (_failingBatches > 1)
                {
                    var since = _failingSince.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                    failing = $"ignore check failing since {since}, {_failingBatches} batches";
                }
                if (current)
                {
                    failedPaths.UnionWith(batch.Paths);
                    MarkFailed(batch, error, timedOut);
                }
            }
            // The queue is rebuilt from the events still parked, so a path an ancestor's answer settled is not sent.
            _waiting.Clear();
            _waitingSet.Clear();
            var stillUnknown = new List<string>[_parked.Count];
            for (var i = _parked.Count - 1; i >= 0; i--)
            {
                var unknown = new List<string>();
                var outcome = Evaluate(_parked[i].Relative, unknown, answers);
                // A failed batch's own events are kept at once, whatever the rerun will answer.
                if (outcome == Outcome.Unknown && unknown.Exists(failedPaths.Contains))
                    outcome = Outcome.Keep;
                switch (outcome)
                {
                    case Outcome.Keep:
                        kept.Add(_parked[i]);
                        _parked.RemoveAt(i);
                        break;
                    case Outcome.Drop:
                        NoteDrop(_parked[i].Relative);
                        dropped = true;
                        _parked.RemoveAt(i);
                        break;
                    default:
                        stillUnknown[i] = unknown;
                        break;
                }
            }
            foreach (var unknown in stillUnknown)
            {
                if (unknown is null)
                    continue;
                foreach (var path in unknown)
                    Wait(path);
            }
            kept.Reverse();
            ArmHoldTimer();
        }
        if (timedOut)
        {
            lock (batch)
            {
                if (!batch.Ended)
                    batch.Cancellation.Cancel();
            }
        }
        if (failure is not null)
            _trace.Note("failure", $"ignore check failed: {failure}");
        if (failing is not null)
            _trace.Note("failing", failing, count: 0);
        foreach (var parked in kept)
            _keep(parked.FullPath, parked.Since);
        if (dropped)
            TraceDrops();
        StartBatch();
    }

    // A fatal line naming one path (a submodule's file, say) blames that path alone: its directory is never sent again
    // and the other paths run once more. Any other failure, or a rerun's, marks every path until the next Clear; a
    // timeout marks them for FailedPathRetry.
    private void MarkFailed(Batch batch, Exception? error, bool timedOut)
    {
        if (timedOut)
        {
            var retryAt = _time.GetTimestamp() + (long)(FailedPathRetry.TotalSeconds * _time.TimestampFrequency);
            foreach (var path in batch.Paths)
                _failed[path] = retryAt;
            return;
        }
        if (!batch.IsRerun && error is GitCommandException command && FatalPath(command, batch.Paths) is { } fatal)
        {
            var parent = fatal.TrimEnd('/');
            var slash = parent.LastIndexOf('/');
            string? opaque = null;
            if (slash < 0)
            {
                _failed[fatal] = null;
            }
            else
            {
                opaque = parent[..(slash + 1)];
                _directories[opaque] = DirectoryVerdict.Opaque;
            }
            var rest = batch
                .Paths.Where(path =>
                    !PathComparer.Equals(path, fatal) && (opaque is null || !path.StartsWith(opaque, PathComparison))
                )
                .ToList();
            if (rest.Count > 0)
            {
                _rerun = rest;
                _inFlight.UnionWith(rest);
            }
            return;
        }
        foreach (var path in batch.Paths)
            _failed[path] = null;
    }

    private static string? FatalPath(GitCommandException exception, IReadOnlyList<string> paths)
    {
        foreach (var line in exception.Result.StandardError.Split('\n'))
        {
            if (!line.StartsWith("fatal:", StringComparison.Ordinal))
                continue;
            foreach (var path in paths)
            {
                if (
                    line.Contains($"'{path}'", StringComparison.Ordinal)
                    || line.Contains($"'{path.TrimEnd('/')}'", StringComparison.Ordinal)
                )
                    return path;
            }
        }
        return null;
    }

    // A path that is not ignored but no longer exists is not cached: it may come back as something else.
    private void Cache(string path, bool dropped)
    {
        if (path.EndsWith('/'))
        {
            if (dropped || Directory.Exists(FullPath(path)))
                _directories[path] = dropped ? DirectoryVerdict.Dropped : DirectoryVerdict.Checked;
            return;
        }
        if (!dropped && !File.Exists(FullPath(path)))
            return;
        if (_files.TryGetValue(path, out var existing))
        {
            _fileOrder.Remove(existing.Node);
            _files.Remove(path);
        }
        _files[path] = (dropped, _fileOrder.AddFirst(path));
        if (_files.Count > FileVerdictCapacity)
        {
            _files.Remove(_fileOrder.Last!.Value);
            _fileOrder.RemoveLast();
        }
    }

    private void ArmHoldTimer()
    {
        if (_parked.Count == 0)
        {
            _holdTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        // Events are parked in time order and removed in place, so the first is the oldest.
        var oldest = _parked[0].Since;
        var due = HoldLimit - _time.GetElapsedTime(oldest);
        _holdTimer.Change(due < TimeSpan.Zero ? TimeSpan.Zero : due, Timeout.InfiniteTimeSpan);
    }

    private void OnHoldLimit()
    {
        var kept = new List<Parked>();
        lock (_gate)
        {
            if (_disposed)
                return;
            var now = _time.GetTimestamp();
            _parked.RemoveAll(parked =>
            {
                if (_time.GetElapsedTime(parked.Since, now) < HoldLimit)
                    return false;
                kept.Add(parked);
                return true;
            });
            ArmHoldTimer();
        }
        foreach (var parked in kept)
            _keep(parked.FullPath, parked.Since);
    }

    private void NoteDrop(string relative)
    {
        var slash = relative.IndexOf('/');
        var top = slash < 0 ? relative : relative[..(slash + 1)];
        _dropsByDirectory[top] = _dropsByDirectory.GetValueOrDefault(top) + 1;
        _drops++;
    }

    private void TraceDrops()
    {
        string text;
        lock (_gate)
        {
            if (_drops == 0)
                return;
            var most = _dropsByDirectory.MaxBy(entry => entry.Value).Key;
            text = $"ignore filter dropped {_drops} events; most under {most}";
        }
        if (!_trace.Note("drops", text, count: 0))
            return;
        lock (_gate)
        {
            _drops = 0;
            _dropsByDirectory.Clear();
        }
    }

    private sealed record Parked(string FullPath, string Relative, long Since);

    private sealed class Batch(
        IgnoreFilter filter,
        IReadOnlyList<string> paths,
        int generation,
        bool isRerun,
        CancellationTokenSource cancellation
    )
    {
        public IReadOnlyList<string> Paths { get; } = paths;

        public int Generation { get; } = generation;

        public bool IsRerun { get; } = isRerun;

        public CancellationTokenSource Cancellation { get; } = cancellation;

        public IgnoreFilter Filter { get; } = filter;

        public ITimer? Timer { get; set; }

        // Set under the batch's lock once its token source is disposed, so a late timeout does not cancel it.
        public bool Ended { get; set; }
    }
}
