namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Formats;

public sealed class AnimCompositorTests
{
    private sealed class Pages(params KtexLevel?[] pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) => index < pages.Length ? pages[index] : null;
    }

    private sealed class Source(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    // One 4x4 opaque page of a single colour (premultiplied RGBA, top-down).
    internal static KtexLevel Solid(byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
            (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = (r, g, b, a);
        return new KtexLevel(4, 4, px);
    }

    // A build with one symbol whose frame 0 (duration 1) is a w x h quad centred on (0,0) covering the whole page.
    internal static (BuildFile Build, BuildSymbol Symbol) Quad(string name, float w, float h)
    {
        var build = new BuildFile { Name = name };
        var symbol = new BuildSymbol { NameHash = KleiHash.Of(name) };
        symbol.Frames.Add(
            new BuildSymbolFrame
            {
                FrameNumber = 0,
                Duration = 1,
                Width = w,
                Height = h,
                VertexStart = 0,
                VertexCount = 6,
            }
        );
        float l = -w / 2,
            t = -h / 2,
            r = w / 2,
            b = h / 2;
        build.Vertices.AddRange([
            new(l, t, 0, 0, 1, 0),
            new(r, t, 0, 1, 1, 0),
            new(l, b, 0, 0, 0, 0),
            new(r, t, 0, 1, 1, 0),
            new(r, b, 0, 1, 0, 0),
            new(l, b, 0, 0, 0, 0),
        ]);
        build.Symbols.Add(symbol);
        return (build, symbol);
    }

    internal static Animation OneFrame(params AnimElement[] elements)
    {
        var anim = new Animation { Name = "idle", FrameRate = 30 };
        var frame = new AnimFrame();
        frame.Elements.AddRange(elements);
        anim.Frames.Add(frame);
        return anim;
    }

    internal static AnimElement Element(string symbol, float tx = 0, float ty = 0, string layer = "layer", uint frame = 0) =>
        new(KleiHash.Of(symbol), frame, KleiHash.Of(layer), 1, 0, 0, 1, tx, ty, 0);

    private static Source Two(out uint red, out uint blue)
    {
        var (rb, rs) = Quad("red", 4, 4);
        var (bb, bs) = Quad("blue", 4, 4);
        red = rs.NameHash;
        blue = bs.NameHash;
        return new Source(
            new()
            {
                [red] = new ResolvedSymbol(rb, rs, new Pages(Solid(255, 0, 0)), "r"),
                [blue] = new ResolvedSymbol(bb, bs, new Pages(Solid(0, 0, 255)), "b"),
            }
        );
    }

    private static (byte B, byte G, byte R, byte A) At(AnimRender r, int x, int y)
    {
        int i = (y * r.Width + x) * 4;
        return (r.Bgra[i], r.Bgra[i + 1], r.Bgra[i + 2], r.Bgra[i + 3]);
    }

    [Fact]
    public void Element_zero_is_drawn_in_front()
    {
        var src = Two(out _, out _);
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("red"), Element("blue")),
                Symbols = src,
                Scale = 1,
            },
            default
        );
        Assert.Equal((4, 4), (r.Width, r.Height));
        Assert.Equal((2, 2), (r.OriginX, r.OriginY));
        Assert.Equal((0, 0, 255, 255), At(r, 1, 1));
    }

    [Fact]
    public void Matrix_translates_and_scale_multiplies()
    {
        var src = Two(out _, out _);
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("red", tx: 10, ty: -6)),
                Symbols = src,
                Scale = 2,
            },
            default
        );
        Assert.Equal((8, 8), (r.Width, r.Height));
        Assert.Equal((-16, 16), (r.OriginX, r.OriginY));
    }

    [Fact]
    public void Missing_symbol_draws_nothing_and_is_reported()
    {
        var src = Two(out _, out _);
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("nope"), Element("red")),
                Symbols = src,
                Scale = 1,
            },
            default
        );
        Assert.Single(r.Misses);
        Assert.Equal(AnimMissKind.SymbolAbsent, r.Misses[0].Kind);
        Assert.Equal((0, 0, 255, 255), At(r, 1, 1));
    }

    [Fact]
    public void Uncovered_frame_and_undecodable_page_are_reported()
    {
        var (b, s) = Quad("red", 4, 4);
        var src = new Source(new() { [s.NameHash] = new ResolvedSymbol(b, s, new Pages(), "x") });
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("red"), Element("red", frame: 5)),
                Symbols = src,
                Scale = 1,
            },
            default
        );
        Assert.Contains(r.Misses, m => m.Kind == AnimMissKind.PageUndecodable && m.Element == 0);
        Assert.Contains(r.Misses, m => m.Kind == AnimMissKind.FrameUncovered && m.Element == 1);
    }

    [Fact]
    public void Hidden_layer_draws_nothing_and_leaves_no_pick()
    {
        var src = Two(out _, out _);
        var input = new AnimRenderInput
        {
            Animation = OneFrame(Element("red", layer: "front"), Element("blue", layer: "back")),
            Symbols = src,
            Scale = 1,
            HiddenLayers = new HashSet<uint> { KleiHash.Of("front") },
            WantPick = true,
        };
        var r = AnimCompositor.Compose(input, default);
        Assert.Equal((255, 0, 0, 255), At(r, 1, 1));
        Assert.Equal(2, r.Pick![1 * r.Width + 1]);
    }

    [Fact]
    public void Pick_names_the_front_most_element()
    {
        var src = Two(out _, out _);
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("red"), Element("blue")),
                Symbols = src,
                Scale = 1,
                WantPick = true,
            },
            default
        );
        Assert.Equal(1, r.Pick![2 * r.Width + 2]);
        Assert.Null(
            AnimCompositor
                .Compose(
                    new AnimRenderInput
                    {
                        Animation = OneFrame(Element("red")),
                        Symbols = src,
                        Scale = 1,
                    },
                    default
                )
                .Pick
        );
    }

    [Fact]
    public void Half_transparent_front_blends_source_over()
    {
        var (rb, rs) = Quad("red", 4, 4);
        var (gb, gs) = Quad("glass", 4, 4);
        var src = new Source(
            new()
            {
                [rs.NameHash] = new ResolvedSymbol(rb, rs, new Pages(Solid(255, 0, 0)), "r"),
                [gs.NameHash] = new ResolvedSymbol(gb, gs, new Pages(Solid(0, 128, 0, 128)), "g"),
            }
        );
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("glass"), Element("red")),
                Symbols = src,
                Scale = 1,
            },
            default
        );
        var (b, g, red, a) = At(r, 1, 1);
        Assert.Equal(255, a);
        Assert.InRange(g, 127, 129);
        Assert.InRange(red, 126, 128);
        Assert.Equal(0, b);
    }

    [Fact]
    public void Colour_is_clamped_to_alpha_like_the_reference_shader()
    {
        var (b, s) = Quad("bad", 4, 4);
        var src = new Source(new() { [s.NameHash] = new ResolvedSymbol(b, s, new Pages(Solid(255, 255, 255, 64)), "x") });
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(Element("bad")),
                Symbols = src,
                Scale = 1,
            },
            default
        );
        var px = At(r, 1, 1);
        Assert.True(px.R <= px.A && px.G <= px.A && px.B <= px.A);
    }

    [Fact]
    public void Bounds_match_the_composed_size_without_rasterising()
    {
        var src = Two(out _, out _);
        var input = new AnimRenderInput
        {
            Animation = OneFrame(Element("red", tx: 3), Element("blue", ty: 5)),
            Symbols = src,
            Scale = 1.5f,
        };
        var bounds = AnimCompositor.Bounds(input);
        var r = AnimCompositor.Compose(input, default);
        Assert.Equal((r.Width, r.Height), (bounds.Width, bounds.Height));
        Assert.Equal((-bounds.Left, -bounds.Top), (r.OriginX, r.OriginY));
    }

    [Fact]
    public void BoundsF_is_the_unrounded_extent_of_the_same_triangles_and_honours_hide_sets()
    {
        var src = Two(out _, out _);
        AnimRenderInput Input(
            float scale,
            string symbol = "red",
            string layer = "front",
            uint[]? hiddenSymbols = null,
            uint[]? hiddenLayers = null
        ) =>
            new()
            {
                Animation = OneFrame(Element(symbol, tx: 10.3f, ty: -6.6f, layer: layer)),
                Symbols = src,
                Scale = scale,
                HiddenSymbols = new HashSet<uint>(hiddenSymbols ?? []),
                HiddenLayers = new HashSet<uint>(hiddenLayers ?? []),
            };
        static void Near(float expected, float actual) =>
            Assert.True(MathF.Abs(expected - actual) <= 1e-3f, $"expected {expected}, got {actual}");

        var f = AnimCompositor.BoundsF(Input(1));
        Near(8.3f, f.Left);
        Near(-8.6f, f.Top);
        Near(12.3f, f.Right);
        Near(-4.6f, f.Bottom);
        Assert.False(f.IsEmpty);
        Assert.Equal(new AnimBounds(8, -9, 13, -4), AnimCompositor.Bounds(Input(1)));

        var doubled = AnimCompositor.BoundsF(Input(2));
        Near(16.6f, doubled.Left);
        Near(24.6f, doubled.Right);

        Assert.True(AnimCompositor.BoundsF(Input(1, hiddenSymbols: [KleiHash.Of("red")])).IsEmpty);
        Assert.True(AnimCompositor.BoundsF(Input(1, hiddenLayers: [KleiHash.Of("front")])).IsEmpty);
        Assert.True(AnimCompositor.BoundsF(Input(1, symbol: "nope")).IsEmpty);
    }

    [Fact]
    public void Banded_output_equals_single_threaded()
    {
        var src = Two(out _, out _);
        var anim = OneFrame(Element("red", tx: 1.3f, ty: 0.7f), Element("blue", tx: -2.1f, ty: 1.9f));
        var one = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = anim,
                Symbols = src,
                Scale = 3.3f,
                WantPick = true,
            },
            default
        );
        var many = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = anim,
                Symbols = src,
                Scale = 3.3f,
                WantPick = true,
                Bands = 5,
            },
            default
        );
        Assert.Equal(one.Bgra, many.Bgra);
        Assert.Equal(one.Pick, many.Pick);
    }

    [Fact]
    public void Triangles_sharing_a_quad_diagonal_never_both_cover_a_pixel()
    {
        // A pixel blended by both triangles of the quad shows alpha 100 + 100 · 155 / 255 ≈ 161 instead of 100.
        var (build, symbol) = Quad("glass", 24, 24);
        var src = new Source(
            new() { [symbol.NameHash] = new ResolvedSymbol(build, symbol, new Pages(Solid(50, 0, 0, 100)), "g") }
        );
        var random = new Random(20261105);
        float Tenths(int range) => random.Next(-range, range + 1) / 10f;

        for (int i = 0; i < 200; i++)
        {
            float a,
                b,
                c,
                d;
            do (a, b, c, d) = (Tenths(20), Tenths(20), Tenths(20), Tenths(20));
            while (MathF.Abs(a * d - b * c) < 0.2f);
            float tx = Tenths(100) + 0.05f,
                ty = Tenths(100) + 0.05f;
            var r = AnimCompositor.Compose(
                new AnimRenderInput
                {
                    Animation = OneFrame(new AnimElement(symbol.NameHash, 0, KleiHash.Of("layer"), a, b, c, d, tx, ty, 0)),
                    Symbols = src,
                    Scale = 1,
                },
                default
            );
            for (int p = 3; p < r.Bgra.Length; p += 4)
                Assert.True(r.Bgra[p] <= 101, $"matrix {i} ({a}, {b}, {c}, {d}, {tx}, {ty}) pixel {p / 4}: alpha {r.Bgra[p]}");
        }
    }

    [Fact]
    public void Empty_frame_composes_to_empty()
    {
        var r = AnimCompositor.Compose(
            new AnimRenderInput
            {
                Animation = OneFrame(),
                Symbols = Two(out _, out _),
                Scale = 1,
            },
            default
        );
        Assert.Same(AnimRender.Empty, r);
    }
}
