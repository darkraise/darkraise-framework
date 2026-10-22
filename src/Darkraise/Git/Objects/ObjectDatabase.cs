using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

public sealed class ObjectDatabase
{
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
}
