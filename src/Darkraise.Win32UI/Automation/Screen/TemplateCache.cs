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

    sealed record Entry(string Path, DateTime LastWriteUtc, ImageData Image);

    static readonly Lock s_lock = new();
    static readonly Dictionary<string, LinkedListNode<Entry>> s_entries = new(StringComparer.OrdinalIgnoreCase);
    static readonly LinkedList<Entry> s_recent = new();

    /// <summary>The decoded image of the template file at <paramref name="fullPath"/>.</summary>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="fullPath"/>.</exception>
    /// <exception cref="InvalidOperationException">The file is not an image <see cref="ImageLoader"/> can decode.</exception>
    public static ImageData Get(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var path = Path.GetFullPath(fullPath);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Template file not found: {path}", path);
        var lastWriteUtc = File.GetLastWriteTimeUtc(path);

        lock (s_lock)
        {
            if (s_entries.TryGetValue(path, out var node))
            {
                s_recent.Remove(node);
                if (node.Value.LastWriteUtc == lastWriteUtc)
                {
                    s_recent.AddFirst(node);
                    return node.Value.Image;
                }
                s_entries.Remove(path);
            }

            var image = ImageLoader.LoadFromFile(path);
            TemplateMatcher.Freeze(image);
            s_entries[path] = s_recent.AddFirst(new Entry(path, lastWriteUtc, image));
            while (s_entries.Count > Capacity)
            {
                var oldest = s_recent.Last!;
                s_recent.RemoveLast();
                s_entries.Remove(oldest.Value.Path);
            }
            return image;
        }
    }

    /// <summary>Forgets every cached template.</summary>
    public static void Clear()
    {
        lock (s_lock)
        {
            s_entries.Clear();
            s_recent.Clear();
        }
    }

    internal static int CountForTest
    {
        get
        {
            lock (s_lock)
                return s_entries.Count;
        }
    }
}
