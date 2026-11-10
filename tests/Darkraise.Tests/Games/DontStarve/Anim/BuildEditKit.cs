namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

/// <summary>One quad of a synthetic frame: a page rectangle drawn at an offset (on-screen units) from the image's top-left.</summary>
internal readonly record struct KitQuad(
    int Page,
    int PageWidth,
    int PageHeight,
    int PageX,
    int PageY,
    int Width,
    int Height,
    float OffsetX = 0,
    float OffsetY = 0
);

internal static class BuildEditKit
{
    /// <summary>Opaque, position-dependent premultiplied pixels; two seeds never give the same bytes.</summary>
    public static byte[] Pattern(int w, int h, int seed)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            px[i] = (byte)((x * 7 + seed * 13) & 255);
            px[i + 1] = (byte)((y * 11 + seed * 17) & 255);
            px[i + 2] = (byte)(((x ^ y) * 5 + seed) & 255);
            px[i + 3] = 255;
        }
        return px;
    }

    public static BuildPagePixels BlankPage(int w, int h) => new(w, h, new byte[w * h * 4]);

    public static void Paste(BuildPagePixels page, int x, int y, byte[] rgba, int w, int h)
    {
        for (int row = 0; row < h; row++)
            Array.Copy(rgba, row * w * 4, page.Premultiplied, ((y + row) * page.Width + x) * 4, w * 4);
    }

    public static void Fill(BuildPagePixels page, int x, int y, int w, int h, byte r, byte g, byte b, byte a)
    {
        for (int yy = y; yy < y + h; yy++)
        for (int xx = x; xx < x + w; xx++)
        {
            int i = (yy * page.Width + xx) * 4;
            (page.Premultiplied[i], page.Premultiplied[i + 1], page.Premultiplied[i + 2], page.Premultiplied[i + 3]) = (
                r,
                g,
                b,
                a
            );
        }
    }

    public static byte[] Rect(BuildPagePixels page, int x, int y, int w, int h)
    {
        var o = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
            Array.Copy(page.Premultiplied, ((y + row) * page.Width + x) * 4, o, row * w * 4, w * 4);
        return o;
    }

    public static BuildSymbol NewSymbol(BuildFile build, string name)
    {
        var symbol = new BuildSymbol { NameHash = build.Names.Add(name) };
        build.Symbols.Add(symbol);
        return symbol;
    }

    /// <summary>
    /// Appends a frame whose quads are laid out the way BuildVertexBuilder.ForFrame lays them out: positions in
    /// on-screen units (page pixels divided by <paramref name="scale"/>), the frame centred on (x, y).
    /// </summary>
    public static BuildSymbolFrame AddFrame(
        BuildFile build,
        BuildSymbol symbol,
        uint number,
        uint duration,
        float x,
        float y,
        float width,
        float height,
        float scale,
        params KitQuad[] quads
    )
    {
        var frame = new BuildSymbolFrame
        {
            FrameNumber = number,
            Duration = duration,
            X = x,
            Y = y,
            Width = width,
            Height = height,
            VertexStart = (uint)build.Vertices.Count,
            VertexCount = (uint)(quads.Length * 6),
        };
        double xoff = x - width / 2.0,
            yoff = y - height / 2.0;
        foreach (var q in quads)
        {
            double left = xoff + q.OffsetX,
                top = yoff + q.OffsetY,
                right = left + q.Width / (double)scale,
                bottom = top + q.Height / (double)scale;
            float umin = (float)(q.PageX / (double)q.PageWidth),
                umax = (float)((q.PageX + q.Width) / (double)q.PageWidth),
                vtop = (float)(1 - q.PageY / (double)q.PageHeight),
                vbottom = (float)(1 - (q.PageY + q.Height) / (double)q.PageHeight);
            float page = q.Page;
            build.Vertices.Add(new BuildVertex((float)left, (float)top, 0, umin, vtop, page));
            build.Vertices.Add(new BuildVertex((float)right, (float)top, 0, umax, vtop, page));
            build.Vertices.Add(new BuildVertex((float)left, (float)bottom, 0, umin, vbottom, page));
            build.Vertices.Add(new BuildVertex((float)right, (float)top, 0, umax, vtop, page));
            build.Vertices.Add(new BuildVertex((float)right, (float)bottom, 0, umax, vbottom, page));
            build.Vertices.Add(new BuildVertex((float)left, (float)bottom, 0, umin, vbottom, page));
        }
        symbol.Frames.Add(frame);
        return frame;
    }

    /// <summary>A one-quad frame that covers its whole image, with <see cref="Pattern"/> pixels pasted into the page.</summary>
    public static BuildSymbolFrame PutFrame(
        BuildFile build,
        IReadOnlyList<BuildPagePixels> pages,
        BuildSymbol symbol,
        uint number,
        int page,
        int px,
        int py,
        int pw,
        int ph,
        int seed,
        float scale = 1f,
        uint duration = 1,
        float x = 0,
        float y = 0
    )
    {
        Paste(pages[page], px, py, Pattern(pw, ph, seed), pw, ph);
        return AddFrame(
            build,
            symbol,
            number,
            duration,
            x,
            y,
            pw / scale,
            ph / scale,
            scale,
            new KitQuad(page, pages[page].Width, pages[page].Height, px, py, pw, ph)
        );
    }

    /// <summary>The compositor's render of one frame of one symbol at identity.</summary>
    public static AnimRender RenderFrame(
        BuildFile build,
        IReadOnlyList<BuildPagePixels?> pages,
        string symbolName,
        uint frameNumber = 0
    )
    {
        var symbol = build.Symbols.Single(s => s.NameHash == KleiHash.Of(symbolName));
        var source = new OneSource(new ResolvedSymbol(build, symbol, new PagesAdapter(pages), "kit"));
        return AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = AnimCompositorTests.OneFrame(AnimCompositorTests.Element(symbolName, frame: frameNumber)),
                Symbols = source,
                Scale = 1f,
            },
            default
        );
    }

    public static FramePixels Image(int w, int h, int seed) => new(w, h, Pattern(w, h, seed));

    /// <summary>
    /// A 64 x 64 page holding symbols arm (frames 0 and 1, 16 x 16 at (0,0) and (16,0)) and head (frame 0, 32 x 16 at
    /// (0,32)). Arm frame 0 has its pivot at (3, -2). The symbols are in insertion order, not hash order.
    /// </summary>
    internal sealed class Rig
    {
        public BuildFile Build { get; } = new() { Name = "rig" };
        public List<BuildPagePixels> Pages { get; } = [BlankPage(64, 64)];
        public BuildSymbol Arm { get; }
        public BuildSymbol Head { get; }
        public BuildSymbolFrame Arm0 { get; }
        public BuildSymbolFrame Arm1 { get; }
        public BuildSymbolFrame Head0 { get; }

        public Rig()
        {
            Arm = NewSymbol(Build, "arm");
            Head = NewSymbol(Build, "head");
            Arm0 = PutFrame(Build, Pages, Arm, 0, 0, 0, 0, 16, 16, 1, x: 3, y: -2);
            Arm1 = PutFrame(Build, Pages, Arm, 1, 0, 16, 0, 16, 16, 2);
            Head0 = PutFrame(Build, Pages, Head, 0, 0, 0, 32, 32, 16, 3);
        }

        public int IndexOf(BuildSymbol symbol) => Build.Symbols.IndexOf(symbol);

        public byte[] BuildBytes() => BuildBinary.Write(Build);

        public byte[] PageBytes(int page = 0) => (byte[])Pages[page].Premultiplied.Clone();
    }

    /// <summary>A 32 x 32 page completely covered by the four 16 x 16 frames of the symbol "tile".</summary>
    public static (BuildFile Build, List<BuildPagePixels> Pages) FullPage()
    {
        var build = new BuildFile { Name = "full" };
        List<BuildPagePixels> pages = [BlankPage(32, 32)];
        var tile = NewSymbol(build, "tile");
        for (int i = 0; i < 4; i++)
            PutFrame(build, pages, tile, (uint)i, 0, i % 2 * 16, i / 2 * 16, 16, 16, i + 1);
        return (build, pages);
    }

    private sealed class PagesAdapter(IReadOnlyList<BuildPagePixels?> pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) =>
            index >= 0 && index < pages.Count && pages[index] is { } p ? new KtexLevel(p.Width, p.Height, p.Premultiplied) : null;
    }

    private sealed class OneSource(ResolvedSymbol resolved) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => symbolHash == resolved.Symbol.NameHash ? resolved : null;
    }
}
