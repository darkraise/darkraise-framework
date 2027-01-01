using System.Collections.Immutable;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Imaging.Recovery;

// Crash-recovery snapshot store (doc 11 §Autosave & recovery store, resolving doc-11 open issue 2).
// Reuses the .dfp mapping layer (DfpDocumentSerializer/DfpManifest/DfpTileEntry) and tile codec, so a
// generation's manifest is a real DfpManifest — only its DfpTileEntry.Chunk field carries a DIFFERENT
// meaning here than inside a .dfp container: it names the GENERATION whose tiles-gNNNN.bin holds that
// tile's bytes (Offset/Length are a byte range within THAT flat file), not an index into the current
// write's own chunk list. That is what lets a tile that has not changed since generation G keep pointing
// at G's file forever instead of being re-encoded into every later generation — the incremental-write
// half of NFR-07.
//
// current.json is THE generation pointer (AtomicFile.Replace, FR-FILE-02): manifest-gNNNN.json and
// tiles-gNNNN.bin are written plainly beforehand, so a crash at any point before the swap leaves
// current.json unchanged and the previous generation fully intact and loadable — the orphaned partial
// files from the failed generation are simply never referenced by anything. preview.png also goes through
// AtomicFile.Replace (see WriteSnapshot), one step earlier, but it is never the commit signal — only
// current.json's swap is.
internal sealed class RecoveryStore
{
    private readonly string _dir;
    private int _generation = -1;

    // Cached from the last successful WriteSnapshot, keyed to the exact revision object it was built
    // from. Ownership canon: WriteSnapshot takes DocumentRevision PARAMETERS — the caller pins both
    // revisions across the call (Task 19's AutosaveScheduler owns that retention); holding a bare
    // reference here (no AddRef/Release) is safe under that contract and is what lets the NEXT call
    // recognize its own prior output via ReferenceEquals below, without re-deriving it from disk.
    private DocumentRevision? _lastRevision;
    private DfpManifest? _lastManifest;
    private Dictionary<TileSurface, int>? _lastIds;

    // The document guid doubles as this store's fault scope, so an armed recovery fault can name ONE
    // document's store. Without it, an autosave timer belonging to an unrelated engine consumes the
    // injection a test armed for its own store — measured, not hypothetical.
    private readonly string _faultScope;

    public RecoveryStore(string sessionDir, Guid docGuid)
    {
        ArgumentNullException.ThrowIfNull(sessionDir);
        _faultScope = docGuid.ToString("N");
        _dir = Path.Combine(sessionDir, _faultScope);
    }

    private RecoveryStore(string folder)
    {
        _faultScope = Path.GetFileName(folder);
        _dir = folder;
    }

    // A store in a folder the host owns (RecoveryManager.WriteSnapshotAsync), not under a session of this engine.
    // Numbering goes on from the generation the folder already holds: starting again at 0 would write over files
    // that current.json still points at, and a process killed in between would leave a store that cannot be read.
    internal static RecoveryStore InFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var store = new RecoveryStore(folder);
        if (File.Exists(Path.Combine(folder, "current.json")))
        {
            try
            {
                store._generation = store.ReadPointer().Generation;
            }
            catch (MalformedFileException)
            {
                // Unreadable: nothing in it is worth keeping, so a full write from generation 0 is right.
            }
        }

