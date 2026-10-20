namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Decoded template images by full path, decoded again when the file's last-write time changes. At most 64 are kept;
/// the least recently used goes first. Thread-safe.
/// </summary>
/// <remarks>
/// An unchanged file always gives the same <see cref="ImageData"/> instance, prepared once for the image matcher (its
/// half-size copy kept with it); do not change its pixels.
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

    readonly Lock _lock = new();
    readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<Entry> _recent = new();

    public ImageData Get(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var path = Path.GetFullPath(fullPath);
        lock (_lock)
        {
            // Read under the lock, so a caller that saw an older time cannot replace an entry decoded for a newer one.
            var lastWriteUtc = File.GetLastWriteTimeUtc(path);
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

            var image = load(path);
            TemplateMatcher.Freeze(image);
            _entries[path] = _recent.AddFirst(new Entry(path, lastWriteUtc, image));
            while (_entries.Count > capacity)
            {
                var oldest = _recent.Last!;
                _recent.RemoveLast();
                _entries.Remove(oldest.Value.Path);
            }
            return image;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
            _recent.Clear();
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
