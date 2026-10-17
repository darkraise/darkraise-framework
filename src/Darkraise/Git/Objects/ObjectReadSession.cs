using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one query batch on one thread.
public sealed class ObjectReadSession : IDisposable
{
    private readonly ObjectDatabase _database;
    private bool _disposed;

    internal ObjectReadSession(ObjectDatabase database)
    {
        _database = database;
    }

    public bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ObjectId.Parse(sha);

        obj = ReadLoose(id);
        if (obj is null)
            return false;

        ObjectId.Verify(id, obj.Type, obj.Content.Span);
        return true;
    }

    public void Dispose() => _disposed = true;

    private GitObject? ReadLoose(byte[] id)
    {
        var hex = ObjectId.ToHex(id);
        foreach (var directory in _database.Directories)
        {
            var loose = LooseObjectReader.TryRead(directory, hex);
            if (loose is not null)
                return loose;
        }
        return null;
    }
}