        return store;
    }

    // Deletes the files of generations the head no longer needs: every older manifest, and each tile file that no
    // entry of the head manifest points at. Runs after current.json was swapped, so a process killed at any moment
    // leaves the head whole; a file that cannot be deleted now is tried again after the next write.
    internal void PruneSuperseded()
    {
        if (_lastManifest is null)
            return;
        var needed = new HashSet<int>();
        foreach (var entry in _lastManifest.TileMap.Entries)
            if (!string.Equals(entry.Encoding, "Uniform", StringComparison.Ordinal))
                needed.Add(entry.Chunk);
        foreach (var file in Directory.EnumerateFiles(_dir, "tiles-g*.bin"))
            if (TryParseGeneration(file, out int generation) && generation != _generation && !needed.Contains(generation))
                TryDelete(file);
        string head = $"manifest-g{_generation:D4}.json";
        foreach (var file in Directory.EnumerateFiles(_dir, "manifest-g*.json"))
            if (!string.Equals(Path.GetFileName(file), head, StringComparison.OrdinalIgnoreCase))
                TryDelete(file);
    }

    internal int TileFileCount => Directory.Exists(_dir) ? Directory.EnumerateFiles(_dir, "tiles-g*.bin").Count() : 0;

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public int HeadGeneration => _generation;

    public int WriteSnapshot(
        DocumentRevision revision,
        DocumentRevision? lastSnapshotted,
        ReadOnlySpan<byte> previewPng = default,
        DfpUnknownNodeSidecar? unknownNodes = null
    )
    {
        ArgumentNullException.ThrowIfNull(revision);
        Directory.CreateDirectory(_dir);
        int generation = _generation + 1;

        var newToOld = BuildSurfaceMap(revision, lastSnapshotted);
        Dictionary<TileSurface, int>? trustedOldIds = null;
        Dictionary<int, Dictionary<TileCoord, DfpTileEntry>>? oldEntriesBySurface = null;
        // Only trust the cached prior state when lastSnapshotted IS the exact revision that state was
        // built from — a caller that breaks the expected sequential chain (or a first-ever call) just
        // gets a full write, which is always correct, only less efficient.
        if (
            lastSnapshotted is not null
            && ReferenceEquals(lastSnapshotted, _lastRevision)
            && _lastManifest is not null
            && _lastIds is not null
        )
        {
            trustedOldIds = _lastIds;
            oldEntriesBySurface = GroupEntriesBySurface(_lastManifest);
        }

        string tilesPath = Path.Combine(_dir, $"tiles-g{generation:D4}.bin");
        RecoverySnapshotCollector collector;
        DfpManifest manifest;
        using (var fs = new FileStream(tilesPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            collector = new RecoverySnapshotCollector(
                new DeflateTileCodec(),
                fs,
                generation,
                newToOld,
                trustedOldIds,
                oldEntriesBySurface
            );
            manifest = new DfpDocumentSerializer().ToManifest(revision, collector, unknownNodes);
            fs.Flush(flushToDisk: true);
        }
        if (collector.TileCount == 0)
            File.Delete(tilesPath); // nothing physically new this generation (fully reused, or all-uniform)
        VerificationHooks.Checkpoint("autosave.chunk-write");

        string manifestPath = Path.Combine(_dir, $"manifest-g{generation:D4}.json");
        using (var fs = File.Create(manifestPath))
        {
            JsonSerializer.Serialize(fs, manifest, DfpJsonContext.Default.DfpManifest);
            fs.Flush(flushToDisk: true);
        }
        VerificationHooks.Checkpoint("autosave.manifest-write");

        // preview.png (doc 11 §Recovery-on-relaunch flow: the RecoveryCandidate's preview PNG bytes) is
        // published through the SAME atomic-replace primitive as current.json, and strictly BEFORE it: if
        // this replace fails, current.json is never touched and the previous generation's preview (still
        // valid for that still-current generation) is left exactly as it was — no torn file. Succeeding
        // here but then failing the pointer swap below leaves preview.png one generation ahead of
        // current.json; that is a cosmetic mismatch in the recovery prompt, never a corrupt or partial
        // file, and the next successful snapshot always re-publishes both together.
        if (!previewPng.IsEmpty)
        {
            AtomicFile.Replace(Path.Combine(_dir, "preview.png"), previewPng, AtomicWriteChannel.Recovery, _faultScope);
            VerificationHooks.Checkpoint("autosave.preview-write");
        }

        byte[] pointerBytes = JsonSerializer.SerializeToUtf8Bytes(
            new CurrentPointer(generation, null),
            RecoveryJsonContext.Default.CurrentPointer
        );
        VerificationHooks.Checkpoint("autosave.pointer-swap");
        AtomicFile.Replace(Path.Combine(_dir, "current.json"), pointerBytes, AtomicWriteChannel.Recovery, _faultScope); // live only from here (NFR-07)

        _generation = generation;
        _lastRevision = revision;
        _lastManifest = manifest;
        _lastIds = collector.Ids;
        return generation;
    }

    public void StampClean(int generation)
    {
        var pointer = ReadPointer();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(
            pointer with
            {
                CleanAtGeneration = generation,
            },
            RecoveryJsonContext.Default.CurrentPointer
        );
        AtomicFile.Replace(Path.Combine(_dir, "current.json"), bytes, AtomicWriteChannel.Recovery, _faultScope);
    }

    public DocumentRevision Load(EngineRuntime runtime, out ImmutableArray<ImportWarning> warnings) =>
        Load(runtime, out warnings, out _);

    public DocumentRevision Load(
        EngineRuntime runtime,
        out ImmutableArray<ImportWarning> warnings,
        out DfpUnknownNodeSidecar unknownNodes
    )
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var pointer = ReadPointer();
        var manifest = ReadManifestFile(Path.Combine(_dir, $"manifest-g{pointer.Generation:D4}.json"));

        // Same hardening funnel as DfpReader, in the same order: dimensions (canvas + every declared
        // surface) before any allocation, then the layer-count cap on the DTO tree before FromManifest
        // builds the live LayerNode tree.
        DocumentLimits.CheckDimensions(manifest.Canvas.Width, manifest.Canvas.Height);
        foreach (var surface in manifest.Surfaces)
            DocumentLimits.CheckDimensions(surface.Width, surface.Height);
        DocumentLimits.CheckLayerCount(CountNodes(manifest.Root));

        var warns = new List<ImportWarning>();
        DocumentRevision revision;
        using (var resolver = new RecoveryTileResolver(_dir, manifest, runtime.Store, new DeflateTileCodec()))
            revision = Rebuild(manifest, resolver, warns.Add, runtime.RawDecoder, runtime.DevelopSources, out unknownNodes);
        warnings = warns.Count == 0 ? ImmutableArray<ImportWarning>.Empty : [.. warns];
        _generation = pointer.Generation;
        return revision;
    }

    public void Delete()
    {
        try
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Somebody else deleted it meanwhile: a discard and the save of the recovered document may meet here.
        }
    }

    // doc 11 §Recovery-on-relaunch flow (Task 20): a cheap, defensive peek at this store's head — pointer
    // + manifest header only, never the full tile resolve/Rebuild that Load performs. Scanning many dead
    // sessions must not pay a full document-materialization cost per candidate, and a Scan that could
    // throw on one corrupt store would take down every other candidate in the same pass with it, so every
    // failure path here resolves to Unreadable instead of propagating.
    internal RecoveryStoreProbe Probe()
    {
        long bytes = ComputeStoreBytes();
        ReadOnlyMemory<byte> preview = TryReadPreview();
        DateTime lastSnapshotUtc = File.GetLastWriteTimeUtc(Path.Combine(_dir, "current.json"));

        CurrentPointer pointer;
        try
        {
            pointer = ReadPointer();
        }
        catch (MalformedFileException)
        {
            return new RecoveryStoreProbe(RecoveryStoreState.Unreadable, lastSnapshotUtc, bytes, preview);
        }
        if (pointer.CleanAtGeneration == pointer.Generation)
            return new RecoveryStoreProbe(RecoveryStoreState.Clean, lastSnapshotUtc, bytes, preview);

        try
        {
            var manifest = ReadManifestFile(Path.Combine(_dir, $"manifest-g{pointer.Generation:D4}.json"));
            DocumentLimits.CheckDimensions(manifest.Canvas.Width, manifest.Canvas.Height);
            foreach (var surface in manifest.Surfaces)
                DocumentLimits.CheckDimensions(surface.Width, surface.Height);
            DocumentLimits.CheckLayerCount(CountNodes(manifest.Root));
        }
        catch (MalformedFileException)
        {
            return new RecoveryStoreProbe(RecoveryStoreState.Unreadable, lastSnapshotUtc, bytes, preview);
        }
        return new RecoveryStoreProbe(RecoveryStoreState.Dirty, lastSnapshotUtc, bytes, preview);
    }

    // doc 11 §Hygiene & caps (Task 21): a fresh, disk-only recount of this store's generation files
    // against the HEAD manifest's tile map — "dead" means a tiles-gNNNN.bin file that exists on disk but
    // that no entry in the current head manifest points at anymore, because every tile it once held has
    // since been superseded by a later generation (or the store was fully re-encoded). Computed from disk
    // rather than the WriteSnapshot-time in-memory cache so it is checkable on ANY store, including one
    // this process never wrote to. Every failure path here mirrors Probe(): a corrupt/partial store
    // degrades to "nothing to compact" rather than throwing, since hygiene must not let one bad store take
    // the rest of a sweep down with it.
    internal RecoveryStoreChunkStats GetChunkStats()
    {
        var present = new HashSet<int>();
        if (Directory.Exists(_dir))
            foreach (var file in Directory.EnumerateFiles(_dir, "tiles-g*.bin"))
                if (TryParseGeneration(file, out int gen))
                    present.Add(gen);
        if (present.Count == 0)
            return new RecoveryStoreChunkStats(0, 0);

        CurrentPointer pointer;
        DfpManifest manifest;
        try
        {
            pointer = ReadPointer();
            manifest = ReadManifestFile(Path.Combine(_dir, $"manifest-g{pointer.Generation:D4}.json"));
        }
        catch (MalformedFileException)
        {
            return new RecoveryStoreChunkStats(present.Count, 0);
        }

        var referenced = new HashSet<int>();
        foreach (var entry in manifest.TileMap.Entries)
            if (!string.Equals(entry.Encoding, "Uniform", StringComparison.Ordinal))
                referenced.Add(entry.Chunk);

        int dead = 0;
        foreach (var gen in present)
            if (!referenced.Contains(gen))
                dead++;
        return new RecoveryStoreChunkStats(present.Count, dead);
    }

    private static bool TryParseGeneration(string tilesFilePath, out int generation)
    {
        const string prefix = "tiles-g";
        string name = Path.GetFileNameWithoutExtension(tilesFilePath);
        generation = 0;
        return name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), out generation);
    }

    // doc 11 §Hygiene & caps (Task 21): a byte-size-only tally, deliberately NOT part of Probe() — Probe()
    // opens current.json for its CONTENT (ReadPointer), which a hygiene sweep must never do against a
    // LIVE session's own store (that file is the exact target of that session's own in-flight
    // AtomicFile.Replace; a concurrent content-read of a file mid-rename is a real sharing-violation race,
    // not a hypothetical one). Metadata-only FileInfo.Length queries carry no such risk, so this is the
    // one store fact hygiene may read for ANY session, live or dead, purely to size the global cap.
    internal long ComputeStoreBytesForHygiene() => ComputeStoreBytes();

    private long ComputeStoreBytes()
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(_dir))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    // a file vanished mid-enumeration (concurrent hygiene sweep) — size is best-effort
                }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return total;
    }

    // Bounded read, same spirit as the format readers' entry caps: preview.png is engine-owned data (Task
    // 19 caps it at a 512px edge), but a bit-rotted or truncated file must degrade to "no preview" rather
    // than fail the whole candidate or admit an unbounded allocation.
    private const long MaxPreviewProbeBytes = 16 * 1024 * 1024;

    private ReadOnlyMemory<byte> TryReadPreview()
    {
        string path = Path.Combine(_dir, "preview.png");
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxPreviewProbeBytes)
                return ReadOnlyMemory<byte>.Empty;
            return File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
    }

    private static DocumentRevision Rebuild(
        DfpManifest manifest,
        RecoveryTileResolver resolver,
        Action<ImportWarning> warn,
        Formats.Raw.IRawDecoder? rawDecoder,
        DevelopSourceFiles developSources,
        out DfpUnknownNodeSidecar unknownNodes
    )
    {
        try
        {
            return new DfpDocumentSerializer().FromManifest(
                manifest,
                resolver,
                warn,
                out unknownNodes,
                rawDecoder: rawDecoder,
                developSources: developSources
            );
        }
        catch (Exception ex) when (IsManifestDataError(ex))
        {
            throw new MalformedFileException("The recovery manifest describes an unreadable document.", ex);
        }
    }

    // Mirrors DfpReader's trust boundary: the mapping layer maps a WELL-FORMED manifest and does not
    // defend against adversarial content, so a garbage enum token or truncated payload from the BCL
    // (Enum.Parse, STJ) is translated into a typed MalformedFileException here.
    private static bool IsManifestDataError(Exception ex) =>
        ex
            is ArgumentException
                or FormatException
                or JsonException
                or NotSupportedException
                or KeyNotFoundException
                or IndexOutOfRangeException
                or OverflowException
                or InvalidOperationException;

    private CurrentPointer ReadPointer()
    {
        string path = Path.Combine(_dir, "current.json");
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MalformedFileException("The recovery store has no current.json pointer.", ex);
        }
        try
        {
            return JsonSerializer.Deserialize(bytes, RecoveryJsonContext.Default.CurrentPointer)
                ?? throw new MalformedFileException("The recovery pointer file is empty.");
        }
        catch (JsonException ex)
        {
            throw new MalformedFileException("The recovery pointer file is not valid JSON.", ex);
        }
    }

    private static DfpManifest ReadManifestFile(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MalformedFileException($"The recovery store is missing '{Path.GetFileName(path)}'.", ex);
        }
        try
        {
            return DfpJson.Read(bytes, DfpJsonContext.Default.DfpManifest);
        }
        catch (JsonException ex)
        {
            throw new MalformedFileException("The recovery manifest is not valid JSON.", ex);
        }
    }

    private static int CountNodes(DfpNodeDto node)
    {
        int count = 1;
        if (node is DfpGroupDto group)
            foreach (var child in group.Children)
                count += CountNodes(child);
        return count;
    }

    // ---- old/new surface identity map (the incremental diff) ----------------------------------------

    // Matches surfaces between two revisions by owning-layer identity (LayerId), not object reference:
    // an edited RasterLayer's surface is always a NEW TileSurface object (SurfaceWriter.Complete never
    // mutates in place), so reference equality alone would only ever recognize a WHOLLY untouched
    // surface. Matching through the stable LayerId lets the collector diff an edited surface tile-by-
    // tile against its own predecessor via TileRef identity (TileSurface.GetRef), which IS preserved
    // per-slot across a partial edit — SurfaceWriter.Complete clones only the touched PAGE, copying
    // every untouched slot's ref into the clone verbatim (doc 01/Stage-2 COW).
    private static Dictionary<TileSurface, TileSurface> BuildSurfaceMap(DocumentRevision revision, DocumentRevision? old)
    {
        var map = new Dictionary<TileSurface, TileSurface>(ReferenceEqualityComparer.Instance);
        if (old is null)
            return map;
        CollectSurfaceMap(revision.Root, old, map);
        foreach (var channel in revision.AlphaChannels)
        foreach (var oldChannel in old.AlphaChannels)
            if (oldChannel.Id == channel.Id)
            {
                map[channel.Surface.Surface] = oldChannel.Surface.Surface;
                break;
            }
        return map;
    }

    private static void CollectSurfaceMap(LayerNode node, DocumentRevision old, Dictionary<TileSurface, TileSurface> map)
    {
        var match = old.FindLayer(node.Id);
        if (node.Mask is not null && match?.Mask is not null)
            map[node.Mask.Surface.Surface] = match.Mask.Surface.Surface;
        if (node is RasterLayer raster && match is RasterLayer oldRaster)
            map[raster.Surface] = oldRaster.Surface;
        if (node is GroupLayer group)
            foreach (var child in group.Children)
                CollectSurfaceMap(child, old, map);
    }

    private static Dictionary<int, Dictionary<TileCoord, DfpTileEntry>> GroupEntriesBySurface(DfpManifest manifest)
    {
        var bySurface = new Dictionary<int, Dictionary<TileCoord, DfpTileEntry>>();
        foreach (var entry in manifest.TileMap.Entries)
        {
            if (string.Equals(entry.Encoding, "Uniform", StringComparison.Ordinal))
                continue; // uniform tiles carry no chunk placement to reuse
            if (!bySurface.TryGetValue(entry.SurfaceId, out var inner))
            {
                inner = new Dictionary<TileCoord, DfpTileEntry>();
                bySurface[entry.SurfaceId] = inner;
            }
            inner[new TileCoord(entry.TileX, entry.TileY)] = entry;
        }
        return bySurface;
    }
}

