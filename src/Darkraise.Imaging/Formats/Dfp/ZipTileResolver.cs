using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Dfp;

// Read-side inverse of ChunkCollector (doc 10 §The .dfp container). A tile is located by opening
// tiles/{chunk+1:D6}.bin and slicing the recorded CHUNK-RELATIVE (offset, length) — the chunk entry's
// physical position in the archive is irrelevant, exactly as the writer promises. Its crc32 is verified
// against the manifest BEFORE the codec sees the bytes, and it decodes into the FIXED BytesPerTile buffer
// the SurfaceWriter hands out, so a hostile tile can neither over-inflate (bomb) nor land silently corrupt.
//
// Chunks are held one at a time: the serializer emits a surface's tiles contiguously, so the natural
// resolve order hits the cached chunk almost every time, while a shuffled tile map still resolves
// correctly (it just re-reads). Peak reader memory therefore stays at one chunk plus one tile, never the
// whole archive.
//
// Sharing is restored, not just tolerated: the writer records a surface shared across layers under ONE id
// (DfpDocumentSerializer's determinism contract), so a repeated id here MUST hand back the same instance.
// Building a fresh surface per call would double the loaded document's tile memory and make the next save
// write those tiles twice, compounding on every cycle.
internal sealed class ZipTileResolver : ITileResolver, IDisposable
{
    // A conforming writer rolls chunks at ~8 MiB plus at most one tile (ChunkCollector). This bound stays
    // generous enough for a future writer's larger target while still refusing a hostile declaration.
    private const long MaxChunkBytes = 64L * 1024 * 1024;

    private readonly ZipArchive _zip;
    private readonly ITileCodec _codec;
    private readonly TileStore _store;
    private readonly CancellationToken _ct;
    private readonly Dictionary<int, List<DfpTileEntry>> _bySurface = new();
    private readonly Dictionary<int, TileSurface> _built = new();
    private byte[]? _chunk;
    private int _chunkIndex = -1;

    public ZipTileResolver(
        ZipArchive zip,
        DfpManifest manifest,
        TileStore store,
        ITileCodec codec,
        CancellationToken ct
    )
    {
        _zip = zip;
        _store = store;
        _codec = codec;
        _ct = ct;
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
            // The map may not carry more tiles for a surface than that surface's own grid holds: an
            // over-declaring manifest is refused rather than allowed to drive unbounded decode work.
            int capacity = baseSurface.TilesX * baseSurface.TilesY;
            if (entries.Count > capacity)
                throw new MalformedFileException(
                    $"Surface {surfaceId} declares {entries.Count} tiles for a {capacity}-tile grid."
                );
            foreach (var entry in entries)
                WriteTile(entry, baseSurface, format, writer);
        }

        var surface = writer.Complete(out var delta);
        // Ownership handoff (Stage-5 canon, mirroring the WIC open path): take the resolver's own ref,
        // drop the writer's transient Rent refs, then release the (uniform) pre-images. The resolver takes
        // exactly ONE ref per distinct surface no matter how many layers go on to reference it, because the
        // revision's pinning walk is per-node: it AddRefs a shared surface once per referencing layer in the
        // constructor and Releases it once per referencing layer in Release, so that pairing balances on its
        // own. Dispose below drops these resolver refs, leaving the revision sole owner — or freeing the
        // surfaces outright if the rebuild never got that far.
        surface.AddRefAll();
        _built.Add(surfaceId, surface);
        delta.ReleaseAfters();
        delta.Dispose();
        return surface;
    }

    private void WriteTile(
        DfpTileEntry entry,
        TileSurface surface,
        in TileFormat format,
        SurfaceWriter writer
    )
    {
        _ct.ThrowIfCancellationRequested();
        if (
            entry.TileX < 0
            || entry.TileY < 0
            || entry.TileX >= surface.TilesX
            || entry.TileY >= surface.TilesY
        )
            throw new MalformedFileException(
                $"Tile ({entry.TileX},{entry.TileY}) lies outside surface {entry.SurfaceId}'s "
                    + $"{surface.TilesX}x{surface.TilesY} grid."
            );

        var index = new TileIndex(entry.TileX, entry.TileY);
        if (string.Equals(entry.Encoding, "Uniform", StringComparison.Ordinal))
        {
            writer.SetUniform(index, entry.UniformValue); // inlined in the map; no chunk bytes
            return;
        }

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
        var chunk = GetChunk(entry.Chunk);
        // Offset is bounded against the chunk BEFORE the sum is formed, so a hostile near-long.MaxValue
        // offset cannot overflow the range check into a false pass.
        if (
            entry.Offset < 0
            || entry.Length < 0
            || entry.Offset > chunk.Length
            || entry.Offset + entry.Length > chunk.Length
        )
            throw new MalformedFileException(
                $"Tile slice ({entry.Offset}, {entry.Length}) runs outside its {chunk.Length}-byte chunk."
            );
        return chunk.AsSpan((int)entry.Offset, entry.Length);
    }

    private byte[] GetChunk(int chunk)
    {
        if (_chunkIndex == chunk && _chunk is not null)
            return _chunk;
        if (chunk < 0)
            throw new MalformedFileException($"Tile map references negative chunk {chunk}.");
        string name = $"tiles/{chunk + 1:D6}.bin";
        var entry =
            _zip.GetEntry(name)
            ?? throw new MalformedFileException($"Tile map references missing chunk '{name}'.");
        _chunk = DfpReader.ReadEntryCapped(entry, MaxChunkBytes, name);
        _chunkIndex = chunk;
        return _chunk;
    }

    // doc-10 TileEncoding is extensible at the container level; a v1 reader understands Raw/Deflate only
    // (Uniform never reaches here — it inlines into the map).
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
    }
}
