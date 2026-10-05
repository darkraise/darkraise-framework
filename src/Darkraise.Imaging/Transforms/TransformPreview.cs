using System.Collections.Concurrent;
using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Transforms;

/// <summary>
/// What a volatile transform-preview revision carries in place of transformed pixels: the map, which layers
/// it moves, the canvas region that can change, and the gesture's level tile cache. The compositor draws
/// every tile that touches <see cref="Region"/> from this; every other tile is the baseline's.
///
/// <para>Reference-counted. Its creator holds one reference and every revision that carries it holds one.
/// It holds a reference on the cache and, for a floating selection, on the float's and the cut's tiles, so a
/// render still compositing an old preview revision after the gesture has ended reads live tiles.</para>
/// </summary>
internal sealed class TransformPreview
{
    private const int T = TileFormat.TileSize;

    private readonly ConcurrentDictionary<LayerId, object> _content = new();
    private int _refs = 1;

    private TransformPreview(
        PreviewMap map,
        RectI region,
        ImmutableHashSet<LayerId> mappedIds,
        FloatingPixels? floating,
        LevelTileCache cache
    )
    {
        Map = map;
        Region = region;
        MappedIds = mappedIds;
        Float = floating;
        Cache = cache;
        cache.Retain();
        if (floating is not null)
        {
            floating.Pixels.AddRefAll();
            floating.Cut!.AddRefAll();
        }
    }

    internal PreviewMap Map { get; }
    internal RectI Region { get; }
    internal ImmutableHashSet<LayerId> MappedIds { get; }
    internal FloatingPixels? Float { get; }
    internal LevelTileCache Cache { get; }

    internal static TransformPreview ForLayers(
        SizeI canvas,
        ImmutableHashSet<LayerId> mappedIds,
        RectD sourceBounds,
        int effectsOutset,
        in PreviewMap map,
        LevelTileCache cache
    ) => new(map, RegionOf(canvas, sourceBounds, effectsOutset, map), mappedIds, null, cache);

    internal static TransformPreview ForFloat(
        SizeI canvas,
        FloatingPixels floating,
        int effectsOutset,
        in PreviewMap map,
        LevelTileCache cache
    )
    {
        if (floating.Cut is null)
            throw new InvalidOperationException("the floating selection's cut has not been built");
        var b = floating.Bounds;
        var source = new RectD(b.X, b.Y, b.Width, b.Height);
        return new(
            map,
            RegionOf(canvas, source, effectsOutset, map),
            ImmutableHashSet<LayerId>.Empty,
            floating,
            cache
        );
    }

    internal void Retain()
    {
        if (Interlocked.Increment(ref _refs) <= 1)
            throw new InvalidOperationException("the transform preview was already released");
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _refs) != 0)
            return;
        if (Float is { } f)
        {
            f.Pixels.ReleaseAll();
            f.Cut!.ReleaseAll();
        }
        Cache.Release();
    }

    /// <summary>
    /// Whether a tile at <paramref name="level"/> can show anything this preview changes. The region's image
    /// at a level is rounded outward, so a level tile touches whenever any tile below it does: a parent is
    /// never derived from a drafted child.
    /// </summary>
    internal bool TouchesTile(int level, TileIndex tile)
    {
        if (Region.IsEmpty)
            return false;
        int step = 1 << level;
        int x0 = Region.X / step,
            y0 = Region.Y / step;
        int x1 = (Region.Right + step - 1) / step,
            y1 = (Region.Bottom + step - 1) / step;
        int tx = tile.X * T,
            ty = tile.Y * T;
        return x0 < tx + T && x1 > tx && y0 < ty + T && y1 > ty;
    }

    /// <summary>
    /// A mapped text, shape or placed layer's content composed with the affine map, built once per preview.
    /// Such content only ever takes an affine; anything else, or a refusal, leaves it where it was.
    /// </summary>
    internal TContent ContentFor<TContent>(LayerNode node, TContent content)
        where TContent : class
    {
        if (Map.IsPerspective || !MappedIds.Contains(node.Id))
            return content;
        var map = Map;
        var mapped = _content.GetOrAdd(
            node.Id,
            _ =>
                ContentTransforms.ContentAdapter(node) is { } adapter
                && adapter.TryApplyTransform(
                    TransformModel.Affine(map.AffineForward),
                    out var moved
                )
                    ? moved
                    : (object)content
        );
        return mapped as TContent ?? content;
    }

    // Effects paint around the content as it lands on the canvas, so the outset grows the mapped rectangle
    // rather than the source before mapping: a grown source would be scaled with the map, and under a
    // perspective map could reach past a horizon the content itself never crosses. The source rectangle is
    // grown before it is clamped, so an effect reaching in from content just past the canvas edge counts.
    private static RectI RegionOf(SizeI canvas, RectD source, int outset, in PreviewMap map)
    {
        var whole = new RectI(0, 0, canvas.Width, canvas.Height);
        int x0 = (int)Math.Floor(source.X),
            y0 = (int)Math.Floor(source.Y);
        int x1 = (int)Math.Ceiling(source.X + source.Width),
            y1 = (int)Math.Ceiling(source.Y + source.Height);
        var from = RectI.Intersect(Grow(new RectI(x0, y0, x1 - x0, y1 - y0), outset), whole);
        var to = RectI.Intersect(Grow(map.MappedRegion(source, canvas), outset), whole);
        return RectI.Union(from, to);
    }

    private static RectI Grow(RectI r, int outset) =>
        r.IsEmpty || outset <= 0
            ? r
            : new RectI(
                r.X - outset,
                r.Y - outset,
                r.Width + (2 * outset),
                r.Height + (2 * outset)
            );
}