// RecoveryStore.Probe's result (Task 20 §Recovery-on-relaunch flow). Clean means the head generation
// already matches CleanAtGeneration — no unsaved work, not a recovery candidate at all. Dirty/Unreadable
// both yield a RecoveryCandidate; Unreadable is discard-only (RecoveryCandidate.IsReadable = false).
internal enum RecoveryStoreState
{
    Clean,
    Dirty,
    Unreadable,
}

internal readonly record struct RecoveryStoreProbe(
    RecoveryStoreState State,
    DateTime LastSnapshotUtc,
    long StoreBytes,
    ReadOnlyMemory<byte> PreviewPng
);

// RecoveryStore.GetChunkStats' result (Task 21 §Hygiene & caps): ChunkCount is every tiles-gNNNN.bin file
// still present on disk; DeadChunkCount is the subset the head manifest no longer references at all.
internal readonly record struct RecoveryStoreChunkStats(int ChunkCount, int DeadChunkCount);

internal readonly record struct TileCoord(int TileX, int TileY);

// Write-side sink mirroring ChunkCollector's ISurfaceCollector role, but per-tile rather than chunk-
// grouped and identity-aware: a tile whose TileRef is unchanged since the matched old surface is never
// re-encoded — its already-recorded placement (possibly in an EARLIER generation's file, transitively,
// if it has been unchanged for several generations) is copied straight into this generation's manifest.
// Register/WriteTile are called by DfpDocumentSerializer.ToManifest in lockstep — one surface's whole
// tile loop always runs to completion before the next Register — so the per-surface plan built in
// Register can be consumed by plain FIFO dequeue in WriteTile.
internal sealed class RecoverySnapshotCollector : ISurfaceCollector
{
    private readonly ITileCodec _codec;
    private readonly Stream _output;
    private readonly int _generation;
    private readonly Dictionary<TileSurface, TileSurface> _newToOld;
    private readonly Dictionary<TileSurface, int>? _oldIds;
    private readonly Dictionary<int, Dictionary<TileCoord, DfpTileEntry>>? _oldEntriesBySurface;
    private readonly Dictionary<TileSurface, int> _ids = new(ReferenceEqualityComparer.Instance);

