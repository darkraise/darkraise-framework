namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

internal sealed record RepackSource(BuildFile Build, List<KtexFile> Files, List<BuildPagePixels?> Pages);

/// <summary>Two pages (256 x 256 and 64 x 64) with five opaque gradient frames at hand-picked, 4-aligned places, one
/// quad each, plus a sixth frame that shares the fifth's vertex range. Quads are written by hand so the fixture does
/// not depend on the vertex builder.</summary>
internal static class RepackFixture
{
    internal static readonly (string Symbol, uint Number, int W, int H, int Page, int X, int Y)[] Layout =
    [
        ("arm", 0, 20, 12, 0, 0, 0),
        ("arm", 1, 36, 28, 0, 32, 0),
        ("head", 0, 8, 8, 0, 0, 32),
        ("head", 1, 40, 40, 0, 80, 0),
        ("leg", 0, 24, 16, 1, 0, 0),
    ];

    internal static readonly (int Width, int Height)[] PageSizes = [(256, 256), (64, 64)];

    internal static byte[] Gradient(int w, int h, int seed)
    {
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            rgba[i] = (byte)(30 + seed * 30 + y);
            rgba[i + 1] = (byte)(40 + seed * 20);
            rgba[i + 2] = (byte)(200 - seed * 25);
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    internal static RepackSource Make(float scale)
    {
        var build = new BuildFile { Name = "repack" };
        build.AtlasNames.AddRange(["atlas-0.tex", "atlas-1.tex"]);
        var regions = PageSizes.Select(_ => new List<(AtlasRect, byte[])>()).ToList();
        for (int i = 0; i < Layout.Length; i++)
        {
            var l = Layout[i];
            regions[l.Page].Add((new AtlasRect(l.X, l.Y, l.W, l.H), Gradient(l.W, l.H, i)));
        }
        var files = PageSizes
            .Select(
                (s, p) =>
                    KleiAtlasPacker.ToKtex(KleiAtlasPacker.BuildPage(s.Width, s.Height, regions[p]), KtexPixelFormat.Dxt5, 1)
            )
            .ToList();

        foreach (var group in Layout.Select((l, i) => (l, i)).GroupBy(x => x.l.Symbol))
        {
            var symbol = new BuildSymbol { NameHash = build.Names.Add(group.Key) };
            foreach (var (l, i) in group)
            {
                float width = l.W / scale,
                    height = l.H / scale,
                    x = 3 + l.Number,
                    y = -5 + 2 * i;
                symbol.Frames.Add(
                    new BuildSymbolFrame
                    {
                        FrameNumber = l.Number,
                        Duration = 1,
                        X = x,
                        Y = y,
                        Width = width,
                        Height = height,
                        VertexStart = (uint)build.Vertices.Count,
                        VertexCount = 6,
                    }
                );
                build.Vertices.AddRange(Quad(x - width / 2, y - height / 2, width, height, l.Page, l.X, l.Y, l.W, l.H));
            }
            build.Symbols.Add(symbol);
        }
        var leg = build.Symbols[2];
        var first = leg.Frames[0];
        leg.Frames.Add(
            new BuildSymbolFrame
            {
                FrameNumber = 1,
                Duration = 1,
                X = first.X,
                Y = first.Y,
                Width = first.Width,
                Height = first.Height,
                VertexStart = first.VertexStart,
                VertexCount = first.VertexCount,
            }
        );
        return new RepackSource(build, files, files.Select(f => (BuildPagePixels?)BuildPagePixels.FromKtex(f)).ToList());
    }

    private static BuildVertex[] Quad(float left, float top, float w, float h, int page, int px, int py, int pw, int ph)
    {
        var (pageW, pageH) = PageSizes[page];
        float right = left + w,
            bottom = top + h,
            u0 = px / (float)pageW,
            u1 = (px + pw) / (float)pageW,
            v0 = 1 - py / (float)pageH,
            v1 = 1 - (py + ph) / (float)pageH;
        return
        [
            new(left, top, 0, u0, v0, page),
            new(right, top, 0, u1, v0, page),
            new(left, bottom, 0, u0, v1, page),
            new(right, top, 0, u1, v0, page),
            new(right, bottom, 0, u1, v1, page),
            new(left, bottom, 0, u0, v1, page),
        ];
    }

    internal static int MaxDiff(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return int.MaxValue;
        int max = 0;
        for (int i = 0; i < a.Length; i++)
            max = Math.Max(max, Math.Abs(a[i] - b[i]));
        return max;
    }

    internal static List<(float X, float Y)> Positions(BuildFile build, BuildSymbolFrame frame) =>
        build
            .Vertices.Skip((int)frame.VertexStart)
            .Take((int)frame.VertexCount)
            .Select(v => (MathF.Round(v.X, 2), MathF.Round(v.Y, 2)))
            .OrderBy(p => p.Item1)
            .ThenBy(p => p.Item2)
            .ToList();

    /// <summary>The page pixel rectangle the frame's quads address (exact for an opaque frame).</summary>
    internal static (int Page, int X, int Y, int W, int H) UvRect(
        BuildFile build,
        BuildSymbolFrame frame,
        IReadOnlyList<(int Width, int Height)> pageSizes
    )
    {
        var quads = build.Vertices.Skip((int)frame.VertexStart).Take((int)frame.VertexCount).ToList();
        int page = (int)quads[0].W;
        var (pw, ph) = pageSizes[page];
        float u0 = quads.Min(v => v.U),
            u1 = quads.Max(v => v.U),
            v0 = quads.Min(v => v.V),
            v1 = quads.Max(v => v.V);
        int x = (int)MathF.Round(u0 * pw),
            y = (int)MathF.Round((1 - v1) * ph);
        return (page, x, y, (int)MathF.Round(u1 * pw) - x, (int)MathF.Round((1 - v0) * ph) - y);
    }
}
