using System.Buffers;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Dfp;

// Write-side sink for the .dfp container (doc 10 §The .dfp container). The serializer streams one non-uniform
// tile at a time through WriteTile; each tile is individually encoded by the codec (Deflate, Raw fallback when
// incompressible) and appended to the in-progress chunk. Chunks target ~8 MiB (rolled before a tile that would
// push past the threshold), staying inside the 8–16 MiB window since a single tile is at most one BytesPerTile.
//
// The recorded placement (chunk index + chunk-relative offset + length + crc32) is CHUNK-RELATIVE and final
// the moment WriteTile returns, so ToManifest hands back a manifest whose tile offsets never need patching:
// the writer serializes, then places each chunk as its own STORED zip entry (tiles/00000N.bin), and a reader
// locates a tile by opening tiles/{chunk+1:D6}.bin and seeking to the offset — the chunk entry's physical
// position in the archive is irrelevant. Uniform tiles never reach here (they inline into the map upstream).
internal sealed class ChunkCollector : ISurfaceCollector
{
    private const int TargetChunkBytes = 8 * 1024 * 1024;

    private readonly ITileCodec _codec;
    private readonly IProgress<OperationProgress>? _progress;
    private readonly CancellationToken _ct;
    private readonly Dictionary<TileSurface, int> _ids = new(ReferenceEqualityComparer.Instance);
    private readonly List<byte[]> _chunks = [];
    private readonly ArrayBufferWriter<byte> _current = new();
    private byte[] _scratch = [];
    private int _nextId;
    private int _tileCount;
    private bool _finished;

    public ChunkCollector(
        ITileCodec codec,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        _codec = codec;
        _progress = progress;
        _ct = ct;
    }

    public int TileCount => _tileCount;

    public int Register(TileSurface surface)
    {
        if (_ids.TryGetValue(surface, out int existing))
            return existing;
        int id = _nextId++;
        _ids[surface] = id;
        return id;
    }

    public TilePlacement WriteTile(ReadOnlySpan<byte> tile)
    {
        _ct.ThrowIfCancellationRequested();

        // MaxEncodedLength for a full tile equals BytesPerTile + Deflate overhead; a tile is always exactly one
        // BytesPerTile buffer, so the bound is derived from its length without threading the format here.
        int max = tile.Length + (tile.Length / 1000) + 64;
        if (_scratch.Length < max)
            _scratch = new byte[max];

        var encoding = _codec.Encode(tile, _scratch, out int written);
        var encoded = _scratch.AsSpan(0, written);

        // Roll to a fresh chunk before a tile that would push the current one past the target, so no chunk
        // exceeds target + one tile. The current (in-progress) chunk's future index is _chunks.Count.
        if (_current.WrittenCount > 0 && _current.WrittenCount + written > TargetChunkBytes)
            RollChunk();

        int chunk = _chunks.Count;
        long offset = _current.WrittenCount;
        _current.Write(encoded);
        uint crc = Crc32.Compute(encoded);

        _tileCount++;
        _progress?.Report(new OperationProgress(null, "Serializing tiles"));
        return new TilePlacement(encoding, chunk, offset, written, crc);
    }

    // Finalizes the trailing partial chunk and returns every chunk's bytes in order. Idempotent.
    public IReadOnlyList<byte[]> FinishChunks()
    {
        if (!_finished)
        {
            _finished = true;
            if (_current.WrittenCount > 0)
                RollChunk();
        }
        return _chunks;
    }

    private void RollChunk()
    {
        _chunks.Add(_current.WrittenSpan.ToArray());
        _current.Clear();
    }
}
