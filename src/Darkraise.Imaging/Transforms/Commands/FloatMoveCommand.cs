using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms.Commands;

// Floating-selection move commit (doc 08 §Move tool). In ONE revision: the source layer keeps
// content×(1−coverage) (the cut), the lifted float is over-composited back at origin+delta (integer
// straight-alpha "over"), and the selection mask translates by the same delta. Rebuilt from the pinned
// baseline on every preview, so nothing compounds and commit is a single undo step.
internal sealed class FloatMoveCommand(FloatingPixels floating, PointI delta) : DocumentCommand
{
    private const int T = TileFormat.TileSize;

    public override string DisplayName => "Move";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (ctx.Revision.FindLayer(floating.SourceLayer) is not RasterLayer src)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                "The floating-move source layer is no longer present."
            );
        ctx.EnsureUnlocked(src, LayerMutationKind.Pixels);

        bool is16 = ctx.Revision.Format.Depth == PixelDepth.Unorm16;
        int unit = is16 ? 65535 : 255;
        var bounds = floating.Bounds;
        var origin = floating.Origin;
        var size = src.Surface.Size;

        using var writer = ctx.OpenWriter(src.Surface);
        using var floatReader = new RasterPixelReader(floating.Pixels);
        using var coverageReader = new MaskPixelReader(floating.Coverage);

        // CUT: the source retains content×(1−coverage) across the lifted region.
        for (int by = 0; by < bounds.Height; by++)
        for (int bx = 0; bx < bounds.Width; bx++)
        {
            byte cov = coverageReader.At(bx, by);
            if (cov == 0)
                continue;
            int lx = origin.X + bx - src.Offset.X;
            int ly = origin.Y + by - src.Offset.Y;
            if (lx < 0 || ly < 0 || lx >= size.Width || ly >= size.Height)
                continue;
            CutAlpha(writer, lx, ly, is16, 255 - cov);
        }

        // MERGE: over-composite the float onto the (already cut) source at origin+delta.
        for (int by = 0; by < bounds.Height; by++)
        for (int bx = 0; bx < bounds.Width; bx++)
        {
            floatReader.At(bx, by, is16, out int fb, out int fg, out int fr, out int fa);
            if (fa == 0)
                continue;
            int lx = origin.X + delta.X + bx - src.Offset.X;
            int ly = origin.Y + delta.Y + by - src.Offset.Y;
            if (lx < 0 || ly < 0 || lx >= size.Width || ly >= size.Height)
                continue;
            MergeOver(writer, lx, ly, is16, unit, fb, fg, fr, fa);
        }

        var newSurface = writer.Complete(out var pixelDelta);
        ctx.RecordDelta(pixelDelta);
        var root = TreeOps.Replace(
            ctx.Revision.Root,
            src.Id,
            src.WithSurface(newSurface, src.Offset)
        );

        var selection = ctx.Revision.Selection;
        var active = selection.Active;
        if (active.IsActive && delta != default)
        {
            var moved = MaskTranslate.Translate(active.Mask, delta, ctx.Store, ctx.RecordDelta);
            selection = selection with
            {
                Active = SelectionState.FromMask(moved, active.Version + 1),
            };
        }

        // Pixels change only where the lift was cut and where the float landed; the source layer's
        // effects then reach `outset` beyond whatever changed. The selection is not in the composite —
        // the marching-ants outline is re-extracted for the whole viewport every frame.
        var cut = new RectI(origin.X, origin.Y, bounds.Width, bounds.Height);
        var landed = new RectI(origin.X + delta.X, origin.Y + delta.Y, bounds.Width, bounds.Height);
        LayerFootprint.MarkVisible(ctx, LayerFootprint.Inflate(RectI.Union(cut, landed), src));
        return ctx.With(root: root, selection: selection);
    }

    private static void CutAlpha(SurfaceWriter w, int lx, int ly, bool is16, int keepCoverage) =>
        FloatingPixels.CutAlpha(
            w.GetTileSpan(new TileIndex(lx / T, ly / T)),
            (ly % T) * T + (lx % T),
            is16,
            keepCoverage
        );

    private static void MergeOver(
        SurfaceWriter w,
        int lx,
        int ly,
        bool is16,
        int unit,
        int fb,
        int fg,
        int fr,
        int fa
    )
    {
        var span = w.GetTileSpan(new TileIndex(lx / T, ly / T));
        int pix = (ly % T) * T + (lx % T);
        if (is16)
        {
            var s = MemoryMarshal.Cast<byte, ushort>(span);
            Over(
                unit,
                fb,
                fg,
                fr,
                fa,
                s[pix * 4],
                s[pix * 4 + 1],
                s[pix * 4 + 2],
                s[pix * 4 + 3],
                out int ob,
                out int og,
                out int or,
                out int oa
            );
            s[pix * 4] = (ushort)ob;
            s[pix * 4 + 1] = (ushort)og;
            s[pix * 4 + 2] = (ushort)or;
            s[pix * 4 + 3] = (ushort)oa;
        }
        else
        {
            Over(
                unit,
                fb,
                fg,
                fr,
                fa,
                span[pix * 4],
                span[pix * 4 + 1],
                span[pix * 4 + 2],
                span[pix * 4 + 3],
                out int ob,
                out int og,
                out int or,
                out int oa
            );
            span[pix * 4] = (byte)ob;
            span[pix * 4 + 1] = (byte)og;
            span[pix * 4 + 2] = (byte)or;
            span[pix * 4 + 3] = (byte)oa;
        }
    }

    // Integer straight-alpha "over" (BlendMath Normal semantics): outA = fa + da·(1−fa); the straight
    // colors are premultiplied by their alphas, summed, and divided by outA. Round-to-nearest keeps the
    // Debug/Release JIT bit-identical (doc 01 determinism rule); an opaque float reduces to a replace.
    private static void Over(
        int unit,
        int fb,
        int fg,
        int fr,
        int fa,
        int db,
        int dg,
        int dr,
        int da,
        out int ob,
        out int og,
        out int or,
        out int oa
    )
    {
        long dAeff = ((long)da * (unit - fa) + unit / 2) / unit; // da·(1 − fa)
        long outA = fa + dAeff;
        if (outA <= 0)
        {
            ob = og = or = oa = 0;
            return;
        }
        ob = (int)(((long)fb * fa + (long)db * dAeff + outA / 2) / outA);
        og = (int)(((long)fg * fa + (long)dg * dAeff + outA / 2) / outA);
        or = (int)(((long)fr * fa + (long)dr * dAeff + outA / 2) / outA);
        oa = (int)outA;
    }
}
