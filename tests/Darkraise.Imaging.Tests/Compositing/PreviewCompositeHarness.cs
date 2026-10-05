using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

/// <summary>
/// Composites any revision at any level through a FRESH compositor, so two revisions never share a cached
/// tile, and derives the normal path's answer the way the compositor itself would.
/// </summary>
internal sealed class PreviewCompositeHarness(TileStore store)
{
    private const int T = TileFormat.TileSize;

    public TileStore Store { get; } = store;

    public static readonly (byte B, byte G, byte R, byte A) Red = (0, 0, 255, 255);
    public static readonly (byte B, byte G, byte R, byte A) Green = (0, 255, 0, 255);
    public static readonly (byte B, byte G, byte R, byte A) Blue = (255, 0, 0, 255);
    public static readonly (byte B, byte G, byte R, byte A) Yellow = (0, 255, 255, 255);

    /// <summary>
    /// A 512-pixel square of four flat quadrants, so every interior pixel is one colour and only the seams
    /// can differ by filter. Straight BGRA, so "Red" is blue 0, green 0, red 255.
    /// </summary>
    public static (byte B, byte G, byte R, byte A) Quadrants(int x, int y) =>
        x < 256 ? (y < 256 ? Red : Blue) : (y < 256 ? Green : Yellow);

    /// <summary>A keystone of the square 256..768: the map every perspective fixture here uses.</summary>
    public static Homography Keystone() =>
        TransformGeometry.SolveHomography(
            new QuadD(
                new PointD(256, 256),
                new PointD(768, 256),
                new PointD(768, 768),
                new PointD(256, 768)
            ),
            new QuadD(
                new PointD(300, 240),
                new PointD(720, 280),
                new PointD(800, 760),
                new PointD(230, 800)
            )
        );

