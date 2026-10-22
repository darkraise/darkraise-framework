using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one query batch on one thread.
public sealed class ObjectReadSession : IDisposable
{
    // git writes chains of at most 4095; anything longer is a corrupt pack or a reference-delta cycle.
    internal const int MaxDeltaChainLength = 10_000;

    private readonly ObjectDatabase _database;
    private readonly DeltaBaseCache _cache;
    private readonly bool _ownsCache;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    private readonly Stack<(PackFile Pack, long Offset, PackEntryHeader Header)> _pending = new();
    private readonly List<PackFile> _packs = [];
    private readonly HashSet<string> _knownIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string PackDirectory, MultiPackIndex Index)> _multiPackIndexes = [];
    private readonly HashSet<string> _coveredIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PackFile?> _coveredPacks = new(StringComparer.OrdinalIgnoreCase);
    private PackFile? _lastHit;
    private bool _packsLoaded;
    private bool _disposed;

    internal ObjectReadSession(ObjectDatabase database, long deltaBaseCacheLimit)
        : this(database, new DeltaBaseCache(deltaBaseCacheLimit), ownsCache: true) { }

    // Borrows a cache that outlives this session; the caller keeps it to one session at a time.
    internal ObjectReadSession(ObjectDatabase database, DeltaBaseCache cache)
        : this(database, cache, ownsCache: false) { }

    private ObjectReadSession(ObjectDatabase database, DeltaBaseCache cache, bool ownsCache)
    {
        _database = database;
        _cache = cache;
        _ownsCache = ownsCache;
    }

    internal DeltaBaseCache Cache => _cache;

    internal IReadOnlyList<PackFile> Packs => _packs;

    public bool TryRead(string sha, [NotNullWhen(true)] out GitObject? obj)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = ObjectId.Parse(sha);

        if (!_packsLoaded)
        {
            LoadMultiPackIndexes();
            LoadNewPacks();
            _packsLoaded = true;
        }

        obj = ReadFromPacks(id) ?? ReadLoose(id);
        // A repack since the last scan may have moved the object into a pack this session has not opened.
        if (obj is null && RescanPacks())
            obj = ReadFromPacks(id);
        if (obj is null)
            return false;

        ObjectId.Verify(_hash, id, obj.Type, obj.Content.Span);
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
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        _coveredPacks.Clear();
        if (_ownsCache)
            _cache.Clear();
        _lastHit = null;
        _pending.Clear();
        _hash.Dispose();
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

        foreach (var (packDirectory, index) in _multiPackIndexes)
        {
            if (
                index.TryFind(id, out var packNumber, out offset)
                && OpenCoveredPack(Path.Combine(packDirectory, index.IndexName(packNumber))) is { } covered
            )
            {
                _lastHit = covered;
                pack = covered;
                return true;
            }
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
        // Reused across reads; a read that threw may have left entries behind.
        var pending = _pending;
        pending.Clear();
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
                // A pack the multi-pack-index covers opens only when a lookup lands in it.
                if (_knownIndexes.Contains(indexPath) || _coveredIndexes.Contains(indexPath))
                    continue;
                // An index whose pack is missing stays unknown, so a later rescan can still pick it up.
                var pack = PackFile.TryOpen(indexPath, _database.ReadPackIndex);
                if (pack is null)
                    continue;
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
                added = true;
            }
        }
        return added;
    }

    private void LoadMultiPackIndexes()
    {
        foreach (var directory in _database.Directories)
        {
            var packDirectory = Path.Combine(directory, "pack");
            var index = MultiPackIndex.TryRead(packDirectory);
            if (index is null)
                continue;
            _multiPackIndexes.Add((packDirectory, index));
            for (var i = 0; i < index.IndexNames.Count; i++)
                _coveredIndexes.Add(Path.Combine(packDirectory, index.IndexName(i)));
        }
    }

    // After a miss the multi-pack-index may name packs a repack replaced, so from here on every pack is
    // searched through its own .idx, exactly as when no multi-pack-index exists.
    private bool RescanPacks()
    {
        _multiPackIndexes.Clear();
        _coveredIndexes.Clear();
        return LoadNewPacks();
    }

    private PackFile? OpenCoveredPack(string indexPath)
    {
        if (!_coveredPacks.TryGetValue(indexPath, out var pack))
        {
            // A null result is remembered too: a pack the index names but a repack deleted stays a miss here.
            pack = PackFile.TryOpen(indexPath, _database.ReadPackIndex);
            _coveredPacks[indexPath] = pack;
            if (pack is not null)
            {
                _knownIndexes.Add(indexPath);
                _packs.Add(pack);
            }
        }
        return pack;
    }
}
