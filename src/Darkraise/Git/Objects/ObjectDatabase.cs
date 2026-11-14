using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public sealed class ObjectDatabase
{
    private readonly Lock _indexLock = new();
    private readonly Dictionary<string, (long Length, DateTime Written, PackIndex Index)> _indexes = new(
        StringComparer.OrdinalIgnoreCase
    );

    private ObjectDatabase(IReadOnlyList<string> directories)
    {
        Directories = directories;
    }

    // The repository's own objects directory first, then its alternates in git's discovery order.
    internal IReadOnlyList<string> Directories { get; }

    public static ObjectDatabase Open(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.ObjectFormat != ObjectFormat.Sha1)
            throw new NotSupportedException("The managed object reader supports SHA-1 repositories only.");

        return new ObjectDatabase(ObjectDirectories.Resolve(Path.Combine(layout.CommonDir, "objects")));
    }

    internal const long DefaultDeltaBaseCacheLimit = 32L * 1024 * 1024;

    public ObjectReadSession OpenSession() => new(this, DefaultDeltaBaseCacheLimit);

    internal ObjectReadSession OpenSession(long deltaBaseCacheLimit) => new(this, deltaBaseCacheLimit);

    internal ObjectReadSession OpenSession(DeltaBaseCache cache) => new(this, cache);

    // Parsing an index hashes and checks the whole .idx, and every batch session would parse it again. Only the
    // parsed bytes are kept, never a file handle; a file whose length or write time changed is parsed again, and
    // an index that fails to parse is not kept, so it fails again on the next open.
    internal PackIndex ReadPackIndex(string indexPath)
    {
        var file = new FileInfo(indexPath);
        if (!file.Exists)
            throw new FileNotFoundException("The pack index no longer exists.", indexPath);
        var (length, written) = (file.Length, file.LastWriteTimeUtc);
        lock (_indexLock)
        {
            if (_indexes.TryGetValue(indexPath, out var cached) && cached.Length == length && cached.Written == written)
                return cached.Index;
        }

        var index = PackIndex.Read(indexPath);
        lock (_indexLock)
            _indexes[indexPath] = (length, written, index);
        return index;
    }
}