    /// <summary>A selection mask of <paramref name="rect"/>, which must lie inside tile (0,0).</summary>
    public static MaskSurface RectMask(SizeI canvas, RectI rect, TileStore store)
    {
        var baseSurface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = rect.Y; y < rect.Bottom; y++)
        for (int x = rect.X; x < rect.Right; x++)
            span[(y * T) + x] = 255;
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(surface);
    }

    public static DocumentRevision SelectionRevision(
        SizeI canvas,
        LayerNode layer,
        DocumentSelection selection
    ) =>
        new(
            new RevisionId(1),
            canvas,
            72,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layer)),
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            1
        );

    public static PreviewCompositeHarness Create() =>
        new(TileStore.CreateForTests(1L * 1024 * 1024 * 1024));

    public byte[] Composite(DocumentRevision revision, int level, TileIndex tile)
    {
        using var compositor = new Compositor(new LayerTreeCompositeProvider(), Store);
        using var lease = compositor.CompositeTile(
            revision,
            compositor.TakeStamp(),
            level,
            tile,
            TestContext.Current.CancellationToken
        );
        return lease.Pixels.ToArray();
    }

    public static byte[] Derive(DocumentRevision revision, int level, TileIndex tile) =>
        DeriveCore(new LayerCompositor(revision.Format), revision, level, tile);

    private static byte[] DeriveCore(
        LayerCompositor lc,
        DocumentRevision rev,
        int level,
        TileIndex tile
    )
    {
        var dst = new byte[rev.Format.BytesPerTile];
        if (level == 0)
        {
            if (!lc.CompositeRootTile(rev, tile, dst))
                Array.Clear(dst);
            return dst;
        }
        for (int q = 0; q < 4; q++)
        {
            var child = DeriveCore(
                lc,
                rev,
                level - 1,
                new TileIndex((tile.X * 2) + (q & 1), (tile.Y * 2) + (q >> 1))
            );
            PyramidMath.Downsample2x2(child, dst, q & 1, q >> 1, rev.Format);
        }
        return dst;
    }

    /// <summary>Largest per-channel difference, 8-bit, over the pixels <paramref name="include"/> keeps.</summary>
    public static int MaxDelta(byte[] a, byte[] b, Func<int, int, bool>? include = null)
    {
        int max = 0;
        for (int y = 0; y < T; y++)
        for (int x = 0; x < T; x++)
        {
            if (include is not null && !include(x, y))
                continue;
            int o = ((y * T) + x) * 4;
            for (int c = 0; c < 4; c++)
                max = Math.Max(max, Math.Abs(a[o + c] - b[o + c]));
        }
        return max;
    }

    /// <summary>As <see cref="MaxDelta"/>, over 16-bit channels.</summary>
    public static int MaxDelta16(byte[] a, byte[] b)
    {
        var x = MemoryMarshal.Cast<byte, ushort>(a);
        var y = MemoryMarshal.Cast<byte, ushort>(b);
        int max = 0;
        for (int i = 0; i < x.Length; i++)
            max = Math.Max(max, Math.Abs(x[i] - y[i]));
        return max;
    }

    public static LayerCommon Common(
        uint id,
        BlendMode mode = BlendMode.Normal,
        float opacity = 1f,
        LayerMask? mask = null,
        LayerEffectStack? effects = null
    ) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            opacity,
            1f,
            mode,
            LayerLocks.None,
            false,
            mask,
            effects ?? LayerEffectStack.Empty,
            id
        );

    /// <summary>A surface painted pixel by pixel, 8- or 16-bit; the callback answers straight 8-bit BGRA.</summary>
    public TileSurface Paint(
        SizeI size,
        Func<int, int, (byte B, byte G, byte R, byte A)> pixel,
        bool wide = false
    )
    {
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        var surface = TileSurface.CreateUniform(size, format, 0ul, Store);
        using var writer = new SurfaceWriter(surface, Store);
        var (tx, ty) = TileMath.TileCount(size);
        for (int j = 0; j < ty; j++)
        for (int i = 0; i < tx; i++)
        {
            var span = writer.GetTileSpan(new TileIndex(i, j));
            span.Clear();
            var wideSpan = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int gx = (i * T) + x,
                    gy = (j * T) + y;
                if (gx >= size.Width || gy >= size.Height)
                    continue;
                var (b, g, r, a) = pixel(gx, gy);
                int o = ((y * T) + x) * 4;
                if (wide)
                {
                    wideSpan[o] = (ushort)(b * 257);
                    wideSpan[o + 1] = (ushort)(g * 257);
                    wideSpan[o + 2] = (ushort)(r * 257);
                    wideSpan[o + 3] = (ushort)(a * 257);
                }
                else
                {
                    span[o] = b;
                    span[o + 1] = g;
                    span[o + 2] = r;
                    span[o + 3] = a;
                }
            }
        }
        var done = writer.Complete(out var delta);
        delta.Dispose();
        return done;
    }

    public static DocumentRevision Revision(SizeI canvas, bool wide, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        return DocumentRevision.CreateInitial(
            new RevisionId(1),
            canvas,
            72,
            wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    /// <summary>The baseline carrying <paramref name="preview"/>; the preview's creator reference is dropped.</summary>
    public static DocumentRevision WithPreview(DocumentRevision baseline, TransformPreview preview)
    {
        var rev = baseline.WithTransformPreview(
            preview,
            new RevisionId(baseline.Id.Value + 1),
            baseline.ContentVersion + 1
        );
        preview.Release();
        return rev;
    }

    /// <summary>A preview that maps nothing but drafts every tile of the canvas.</summary>
    public static TransformPreview Untouched(SizeI canvas, LevelTileCache cache) =>
        TransformPreview.ForLayers(
            canvas,
            ImmutableHashSet<LayerId>.Empty,
            new RectD(0, 0, canvas.Width, canvas.Height),
            0,
            PreviewMap.Affine(Matrix3x2D.Identity),
            cache
        );
}
