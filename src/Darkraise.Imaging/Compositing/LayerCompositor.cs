using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

public sealed class LayerCompositor(TileFormat docFormat)
{
    private const int T = TileFormat.TileSize; // 256
    private const int AdjustmentCacheLimit = 16;
    private readonly bool _is16 = docFormat.Depth == PixelDepth.Unorm16;
    private readonly ConcurrentDictionary<(ulong, PixelDepth), CompiledAdjustment> _adjCache =
        new();

    /// <summary>
    /// The per-tile context every composite carries: the document's PPI for text, and the preview being drawn
    /// (null for every normal composite). With no preview, <see cref="Scale"/> is 1 and every leaf reads
    /// exactly what it read before this existed.
    /// </summary>
    internal readonly record struct Walk(double Ppi, PreviewWalk? Preview)
    {
        internal double Scale => Preview?.Scale ?? 1.0;
    }

    private static TContent Content<TContent>(LayerNode node, TContent content, in Walk w)
        where TContent : class => w.Preview?.Preview.ContentFor(node, content) ?? content;

    private static MaskSampling.TileCache? MaskCache(LayerNode owner, LayerMask? mask, in Walk w) =>
        mask is null ? null : new MaskSampling.TileCache(mask, w.Preview?.MaskView(owner, mask));

    public bool CompositeRootTile(DocumentRevision revision, TileIndex tile, Span<byte> dst)
    {
        float[] acc = ArrayPool<float>.Shared.Rent(T * T * 4);
        try
        {
            Array.Clear(acc, 0, T * T * 4); // transparent (rule 8 over transparency)
            CompositeChildren(revision.Root.Children, tile, acc, new Walk(revision.Ppi, null));
            return CompositeKernels.Quantize(acc.AsSpan(0, T * T * 4), dst, T * T, _is16);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(acc);
        }
    }

    internal bool CompositePreviewTile(
        DocumentRevision revision,
        TransformPreview preview,
        int level,
        TileIndex tile,
        Span<byte> dst
    )
    {
        float[] acc = ArrayPool<float>.Shared.Rent(T * T * 4);
        try
        {
            Array.Clear(acc, 0, T * T * 4);
            CompositeChildren(
                revision.Root.Children,
                tile,
                acc,
                new Walk(revision.Ppi, new PreviewWalk(preview, level))
            );
            return CompositeKernels.Quantize(acc.AsSpan(0, T * T * 4), dst, T * T, _is16);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(acc);
        }
    }

