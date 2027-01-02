using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Dfp;

// Where one encoded tile landed in the container's chunk stream (doc 10 §The .dfp container). Returned by
// ISurfaceCollector.WriteTile so the tile map can point at it; the tuple mirrors DfpTileEntry's non-uniform
// fields (uniform tiles never reach the collector — they inline into the map with their solid value).
internal readonly record struct TilePlacement(TileEncoding Encoding, int Chunk, long Offset, int Length, uint Crc32);

// The write-side sink for surface pixels (doc 10 §Data structures — engine-internal seam shared with doc 11).
// Register assigns a stable SurfaceId per DISTINCT surface, deduped by reference so a source surface shared
// across layers stores exactly once. WriteTile hands one non-uniform tile to the codec/chunk writer (Task 9)
// and reports where it landed. The serializer streams tiles through WriteTile one at a time rather than
// materializing a surface's whole grid, so peak collector memory stays at a single tile.
internal interface ISurfaceCollector
{
    int Register(TileSurface surface);

    TilePlacement WriteTile(ReadOnlySpan<byte> tile);
}

// The read-side source for surface pixels (the inverse of ISurfaceCollector). Given a SurfaceId plus the
// dimensions/format the caller derives from the manifest canvas, it rebuilds the tile surface from the
// container's chunk stream + tile map. Size/format are supplied by the caller because the frozen tile map
// keys tiles by (surfaceId, tileX, tileY) only and carries no per-surface header.
internal interface ITileResolver
{
    TileSurface Resolve(int surfaceId, SizeI size, TileFormat format);
}

// The revision <-> manifest bridge (doc 10 §Public API; doc 11 shares it). ToManifest maps a pinned
// DocumentRevision onto the frozen DTO graph while streaming its surface tiles into the collector, then
// splices back any preserved unknown nodes the caller carries; FromManifest rebuilds a live revision,
// pulling surfaces from the resolver and reporting lossy or forward-compat outcomes through warn (an unknown
// layer kind warns and is dropped from the editable tree — never throws — while its raw JSON is captured
// into the returned sidecar so a save can re-emit it verbatim, keeping doc 10 §Versioning's round-trip
// promise across an edit cycle).
internal interface IDocumentSerializer
{
    DfpManifest ToManifest(DocumentRevision revision, ISurfaceCollector surfaces, DfpUnknownNodeSidecar? unknownNodes = null);

    DocumentRevision FromManifest(
        DfpManifest manifest,
        ITileResolver tiles,
        Action<ImportWarning> warn,
        out DfpUnknownNodeSidecar unknownNodes,
        DocumentMetadata? metadata = null,
        Dcp.ICameraProfileResolver? cameraProfiles = null,
        Raw.IRawDecoder? rawDecoder = null,
        DevelopSourceFiles? developSources = null,
        CancellationToken ct = default
    );
}
