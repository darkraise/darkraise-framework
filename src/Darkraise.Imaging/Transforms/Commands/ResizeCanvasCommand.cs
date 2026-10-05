using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms.Commands;

public enum CanvasAnchor : byte
{
    TopLeft,
    Top,
    TopRight,
    Left,
    Center,
    Right,
    BottomLeft,
    Bottom,
    BottomRight,
}

// Canvas Size (doc 08 §Canvas Size, FR-XFRM-03): pure re-anchoring, never resampling. The 3x3 anchor
// grid picks where the OLD canvas's content lands inside the NEW one; every raster layer's offset, every
// layer mask's offset, and every guide shift by that same (dx, dy) so on-canvas content never moves
// relative to itself (the AC). Canvas-domain surfaces (the selection masks, alpha channels) have no
// offset of their own — they are rebuilt at the new size instead of shifted, since doc 04's MaskSurface
// is exactly canvas-sized. Shrinking never resamples or clips an ordinary raster surface, only slides
// the crop window (doc 08: "non-destructive crop, pixels retained" — FR-DOC-02).
public sealed class ResizeCanvasCommand(
    SizeI newSize,
    CanvasAnchor anchor,
    ColorRgba? extensionColor
) : DocumentCommand
{
    public override string DisplayName => "Canvas Size";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.Validate(newSize); // throws before any mutation (D20 caps)

        var oldCanvas = ctx.Revision.CanvasSize;
        if (newSize == oldCanvas)
            return ctx.Revision; // no-op: ExecuteAsync's ReferenceEquals guard skips publishing

        var (dx, dy) = CanvasReanchor.OriginShift(oldCanvas, newSize, anchor);
        return CanvasReanchor.Apply(ctx, newSize, dx, dy, extensionColor);
    }
}

// Shared by ResizeCanvasCommand (anchor-derived shift) and RevealAllCommand (union-derived shift).
internal static class CanvasReanchor
{
    // Which corner/edge/center of the 3x3 grid keeps the old canvas's content anchored: a Left-column
    // anchor pins the left edge (dx = 0, growth/shrink happens on the right), a Right-column anchor pins
    // the right edge (dx = newW - oldW, growth/shrink happens on the left), Center splits the delta in
    // two (odd deltas favor the right/bottom edge — C# integer division truncates toward zero).
    public static (int Dx, int Dy) OriginShift(SizeI oldSize, SizeI newSize, CanvasAnchor anchor)
    {
        int dw = newSize.Width - oldSize.Width;
        int dh = newSize.Height - oldSize.Height;
        int dx = anchor switch
        {
            CanvasAnchor.TopLeft or CanvasAnchor.Left or CanvasAnchor.BottomLeft => 0,
            CanvasAnchor.Top or CanvasAnchor.Center or CanvasAnchor.Bottom => dw / 2,
            _ => dw, // TopRight, Right, BottomRight
        };
        int dy = anchor switch
        {
            CanvasAnchor.TopLeft or CanvasAnchor.Top or CanvasAnchor.TopRight => 0,
            CanvasAnchor.Left or CanvasAnchor.Center or CanvasAnchor.Right => dh / 2,
            _ => dh, // BottomLeft, Bottom, BottomRight
        };
        return (dx, dy);
    }

    public static DocumentRevision Apply(
        CommandContext ctx,
        SizeI newCanvas,
        int dx,
        int dy,
        ColorRgba? extensionColor
    )
    {
        var rev = ctx.Revision;
        var (root, channels, selection, guides) = Remap(
            ctx,
            rev.Root,
            rev.AlphaChannels,
            rev.Selection,
            rev.Guides,
            rev.CanvasSize,
            newCanvas,
            dx,
            dy,
            extensionColor
        );

        ctx.MarkWholeCanvas(); // old extent
        ctx.MarkDirty(new RectI(0, 0, newCanvas.Width, newCanvas.Height)); // new extent

        return ctx.With(
            root: root,
            guides: guides,
            channels: channels,
            selection: selection,
            canvasSize: newCanvas,
            develop: Develop.DevelopFollow.After(
                rev,
                Matrix3x2D.Translation(dx, dy),
                root,
                claimMovedPixels: extensionColor is null
            )
        );
    }

