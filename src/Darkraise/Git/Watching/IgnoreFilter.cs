namespace Darkraise.Git.Watching;

// Drops work-tree events under ignored paths before they reach the debouncer. Verdicts come from an ignore check in
// batches, one batch at a time; an event whose verdicts are not known yet waits (parks) for its batch, but never longer
// than HoldLimit. Nested repositories and links are never sent: git refuses or follows them, so their events are kept.
internal sealed class IgnoreFilter : IDisposable
{
    internal static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan BatchTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan FailedPathRetry = TimeSpan.FromSeconds(60);
    internal const int FileVerdictCapacity = 4096;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly object _gate = new();
    private readonly string _workTree;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> _check;
    private readonly TimeProvider _time;
    private readonly WatcherTrace _trace;
    private readonly Action<string> _keep;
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
    private readonly List<IReadOnlyList<string>> _sent = [];
    private readonly Dictionary<string, int> _dropsByDirectory = new(PathComparer);
    private int _drops;
    private int _generation;
    private bool _running;
    private bool _disposed;
    private int _batches;

    public IgnoreFilter(
        string workTree,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> check,
        TimeProvider time,
        WatcherTrace trace,
        Action<string> keep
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
                if (!_running && _parked.Count == 0)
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
            _keep(fullPath);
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
            _keep(fullPath);
        else if (outcome == Outcome.Drop)
            TraceDrops();
        StartBatch();
    }

    public void Clear(string cause)
    {
        lock (_gate)
        {
            _directories.Clear();
            _plainDirectories.Clear();
            _files.Clear();
            _fileOrder.Clear();
            _generation++;
        }
        _trace.Note("clear", $"ignore cache cleared: {cause}");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _parked.Clear();
            _waiting.Clear();
            _waitingSet.Clear();
            _inFlight.Clear();
        }
        _lifetime.Cancel();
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
                    unknown.Add(relative[..(slash + 1)]);
                    break;
            }
        }
        if (unknown.Count > 0)
        {
            // The path itself is sent with its ancestors, so it is answered in the same batch.
            unknown.Add(IsKnownOrExistingDirectory(relative) ? relative + "/" : relative);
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

    private static Outcome Unknown(List<string> unknown, string path)
    {
        unknown.Add(path);
        return Outcome.Unknown;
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
        IReadOnlyList<string> paths;
        int generation;
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed || _running || _waiting.Count == 0)
                return;
            paths = [.. _waiting];
            _waiting.Clear();
            _waitingSet.Clear();
            _inFlight.UnionWith(paths);
            _running = true;
            generation = _generation;
            _batches++;
            _sent.Add(paths);
            token = _lifetime.Token;
        }
        _ = RunBatchAsync(paths, generation, token);
    }

    private async Task RunBatchAsync(IReadOnlyList<string> paths, int generation, CancellationToken token)
    {
        IReadOnlyList<bool>? verdicts = null;
        try
        {
            verdicts = await _check(paths, token).ConfigureAwait(false);
            if (verdicts.Count != paths.Count)
                verdicts = null;
        }
        catch (Exception)
        {
            // A failed batch caches nothing: its parked events wait for their hold limit.
        }
        Complete(paths, generation, verdicts);
    }

    private void Complete(IReadOnlyList<string> paths, int generation, IReadOnlyList<bool>? verdicts)
    {
        var kept = new List<string>();
        var dropped = false;
        lock (_gate)
        {
            _running = false;
            _inFlight.Clear();
            if (_disposed)
                return;
            Dictionary<string, bool>? answers = null;
            if (verdicts is not null && generation == _generation)
            {
                answers = new Dictionary<string, bool>(PathComparer);
                for (var i = 0; i < paths.Count; i++)
                {
                    answers[paths[i]] = verdicts[i];
                    Cache(paths[i], verdicts[i]);
                }
            }
            if (answers is not null || generation != _generation)
            {
                for (var i = _parked.Count - 1; i >= 0; i--)
                {
                    var unknown = new List<string>();
                    switch (Evaluate(_parked[i].Relative, unknown, answers))
                    {
                        case Outcome.Keep:
                            kept.Add(_parked[i].FullPath);
                            _parked.RemoveAt(i);
                            break;
                        case Outcome.Drop:
                            NoteDrop(_parked[i].Relative);
                            dropped = true;
                            _parked.RemoveAt(i);
                            break;
                        default:
                            foreach (var path in unknown)
                                Wait(path);
                            break;
                    }
                }
                kept.Reverse();
            }
            ArmHoldTimer();
        }
        foreach (var path in kept)
            _keep(path);
        if (dropped)
            TraceDrops();
        StartBatch();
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
        var oldest = _parked.Min(parked => parked.Since);
        var due = HoldLimit - _time.GetElapsedTime(oldest);
        _holdTimer.Change(due < TimeSpan.Zero ? TimeSpan.Zero : due, Timeout.InfiniteTimeSpan);
    }

    private void OnHoldLimit()
    {
        var kept = new List<string>();
        lock (_gate)
        {
            if (_disposed)
                return;
            var now = _time.GetTimestamp();
            _parked.RemoveAll(parked =>
            {
                if (_time.GetElapsedTime(parked.Since, now) < HoldLimit)
                    return false;
                kept.Add(parked.FullPath);
                return true;
            });
            ArmHoldTimer();
        }
        foreach (var path in kept)
            _keep(path);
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
}
