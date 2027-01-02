using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Documents.Commands;

// Writes straight BGRA pixels into one raster layer, or clears them to transparent black. Rectangles are
// canvas coordinates; whatever part falls outside the layer's surface is ignored, and a call that touches
// nothing returns the revision it was given so the engine records no history entry.
internal static class RectPixelWriter
{
    private const int T = TileFormat.TileSize;

    public static DocumentRevision Write(CommandContext ctx, LayerId layerId, IEnumerable<(RectI Rect, byte[]? Rgba)> items)
    {
        if (ctx.RequireLayer(layerId) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Writing pixels requires a raster layer."
            );
        ctx.EnsureUnlocked(layer, LayerMutationKind.Pixels);

        var offset = layer.Offset;
        var surfaceBounds = new RectI(0, 0, layer.Surface.Size.Width, layer.Surface.Size.Height);
        var parts = new List<(RectI Rect, byte[]? Rgba, RectI Clipped)>();
        var touched = default(RectI);
        foreach (var (rect, rgba) in items)
        {
            var clipped = RectI.Intersect(
                new RectI(rect.X - offset.X, rect.Y - offset.Y, rect.Width, rect.Height),
                surfaceBounds
            );
            if (clipped.IsEmpty)
                continue;
            parts.Add((rect, rgba, clipped));
            touched = RectI.Union(touched, clipped);
        }
        if (parts.Count == 0)
            return ctx.Revision;

        bool is16 = layer.Surface.Format.Depth == PixelDepth.Unorm16;
        int bpp = layer.Surface.Format.BytesPerPixel;

        using var writer = ctx.OpenWriter(layer.Surface);
        foreach (var (rect, rgba, clipped) in parts)
        foreach (var tile in TileMath.TilesCovering(clipped))
        {
            var span = writer.GetTileSpan(tile);
            var part = RectI.Intersect(clipped, new RectI(tile.X * T, tile.Y * T, T, T));
            for (int sy = part.Y; sy < part.Bottom; sy++)
            {
                int rowStart = ((sy % T) * T + (part.X % T)) * bpp;
                if (rgba is null)
                {
                    span.Slice(rowStart, part.Width * bpp).Clear();
                    continue;
                }
                int srcRow = ((sy + offset.Y - rect.Y) * rect.Width + (part.X + offset.X - rect.X)) * 4;
                for (int i = 0; i < part.Width; i++)
                {
                    int s = srcRow + i * 4;
                    int d = rowStart + i * bpp;
                    if (is16)
                    {
                        WriteChannel16(span, d, rgba[s + 2]);
                        WriteChannel16(span, d + 2, rgba[s + 1]);
                        WriteChannel16(span, d + 4, rgba[s]);
                        WriteChannel16(span, d + 6, rgba[s + 3]);
                    }
                    else
                    {
                        span[d] = rgba[s + 2];
                        span[d + 1] = rgba[s + 1];
                        span[d + 2] = rgba[s];
                        span[d + 3] = rgba[s + 3];
                    }
                }
            }
        }

        var surface = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        var newLayer = layer
            .WithSurface(surface, layer.Offset)
            .WithCommon(layer.Common with { ContentVersion = ctx.NextContentVersion() });
        var root = TreeOps.Replace(ctx.Revision.Root, layer.Id, newLayer);
        var canvasTouched = new RectI(touched.X + offset.X, touched.Y + offset.Y, touched.Width, touched.Height);
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(canvasTouched, layer));
        return ctx.With(root: root);
    }

    private static void WriteChannel16(Span<byte> span, int at, byte value)
    {
        ushort v = DepthMath.Expand8To16(value);
        span[at] = (byte)v;
        span[at + 1] = (byte)(v >> 8);
    }
}

public sealed class WriteRectCommand : DocumentCommand
{
    private readonly LayerId _layer;
    private readonly RectI _rect;
    private readonly byte[] _straightRgba;

    public WriteRectCommand(LayerId layer, RectI rect, byte[] straightRgba)
    {
        ArgumentNullException.ThrowIfNull(straightRgba);
        if (rect.IsEmpty)
            throw new ArgumentException("The rectangle must not be empty.", nameof(rect));
        if (straightRgba.Length != rect.Width * rect.Height * 4)
            throw new ArgumentException("The pixel array must hold width x height x 4 bytes.", nameof(straightRgba));
        (_layer, _rect, _straightRgba) = (layer, rect, straightRgba);
    }

    public override string DisplayName => "Write Pixels";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        RectPixelWriter.Write(ctx, _layer, [(_rect, _straightRgba)]);
}

