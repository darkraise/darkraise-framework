using System.Collections.Concurrent;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

public readonly record struct NodeId(long Value) // doc 02 owns node identity (Stage 3)
{
    // NodeId ↔ LayerId: doc 02 owns node identity, the Value is shared.
    public static NodeId FromLayer(LayerId id) => new(id.Value);

    public LayerId ToLayerId() => new((uint)Value);
}

public sealed class CompositeReadLease : IDisposable
{
    private readonly byte[] _pixels;
    private int _length;

    internal CompositeReadLease(byte[] pixels, int length, int stride, TileFormat format)
    {
        _pixels = pixels;
        _length = length;
        Stride = stride;
        Format = format;
    }

    public ReadOnlySpan<byte> Pixels => _pixels.AsSpan(0, _length);
    public int Stride { get; }
    public TileFormat Format { get; }

    public void Dispose() { } // owns its own copy; no pinned source
}

public sealed class CompositeSampler
{
    // The crossover RenderDirector measured for the same tile loop, and it matters more on this seam
    // than on that one: a single-tile region is a routine request here, not an edge case, and below two
    // tiles there is nothing to fan out over.
    private const int ParallelCompositeMinTiles = 2;

    private readonly Compositor _compositor;
    private readonly ConcurrentDictionary<TileFormat, LayerCompositor> _belowByFormat = new();

    internal CompositeSampler(Compositor compositor) => _compositor = compositor;

    /// <summary>
    /// The stamp to pass to <see cref="ReadCompositeRegion(DocumentRevision, int, RectI, NodeId?, int, CancellationToken)"/>.
    /// Read it before pinning the revision you will read. A sampler over a compositor that is never
    /// invalidated can read it at any time.
    /// </summary>
    public int TakeStamp() => _compositor.TakeStamp();

    public CompositeReadLease ReadCompositeRegion(
        DocumentRevision revision,
        int stamp,
        RectI region,
        NodeId? belowNode = null,
        int level = 0,
        CancellationToken ct = default
    )
    {
        if (level != 0)
            throw new NotSupportedException("level>0 composite reads land with doc 08 resampling");

        int bpp = revision.Format.BytesPerPixel;
        int stride = region.Width * bpp;
        var dst = new byte[stride * region.Height];

        // Stays serial: one tileBuf and one LayerCompositor are shared across the iterations below, so
        // fanning this branch out would need per-worker scratch rather than only disjoint destinations.
        if (belowNode is { } node)
        {
            var stopBefore = node.ToLayerId();
            var compositor = _belowByFormat.GetOrAdd(revision.Format, f => new LayerCompositor(f));
            var tileBuf = new byte[TileFormat.TileSize * TileFormat.TileSize * bpp];
            foreach (var tile in TileMath.TilesCovering(region))
            {
                ct.ThrowIfCancellationRequested();
                compositor.CompositeRootTileBelow(revision, tile, stopBefore, tileBuf); // backdrop below the node
                CopyTileOverlap(tileBuf, tile, region, dst, stride, bpp);
            }
            return new CompositeReadLease(dst, dst.Length, stride, revision.Format);
        }

        var tiles = TileMath.TilesCovering(region);
        if (tiles.Length < ParallelCompositeMinTiles)
        {
            foreach (var tile in tiles)
                CompositeTileInto(revision, stamp, level, tile, region, dst, stride, bpp, ct);
            return new CompositeReadLease(dst, dst.Length, stride, revision.Format);
        }
        // Fans out onto the .NET thread pool rather than the engine's own WorkerPool, so it cannot starve
        // the lanes or the command queue, and Parallel.For runs the calling thread as one of its workers
        // so it still makes progress under EngineOptions.WorkerThreads = 1.
        var options = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = Environment.ProcessorCount,
        };
        try
        {
            Parallel.For(
                0,
                tiles.Length,
                options,
                i =>
                    CompositeTileInto(
                        revision,
                        stamp,
                        level,
                        tiles[i],
                        region,
                        dst,
                        stride,
                        bpp,
                        ct
                    )
            );
        }
        catch (AggregateException)
        {
            // Parallel wraps whatever the body threw. Callers filter a cancelled read with
            // `catch (OperationCanceledException) when (ct.IsCancellationRequested)`, which an aggregate
            // slips straight past — a user's cancel would surface as a failed export instead.
            ct.ThrowIfCancellationRequested();
            throw;
        }
        return new CompositeReadLease(dst, dst.Length, stride, revision.Format);
    }

    // Distinct tiles intersect the region in disjoint rects, so no two calls can write the same byte of
    // dst and the loop's order cannot reach the result. Everything else here is already built for
    // concurrent callers: CompositeCache serializes on its own gate and drops the loser of an insert
    // race, EngineDiagnostics counts through Interlocked, and LayerCompositor keeps no per-call state
    // outside ArrayPool rentals.
    private void CompositeTileInto(
        DocumentRevision revision,
        int stamp,
        int level,
        TileIndex tile,
        RectI region,
        byte[] dst,
        int stride,
        int bpp,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        using var lease = _compositor.CompositeTile(revision, stamp, level, tile, ct);
        CopyTileOverlap(lease.Pixels, tile, region, dst, stride, bpp); // intersect tile with region, copy rows
    }

    // Copy the overlap of a 256² composite tile into the contiguous output at (region-relative) coordinates.
    private static void CopyTileOverlap(
        ReadOnlySpan<byte> tile,
        TileIndex t,
        RectI region,
        byte[] dst,
        int stride,
        int bpp
    )
    {
        const int S = TileFormat.TileSize;
        var tileRect = new RectI(t.X * S, t.Y * S, S, S);
        var ov = RectI.Intersect(tileRect, region);
        if (ov.IsEmpty)
            return;
        for (int y = ov.Y; y < ov.Bottom; y++)
        {
            int srcOff = ((y - tileRect.Y) * S + (ov.X - tileRect.X)) * bpp;
            int dstOff = (y - region.Y) * stride + (ov.X - region.X) * bpp;
            tile.Slice(srcOff, ov.Width * bpp).CopyTo(dst.AsSpan(dstOff, ov.Width * bpp));
        }
    }
}