    // Same shift/remap bookkeeping as Apply, factored out so CropCommand (X6) can thread an
    // already-rewritten tree (post-straighten) through the identical offset-shift/selection-clip/
    // guide-shift logic instead of Apply's ctx.Revision-only inputs, without calling ctx.With() until
    // its own final step (trim) has also run — one revision built per command, as everywhere else.
    internal static (
        GroupLayer Root,
        ImmutableArray<AlphaChannel> Channels,
        DocumentSelection Selection,
        ImmutableArray<Guide> Guides
    ) Remap(
        CommandContext ctx,
        GroupLayer root,
        ImmutableArray<AlphaChannel> channels,
        DocumentSelection selection,
        ImmutableArray<Guide> guides,
        SizeI oldCanvas,
        SizeI newCanvas,
        int dx,
        int dy,
        ColorRgba? extensionColor
    )
    {
        var fillTargetId = extensionColor is not null
            ? FindOpaqueBottomLayerId(root, oldCanvas)
            : null;

        var newRoot = (GroupLayer)ShiftNode(
            root,
            dx,
            dy,
            fillTargetId,
            extensionColor,
            newCanvas,
            ctx
        );
        var newChannels = RemapChannels(channels, newCanvas, dx, dy, ctx);
        var newSelection = RemapSelection(ctx, selection, dx, dy, newCanvas);
        var newGuides = ShiftGuides(guides, dx, dy);
        return (newRoot, newChannels, newSelection, newGuides);
    }

    // "Opaque-bottom raster layer" (doc 08 open issue 5) is our structural pin for a Photoshop-style
    // Background layer, since doc 02 has no such concept: the bottom-most child is a RasterLayer that
    // exactly covers the old canvas at full opacity, Normal blend, and no mask. This is a shape/opacity-
    // metadata check, not a per-pixel alpha scan — a raster whose own content has transparent holes
    // still counts if the layer itself is structurally opaque, matching a real Background layer's role.
    private static LayerId? FindOpaqueBottomLayerId(GroupLayer root, SizeI oldCanvas)
    {
        if (root.Children.Length == 0 || root.Children[0] is not RasterLayer r)
            return null;
        bool coversCanvas = r.Offset == new PointI(0, 0) && r.Surface.Size == oldCanvas;
        bool opaque =
            r.IsVisible
            && r.Opacity >= 1f
            && r.FillOpacity >= 1f
            && r.BlendMode == BlendMode.Normal
            && r.Mask is null;
        return coversCanvas && opaque ? r.Id : null;
    }

    private static LayerNode ShiftNode(
        LayerNode node,
        int dx,
        int dy,
        LayerId? fillTargetId,
        ColorRgba? extensionColor,
        SizeI newCanvas,
        CommandContext ctx
    )
    {
        var common = ShiftMask(node.Common, dx, dy);
        switch (node)
        {
            case RasterLayer r when fillTargetId is { } id && id == r.Id:
                return ExtendAndFill(r, common, dx, dy, newCanvas, extensionColor!.Value, ctx);
            case RasterLayer r:
                return new RasterLayer(
                    common,
                    r.Surface,
                    new PointI(r.Offset.X + dx, r.Offset.Y + dy)
                );
            case GroupLayer g:
                var b = g.Children.ToBuilder();
                for (int i = 0; i < b.Count; i++)
                    b[i] = ShiftNode(b[i], dx, dy, fillTargetId, extensionColor, newCanvas, ctx);
                return new GroupLayer(common, b.ToImmutable());
            default:
                return node.WithCommon(common);
        }
    }

    // Position-only change: no ContentVersion bump (mirrors the Move tool's offset-only fast path — the
    // per-layer content/thumbnail caches key on pixel content, which nothing here touches).
    private static LayerCommon ShiftMask(in LayerCommon c, int dx, int dy) =>
        c.Mask is null
            ? c
            : c with
            {
                Mask = c.Mask.With(offset: new PointI(c.Mask.Offset.X + dx, c.Mask.Offset.Y + dy)),
            };

