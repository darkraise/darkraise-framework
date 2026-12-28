using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Decoded template images by the file a path names (short names expanded, links followed), decoded again when the
/// file's last-write time changes. At most 64 are kept; the least recently used goes first. Thread-safe.
/// </summary>
/// <remarks>
/// An unchanged file always gives the same <see cref="ImageData"/> instance, prepared once for the image matcher (the
/// averages of its pixel blocks kept with it); do not change its pixels.
/// </remarks>
public static class TemplateCache
{
    internal const int Capacity = 64;

    static readonly TemplateStore s_store = new(ImageLoader.LoadFromFile, Capacity);

    /// <summary>The decoded image of the template file at <paramref name="fullPath"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="fullPath"/> is null.</exception>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="fullPath"/>.</exception>
    /// <exception cref="InvalidOperationException">The file is not an image <see cref="ImageLoader"/> can decode.</exception>
    public static ImageData Get(string fullPath) => s_store.Get(fullPath);

    /// <summary>Forgets every cached template.</summary>
    public static void Clear() => s_store.Clear();

    internal static int CountForTest => s_store.CountForTest;
}

/// <summary><see cref="TemplateCache"/>'s store, with its loader and capacity passed in so a test can run its own.</summary>
internal sealed class TemplateStore(Func<string, ImageData> load, int capacity)
{
    sealed record Entry(string Path, DateTime LastWriteUtc, ImageData Image);

    // A decode in progress of one version of a file; every caller asking for that version waits on it.
    sealed record Pending(DateTime LastWriteUtc, Lazy<ImageData> Image);

    readonly Lock _lock = new();
    readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<Entry> _recent = new();
    readonly Dictionary<string, Pending> _pending = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Called by a caller about to wait for another caller's decode of the same file version.</summary>
    internal Action? WaitingForAnotherDecode { get; set; }

    public ImageData Get(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var requested = Path.GetFullPath(fullPath);
        string path;
        Pending pending;
        bool joined;
        lock (_lock)
        {
            // Read under the lock, so a caller that saw an older time cannot replace an entry decoded for a newer one.
            (path, var lastWriteUtc) = Identify(requested);
            if (_entries.TryGetValue(path, out var node))
            {
                _recent.Remove(node);
                if (node.Value.LastWriteUtc == lastWriteUtc)
                {
                    _recent.AddFirst(node);
                    return node.Value.Image;
                }
                _entries.Remove(path);
            }
            joined = _pending.TryGetValue(path, out var current) && current.LastWriteUtc == lastWriteUtc;
            if (joined)
            {
                pending = current!;
            }
            else
            {
                var file = path;
                pending = new Pending(
                    lastWriteUtc,
                    new Lazy<ImageData>(() => Decode(file), LazyThreadSafetyMode.ExecutionAndPublication)
                );
                _pending[path] = pending;
            }
        }
        if (joined)
            WaitingForAnotherDecode?.Invoke();

        // Decoded outside the lock, so a large image holds up only the callers that want that same file.
        ImageData image;
        try
        {
            image = pending.Image.Value;
        }
        catch
        {
            lock (_lock)
                RemovePending(path, pending);
            throw;
        }
        lock (_lock)
        {
            // A decode of a newer version, or Clear, replaced this one: its image still answers this caller, not the cache.
            if (RemovePending(path, pending))
            {
                if (_entries.Remove(path, out var stale))
                    _recent.Remove(stale);
                _entries[path] = _recent.AddFirst(new Entry(path, pending.LastWriteUtc, image));
                while (_entries.Count > capacity)
                {
                    var oldest = _recent.Last!;
                    _recent.RemoveLast();
                    _entries.Remove(oldest.Value.Path);
                }
            }
        }
        return image;
    }

    ImageData Decode(string path)
    {
        var image = load(path);
        TemplateMatcher.Freeze(image);
        return image;
    }

    bool RemovePending(string path, Pending pending)
    {
        if (!_pending.TryGetValue(path, out var current) || !ReferenceEquals(current, pending))
            return false;
        _pending.Remove(path);
        return true;
    }

    // The file a path names and its last-write time, both read through one handle, so a link reports its target.
    static (string Path, DateTime LastWriteUtc) Identify(string path)
    {
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException($"Template file not found: {path}", path, exception);
        }
        using (handle)
            return (FinalPath(handle) ?? path, File.GetLastWriteTimeUtc(handle));
    }

    // GetFinalPathNameByHandle answers \\?\C:\dir\file or \\?\UNC\server\share\file; null when it cannot.
    static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[260];
        var length = NativeMethods.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length >= buffer.Length)
        {
            buffer = new char[length];
            length = NativeMethods.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        }
        if (length == 0 || length >= buffer.Length)
            return null;
        var path = new string(buffer, 0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            return @"\\" + path[8..];
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
            _recent.Clear();
            _pending.Clear();
        }
    }

    /// <summary>The number of cached templates; throws when the index and the recency list disagree.</summary>
    internal int CountForTest
    {
        get
        {
            lock (_lock)
            {
                if (_recent.Count != _entries.Count)
                    throw new InvalidOperationException($"{_entries.Count} entries, but {_recent.Count} in the recency list.");
                return _entries.Count;
            }
        }
    }
}
