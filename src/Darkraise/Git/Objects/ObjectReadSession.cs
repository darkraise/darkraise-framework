using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one query batch on one thread.
public sealed class ObjectReadSession : IDisposable
{
    // git writes chains of at most 4095; anything longer is a corrupt pack or a reference-delta cycle.
    internal const int MaxDeltaChainLength = 10_000;

    private readonly ObjectDatabase _database;
    private readonly DeltaBaseCache _cache;
    private readonly List<PackFile> _packs = [];
    private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);
    private PackFile? _lastHit;
    private bool _packsLoaded;
    private bool _disposed;

    internal ObjectReadSession(ObjectDatabase database, long deltaBaseCacheLimit)
    {
        _database = database;
        _cache = new DeltaBaseCache(deltaBaseCacheLimit);
    }

    internal DeltaBaseCache Cache => _cache;

    internal IReadOnlyList<PackFile> Packs => _packs;

    public bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ObjectId.Parse(sha);

        if (!_packsLoaded)
        {
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && LoadNewPacks())
            obj = ReadFromPacks(id);
        if (obj is null)
            return false;

        ObjectId.Verify(id, obj.Type, obj.Content.Span);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var pack in _packs)
            pack.Dispose();
        _packs.Clear();
        _cache.Clear();
        _lastHit = null;
    }

    private GitObject? ReadFromPacks(byte[] id)
    {
        if (!TryLocate(id, out var pack, out var offset))
            return null;
        var (type, data) = ReadPacked(pack, offset);
        return new GitObject(type, data);
    }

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

    private bool TryLocate(ReadOnlySpan<byte> id, [NotNullWhen(true)] out PackFile? pack, out long offset)
    {
        if (_lastHit is not null && _lastHit.TryFindOffset(id, out offset))
        {
            pack = _lastHit;
            return true;
        }

        foreach (var candidate in _packs)
        {
            if (candidate != _lastHit && candidate.TryFindOffset(id, out offset))
            {
                _lastHit = candidate;
                pack = candidate;
                return true;
            }
        }

        pack = null;
        offset = 0;
        return false;
    }

    private (GitObjectType Type, byte[] Data) ReadPacked(PackFile pack, long offset)
    {
        var pending = new Stack<(PackFile Pack, long Offset, PackEntryHeader Header)>();
        var currentPack = pack;
        var currentOffset = offset;
        GitObjectType type;
        byte[] data;

        while (true)
        {
            if (_cache.TryGet(currentPack, currentOffset, out type, out data))
                break;

            var header = currentPack.ReadHeader(currentOffset);
            if (!header.IsDelta)
            {
                type = (GitObjectType)header.Kind;
                data = currentPack.Inflate(header.DataOffset, header.Size);
                if (pending.Count > 0)
                    _cache.Add(currentPack, currentOffset, type, data);
                break;
            }

            pending.Push((currentPack, currentOffset, header));
            if (pending.Count > MaxDeltaChainLength)
                throw new InvalidDataException($"Delta chain in '{pack.PackPath}' is longer than {MaxDeltaChainLength}.");

            if (header.Kind == PackEntryKind.OffsetDelta)
            {
                currentOffset = header.BaseOffset;
            }
            else if (!TryLocate(header.BaseId, out currentPack, out currentOffset))
            {
                var loose =
                    ReadLoose(header.BaseId!)
                    ?? throw new InvalidDataException(
                        $"Delta base {ObjectId.ToHex(header.BaseId)} for '{pack.PackPath}' is missing."
                    );
                type = loose.Type;
                data = loose.Content.ToArray();
                break;
            }
        }

        while (pending.Count > 0)
        {
            var (entryPack, entryOffset, header) = pending.Pop();
            var delta = entryPack.Inflate(header.DataOffset, header.Size);
            data = DeltaApplier.Apply(data, delta);
            _cache.Add(entryPack, entryOffset, type, data);
        }

        return (type, data);
    }

    private bool LoadNewPacks()
    {
        var added = false;
        foreach (var directory in _database.Directories)
        {
            var packDirectory = Path.Combine(directory, "pack");
            if (!Directory.Exists(packDirectory))
                continue;

            foreach (var indexPath in ObjectDirectories.GetFiles(packDirectory, "*.idx"))
            {
                if (_knownIndexes.Contains(indexPath))
                    continue;
                // An index whose pack is missing stays unknown, so a later rescan can still pick it up.
                var pack = PackFile.TryOpen(indexPath);
                if (pack is null)
                    continue;
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
                added = true;
            }
        }
        return added;
    }
}
