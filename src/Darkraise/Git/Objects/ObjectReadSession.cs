using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Git.Objects;

// Not thread-safe: one session serves one read, one caller at a time.
public sealed class ObjectReadSession : IDisposable
{
    // git writes chains of at most 4095; anything longer is a corrupt pack or a reference-delta cycle.
    internal const int MaxDeltaChainLength = 10_000;

    // Without a .rev file, the first entry end sorts every offset of the pack (8 bytes each, kept for the database's
    // life). Above this many objects that costs the first screen more than run reads save, so each object is read alone.
    // Reading the .rev file costs the first screen too, so a first batch over the limit reads each object alone whether
    // or not one exists, and only later batches load it.
    internal const int DefaultSortedOffsetsLimit = 1_000_000;

    internal int SortedOffsetsLimit { get; set; } = DefaultSortedOffsetsLimit;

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

        EnsurePacksLoaded();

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
        if (_run is not null)
            ArrayPool<byte>.Shared.Return(_run);
        _run = null;
        _hash.Dispose();
    }

    // A run is one positional read over neighbouring entries of one pack; gaps up to RunGap bytes are read through.
    private const int RunGap = 64 * 1024;
    private const int RunLimit = 4 * 1024 * 1024;

    private byte[]? _run;

    internal bool HasReadRunForTest => _run is not null;

    internal int ReadRunCountForTest { get; private set; }

    private readonly record struct Located(int Index, PackFile Pack, long Offset, long End);

    // Reads the objects in pack order rather than the order given, so neighbouring entries share one read, and
    // returns them in the order given: null where TryRead would return false. Every object is verified.
    internal GitObject?[] TryReadMany(IReadOnlyList<string> shas)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(shas);

        var results = new GitObject?[shas.Count];
        if (shas.Count == 0)
            return results;
        EnsurePacksLoaded();

        var ids = new byte[shas.Count][];
        var located = new List<Located>(shas.Count);
        var unlocated = new List<int>();
        var ordinals = new Dictionary<PackFile, int>();
        HashSet<PackFile>? declined = null;
        for (var i = 0; i < shas.Count; i++)
        {
            ids[i] = ObjectId.Parse(shas[i]);
            if (!TryLocate(ids[i], out var pack, out var offset))
            {
                unlocated.Add(i);
                continue;
            }
            ordinals.TryAdd(pack, ordinals.Count);
            // An offset the pack's own index does not list cannot be bounded, so it is read alone (End -1), and so is
            // every object of a pack too large to sort: in the first batch over it whether or not a .rev file exists,
            // and in later batches when none does.
            var index = pack.Index;
            var requested = index.ReverseIndexRequested;
            var bounded = index.Count <= SortedOffsetsLimit || (requested && index.HasReverseIndex);
            if (!bounded && !requested)
                (declined ??= []).Add(pack);
            var end = bounded && index.TryGetEntryEnd(offset, pack.DataEnd, out var entryEnd) ? entryEnd : -1;
            located.Add(new Located(i, pack, offset, end));
        }
        if (declined is not null)
        {
            foreach (var pack in declined)
                pack.Index.RequestReverseIndex();
        }
        located.Sort((x, y) => x.Pack == y.Pack ? x.Offset.CompareTo(y.Offset) : ordinals[x.Pack].CompareTo(ordinals[y.Pack]));

        var first = 0;
        while (first < located.Count)
        {
            var head = located[first];
            var last = first;
            if (head.End < 0 || head.End - head.Offset > RunLimit)
            {
                var (type, data) = ReadPacked(head.Pack, head.Offset);
                results[head.Index] = Verified(ids[head.Index], type, data);
            }
            else
            {
                while (last + 1 < located.Count)
                {
                    var next = located[last + 1];
                    if (
                        next.Pack != head.Pack
                        || next.End < 0
                        || next.Offset - located[last].End > RunGap
                        || next.End - head.Offset > RunLimit
                    )
                        break;
                    last++;
                }
                ReadRun(located, first, last, ids, results);
            }
            first = last + 1;
        }

        // Loose objects, and objects a repack moved into a pack this session has not opened, take TryRead's path.
        foreach (var i in unlocated)
            results[i] = TryRead(shas[i], out var obj) ? obj : null;
        return results;
    }

    private void EnsurePacksLoaded()
    {
        if (_packsLoaded)
            return;
        LoadMultiPackIndexes();
        LoadNewPacks();
        _packsLoaded = true;
    }

    private void ReadRun(List<Located> located, int first, int last, byte[][] ids, GitObject?[] results)
    {
        ReadRunCountForTest++;
        var pack = located[first].Pack;
        var start = located[first].Offset;
        var length = (int)(located[last].End - start);
        if (_run is null || _run.Length < length)
        {
            if (_run is not null)
                ArrayPool<byte>.Shared.Return(_run);
            // No run exceeds RunLimit, so a first rental of that size lasts the session.
            _run = ArrayPool<byte>.Shared.Rent(Math.Max(length, RunLimit));
            _database.CountRunRent();
        }
        pack.ReadExactlyAt(start, _run.AsSpan(0, length));
        for (var k = first; k <= last; k++)
        {
            var entry = located[k];
            var (type, data) = ReadFromRun(entry, start, _run);
            results[entry.Index] = Verified(ids[entry.Index], type, data);
        }
    }

    private (GitObjectType Type, byte[] Data) ReadFromRun(Located entry, long runStart, byte[] run)
    {
        if (_cache.TryGet(entry.Pack, entry.Offset, out var cachedType, out var cachedData))
            return (cachedType, cachedData);

        var header = entry.Pack.ParseHeader(
            run.AsSpan((int)(entry.Offset - runStart), (int)(entry.End - entry.Offset)),
            entry.Offset
        );
        if (header.DataOffset >= entry.End)
            throw new InvalidDataException($"Entry at {entry.Offset} in '{entry.Pack.PackPath}' is truncated.");
        var inflated = entry.Pack.Inflate(
            run,
            (int)(header.DataOffset - runStart),
            (int)(entry.End - header.DataOffset),
            header.DataOffset,
            header.Size
        );
        if (!header.IsDelta)
            return ((GitObjectType)header.Kind, inflated);

        var (type, baseData) =
            header.Kind == PackEntryKind.OffsetDelta
                ? ReadPacked(entry.Pack, header.BaseOffset, isBase: true)
                : ReadReferenceBase(entry.Pack, header.BaseId!);
        var data = DeltaApplier.Apply(baseData, inflated);
        _cache.Add(entry.Pack, entry.Offset, type, data);
        return (type, data);
    }

    private (GitObjectType Type, byte[] Data) ReadReferenceBase(PackFile pack, byte[] baseId) =>
        TryLocateReferenceBase(pack, baseId, out var basePack, out var baseOffset, out var loose)
            ? ReadPacked(basePack, baseOffset, isBase: true)
            : (loose.Type, loose.Content.ToArray());

    // False when no pack holds the base, which is then read loose; a base found in neither is missing.
    private bool TryLocateReferenceBase(
        PackFile pack,
        byte[] baseId,
        [NotNullWhen(true)] out PackFile? basePack,
        out long baseOffset,
        [NotNullWhen(false)] out GitObject? loose
    )
    {
        if (TryLocate(baseId, out basePack, out baseOffset))
        {
            loose = null;
            return true;
        }
        loose =
            ReadLoose(baseId)
            ?? throw new InvalidDataException($"Delta base {ObjectId.ToHex(baseId)} for '{pack.PackPath}' is missing.");
        return false;
    }

    private GitObject Verified(byte[] id, GitObjectType type, byte[] data)
    {
        ObjectId.Verify(_hash, id, type, data);
        return new GitObject(type, data);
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

    private (GitObjectType Type, byte[] Data) ReadPacked(PackFile pack, long offset, bool isBase = false)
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
                if (pending.Count > 0 || isBase)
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
            else if (!TryLocateReferenceBase(pack, header.BaseId!, out currentPack, out currentOffset, out var loose))
            {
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

            var indexPaths = ObjectDirectories.GetFiles(packDirectory, "*.idx");
            _database.Prune(packDirectory, indexPaths);
            foreach (var indexPath in indexPaths)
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
            var index = _database.ReadMultiPackIndex(packDirectory);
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
