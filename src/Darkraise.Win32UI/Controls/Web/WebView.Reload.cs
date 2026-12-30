using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Loading and AutoReload (UX-11): a load's result is taken on the next pump; the files the page read are watched and
// a change reloads 200 ms after the last one with the scroll position kept, a change during a reload waiting for it to end.
public sealed partial class WebView
{
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(200);

    // From the first change: a file that is written all the time puts a reload off no longer than this.
    private static readonly TimeSpan LongestDelay = TimeSpan.FromSeconds(1);

    private Task<WebLoadResult>? _loading;
    private string _loadingPath = "";
    private (float X, float Y)? _keepScroll;
    private (TimeSpan Due, TimeSpan Latest)? _reload;
    private bool _autoReload;
    private IDisposable? _watch;
    private long _watchedVersion = -1;

    /// <summary>
    /// Gets or sets whether the page reloads when its file, or a local style sheet, script or image it read, changes on
    /// disk: 200 ms after the change, or a second after the first of many that leave no such pause, keeping the scroll
    /// position.
    /// </summary>
    public bool AutoReload
    {
        get => _autoReload;
        set
        {
            if (_autoReload == value)
                return;
            _autoReload = value;
            SyncWatch();
        }
    }

    private void StartLoad(bool keepScroll)
    {
        WebPage page = EnsurePage();
        _isNavigated = _isNavigating = _isDownloading = false;
        // After a failed load there is no frame: the position kept for it waits for the reload that works.
        if (!keepScroll)
        {
            _keepScroll = null;
            StopWatching();
        }
        else if (_frame is { } frame)
            _keepScroll = (frame.ScrollX, frame.ScrollY);
        _reload = null;
        _readBefore = BeginRecording();
        page.PrefersReducedMotion = !MotionSettings.AnimationsEnabled;
        if (_source is { } path)
        {
            _loadingPath = path;
            _loading = page.LoadAsync(path);
        }
        else if (_html is var (html, directory))
        {
            _loadingPath = directory;
            _loading = page.LoadHtml(html, directory);
        }
        Pump();
    }

    // A finished load: the new page is shown with the kept scroll position, or no page and the failure is raised.
    private void CheckLoad()
    {
        if (_loading is not { IsCompleted: true } task || _page is not { } page)
            return;
        _loading = null;
        bool isNavigated = _isNavigating;
        _isNavigating = false;
        if (!task.IsCompletedSuccessfully)
        {
            KeepPage();
            return;
        }
        WebLoadResult result = task.Result;
        if (!result.IsLoaded)
        {
            // A file to save, also one more than the page may have saved, and an answer without content (204, 205) are no
            // failures.
            bool isEmpty = result is { NetworkFailure: NetworkFailure.None, Status: 204 or 205 };
            if (result.Failure == ResourceFailure.Download || isEmpty || _isDownloading)
            {
                KeepPage();
                if (result.Download is { } answer)
                    Offer(result, answer);
                else if (!isEmpty && result.Failure != ResourceFailure.Download)
                    Fail(result);
                return;
            }
            page.Unload();
            _readBefore = null;
            _frame = null;
            _reportedIssues = 0;
            if (isNavigated)
            {
                (_isNavigated, _source, _html) = (true, null, null);
                StopWatching();
            }
            Invalidate();
            Fail(result);
            return;
        }
        _readBefore = null;
        if (isNavigated)
            ShowNavigated(page);
        if (_keepScroll is { } scroll && page.Update() is not null)
            page.ScrollTo(null, scroll.X, scroll.Y);
        _keepScroll = null;
        if (page.Update() is { } list)
        {
            _frame = null;
            Accept(list);
        }
        (_reportedIssues, _shownTitle) = (page.IssueCount, page.Title);
        Loaded?.Invoke(this, EventArgs.Empty);
    }

    private void SyncWatch()
    {
        if (!_autoReload || _recorder is null || _page is null)
        {
            StopWatching();
            return;
        }
        if (_recorder.Version == _watchedVersion)
            return;
        // A reload starts with no file read yet: the files watched so far stay watched until it reads one.
        Dictionary<string, FileStamp?> files = _recorder.Files();
        if (files.Count == 0)
            return;
        _watchedVersion = _recorder.Version;
        _watch?.Dispose();
        _watch = WatchFiles?.Invoke(files.Keys, FilesChanged) ?? new LocalFileWatch(files, FilesChanged);
    }

    private void StopWatching()
    {
        _watch?.Dispose();
        _watch = null;
        _watchedVersion = -1;
        _reload = null;
    }

    // Called on a watcher's or a timer's thread; the reload is on the owner thread.
    private void FilesChanged()
    {
        IWebHost host = Host;
        TimeSpan at = host.Now;
        host.Post(() =>
        {
            if (IsDisposed || _page is null || !_autoReload)
                return;
            TimeSpan latest = _reload?.Latest ?? at + LongestDelay;
            TimeSpan due = at + ReloadDelay;
            _reload = (due < latest ? due : latest, latest);
            ScheduleTicks();
        });
    }
}