    // Grows (never shrinks) the opaque bottom layer's own surface to cover every pixel the new canvas
    // newly exposes, filling only the band with no prior content — old pixels are always copied verbatim,
    // so this stays non-destructive even on the shrinking axis of a mixed grow/shrink resize.
    private static RasterLayer ExtendAndFill(
        RasterLayer r,
        in LayerCommon common,
        int dx,
        int dy,
        SizeI newCanvas,
        ColorRgba extensionColor,
        CommandContext ctx
    )
    {
        var translatedOld = new RectI(dx, dy, r.Surface.Size.Width, r.Surface.Size.Height);
        var newCanvasRect = new RectI(0, 0, newCanvas.Width, newCanvas.Height);
        var extended = RectI.Union(translatedOld, newCanvasRect);
        int localDx = dx - extended.X;
        int localDy = dy - extended.Y;
        ulong fillValue = PackBgraUniform(extensionColor, r.Surface.Format);
        var filled = TranslateSurface(
            r.Surface,
            new SizeI(extended.Width, extended.Height),
            localDx,
            localDy,
            fillValue,
            ctx
        );
        return new RasterLayer(
            common with
            {
                ContentVersion = ctx.NextContentVersion(),
            },
            filled,
            new PointI(extended.X, extended.Y)
        );
    }

    private static ImmutableArray<AlphaChannel> RemapChannels(
        ImmutableArray<AlphaChannel> channels,
        SizeI newCanvas,
        int dx,
        int dy,
        CommandContext ctx
    )
    {
        if (channels.Length == 0)
            return channels;
        var b = ImmutableArray.CreateBuilder<AlphaChannel>(channels.Length);
        foreach (var ch in channels)
        {
            var surface = TranslateSurface(ch.Surface.Surface, newCanvas, dx, dy, 0ul, ctx);
            b.Add(new AlphaChannel(ch.Id, ch.Name, MaskSurface.FromSurface(surface)));
        }
        return b.ToImmutable();
    }

    // Selection masks are canvas-domain (doc 04): rebuilt at the new size with old coverage translated to
    // (dx, dy); a resize that clips away every selected pixel auto-deselects with a warning, mirroring
    // ResizeImageCommand's ScaleSelection (doc 04 warnings-not-errors).
    private static DocumentSelection RemapSelection(
        CommandContext ctx,
        DocumentSelection sel,
        int dx,
        int dy,
        SizeI newCanvas
    )
    {
        if (!sel.Active.IsActive && sel.Stored is null && sel.QuickMask is null)
            return sel;

        SelectionState active = SelectionState.None;
        if (sel.Active.IsActive)
        {
            ulong version = sel.Active.Version + 1;
            var remapped = TranslateSurface(sel.Active.Mask.Surface, newCanvas, dx, dy, 0ul, ctx);
            var state = SelectionState.FromMask(MaskSurface.FromSurface(remapped), version);
            if (state.Bounds.IsEmpty)
                ctx.AddWarning(
                    new OperationWarning(
                        "SelectionEmptyAfterCanvasResize",
                        "Resizing the canvas left nothing selected; the selection was cleared."
                    )
                );
            else
                active = state;
        }
        MaskSurface? stored = sel.Stored is null
            ? null
            : MaskSurface.FromSurface(
                TranslateSurface(sel.Stored.Surface, newCanvas, dx, dy, 0ul, ctx)
            );
        var quickMask = sel.QuickMask is null
            ? null
            : sel.QuickMask with
            {
                Mask = MaskSurface.FromSurface(
                    TranslateSurface(sel.QuickMask.Mask.Surface, newCanvas, dx, dy, 0ul, ctx)
                ),
            };
        return new DocumentSelection(active, stored, quickMask);
    }

    private static ImmutableArray<Guide> ShiftGuides(ImmutableArray<Guide> guides, int dx, int dy)
    {
        if (guides.Length == 0)
            return guides;
        var b = guides.ToBuilder();
        for (int i = 0; i < b.Count; i++)
        {
            double shift = b[i].Orientation == GuideOrientation.Horizontal ? dy : dx;
            b[i] = b[i] with { Position = b[i].Position + shift };
        }
        return b.ToImmutable();
    }

