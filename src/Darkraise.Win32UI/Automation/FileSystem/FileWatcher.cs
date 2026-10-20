namespace Darkraise.Win32UI.Automation.FileSystem;

/// <summary>
/// File system change watcher. Wraps <see cref="FileSystemWatcher"/> — zero external dependencies.
/// </summary>
public sealed class FileWatcher : IDisposable
{
    readonly FileSystemWatcher _watcher;
    readonly Action<FileWatchChange> _onChange;
    readonly Action<Exception>? _onError;
    bool _disposed;

    FileWatcher(FileSystemWatcher watcher, Action<FileWatchChange> onChange, Action<Exception>? onError)
    {
        _watcher = watcher;
        _onChange = onChange;
        _onError = onError;
    }

    /// <summary>
    /// Watches a file or directory for changes.
    /// </summary>
    /// <param name="path">Full path to the file or directory to watch.</param>
    /// <param name="onChange">Callback invoked on each file system change.</param>
    /// <returns>A <see cref="FileWatcher"/> that must be disposed to stop watching.</returns>
    public static FileWatcher Watch(string path, Action<FileWatchChange> onChange) => Watch(path, "*", onChange);

    /// <summary>
    /// Watches a directory for changes matching a filter pattern.
    /// </summary>
    /// <param name="path">Full path to the directory to watch.</param>
    /// <param name="filter">File name filter (e.g., "*.txt").</param>
    /// <param name="onChange">Callback invoked on each file system change.</param>
    /// <returns>A <see cref="FileWatcher"/> that must be disposed to stop watching.</returns>
    public static FileWatcher Watch(string path, string filter, Action<FileWatchChange> onChange) =>
        Watch(path, filter, false, onChange, null);

    /// <summary>
    /// Watches a directory for changes matching a filter pattern, optionally in its subdirectories too.
    /// </summary>
    /// <param name="path">Full path to the directory to watch, or to one file in it.</param>
    /// <param name="filter">File name filter (e.g., "*.txt"); ignored when <paramref name="path"/> names a file.</param>
    /// <param name="includeSubdirectories">Whether changes in subdirectories are reported too.</param>
    /// <param name="onChange">Callback invoked on each file system change.</param>
    /// <param name="onError">
    /// Callback invoked with the exception when the watcher fails, for example when the watched directory is deleted.
    /// Watching then stops.
    /// </param>
    /// <returns>A <see cref="FileWatcher"/> that must be disposed to stop watching.</returns>
    public static FileWatcher Watch(
        string path,
        string filter,
        bool includeSubdirectories,
        Action<FileWatchChange> onChange,
        Action<Exception>? onError
    )
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(onChange);

        string directory;
        string actualFilter;

        if (File.Exists(path))
        {
            directory = System.IO.Path.GetDirectoryName(path) ?? throw new ArgumentException("Invalid path", nameof(path));
            actualFilter = System.IO.Path.GetFileName(path);
        }
        else
        {
            directory = path;
            actualFilter = filter;
        }

        var watcher = new FileSystemWatcher(directory, actualFilter)
        {
            NotifyFilter =
                NotifyFilters.FileName
                | NotifyFilters.DirectoryName
                | NotifyFilters.LastWrite
                | NotifyFilters.Size
                | NotifyFilters.CreationTime,
            IncludeSubdirectories = includeSubdirectories,
        };

        var fw = new FileWatcher(watcher, onChange, onError);

        watcher.Created += (_, e) => fw.Raise(e.FullPath, e.Name, FileWatchChangeType.Created);
        watcher.Changed += (_, e) => fw.Raise(e.FullPath, e.Name, FileWatchChangeType.Changed);
        watcher.Deleted += (_, e) => fw.Raise(e.FullPath, e.Name, FileWatchChangeType.Deleted);
        watcher.Renamed += (_, e) => fw.Raise(e.FullPath, e.Name, FileWatchChangeType.Renamed);
        watcher.Error += (_, e) => fw.RaiseError(e.GetException());

        watcher.EnableRaisingEvents = true;
        return fw;
    }

    /// <summary>Gets whether the watcher is currently paused.</summary>
    public bool IsPaused => !_watcher.EnableRaisingEvents;

    /// <summary>Gets the watched path.</summary>
    public string Path => _watcher.Path;

    /// <summary>Gets the file filter.</summary>
    public string Filter => _watcher.Filter;

    /// <summary>Pauses change notifications.</summary>
    public void Pause() => _watcher.EnableRaisingEvents = false;

    /// <summary>Resumes change notifications.</summary>
    public void Resume() => _watcher.EnableRaisingEvents = true;

    /// <summary>Releases all resources.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }

    void Raise(string fullPath, string? name, FileWatchChangeType changeType)
    {
        if (!_disposed)
            _onChange(new FileWatchChange(fullPath, name ?? "", changeType));
    }

    void RaiseError(Exception exception)
    {
        if (!_disposed)
            _onError?.Invoke(exception);
    }
}

/// <summary>Arguments for a file system change event.</summary>
/// <param name="FullPath">Full path of the changed file.</param>
/// <param name="Name">Name of the changed file.</param>
/// <param name="ChangeType">Type of change that occurred.</param>
public record FileWatchChange(string FullPath, string Name, FileWatchChangeType ChangeType);

/// <summary>Type of file system change.</summary>
public enum FileWatchChangeType
{
    /// <summary>A file or directory was created.</summary>
    Created,

    /// <summary>A file or directory was modified.</summary>
    Changed,

    /// <summary>A file or directory was deleted.</summary>
    Deleted,

    /// <summary>A file or directory was renamed.</summary>
    Renamed,
}
