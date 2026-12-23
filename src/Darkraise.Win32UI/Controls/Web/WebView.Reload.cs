using Darkraise.Web;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Loading and AutoReload (UX-11): a load's result is taken on the next pump; the files the page read are watched and
// a change reloads 200 ms later with the scroll position kept, a change during a reload waiting for it to end.
public sealed partial class WebView
{
    private static readonly TimeSpan ReloadDelay = TimeSpan.FromMilliseconds(200);

    private Task<WebLoadResult>? _loading;
    private string _loadingPath = "";
    private (float X, float Y)? _keepScroll;
    private TimeSpan? _reloadDue;
    private bool _autoReload;
    private IDisposable? _watch;
    private long _watchedVersion = -1;

    /// <summary>
    /// Gets or sets whether the page reloads when its file, or a local style sheet, script or image it read, changes on
    /// disk: 200 ms after the change, keeping the scroll position.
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
        // After a failed load there is no frame: the position kept for it waits for the reload that works.
        if (!keepScroll)
            _keepScroll = null;
        else if (_frame is { } frame)
            _keepScroll = (frame.ScrollX, frame.ScrollY);
        _reloadDue = null;
        _recorder!.Reset();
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
        if (!task.IsCompletedSuccessfully)
            return;
        WebLoadResult result = task.Result;
        if (!result.IsLoaded)
        {
            page.Unload();
            _frame = null;
            _reportedIssues = 0;
            Invalidate();
            LoadFailed?.Invoke(this, new WebLoadFailedEventArgs(_loadingPath, result.Reason ?? "The file could not be read."));
            return;
        }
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
            _watch?.Dispose();
            _watch = null;
            _watchedVersion = -1;
            return;
        }
        if (_recorder.Version == _watchedVersion)
            return;
        // A reload starts with no file read yet: the files watched so far stay watched until it reads one.
        IReadOnlyCollection<string> files = _recorder.Files();
        if (files.Count == 0)
            return;
        _watchedVersion = _recorder.Version;
        _watch?.Dispose();
        _watch = WatchFiles(files, FilesChanged);
    }

    // Called on a watcher's thread: the reload is due 200 ms after the change, on the owner thread.
    private void FilesChanged()
    {
        IWebHost host = Host;
        TimeSpan at = host.Now;
        host.Post(() =>
        {
            if (IsDisposed || _page is null)
                return;
            _reloadDue = at + ReloadDelay;
            ScheduleTicks();
        });
    }

    /// <summary>Watches files for changes; the callback runs on a watcher thread.</summary>
    internal static IDisposable WatchLocalFiles(IReadOnlyCollection<string> files, Action changed)
    {
        var watchers = new List<FileSystemWatcher>();
        foreach (IGrouping<string, string> folder in files.GroupBy(f => Path.GetDirectoryName(f) ?? "", PathComparer))
        {
            if (!Directory.Exists(folder.Key))
                continue;
            var names = new HashSet<string>(folder.Select(Path.GetFileName)!, PathComparer);
            var watcher = new FileSystemWatcher
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            void Changed(object sender, FileSystemEventArgs e)
            {
                if (e.Name is { } name && names.Contains(name))
                    changed();
            }
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += (sender, e) =>
            {
                if (names.Contains(e.Name ?? "") || names.Contains(e.OldName ?? ""))
                    changed();
            };
            // Changes were lost, in a folder where many files change at once: one of them may have been to a file of the page.
            // After any other error, as on a drive that tells of no changes, there is nothing to read again.
            watcher.Error += (_, e) =>
            {
                if (e.GetException() is InternalBufferOverflowException)
                    changed();
            };
            try
            {
                watcher.Path = folder.Key;
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            // A file can be read in a folder that cannot be: its changes show at the next reload.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                watcher.Dispose();
            }
        }
        return new Watchers(watchers);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed class Watchers(List<FileSystemWatcher> watchers) : IDisposable
    {
        public void Dispose()
        {
            foreach (FileSystemWatcher watcher in watchers)
                watcher.Dispose();
            watchers.Clear();
        }
    }
}

// Passes reads to the host's loader and keeps the local paths read since the last reset, so a reload can watch them.
// Reads come from background threads.
internal sealed class RecordingResourceLoader(IResourceLoader inner) : IResourceLoader
{
    private readonly object _gate = new();
    private readonly HashSet<string> _files = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal
    );
    private long _version;

    internal long Version
    {
        get
        {
            lock (_gate)
                return _version;
        }
    }

    internal IReadOnlyCollection<string> Files()
    {
        lock (_gate)
            return [.. _files];
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _files.Clear();
            _version++;
        }
    }

    public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
    {
        ResourceLoadResult result = inner.Load(location, maxBytes, cancellationToken);
        // A refused path is not watched either: that would contact the server or device it names.
        if (result.Failure != ResourceFailure.Refused && Path.IsPathFullyQualified(location))
            lock (_gate)
                if (_files.Add(location))
                    _version++;
        return result;
    }
}