// A file's time and length, by which a change to it is seen.
internal readonly record struct FileStamp(DateTime Written, long Length)
{
    // Null for a file that is not there. File.Exists comes first because FileInfo throws for a path no file can have.
    internal static FileStamp? Of(string path) =>
        File.Exists(path) && new FileInfo(path) is { Exists: true } file ? new(file.LastWriteTimeUtc, file.Length) : null;
}

// Tells when one of the files a page read is no longer as it was then. Watchers tell at once, but none sees a folder that was
// missing or was replaced, or a change from before it started, and one can end or never tell of anything, as on some network
// drives: so the files are looked at on a slow timer too. The looks end with the first change told, because the page then reads
// its files anew and gets another watch; the watchers go on, to put the reload off while files are still being saved.
internal sealed class LocalFileWatch : IDisposable
{
    private static readonly TimeSpan LookAfter = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly Dictionary<string, FileStamp?> _files;
    private readonly Action _changed;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _timer;
    private bool _hasTold;
    private bool _isDisposed;

    /// <summary>Watches files, given as they were when read; the callback runs on a watcher's or a timer's thread.</summary>
    internal LocalFileWatch(Dictionary<string, FileStamp?> files, Action changed)
    {
        _files = files;
        _changed = changed;
        _timer = new Timer(_ => Look(), null, LookAfter, Timeout.InfiniteTimeSpan);
        foreach (IGrouping<string, string> folder in files.Keys.GroupBy(f => Path.GetDirectoryName(f) ?? "", PathComparer))
            if (Directory.Exists(folder.Key))
                Watch(folder.Key, new HashSet<string>(folder.Select(Path.GetFileName)!, PathComparer));
    }

    internal static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // A file that is gone is no change until it is there again: its drive may be away for a moment.
    internal void Look()
    {
        bool isChanged = _files.Any(file => FileStamp.Of(file.Key) is { } now && now != file.Value);
        lock (_gate)
        {
            if (_isDisposed || _hasTold)
                return;
            if (isChanged)
                Tell();
            else
                _timer.Change(LookAfter, Timeout.InfiniteTimeSpan);
        }
    }

    internal void Tell()
    {
        lock (_gate)
        {
            if (_isDisposed)
                return;
            _hasTold = true;
            _changed();
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _isDisposed = true;
        _timer.Dispose();
        foreach (FileSystemWatcher watcher in _watchers)
            watcher.Dispose();
    }

    private void Watch(string folder, HashSet<string> names)
    {
        var watcher = new FileSystemWatcher
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
        };
        void Changed(object sender, FileSystemEventArgs e)
        {
            if (names.Contains(e.Name ?? ""))
                Tell();
        }
        watcher.Changed += Changed;
        watcher.Created += Changed;
        watcher.Deleted += Changed;
        watcher.Renamed += (_, e) =>
        {
            if (names.Contains(e.Name ?? "") || names.Contains(e.OldName ?? ""))
                Tell();
        };
        // Changes were lost, in a folder where many files change at once: one of them may have been to a file of the page.
        // Any other error ends the watcher, and the looks go on without it.
        watcher.Error += (_, e) =>
        {
            if (e.GetException() is InternalBufferOverflowException)
                Tell();
        };
        try
        {
            watcher.Path = folder;
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        // A file can be read in a folder that cannot be: the looks still see it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher.Dispose();
        }
    }
}

// The files that a page read, and their version in the loader that recorded them.
internal sealed record RecordedFiles(Dictionary<string, FileStamp?> Files, long Version);

// Passes reads to the host's loader and keeps the local files read since the last reset, each as it was when first read, so a
// reload can watch them. Reads come from background threads.
internal sealed class RecordingResourceLoader(IResourceLoader inner) : IResourceLoader
{
    private readonly object _gate = new();
    private readonly Dictionary<string, FileStamp?> _files = new(LocalFileWatch.PathComparer);
    private long _version;

    internal long Version
    {
        get
        {
            lock (_gate)
                return _version;
        }
    }

    internal Dictionary<string, FileStamp?> Files()
    {
        lock (_gate)
            return new(_files, _files.Comparer);
    }

    // Gives what was recorded until now, for a load that comes to nothing.
    internal RecordedFiles Reset()
    {
        lock (_gate)
        {
            var before = new RecordedFiles(new(_files, _files.Comparer), _version);
            _files.Clear();
            _version++;
            return before;
        }
    }

    internal void Restore(RecordedFiles before)
    {
        lock (_gate)
        {
            _files.Clear();
            foreach ((string path, FileStamp? stamp) in before.Files)
                _files[path] = stamp;
            _version = before.Version;
        }
    }

    public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
    {
        ResourceLoadResult result = inner.Load(location, maxBytes, cancellationToken);
        // A refused path is neither looked at nor watched: that would contact the server or device it names.
        if (result.Failure == ResourceFailure.Refused || !Path.IsPathFullyQualified(location))
            return result;
        Record(location);
        if (LinkedFile(location) is { } target)
            Record(target);
        return result;
    }

    private void Record(string path)
    {
        FileStamp? stamp = FileStamp.Of(path);
        lock (_gate)
            if (_files.TryAdd(path, stamp))
                _version++;
    }

    // The file a link to a file ends at. The link has a time of its own, which an edit of that file does not change.
    private static string? LinkedFile(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path) is { LinkTarget: not null } link
                ? link.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