    private int _nextId;
    private long _position;
    private int _tileCount;
    private byte[] _scratch = [];
    private Queue<DfpTileEntry?>? _plan;

    public RecoverySnapshotCollector(
        ITileCodec codec,
        Stream output,
        int generation,
        Dictionary<TileSurface, TileSurface> newToOld,
        Dictionary<TileSurface, int>? oldIds,
        Dictionary<int, Dictionary<TileCoord, DfpTileEntry>>? oldEntriesBySurface
    )
    {
        _codec = codec;
        _output = output;
        _generation = generation;
        _newToOld = newToOld;
        _oldIds = oldIds;
        _oldEntriesBySurface = oldEntriesBySurface;
    }

    public Dictionary<TileSurface, int> Ids => _ids;
    public int TileCount => _tileCount;

    public int Register(TileSurface surface)
    {
        if (_ids.TryGetValue(surface, out int existing))
        {
            _plan = null; // a dedup hit never loops tiles again (DfpDocumentSerializer's `recorded` set)
            return existing;
        }
        int id = _nextId++;
        _ids[surface] = id;
        _plan = BuildPlan(surface);
        return id;
    }

    public TilePlacement WriteTile(ReadOnlySpan<byte> tile)
    {
        var reuse = _plan!.Dequeue();
        if (reuse is { } old)
            return new TilePlacement(Enum.Parse<TileEncoding>(old.Encoding), old.Chunk, old.Offset, old.Length, old.Crc32);

        int max = tile.Length + (tile.Length / 1000) + 64;
        if (_scratch.Length < max)
            _scratch = new byte[max];
        var encoding = _codec.Encode(tile, _scratch, out int written);
        var encoded = _scratch.AsSpan(0, written);
        long offset = _position;
        _output.Write(encoded);
        _position += written;
        _tileCount++;
        uint crc = Crc32.Compute(encoded);
        return new TilePlacement(encoding, _generation, offset, written, crc);
    }