public sealed class ClearRectsCommand(LayerId layer, IReadOnlyList<RectI> rects) : DocumentCommand
{
    public override string DisplayName => "Clear Pixels";

    protected internal override DocumentRevision Apply(CommandContext ctx) =>
        RectPixelWriter.Write(ctx, layer, rects.Where(r => !r.IsEmpty).Select(r => (r, (byte[]?)null)));
}

// Repack: flattens the visible layers to one raster layer on a canvas of the requested size, keeps every
// slice's pixels (moved slices land on their new top-left, painting over unmoved ones), and clears the rest.
public sealed class ArrangeSlicesCommand(SizeI canvasSize, IReadOnlyDictionary<SliceId, PointI> moves) : DocumentCommand
{
    public override string DisplayName => "Repack";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.Validate(canvasSize);
        var rev = ctx.Revision;
        var known = rev.Slices.Select(s => s.Id).ToHashSet();
        foreach (var id in moves.Keys)
            if (!known.Contains(id))
                throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No slice {id.Value}");

        // Every child, the hidden ones too: the compositor skips them with the layers clipped to them.
        var flattened = SubtreeRasterizer.Render(rev.Root.Children, ctx, opaqueWhite: false);

        var blank = TileSurface.CreateUniform(canvasSize, rev.Format, 0ul, ctx.Store);
        TileSurface surface;
        using (var writer = ctx.OpenWriter(blank))
        {
            foreach (var slice in rev.Slices)
                if (!moves.ContainsKey(slice.Id))
                    CopyRect(flattened, writer, slice.Bounds, slice.Bounds.X, slice.Bounds.Y);
            foreach (var slice in rev.Slices)
                if (moves.TryGetValue(slice.Id, out var to))
                    CopyRect(flattened, writer, slice.Bounds, to.X, to.Y);
            surface = writer.Complete(out var delta);
            ctx.RecordDelta(delta);
        }

        var node = new RasterLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            surface,
            new PointI(0, 0)
        );
        var newRoot = rev.Root.WithChildren(ImmutableArray.Create<LayerNode>(node));

        var newSlices = rev
            .Slices.Select(s =>
                moves.TryGetValue(s.Id, out var to)
                    ? s with
                    {
                        Bounds = new RectI(to.X, to.Y, s.Bounds.Width, s.Bounds.Height),
                    }
                    : s
            )
            .ToImmutableArray();

        ImmutableArray<AlphaChannel>? channels = null;
        DocumentSelection? selection = null;
        if (canvasSize != rev.CanvasSize)
        {
            var remapped = CanvasReanchor.Remap(
                ctx,
                newRoot,
                rev.AlphaChannels,
                rev.Selection,
                rev.Guides,
                rev.CanvasSize,
                canvasSize,
                0,
                0,
                null
            );
            channels = remapped.Channels;
            selection = remapped.Selection;
        }

        ctx.MarkWholeCanvas();
        ctx.MarkDirty(new RectI(0, 0, canvasSize.Width, canvasSize.Height));
        return ctx.With(root: newRoot, canvasSize: canvasSize, slices: newSlices, channels: channels, selection: selection);
    }

    // Whole-pixel runs, split at every tile edge of the source and of the destination.
    private void CopyRect(TileSurface source, SurfaceWriter dest, RectI from, int toX, int toY)
    {
        const int T = TileFormat.TileSize;
        int shiftX = toX - from.X,
            shiftY = toY - from.Y;
        var region = RectI.Intersect(from, new RectI(0, 0, source.Size.Width, source.Size.Height));
        region = RectI.Intersect(region, new RectI(-shiftX, -shiftY, canvasSize.Width, canvasSize.Height));
        int bpp = source.Format.BytesPerPixel;

        for (int y = region.Y; y < region.Bottom; y++)
        {
            int x = region.X;
            while (x < region.Right)
            {
                int dx = x + shiftX;
                int run = Math.Min(region.Right - x, Math.Min(T - (x % T), T - (dx % T)));
                var destTile = dest.GetTileSpan(new TileIndex(dx / T, (y + shiftY) / T));
                using var lease = source.ReadTile(new TileIndex(x / T, y / T));
                int srcAt = ((y % T) * T + (x % T)) * bpp;
                int destAt = (((y + shiftY) % T) * T + (dx % T)) * bpp;
                lease.Pixels.Slice(srcAt, run * bpp).CopyTo(destTile.Slice(destAt, run * bpp));
                x += run;
            }
        }
    }
}