    // Rebuilds src translated by (dx, dy) into a destSize surface: pixels with no corresponding source
    // pixel keep the uniform fillUniform value (0 = clear, for masks/channels; a packed color for the
    // extension-fill raster case). A tile-aligned shift whose destination tile is fully covered by source
    // content takes the SetUniform fast path when that source tile is itself uniform; everything else
    // falls back to a per-row byte copy (correct for any phase/format, just not maximally fast).
    // Internal (not private): a destSize SMALLER than src's own extent is exactly CropCommand's
    // deletePixelsOutside trim (X6) — "grow with fill" and "shrink to canvas" are the same COW rebuild.
    internal static TileSurface TranslateSurface(
        TileSurface src,
        SizeI destSize,
        int dx,
        int dy,
        ulong fillUniform,
        CommandContext ctx
    )
    {
        var dest = TileSurface.CreateUniform(destSize, src.Format, fillUniform, ctx.Store);
        using var writer = ctx.OpenWriter(dest);
        var overlap = RectI.Intersect(
            new RectI(dx, dy, src.Size.Width, src.Size.Height),
            new RectI(0, 0, destSize.Width, destSize.Height)
        );
        if (!overlap.IsEmpty)
        {
            int bpp = src.Format.BytesPerPixel;
            int tileSize = TileFormat.TileSize;
            foreach (var tile in TileMath.TilesCovering(overlap))
            {
                int tileX0 = tile.X * tileSize;
                int tileY0 = tile.Y * tileSize;
                bool tileFullyCovered =
                    overlap.X <= tileX0
                    && overlap.Y <= tileY0
                    && overlap.Right >= tileX0 + tileSize
                    && overlap.Bottom >= tileY0 + tileSize;
                if (
                    tileFullyCovered
                    && dx % tileSize == 0
                    && dy % tileSize == 0
                    && src.TryGetUniform(
                        new TileIndex(tile.X - dx / tileSize, tile.Y - dy / tileSize),
                        out ulong uniform
                    )
                )
                {
                    writer.SetUniform(tile, uniform);
                    continue;
                }

                int rowStartX = Math.Max(overlap.X, tileX0);
                int rowEndX = Math.Min(overlap.Right, tileX0 + tileSize);
                int rowStartY = Math.Max(overlap.Y, tileY0);
                int rowEndY = Math.Min(overlap.Bottom, tileY0 + tileSize);
                var destSpan = writer.GetTileSpan(tile);
                for (int destY = rowStartY; destY < rowEndY; destY++)
                {
                    int srcY = destY - dy;
                    int localDestY = destY - tileY0;
                    int destByteOffset = (localDestY * tileSize + (rowStartX - tileX0)) * bpp;
                    CopyRow(
                        src,
                        srcY,
                        rowStartX - dx,
                        rowEndX - rowStartX,
                        destSpan,
                        destByteOffset,
                        bpp
                    );
                }
            }
        }
        var result = writer.Complete(out var delta);
        ctx.RecordDelta(delta);
        return result;
    }

    private static void CopyRow(
        TileSurface src,
        int srcY,
        int srcX0,
        int count,
        Span<byte> destSpan,
        int destByteOffset,
        int bpp
    )
    {
        int tileSize = TileFormat.TileSize;
        int remaining = count;
        int srcX = srcX0;
        int destOff = destByteOffset;
        int srcTileY = srcY / tileSize;
        int localSrcY = srcY % tileSize;
        while (remaining > 0)
        {
            int srcTileX = srcX / tileSize;
            int localSrcX = srcX % tileSize;
            int n = Math.Min(remaining, tileSize - localSrcX);
            var index = new TileIndex(srcTileX, srcTileY);
            var dest = destSpan.Slice(destOff, n * bpp);
            // A uniform tile may belong to a store-less surface (MaskSurface.CreateUniform), whose ReadTile
            // would dereference a null store.
            if (src.TryGetUniform(index, out ulong uniform))
            {
                TileSurface.FillUniform(dest, src.Format, uniform);
            }
            else
            {
                using var lease = src.ReadTile(index);
                int srcByteOffset = (localSrcY * tileSize + localSrcX) * bpp;
                lease.Pixels.Slice(srcByteOffset, n * bpp).CopyTo(dest);
            }
            srcX += n;
            destOff += n * bpp;
            remaining -= n;
        }
    }

    // Pixel byte order is BGRA regardless of depth (doc 01/03; see Darkraise.Imaging.Color.ColorTransform), so the packed
    // uniform's low bytes must read B, G, R, A least-significant-first to match FillUniform's byte-for-
    // byte tiling of the value.
    private static ulong PackBgraUniform(ColorRgba color, TileFormat format)
    {
        if (format.Depth == PixelDepth.Unorm8)
            return color.B
                | ((ulong)color.G << 8)
                | ((ulong)color.R << 16)
                | ((ulong)color.A << 24);

        ushort b = DepthMath.Expand8To16(color.B);
        ushort g = DepthMath.Expand8To16(color.G);
        ushort r = DepthMath.Expand8To16(color.R);
        ushort a = DepthMath.Expand8To16(color.A);
        return b | ((ulong)g << 16) | ((ulong)r << 32) | ((ulong)a << 48);
    }
}