    private Queue<DfpTileEntry?> BuildPlan(TileSurface surface)
    {
        var plan = new Queue<DfpTileEntry?>();
        _newToOld.TryGetValue(surface, out var oldSurface);
        Dictionary<TileCoord, DfpTileEntry>? oldEntries = null;
        if (
            oldSurface is not null
            && _oldIds is not null
            && _oldEntriesBySurface is not null
            && _oldIds.TryGetValue(oldSurface, out int oldId)
        )
            _oldEntriesBySurface.TryGetValue(oldId, out oldEntries);

        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            var index = new TileIndex(tx, ty);
            if (surface.TryGetUniform(index, out _))
                continue; // never reaches WriteTile — DfpDocumentSerializer inlines it into the map

            DfpTileEntry? reuse = null;
            if (
                oldSurface is not null
                && tx < oldSurface.TilesX
                && ty < oldSurface.TilesY
                && surface.GetRef(index) == oldSurface.GetRef(index)
                && oldEntries is not null
                && oldEntries.TryGetValue(new TileCoord(tx, ty), out var entry)
            )
                reuse = entry;
            plan.Enqueue(reuse);
        }
        return plan;
    }
}

// Read-side inverse of RecoverySnapshotCollector: a tile's Chunk field names the GENERATION whose flat
// tiles-gNNNN.bin holds it, so resolving one manifest's surfaces may open several generation files.
// Each generation file is opened once and stays open — in practice most tiles settle in an early generation
// and never move again, so a load touches a small number of distinct files regardless of how many
// generations the document has been through — and each tile's range is read on its own, because a full
// snapshot of a large document is a file of many gigabytes. That is where this diverges from
// ZipTileResolver, which reads one container's chunk stream; the surface-identity half below is the same
// contract, because both resolvers invert the same reference-deduped writer.
//
// Sharing is restored, not just tolerated: the collector's Register dedupes by REFERENCE, so a surface
// shared across layers is recorded under ONE id, and a repeated id here MUST hand back the same instance.
// Building a fresh surface per call would double the recovered document's tile memory and make the next
// autosave generation record those tiles twice, compounding on every cycle.
internal sealed class RecoveryTileResolver : ITileResolver, IDisposable
{
    private const int MaxOpenFiles = 64;