    // Reads the backdrop B a node sees: composites in document order and stops the instant the walk
    // reaches stopBefore — that node and everything above it in its scope contribute nothing (doc 06
    // §AdjustmentInput). The descent follows the stop's ancestor path so pass-through groups share the
    // backdrop while isolated groups and clip units confine it to their own scope.
    public bool CompositeRootTileBelow(
        DocumentRevision revision,
        TileIndex tile,
        LayerId stopBefore,
        Span<byte> dst
    )
    {
        if (revision.PathOf(stopBefore) is not { } path)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"Layer {stopBefore.Value} is not in the revision."
            );
        float[] acc = ArrayPool<float>.Shared.Rent(T * T * 4);
        try
        {
            Array.Clear(acc, 0, T * T * 4);
            CompositeBelowStop(
                revision.Root.Children,
                tile,
                acc,
                path,
                0,
                new Walk(revision.Ppi, null)
            );
            return CompositeKernels.Quantize(acc.AsSpan(0, T * T * 4), dst, T * T, _is16);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(acc);
        }
    }

    // Composites the items strictly below the stop within this scope, then hands the stop-containing
    // item to HandleStopItem and returns — never touching items above the stop, so the walk aborts
    // upward. path.Indices[depth] is the child index at this level that holds (or is) the stop.
    private void CompositeBelowStop(
        ImmutableArray<LayerNode> children,
        TileIndex tile,
        float[] acc,
        LayerPath path,
        int depth,
        in Walk w
    )
    {
        int targetIndex = path.Indices[depth];
        bool terminal = depth == path.Indices.Length - 1;
        int childIndex = 0;
        foreach (var item in BuildItems(children))
        {
            int span = item is ClipUnit u ? 1 + u.Clipped.Length : 1;
            if (childIndex + span <= targetIndex) // item lies entirely below the stop
            {
                CompositeItem(item, tile, acc, w);
                childIndex += span;
                continue;
            }
            HandleStopItem(item, childIndex, targetIndex, terminal, tile, acc, path, depth, w);
            return;
        }
    }

    private void HandleStopItem(
        Item item,
        int itemBaseIndex,
        int targetIndex,
        bool terminal,
        TileIndex tile,
        float[] acc,
        LayerPath path,
        int depth,
        in Walk w
    )
    {
        switch (item)
        {
            case NodeItem { Node: GroupLayer g } when !terminal: // stop nested in an ancestor group
                DescendGroup(g, tile, acc, path, depth, w);
                break;
            case NodeItem: // stop is a standalone node — it and everything above contribute nothing
                break;
            case ClipUnit when targetIndex == itemBaseIndex && terminal: // stop IS the clip base
                break; // the whole unit contributes nothing
            case ClipUnit u when targetIndex == itemBaseIndex: // stop nested in the clip base group
                if (!u.Base.IsVisible) // invisible base ⇒ nothing to descend into (rule 1)
                    Array.Clear(acc, 0, T * T * 4);
                else
                    DescendGroup(
                        (GroupLayer)WithoutMaskOpacityMode(u.Base),
                        tile,
                        acc,
                        path,
                        depth,
                        w
                    );
                break;
            case ClipUnit u: // stop is a clipped member — the node sees the unit's U accumulator
                CompositeClipBelow(
                    u,
                    targetIndex - itemBaseIndex - 1,
                    terminal,
                    tile,
                    acc,
                    path,
                    depth,
                    w
                );
                break;
        }
    }

    // Descends the ancestor group on the stop's path. Pass-through groups (plain or reduced/masked)
    // share the backdrop — the reduced lerp happens above the stop, so a shared read is equivalent;
    // an isolated group gives the stop a fresh transparent backdrop (rule 8).
    private void DescendGroup(
        GroupLayer g,
        TileIndex tile,
        float[] acc,
        LayerPath path,
        int depth,
        in Walk w
    )
    {
        if (g.BlendMode != BlendMode.PassThrough)
            Array.Clear(acc, 0, T * T * 4); // isolated: children never see the outer backdrop
        CompositeBelowStop(g.Children, tile, acc, path, depth + 1, w);
    }

    // The clipped stop's backdrop is the clip unit's accumulator U (rule 2): base content with
    // mask/opacity/mode stripped, plus the clipped members below the stop, over transparency.
    // acc is rebuilt as exactly that U (content below the unit contributes nothing). Mirrors
    // CompositeClipUnit's opaque-base mechanism: clipped members blend over the base treated as
    // OPAQUE, then the base's real footprint is reapplied as U's alpha once at the end, so a
    // fractional base alpha doesn't mis-weight the straight RGB (binary footprints are unaffected).
    private void CompositeClipBelow(
        ClipUnit u,
        int stopClipIndex,
        bool terminal,
        TileIndex tile,
        float[] acc,
        LayerPath path,
        int depth,
        in Walk w
    )
    {
        Array.Clear(acc, 0, T * T * 4);
        if (!u.Base.IsVisible) // invisible base ⇒ the whole unit's U is empty (rule 1)
            return;
        CompositeNode(WithoutMaskOpacityMode(u.Base), tile, acc, w); // U = base content (footprint)
        var footprint = Rent();
        try
        {
            for (int i = 0; i < T * T; i++)
            {
                footprint[i] = acc[i * 4 + 3];
                acc[i * 4 + 3] = footprint[i] > 0f ? 1f : 0f; // clipped members blend over an opaque base
            }
            for (int j = 0; j < stopClipIndex; j++)
            {
                var c = u.Clipped[j];
                if (!c.IsVisible)
                    continue;
                CompositeNode(c, tile, acc, w); // clipped content blends onto U
            }
            if (!terminal) // stop nested inside a clipped member group — descend onto U
                DescendGroup((GroupLayer)u.Clipped[stopClipIndex], tile, acc, path, depth, w);
            for (int i = 0; i < T * T; i++)
                acc[i * 4 + 3] = System.Math.Min(acc[i * 4 + 3], footprint[i]); // floor at U's real coverage
        }
        finally
        {
            Return(footprint);
        }
    }

    // acc holds straight RGBA in [0,1]; iterate bottom→top (Children order is bottom→top).
    // Rule 2 (clipping) and rule 7 (groups): children are first partitioned into composite items —
    // a standalone node, or a maximal run of ClipsToBelow nodes bundled with the base they clip to
    // — then each item composites onto acc in order.
    private void CompositeChildren(
        ImmutableArray<LayerNode> children,
        TileIndex tile,
        float[] acc,
        in Walk w
    )
    {
        foreach (var item in BuildItems(children))
            CompositeItem(item, tile, acc, w);
    }

    private void CompositeItem(Item item, TileIndex tile, float[] acc, in Walk w)
    {
        switch (item)
        {
            case NodeItem { Node: var n } when n.IsVisible: // rule 1: invisible contributes nothing
                CompositeNode(n, tile, acc, w);
                break;
            case ClipUnit u when u.Base.IsVisible: // an invisible base hides its clip stack too
                CompositeClipUnit(u, tile, acc, w);
                break;
        }
    }

    private abstract record Item;

    private sealed record NodeItem(LayerNode Node) : Item;

    private sealed record ClipUnit(LayerNode Base, ImmutableArray<LayerNode> Clipped) : Item;

    // A clipped node with no valid base (nothing non-clipped below it among these siblings)
    // composites unclipped — it becomes its own standalone NodeItem instead of a ClipUnit.
    private static ImmutableArray<Item> BuildItems(ImmutableArray<LayerNode> children)
    {
        var items = ImmutableArray.CreateBuilder<Item>();
        for (int i = 0; i < children.Length; i++)
        {
            var node = children[i];
            if (node.ClipsToBelow)
            {
                items.Add(new NodeItem(node));
                continue;
            }
            var run = ImmutableArray.CreateBuilder<LayerNode>();
            while (i + 1 < children.Length && children[i + 1].ClipsToBelow)
                run.Add(children[++i]);
            items.Add(run.Count == 0 ? new NodeItem(node) : new ClipUnit(node, run.ToImmutable()));
        }
        return items.ToImmutable();
    }

    private void CompositeNode(LayerNode node, TileIndex tile, float[] acc, in Walk w)
    {
        // Effect-bearing leaf content (doc 07 rule 4): render the content plus its below/above-content
        // effects as one unit, then composite that unit onto acc under the layer's own opacity/blend. Only
        // renderable leaf content participates — group-attached effects persist but do not render in v1 (doc
        // 07 open issue 3), and the still-dormant placed/fill carriers have no alpha to derive effects from.
        if (!node.Effects.IsEmpty && HasEffectContent(node))
        {
            CompositeNodeWithEffects(node, tile, acc, w);
            return;
        }
        switch (node)
        {
            case RasterLayer r when w.Preview is { } pw && pw.TakesRaster(r):
                CompositePreviewRaster(r, tile, acc, w);
                break;
            case RasterLayer r:
                CompositeRaster(r, tile, acc);
                break;
            case AdjustmentLayer a:
                ApplyAdjustment(a, tile, acc, w);
                break;
            case GroupLayer g
                when g.BlendMode == BlendMode.PassThrough && g.Mask is null && g.Opacity >= 1f:
                CompositeChildren(g.Children, tile, acc, w); // plain pass-through: children onto shared backdrop
                break;
            case GroupLayer g when g.BlendMode == BlendMode.PassThrough:
                CompositePassThroughReduced(g, tile, acc, w); // reduced-opacity/masked pass-through
                break;
            case GroupLayer g:
                CompositeIsolatedGroup(g, tile, acc, w); // isolated group (mode ≠ pass-through)
                break;
            // Parametric content (doc 07 hook): a committed text/shape layer with real ink rasterizes on
            // demand into a tile buffer and blends through the raster pipeline (opacity/mode/mask). Empty
            // content stays skipped, as do the still-dormant carriers below.
            case TextLayer t when HasInk(t.Content):
                CompositeParametric(
                    t,
                    new TextParametricContent(Content(t, t.Content, w), w.Ppi),
                    tile,
                    acc,
                    w
                );
                break;
            case ShapeLayer s when HasInk(s.Content):
                CompositeParametric(
                    s,
                    new ShapeParametricContent(Content(s, s.Content, w)),
                    tile,
                    acc,
                    w
                );
                break;
            // Placed content (FR-DOC-12) samples its source through the placement matrix on every
            // composite — the matrix is never baked into pixels, so the source stays lossless.
            case PlacedLayer p when p.Content.Source is not null:
                CompositeParametric(
                    p,
                    new PlacedParametricContent(Content(p, p.Content, w)),
                    tile,
                    acc,
                    w
                );
                break;
            // Empty and dormant subtypes (Task-1 canon, LayerSubtypes.cs): render as empty content until
            // their producing stage adds a case. Kept explicit so a switch-shape change can't
            // silently start skipping (or matching) one of these by accident.
            case TextLayer or ShapeLayer or PlacedLayer or FillLayer or LiveFilterLayer:
                break;
        }
    }

    // A shape carries ink once it has a fill or a stroke to paint. The text rule lives on TextContent
    // itself (TextContent.HasInk), because the type tool needs the same answer for a live session and
    // two copies of it would be free to disagree. The empty/default carriers stay skipped
    // (byte-invariant for raster-only composites).
    private static bool HasInk(Text.TextContent content) => content.HasInk;

    private static bool HasInk(Vector.ShapeContent content) =>
        content.Fill is not null || content.Stroke is not null;

    // Rasterizes parametric content into a transient tile buffer (no cache — doc 01's per-(ContentVersion,
    // scale) raster cache is a ledgered perf follow-up) and blends it onto acc exactly like a raster layer:
    // opacity, blend mode, and layer mask. The normal composite runs it at level 0 / scale 1.0 and derives
    // higher pyramid levels from its own level-0 downsample; a transform preview runs it at its level's
    // scale, with the tile in that level's coordinates. The buffer is pool-rented and returned; a disposable
    // content adapter (text owns a DirectWrite factory) is disposed after the tile.
    private void CompositeParametric(
        LayerNode node,
        IBufferParametricContent content,
        TileIndex tile,
        float[] acc,
        in Walk w
    )
    {
        int bpp = docFormat.BytesPerPixel;
        byte[] buf = ArrayPool<byte>.Shared.Rent(T * T * bpp);
        try
        {
            var span = buf.AsSpan(0, T * T * bpp);
            span.Clear(); // transparent outside coverage; the writer fills the whole region regardless
            int baseX = tile.X * T,
                baseY = tile.Y * T;
            content.RasterizeToBuffer(
                new RectI(baseX, baseY, T, T),
                w.Scale,
                span,
                docFormat,
                CancellationToken.None
            );
            using var maskCache = MaskCache(node, node.Mask, w);
            for (int py = 0; py < T; py++)
            for (int px = 0; px < T; px++)
            {
                int i = py * T + px;
                ReadBufferPixel(span, i, out float sr, out float sg, out float sb, out float sa);
                if (sa <= 0f)
                    continue; // transparent contributes nothing
                byte cov8 = maskCache?.Coverage8(baseX + px, baseY + py) ?? 255;
                float cover = cov8 * (1f / 255f) * node.Opacity;
                int o = i * 4;
                BlendMath.OverPixel(
                    node.BlendMode,
                    acc[o],
                    acc[o + 1],
                    acc[o + 2],
                    acc[o + 3],
                    sr,
                    sg,
                    sb,
                    sa,
                    cover,
                    out acc[o],
                    out acc[o + 1],
                    out acc[o + 2],
                    out acc[o + 3]
                );
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            (content as IDisposable)?.Dispose();
        }
    }

    // Unpacks one straight-BGRA pixel from a dense tile buffer into R,G,B,A floats in [0,1].
    private void ReadBufferPixel(
        ReadOnlySpan<byte> buf,
        int i,
        out float r,
        out float g,
        out float b,
        out float a
    )
    {
        if (!_is16)
        {
            b = buf[i * 4] / 255f;
            g = buf[i * 4 + 1] / 255f;
            r = buf[i * 4 + 2] / 255f;
            a = buf[i * 4 + 3] / 255f;
        }
        else
        {
            var s = MemoryMarshal.Cast<byte, ushort>(buf);
            b = s[i * 4] / 65535f;
            g = s[i * 4 + 1] / 65535f;
            r = s[i * 4 + 2] / 65535f;
            a = s[i * 4 + 3] / 65535f;
        }
    }

    // Isolated group (rule 7, mode ≠ PassThrough): children composite into a fresh transparent
    // sub-accumulator, then the whole result is composited onto acc as one unit via the group's own
    // mode/mask/opacity — unlike pass-through, children never see the outer backdrop.
    private void CompositeIsolatedGroup(GroupLayer g, TileIndex tile, float[] acc, in Walk w)
    {
        var t = Rent();
        Array.Clear(t, 0, T * T * 4);
        CompositeChildren(g.Children, tile, t, w);
        OverBuffer(acc, t, g.BlendMode, owner: g, g.Mask, g.Opacity, tile, w);
        Return(t);
    }

    // Reduced-opacity or masked pass-through group (rule 7): children still see the real backdrop
    // (R starts as a copy of B, not transparent), but the group's opacity/mask apply once to the
    // combined result rather than to each child individually — R is lerped back into acc per pixel.
    private void CompositePassThroughReduced(GroupLayer g, TileIndex tile, float[] acc, in Walk w)
    {
        var r = Rent();
        Array.Copy(acc, r, T * T * 4);
        CompositeChildren(g.Children, tile, r, w);
        int baseX = tile.X * T,
            baseY = tile.Y * T;
        using var maskCache = MaskCache(g, g.Mask, w);
        for (int py = 0; py < T; py++)
        for (int px = 0; px < T; px++)
        {
            int i = py * T + px;
            byte cov8 = maskCache?.Coverage8(baseX + px, baseY + py) ?? 255;
            float m = cov8 * (1f / 255f) * g.Opacity;
            int o = i * 4;
            for (int c = 0; c < 4; c++)
                acc[o + c] += (r[o + c] - acc[o + c]) * m;
        }
        Return(r);
    }

    // Clip unit (rule 2): the base's own content (mask/opacity/mode stripped) fills a fresh
    // sub-accumulator U; each clipped layer then blends onto U in turn. The clipped layers blend
    // against the base treated as OPAQUE, so their straight RGB is weighted against the base color
    // at full strength rather than being un-premultiplied by a fractional base alpha; the base's
    // real coverage is reapplied as the unit's alpha at the end. Doing the alpha weighting up front
    // (instead of clamping alpha down after each layer, which left the straight RGB divided by the
    // larger pre-clamp alpha) is what keeps a fractional-footprint base premultiply-correct — for a
    // binary 0/1 footprint the two are identical. The finished U is composited onto acc using the
    // base's real mask/opacity/mode, exactly as a single layer would be.
    private void CompositeClipUnit(ClipUnit u, TileIndex tile, float[] acc, in Walk w)
    {
        var uBuf = Rent();
        Array.Clear(uBuf, 0, T * T * 4);
        CompositeNode(WithoutMaskOpacityMode(u.Base), tile, uBuf, w); // U = base content (footprint)
        var footprint = Rent(); // rented at T*T*4 for pool reuse — only [0, T*T) holds data
        for (int i = 0; i < T * T; i++)
        {
            footprint[i] = uBuf[i * 4 + 3];
            uBuf[i * 4 + 3] = footprint[i] > 0f ? 1f : 0f; // clipped layers blend over an opaque base
        }
        foreach (var c in u.Clipped)
        {
            if (!c.IsVisible)
                continue;
            CompositeNode(c, tile, uBuf, w); // adjustments transform U in place; content blends onto it
        }
        for (int i = 0; i < T * T; i++)
            uBuf[i * 4 + 3] = footprint[i]; // reapply the base footprint as the unit's real coverage
        OverBuffer(
            acc,
            uBuf,
            u.Base.BlendMode,
            owner: u.Base,
            u.Base.Mask,
            u.Base.Opacity,
            tile,
            w
        ); // finished unit via base props
        Return(uBuf);
        Return(footprint);
    }

    // Also drops Effects so a clip/group base's internal accumulator (base content with mask/opacity/mode
    // stripped) never renders the base's own effects — clip/group internals stay byte-identical to the
    // pre-effects behavior, and effects on a clip base are a documented v1 non-goal.
    private static LayerNode WithoutMaskOpacityMode(LayerNode n) =>
        n.WithCommon(
            n.Common with
            {
                Mask = null,
                Opacity = 1f,
                BlendMode = BlendMode.Normal,
                Effects = LayerEffectStack.Empty,
            }
        );

    private static bool HasEffectContent(LayerNode node) =>
        node switch
        {
            RasterLayer => true,
            TextLayer t => HasInk(t.Content),
            ShapeLayer s => HasInk(s.Content),
            PlacedLayer p => p.Content.Source is not null,
            _ => false, // groups, adjustments, and the dormant fill/live-filter carriers
        };

    // Renders the content + its effects as one unit (doc 07): the layer's masked alpha is extracted over the
    // tile inflated by MeasureOutset (so offset shadows and blur halos beyond the content are covered), the
    // below-content passes (Drop Shadow, Outer Glow) blend UNDER the content, the content composites over
    // them with mask/neutral opacity, the above-content pass (Stroke) blends OVER it, and the finished unit
    // composites onto acc with the layer's real opacity/blend (mask is already baked into the unit).
    private void CompositeNodeWithEffects(LayerNode node, TileIndex tile, float[] acc, in Walk w)
    {
        var stack = node.Effects;
        int outset = LayerEffectRenderer.MeasureOutset(stack, w.Scale);
        int size = T + (2 * outset);
        int workX = (tile.X * T) - outset;
        int workY = (tile.Y * T) - outset;
        var cover = ExtractMaskedCover(node, workX, workY, size, w);
        var unit = Rent();
        try
        {
            Array.Clear(unit, 0, T * T * 4);
            var ctx = new EffectRenderContext(cover, size, size, outset, unit, stack, w.Scale);
            LayerEffectRenderer.RenderBelowContent(in ctx);
            CompositeContentInto(node, tile, unit, w);
            LayerEffectRenderer.RenderAboveContent(in ctx);
            OverBuffer(acc, unit, node.BlendMode, owner: null, mask: null, node.Opacity, tile, w);
        }
        finally
        {
            Return(unit);
        }
    }

    // Composites just the content into the unit through the SAME pixel pipeline as a normal composite, but
    // with neutral opacity/blend and its effects cleared (opacity/blend wrap the whole unit later; effects
    // are already handled). The mask is kept so content clips to the revealed region.
    private void CompositeContentInto(LayerNode node, TileIndex tile, float[] unit, in Walk w)
    {
        var neutral = node.Common with
        {
            Opacity = 1f,
            BlendMode = BlendMode.Normal,
            Effects = LayerEffectStack.Empty,
        };
        switch (node)
        {
            case RasterLayer r:
                var neutralRaster = (RasterLayer)r.WithCommon(neutral);
                if (w.Preview is { } pw && pw.TakesRaster(neutralRaster))
                    CompositePreviewRaster(neutralRaster, tile, unit, w);
                else
                    CompositeRaster(neutralRaster, tile, unit);
                break;
            case TextLayer t:
                CompositeParametric(
                    t.WithCommon(neutral),
                    new TextParametricContent(Content(t, t.Content, w), w.Ppi),
                    tile,
                    unit,
                    w
                );
                break;
            case ShapeLayer s:
                CompositeParametric(
                    s.WithCommon(neutral),
                    new ShapeParametricContent(Content(s, s.Content, w)),
                    tile,
                    unit,
                    w
                );
                break;
            case PlacedLayer p when p.Content.Source is not null:
                CompositeParametric(
                    p.WithCommon(neutral),
                    new PlacedParametricContent(Content(p, p.Content, w)),
                    tile,
                    unit,
                    w
                );
                break;
        }
    }

    // The layer's masked alpha over the work region as a Q16 coverage field (row-major, size × size). Reads
    // cross tiles freely and honor the layer offset; the mask is applied so effects derive from the masked
    // shape (doc 07). Off-content pixels stay 0.
    private int[] ExtractMaskedCover(LayerNode node, int workX, int workY, int size, in Walk w)
    {
        var cover = new int[size * size];
        switch (node)
        {
            case RasterLayer r:
                ExtractRasterCover(r, workX, workY, size, cover, w);
                break;
            case TextLayer t:
                ExtractParametricCover(
                    node,
                    new TextParametricContent(Content(t, t.Content, w), w.Ppi),
                    workX,
                    workY,
                    size,
                    cover,
                    w
                );
                break;
            case ShapeLayer s:
                ExtractParametricCover(
                    node,
                    new ShapeParametricContent(Content(s, s.Content, w)),
                    workX,
                    workY,
                    size,
                    cover,
                    w
                );
                break;
            case PlacedLayer p when p.Content.Source is not null:
                ExtractParametricCover(
                    node,
                    new PlacedParametricContent(Content(p, p.Content, w)),
                    workX,
                    workY,
                    size,
                    cover,
                    w
                );
                break;
        }
        return cover;
    }

    private void ExtractRasterCover(
        RasterLayer r,
        int workX,
        int workY,
        int size,
        int[] cover,
        in Walk w
    )
    {
        if (w.Preview is { } preview && preview.TakesRaster(r))
        {
            ExtractPreviewRasterCover(r, workX, workY, size, cover, w);
            return;
        }
        var s = r.Surface;
        int lx0 = workX - r.Offset.X,
            ly0 = workY - r.Offset.Y;
        var layerRect = RectI.Intersect(
            new RectI(lx0, ly0, size, size),
            new RectI(0, 0, s.Size.Width, s.Size.Height)
        );
        if (layerRect.IsEmpty)
            return;
        using var maskCache = MaskCache(r, r.Mask, w);
        foreach (var idx in TileMath.TilesCovering(layerRect))
        {
            int tileX0 = idx.X * T,
                tileY0 = idx.Y * T;
            int x0 = Math.Max(layerRect.X, tileX0),
                x1 = Math.Min(layerRect.Right, tileX0 + T);
            int y0 = Math.Max(layerRect.Y, tileY0),
                y1 = Math.Min(layerRect.Bottom, tileY0 + T);
            bool uniform = s.TryGetUniform(idx, out ulong uval);
            var lease = uniform ? null : s.ReadTile(idx);
            try
            {
                for (int ly = y0; ly < y1; ly++)
                for (int lx = x0; lx < x1; lx++)
                {
                    int a16 = uniform
                        ? UniformAlphaQ16(uval)
                        : ReadTileAlphaQ16(lease!, ((ly - tileY0) * T) + (lx - tileX0));
                    if (a16 <= 0)
                        continue;
                    int cx = lx + r.Offset.X,
                        cy = ly + r.Offset.Y;
                    int mask8 = maskCache?.Coverage8(cx, cy) ?? 255;
                    cover[((cy - workY) * size) + (cx - workX)] =
                        mask8 == 255 ? a16 : ((a16 * mask8) + 127) / 255;
                }
            }
            finally
            {
                lease?.Dispose();
            }
        }
    }

    private static void ExtractPreviewRasterCover(
        RasterLayer r,
        int workX,
        int workY,
        int size,
        int[] cover,
        in Walk w
    )
    {
        using var sampler = new PreviewRasterSampler(w.Preview!, r);
        using var maskCache = MaskCache(r, r.Mask, w);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            if (!sampler.Sample(workX + x, workY + y, out _, out _, out _, out float a))
                continue;
            int a16 = (int)Math.Round(a * 65535f);
            if (a16 <= 0)
                continue;
            int mask8 = maskCache?.Coverage8(workX + x, workY + y) ?? 255;
            cover[(y * size) + x] = mask8 == 255 ? a16 : ((a16 * mask8) + 127) / 255;
        }
    }

    private void ExtractParametricCover(
        LayerNode node,
        IBufferParametricContent content,
        int workX,
        int workY,
        int size,
        int[] cover,
        in Walk w
    )
    {
        int bpp = docFormat.BytesPerPixel;
        byte[] buf = ArrayPool<byte>.Shared.Rent(size * size * bpp);
        try
        {
            var span = buf.AsSpan(0, size * size * bpp);
            span.Clear();
            content.RasterizeToBuffer(
                new RectI(workX, workY, size, size),
                w.Scale,
                span,
                docFormat,
                CancellationToken.None
            );
            using var maskCache = MaskCache(node, node.Mask, w);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = (y * size) + x;
                int a16 = ReadBufferAlphaQ16(span, i);
                if (a16 <= 0)
                    continue;
                int mask8 = maskCache?.Coverage8(workX + x, workY + y) ?? 255;
                cover[i] = mask8 == 255 ? a16 : ((a16 * mask8) + 127) / 255;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
            (content as IDisposable)?.Dispose();
        }
    }

    private int UniformAlphaQ16(ulong v) =>
        _is16 ? (int)((v >> 48) & 0xFFFF) : (int)(((v >> 24) & 0xFF) * 257);

    private int ReadTileAlphaQ16(TileReadLease lease, int inner)
    {
        if (!_is16)
            return lease.Pixels[(inner * 4) + 3] * 257;
        return MemoryMarshal.Cast<byte, ushort>(lease.Pixels)[(inner * 4) + 3];
    }

    private int ReadBufferAlphaQ16(ReadOnlySpan<byte> buf, int i)
    {
        if (!_is16)
            return buf[(i * 4) + 3] * 257;
        return MemoryMarshal.Cast<byte, ushort>(buf)[(i * 4) + 3];
    }

    // Groups (unlike ApplyAdjustment) composite alpha too via OverPixel — a group can extend or
    // reduce backdrop coverage, not just recolor it.
    private static void OverBuffer(
        float[] acc,
        float[] src,
        BlendMode mode,
        LayerNode? owner,
        LayerMask? mask,
        float opacity,
        TileIndex tile,
        in Walk w
    )
    {
        int baseX = tile.X * T,
            baseY = tile.Y * T;
        using var maskCache = owner is null ? null : MaskCache(owner, mask, w);
        float[] coverBuf = RentRow();
        try
        {
            if (maskCache is null)
                Array.Fill(coverBuf, 255 * (1f / 255f) * opacity, 0, T * 4);
            for (int py = 0; py < T; py++)
            {
                if (maskCache is not null)
                    FillCover(coverBuf, maskCache, baseX, baseY + py, T, opacity);
                BlendFloatRun(
                    mode,
                    acc.AsSpan(py * T * 4, T * 4),
                    src.AsSpan(py * T * 4, T * 4),
                    coverBuf,
                    T
                );
            }
        }
        finally
        {
            Return(coverBuf);
        }
    }

    private static float[] Rent() => ArrayPool<float>.Shared.Rent(T * T * 4);

    private static float[] RentRow() => ArrayPool<float>.Shared.Rent(T * 4);

    private static void Return(float[] a) => ArrayPool<float>.Shared.Return(a);

    private void CompositeRaster(RasterLayer r, TileIndex tile, float[] acc) =>
        BlendRasterRuns(
            r,
            new SurfaceTiles(r.Surface),
            r.Offset.X,
            r.Offset.Y,
            r.Surface.Size.Width,
            r.Surface.Size.Height,
            tile,
            acc,
            new Walk(0, null)
        );

    // Walks the tile in runs rather than pixels. A run is the longest stretch of one canvas row that
    // lies inside the layer footprint AND inside a single source tile, so the three questions the old
    // per-pixel read answered — is this pixel on the layer, which source tile holds it, is that tile
    // uniform — are each answered once for up to 256 pixels instead of 65,536 times per tile. The
    // canvas tile and the layer tile are the same size, so a run boundary can only be the footprint
    // edge or a source-tile edge and at most four source tiles are ever leased, exactly as before.
    // (ox, oy) and (width, height) place the source in the canvas pixels of the tiles' own level.
    private void BlendRasterRuns<TTiles>(
        RasterLayer r,
        TTiles tiles,
        int ox,
        int oy,
        int width,
        int height,
        TileIndex tile,
        float[] acc,
        in Walk w
    )
        where TTiles : struct, IRasterTiles
    {
        int baseX = tile.X * T,
            baseY = tile.Y * T;
        int x0 = Math.Max(baseX, ox),
            x1 = Math.Min(baseX + T, ox + width);
        int y0 = Math.Max(baseY, oy),
            y1 = Math.Min(baseY + T, oy + height);
        if (x0 >= x1 || y0 >= y1)
            return; // the layer does not reach this tile: every pixel was a skip
        using var leases = new TileLeaseCache<TTiles>(tiles);
        using var maskCache = MaskCache(r, r.Mask, w);
        float[] coverBuf = RentRow();
        try
        {
            if (maskCache is null)
                Array.Fill(coverBuf, 255 * (1f / 255f) * r.Opacity, 0, T * 4);
            for (int cy = y0; cy < y1; cy++)
            {
                int ly = cy - oy;
                var rowSpan = acc.AsSpan((cy - baseY) * T * 4, T * 4);
                for (int cx = x0; cx < x1; )
                {
                    int lx = cx - ox;
                    int innerX = lx % T;
                    int run = Math.Min(x1 - cx, T - innerX);
                    if (maskCache is not null)
                        FillCover(coverBuf, maskCache, cx, cy, run, r.Opacity);
                    var accRun = rowSpan.Slice((cx - baseX) * 4, run * 4);
                    var idx = new TileIndex(lx / T, ly / T);
                    if (tiles.TryGetUniform(idx, out ulong u))
                    {
                        // A wholly zero uniform tile is the one case the old read reported as "off
                        // the layer", so the run contributes nothing rather than blending zeros.
                        if (u != 0)
                            BlendUniformRun(r.BlendMode, accRun, coverBuf, run, u);
                    }
                    else
                    {
                        var pixels = leases.Get(idx).Pixels;
                        int inner = ((ly % T) * T) + innerX;
                        BlendRun(r.BlendMode, accRun, pixels, inner, coverBuf, run, _is16);
                    }
                    cx += run;
                }
            }
        }
        finally
        {
            Return(coverBuf);
        }
    }

    // A raster layer at a pyramid level, or one the preview moves. Untouched layers whose offset lands on a
    // whole level pixel read level tiles in runs through the same kernels as level 0; anything else is
    // sampled pixel by pixel.
    private void CompositePreviewRaster(RasterLayer r, TileIndex tile, float[] acc, in Walk w)
    {
        var pw = w.Preview!;
        if (
            !pw.IsMapped(r.Id)
            && !pw.IsFloatSource(r.Id)
            && r.Offset.X % pw.Step == 0
            && r.Offset.Y % pw.Step == 0
        )
        {
            CompositeAlignedLevelRaster(r, tile, acc, w);
            return;
        }
        int baseX = tile.X * T,
            baseY = tile.Y * T;
        using var sampler = new PreviewRasterSampler(pw, r);
        using var maskCache = MaskCache(r, r.Mask, w);
        for (int py = 0; py < T; py++)
        for (int px = 0; px < T; px++)
        {
            if (
                !sampler.Sample(
                    baseX + px,
                    baseY + py,
                    out float sr,
                    out float sg,
                    out float sb,
                    out float sa
                )
            )
                continue;
            float cover =
                (maskCache?.Coverage8(baseX + px, baseY + py) ?? 255) * (1f / 255f) * r.Opacity;
            int o = ((py * T) + px) * 4;
            BlendMath.OverPixel(
                r.BlendMode,
                acc[o],
                acc[o + 1],
                acc[o + 2],
                acc[o + 3],
                sr,
                sg,
                sb,
                sa,
                cover,
                out acc[o],
                out acc[o + 1],
                out acc[o + 2],
                out acc[o + 3]
            );
        }
    }

    // With the offset a whole number of level pixels, level pixel u of the layer sits exactly on canvas
    // level pixel u + offset / step, so the level tiles run through the same loop as level 0.
    private void CompositeAlignedLevelRaster(RasterLayer r, TileIndex tile, float[] acc, in Walk w)
    {
        var pw = w.Preview!;
        BlendRasterRuns(
            r,
            new LevelTiles(pw.Cache, LevelSource.Color(r.Surface), pw.Level),
            r.Offset.X / pw.Step,
            r.Offset.Y / pw.Step,
            LevelTileCache.Extent(r.Surface.Size.Width, pw.Level),
            LevelTileCache.Extent(r.Surface.Size.Height, pw.Level),
            tile,
            acc,
            w
        );
    }

    private static void FillCover(
        float[] cover,
        MaskSampling.TileCache maskCache,
        int cx,
        int cy,
        int run,
        float opacity
    )
    {
        for (int i = 0; i < run; i++)
        {
            float c = maskCache.Coverage8(cx + i, cy) * (1f / 255f) * opacity;
            cover[(i * 4) + 0] = c;
            cover[(i * 4) + 1] = c;
            cover[(i * 4) + 2] = c;
            cover[(i * 4) + 3] = c;
        }
    }

    private void BlendUniformRun(
        BlendMode mode,
        Span<float> acc,
        ReadOnlySpan<float> cover,
        int run,
        ulong u
    )
    {
        float sr,
            sg,
            sb,
            sa;
        if (!_is16)
            Unpack8((uint)u, out sb, out sg, out sr, out sa);
        else
            Unpack16(u, out sb, out sg, out sr, out sa);
        if (mode == BlendMode.Normal)
        {
            CompositeKernels.OverNormalUniform(acc, sr, sg, sb, sa, cover, run);
            return;
        }
        for (int i = 0; i < run * 4; i += 4)
            BlendMath.OverPixel(
                mode,
                acc[i],
                acc[i + 1],
                acc[i + 2],
                acc[i + 3],
                sr,
                sg,
                sb,
                sa,
                cover[i],
                out acc[i],
                out acc[i + 1],
                out acc[i + 2],
                out acc[i + 3]
            );
    }

    // Float-source form, for a sub-accumulator (a group, a clip unit, an effect unit) blending down.
    private static void BlendFloatRun(
        BlendMode mode,
        Span<float> acc,
        ReadOnlySpan<float> src,
        ReadOnlySpan<float> cover,
        int run
    )
    {
        for (int i = 0; i < run * 4; i += 4)
            BlendMath.OverPixel(
                mode,
                acc[i],
                acc[i + 1],
                acc[i + 2],
                acc[i + 3],
                src[i],
                src[i + 1],
                src[i + 2],
                src[i + 3],
                cover[i],
                out acc[i],
                out acc[i + 1],
                out acc[i + 2],
                out acc[i + 3]
            );
    }

    private static void BlendRun(
        BlendMode mode,
        Span<float> acc,
        ReadOnlySpan<byte> tile,
        int inner,
        ReadOnlySpan<float> cover,
        int run,
        bool is16
    )
    {
        if (!is16)
        {
            var src = tile.Slice(inner * 4, run * 4);
            if (mode == BlendMode.Normal)
            {
                CompositeKernels.OverNormal8(acc, src, cover, run);
                return;
            }
            for (int i = 0, o = 0; i < run; i++, o += 4)
                BlendMath.OverPixel(
                    mode,
                    acc[o],
                    acc[o + 1],
                    acc[o + 2],
                    acc[o + 3],
                    src[o + 2] / 255f,
                    src[o + 1] / 255f,
                    src[o] / 255f,
                    src[o + 3] / 255f,
                    cover[o],
                    out acc[o],
                    out acc[o + 1],
                    out acc[o + 2],
                    out acc[o + 3]
                );
            return;
        }
        var wide = MemoryMarshal.Cast<byte, ushort>(tile).Slice(inner * 4, run * 4);
        if (mode == BlendMode.Normal)
        {
            CompositeKernels.OverNormal16(acc, wide, cover, run);
            return;
        }
        for (int i = 0, o = 0; i < run; i++, o += 4)
            BlendMath.OverPixel(
                mode,
                acc[o],
                acc[o + 1],
                acc[o + 2],
                acc[o + 3],
                wide[o + 2] / 65535f,
                wide[o + 1] / 65535f,
                wide[o] / 65535f,
                wide[o + 3] / 65535f,
                cover[o],
                out acc[o],
                out acc[o + 1],
                out acc[o + 2],
                out acc[o + 3]
            );
    }

    // Rule 3/6 (doc 02 §Composite semantics): f(B) computed over the current accumulator, then
    // Over(B, f(B), adj.BlendMode, coverage = mask·opacity). Adjustments never change backdrop
    // coverage, so acc's alpha is left untouched — only r/g/b are written back.
    private void ApplyAdjustment(AdjustmentLayer a, TileIndex tile, float[] acc, in Walk w)
    {
        int bpp = docFormat.BytesPerPixel;
        byte[] srcBuf = ArrayPool<byte>.Shared.Rent(T * T * bpp);
        byte[] dstBuf = ArrayPool<byte>.Shared.Rent(T * T * bpp);
        try
        {
            var src = srcBuf.AsSpan(0, T * T * bpp);
            var dst = dstBuf.AsSpan(0, T * T * bpp);
            // quantize B → doc-depth BGRA
            CompositeKernels.Quantize(acc.AsSpan(0, T * T * 4), src, T * T, _is16);
            GetCompiled(a).ProcessRow(src, dst); // f(B); alpha preserved within ProcessRow

            int baseX = tile.X * T,
                baseY = tile.Y * T;
            using var maskCache = MaskCache(a, a.Mask, w);
            for (int py = 0; py < T; py++)
            for (int px = 0; px < T; px++)
            {
                int i = py * T + px;
                int o = i * 4;
                if (acc[o + 3] <= 0f) // f over nothing (transparent backdrop) = nothing
                    continue;
                int cx = baseX + px,
                    cy = baseY + py;
                byte cov8 = maskCache?.Coverage8(cx, cy) ?? 255;
                float cover = cov8 * (1f / 255f) * a.Opacity;
                if (cover <= 0f)
                    continue;
                ReadAdjustedPixel(dst, i, out float fr, out float fg, out float fb);
                // Opaque alphas both sides — coverage carries the mix — so this reduces to
                // co = cover·Blend(cb, f) + (1−cover)·cb for every mode without touching acc's
                // alpha (adjustments never change backdrop coverage; discard the returned alpha).
                BlendMath.OverPixel(
                    a.BlendMode,
                    acc[o],
                    acc[o + 1],
                    acc[o + 2],
                    1f,
                    fr,
                    fg,
                    fb,
                    1f,
                    cover,
                    out acc[o],
                    out acc[o + 1],
                    out acc[o + 2],
                    out _
                );
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(srcBuf);
            ArrayPool<byte>.Shared.Return(dstBuf);
        }
    }

    internal CompiledAdjustment GetCompiled(AdjustmentLayer a)
    {
        var key = (a.ContentVersion, docFormat.Depth);
        // Crude flush: interactive scrubbing (Task 25) can churn one entry per parameter tweak, and
        // entries are cheap to recompile, so cap the cache instead of growing it unbounded per edit.
        if (_adjCache.Count >= AdjustmentCacheLimit)
            _adjCache.Clear(); // benign race with a concurrent inserter — worst case a recompile
        return _adjCache.GetOrAdd(
            key,
            _ => CompiledAdjustment.Compile(a.Parameters, docFormat.Depth)
        );
    }

    private void ReadAdjustedPixel(
        ReadOnlySpan<byte> buf,
        int i,
        out float r,
        out float g,
        out float b
    )
    {
        if (!_is16)
        {
            b = buf[i * 4] / 255f;
            g = buf[i * 4 + 1] / 255f;
            r = buf[i * 4 + 2] / 255f;
        }
        else
        {
            var s = MemoryMarshal.Cast<byte, ushort>(buf);
            b = s[i * 4] / 65535f;
            g = s[i * 4 + 1] / 65535f;
            r = s[i * 4 + 2] / 65535f;
        }
    }

    private static void Unpack8(uint v, out float b, out float g, out float r, out float a)
    {
        b = (v & 0xFF) / 255f;
        g = (v >> 8 & 0xFF) / 255f;
        r = (v >> 16 & 0xFF) / 255f;
        a = (v >> 24 & 0xFF) / 255f;
    }

    private static void Unpack16(ulong v, out float b, out float g, out float r, out float a)
    {
        b = (v & 0xFFFF) / 65535f;
        g = (v >> 16 & 0xFFFF) / 65535f;
        r = (v >> 32 & 0xFFFF) / 65535f;
        a = (v >> 48 & 0xFFFF) / 65535f;
    }

    private interface IRasterTiles
    {
        bool TryGetUniform(TileIndex index, out ulong value);

        TileReadLease Read(TileIndex index);
    }

    private readonly struct SurfaceTiles(TileSurface surface) : IRasterTiles
    {
        public bool TryGetUniform(TileIndex index, out ulong value) =>
            surface.TryGetUniform(index, out value);

        public TileReadLease Read(TileIndex index) => surface.ReadTile(index);
    }

    private readonly struct LevelTiles(LevelTileCache cache, LevelSource source, int level)
        : IRasterTiles
    {
        public bool TryGetUniform(TileIndex index, out ulong value) =>
            cache.TryGetUniform(source, level, index, out value);

        public TileReadLease Read(TileIndex index) =>
            cache.GetTile(source, level, index, CancellationToken.None);
    }

    // A canvas tile is exactly one layer tile wide/tall (both are TileFormat.TileSize), so a
    // non-tile-aligned Offset can straddle at most 2 tile columns × 2 tile rows = 4 distinct layer
    // tiles per canvas tile. Holding up to 4 leases live for the whole raster scan (instead of
    // per-pixel ReadTile) avoids both the 65,536-lease-per-tile cost of a naive port and the
    // thrash of a single-slot cache re-leasing every row when the scan crosses a column boundary.
    private sealed class TileLeaseCache<TTiles>(TTiles tiles) : IDisposable
        where TTiles : struct, IRasterTiles
    {
        private TileIndex _i0,
            _i1,
            _i2,
            _i3;
        private TileReadLease? _l0,
            _l1,
            _l2,
            _l3;
        private int _count;

        internal TileReadLease Get(TileIndex index)
        {
            if (_count > 0 && _i0 == index)
                return _l0!;
            if (_count > 1 && _i1 == index)
                return _l1!;
            if (_count > 2 && _i2 == index)
                return _l2!;
            if (_count > 3 && _i3 == index)
                return _l3!;

            if (_count >= 4)
                throw new InvalidOperationException("TileLeaseCache overflow");

            var lease = tiles.Read(index);
            switch (_count)
            {
                case 0:
                    _i0 = index;
                    _l0 = lease;
                    break;
                case 1:
                    _i1 = index;
                    _l1 = lease;
                    break;
                case 2:
                    _i2 = index;
                    _l2 = lease;
                    break;
                default:
                    _i3 = index;
                    _l3 = lease;
                    break;
            }
            _count++;
            return lease;
        }

        public void Dispose()
        {
            _l0?.Dispose();
            _l1?.Dispose();
            _l2?.Dispose();
            _l3?.Dispose();
        }
    }
}
