using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint.Inpainting;

/// <summary>Documents the inpainting tests share: stripes of period 12 with a magenta object at (40..56, 40..56).</summary>
internal static class InpaintTestDocs
{
    internal const int T = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    internal static LayerCommon Common(uint id, LayerLocks locks = LayerLocks.None) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            locks,
            false,
            null,
            LayerEffectStack.Empty,
            id
        );

    // Straight BGRA8: vertical stripes of period 12, with a magenta object at (40..56, 40..56).
    internal static RasterLayer Striped(
        uint id,
        SizeI size,
        TileStore store,
        byte alpha = 255,
        LayerLocks locks = LayerLocks.None
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        for (int ty = 0; ty < (size.Height + T - 1) / T; ty++)
        for (int tx = 0; tx < (size.Width + T - 1) / T; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int ly = 0; ly < T; ly++)
            for (int lx = 0; lx < T; lx++)
            {
                int x = tx * T + lx,
                    y = ty * T + ly;
                int p = (ly * T + lx) * 4;
                bool obj = x is >= 40 and < 56 && y is >= 40 and < 56;
                byte v = (byte)(x % 12 < 6 ? 230 : 25);
                span[p] = obj ? (byte)255 : v;
                span[p + 1] = obj ? (byte)0 : (byte)128;
                span[p + 2] = obj ? (byte)255 : v;
                span[p + 3] = obj ? (byte)255 : alpha;
            }
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return new RasterLayer(Common(id, locks), done, default);
    }

    internal static RasterLayer Empty(uint id, SizeI size, TileStore store) =>
        new(Common(id), TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store), default);

    internal static Document DocWith(EngineRuntime engine, SizeI canvas, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    internal static Task<CommandResult> Select(Document doc, RectD rect, bool antiAlias = false) =>
        doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(rect),
                SelectionCombineMode.Replace,
                antiAlias
            ),
            ct: Ct
        );

    internal static (int B, int G, int R, int A) Px(Document doc, uint id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / T, y / T));
        int i = ((y % T) * T + (x % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    internal static readonly (int, int, int, int) Magenta = (255, 0, 255, 255);
}