    private readonly string _dir;
    private readonly ITileCodec _codec;
    private readonly TileStore _store;
    private readonly Dictionary<int, List<DfpTileEntry>> _bySurface = new();
    private readonly Dictionary<int, SafeFileHandle> _files = new();
    private byte[] _tile = [];
    private readonly Dictionary<int, TileSurface> _built = new();

    public RecoveryTileResolver(string dir, DfpManifest manifest, TileStore store, ITileCodec codec)
    {
        _dir = dir;
        _store = store;
        _codec = codec;
        foreach (var entry in manifest.TileMap.Entries)
        {
            if (!_bySurface.TryGetValue(entry.SurfaceId, out var list))
            {
                list = new List<DfpTileEntry>();
                _bySurface[entry.SurfaceId] = list;
            }
            list.Add(entry);
        }
    }

    public TileSurface Resolve(int surfaceId, SizeI size, TileFormat format)
    {
        if (_built.TryGetValue(surfaceId, out var shared))
        {
            // Every well-formed manifest asks for a given id at one extent and one format — the size comes
            // from that id's surface-table row and the format from its recorded depth. A file that asks for
            // the same id at two shapes is describing two different surfaces under one id, so it is refused
            // rather than served an aliased instance whose pixels do not match what the caller expects.
            if (shared.Size != size || shared.Format != format)
                throw new MalformedFileException(
                    $"Surface {surfaceId} is referenced as both {shared.Size.Width}x{shared.Size.Height} "
                        + $"{shared.Format.Depth}/{shared.Format.Channels} and {size.Width}x{size.Height} "
                        + $"{format.Depth}/{format.Channels}."
                );
            return shared;
        }

        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, _store);
        using var writer = new SurfaceWriter(baseSurface, _store);
        if (_bySurface.TryGetValue(surfaceId, out var entries))
        {
            int capacity = baseSurface.TilesX * baseSurface.TilesY;
            if (entries.Count > capacity)
                throw new MalformedFileException(
                    $"Surface {surfaceId} declares {entries.Count} tiles for a {capacity}-tile grid."
                );
            foreach (var entry in entries)
                WriteTile(entry, baseSurface, format, writer);
        }

        var surface = writer.Complete(out var delta);
        // Ownership handoff (Stage-5 canon): take this resolver's own ref, drop the writer's transient Rent
        // refs, then release the (uniform) pre-images. The resolver takes exactly ONE ref per distinct
        // surface no matter how many layers go on to reference it, because the revision's pinning walk is
        // per-node: it AddRefs a shared surface once per referencing layer in the constructor and Releases
        // it once per referencing layer in Release, so that pairing balances on its own. Recording the
        // surface before ReleaseAfters keeps the throw-part-way path exact — Load holds this resolver in a
        // using, so Dispose drops these resolver refs whether the rebuild completed or not, leaving the
        // revision sole owner or freeing the surfaces outright.
        surface.AddRefAll();
        _built.Add(surfaceId, surface);
        delta.ReleaseAfters();
        delta.Dispose();
        return surface;
    }

    private void WriteTile(DfpTileEntry entry, TileSurface surface, in TileFormat format, SurfaceWriter writer)
    {
        if (entry.TileX < 0 || entry.TileY < 0 || entry.TileX >= surface.TilesX || entry.TileY >= surface.TilesY)
            throw new MalformedFileException(
                $"Tile ({entry.TileX},{entry.TileY}) lies outside surface {entry.SurfaceId}'s "
                    + $"{surface.TilesX}x{surface.TilesY} grid."
            );

        var index = new TileIndex(entry.TileX, entry.TileY);
        if (string.Equals(entry.Encoding, "Uniform", StringComparison.Ordinal))
        {
            writer.SetUniform(index, entry.UniformValue);
            return;
        }

        // No tile encodes to more than the codec's own bound.
        if (entry.Length > _codec.MaxEncodedLength(format))
            throw new MalformedFileException(
                $"Tile ({entry.TileX},{entry.TileY}) of surface {entry.SurfaceId} declares {entry.Length} bytes; "
                    + $"an encoded tile has at most {_codec.MaxEncodedLength(format)}."
            );

        var stored = Slice(entry);
        uint actual = Crc32.Compute(stored);
        if (actual != entry.Crc32)
            throw new MalformedFileException(
                $"Tile ({entry.TileX},{entry.TileY}) of surface {entry.SurfaceId} failed its crc32 "
                    + $"check (recorded 0x{entry.Crc32:X8}, computed 0x{actual:X8})."
            );

        // GetTileSpan hands back exactly one BytesPerTile buffer, so the codec's bomb guard fails closed
        // on a payload that inflates to anything other than one tile.
        _codec.Decode(stored, ParseEncoding(entry.Encoding), format, writer.GetTileSpan(index));
    }

    private ReadOnlySpan<byte> Slice(DfpTileEntry entry)
    {
        if (entry.Chunk < 0)
            throw new MalformedFileException($"Tile map references negative generation {entry.Chunk}.");
        string name = $"tiles-g{entry.Chunk:D4}.bin";
        try
        {
            var file = OpenGenerationFile(entry.Chunk, name);
            long length = RandomAccess.GetLength(file);
            // Offset is bounded against the file BEFORE the sum is formed, so a hostile near-long.MaxValue
            // offset cannot overflow the range check into a false pass.
            if (entry.Offset < 0 || entry.Length < 0 || entry.Offset > length || entry.Offset + entry.Length > length)
                throw new MalformedFileException(
                    $"Tile slice ({entry.Offset}, {entry.Length}) runs outside its {length}-byte "
                        + $"generation {entry.Chunk} file."
                );
            if (_tile.Length < entry.Length)
                _tile = new byte[entry.Length];
            var tile = _tile.AsSpan(0, entry.Length);
            for (int read = 0; read < tile.Length; )
            {
                int count = RandomAccess.Read(file, tile[read..], entry.Offset + read);
                if (count == 0)
                    throw new EndOfStreamException();
                read += count;
            }
            return tile;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not FileFormatException)
        {
            throw new MalformedFileException($"The recovery store is missing generation file '{name}'.", ex);
        }
    }

    private SafeFileHandle OpenGenerationFile(int generation, string name)
    {
        if (_files.TryGetValue(generation, out var open))
            return open;
        if (_files.Count == MaxOpenFiles)
            CloseFiles();
        var file = File.OpenHandle(
            Path.Combine(_dir, name),
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete,
            FileOptions.RandomAccess
        );
        _files[generation] = file;
        return file;
    }

    private void CloseFiles()
    {
        foreach (var file in _files.Values)
            file.Dispose();
        _files.Clear();
    }

    // doc-10 TileEncoding is extensible at the container level; the recovery store, like DfpReader, only
    // understands Raw/Deflate (Uniform never reaches here — it inlines into the map).
    private static TileEncoding ParseEncoding(string encoding) =>
        encoding switch
        {
            "Raw" => TileEncoding.Raw,
            "Deflate" => TileEncoding.Deflate,
            _ => throw new MalformedFileException($"Unknown tile encoding '{encoding}'."),
        };

    public void Dispose()
    {
        foreach (var surface in _built.Values)
            surface.ReleaseAll();
        _built.Clear();
        CloseFiles();
    }
}
