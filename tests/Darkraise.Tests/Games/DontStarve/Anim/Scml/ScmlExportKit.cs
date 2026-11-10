namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;

internal sealed record ScmlWant(
    uint Symbol,
    uint Frame,
    uint Layer,
    string? LayerName,
    float A,
    float B,
    float C,
    float D,
    float Tx,
    float Ty
);

internal sealed class PageSet(IReadOnlyList<BuildPagePixels> pages) : IAtlasPages
{
    public KtexLevel? Page(int index) =>
        (uint)index < (uint)pages.Count
            ? new KtexLevel(pages[index].Width, pages[index].Height, pages[index].Premultiplied)
            : null;
}

internal sealed class MapSource(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
{
    public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;

    public static MapSource Of(BuildFile build, IAtlasPages pages, object source)
    {
        var map = new Dictionary<uint, ResolvedSymbol>();
        foreach (var s in build.Symbols)
            map.TryAdd(s.NameHash, new ResolvedSymbol(build, s, pages, source));
        return new MapSource(map);
    }
}

/// <summary>
/// Build "fx" (128 x 64 page): arm #0 (16 x 16, pivot 3/-2) and #1, head, slab #0 (8 x 8, duration 3) and #5, flat #0 (width 0),
/// ghost (half transparent); build "swap" holds wing. The names table knows every symbol and the layers used by the tests but
/// not "mystery".
/// </summary>
internal sealed class ScmlExportKit
{
    public BuildFile Build { get; } = new() { Name = "fx" };
    public BuildFile Swap { get; } = new() { Name = "swap" };
    public List<BuildPagePixels> Pages { get; } = [BuildEditKit.BlankPage(128, 64)];
    public List<BuildPagePixels> SwapPages { get; } = [BuildEditKit.BlankPage(64, 64)];
    private readonly Dictionary<uint, string> known = [];

    public ScmlExportKit()
    {
        var arm = BuildEditKit.NewSymbol(Build, "arm");
        BuildEditKit.PutFrame(Build, Pages, arm, 0, 0, 0, 0, 16, 16, 1, x: 3, y: -2);
        BuildEditKit.PutFrame(Build, Pages, arm, 1, 0, 16, 0, 16, 16, 2);
        BuildEditKit.PutFrame(Build, Pages, BuildEditKit.NewSymbol(Build, "head"), 0, 0, 0, 32, 32, 16, 3);
        var slab = BuildEditKit.NewSymbol(Build, "slab");
        BuildEditKit.PutFrame(Build, Pages, slab, 0, 0, 40, 0, 8, 8, 4, duration: 3);
        BuildEditKit.PutFrame(Build, Pages, slab, 5, 0, 48, 0, 8, 8, 5);
        BuildEditKit.AddFrame(Build, BuildEditKit.NewSymbol(Build, "flat"), 0, 1, 0, 0, 0f, 8f, 1f);
        var ghost = BuildEditKit.NewSymbol(Build, "ghost");
        BuildEditKit.Fill(Pages[0], 64, 0, 8, 8, 100, 50, 25, 128);
        BuildEditKit.AddFrame(Build, ghost, 0, 1, 0, 0, 8, 8, 1f, new KitQuad(0, 128, 64, 64, 0, 8, 8));
        BuildEditKit.PutFrame(Swap, SwapPages, BuildEditKit.NewSymbol(Swap, "wing"), 0, 0, 0, 0, 8, 8, 6);
        foreach (
            string name in new[]
            {
                "arm",
                "head",
                "slab",
                "flat",
                "ghost",
                "wing",
                "front",
                "back",
                "limb1",
                "la",
                "lb",
                "lc",
                "ld",
                "ent",
                "e1",
                "e2",
                "e3",
            }
        )
            known[KleiHash.Of(name)] = name;
    }

    public AnimExportScene Scene(IReadOnlySet<uint>? hiddenSymbols = null, IReadOnlySet<uint>? hiddenLayers = null)
    {
        var map = new Dictionary<uint, ResolvedSymbol>();
        foreach (var s in Build.Symbols)
            map[s.NameHash] = new ResolvedSymbol(Build, s, new PageSet(Pages), "fx");
        foreach (var s in Swap.Symbols)
            map[s.NameHash] = new ResolvedSymbol(Swap, s, new PageSet(SwapPages), "swap");
        return new AnimExportScene(
            new MapSource(map),
            hiddenSymbols ?? new HashSet<uint>(),
            hiddenLayers ?? new HashSet<uint>(),
            null,
            h => known.GetValueOrDefault(h)
        );
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Tests call it on the kit beside Plan and Scene."
    )]
    public AnimFile Source(IEnumerable<Animation> variants)
    {
        var file = new AnimFile();
        file.Names.Add("ent");
        file.Animations.AddRange(variants);
        return file;
    }

    public ScmlExportPlan Plan(
        IReadOnlyList<Animation> variants,
        string stem = "herta",
        IReadOnlySet<uint>? hiddenSymbols = null
    ) => ScmlExport.Plan(Scene(hiddenSymbols), Build, variants, Source(variants), stem);

    public static Animation Variant(string name, AnimFacing facing, float rate, params AnimFrame[] frames)
    {
        var v = new Animation
        {
            Name = name,
            Facing = facing,
            BankHash = KleiHash.Of("ent"),
            FrameRate = rate,
        };
        v.Frames.AddRange(frames);
        return v;
    }

    public static AnimFrame Frame(params AnimElement[] elements) => AnimEditingKit.Frame(0, elements);

    public static AnimElement El(
        string symbol,
        string layer,
        uint frame,
        float tx = 0,
        float ty = 0,
        float a = 1,
        float b = 0,
        float c = 0,
        float d = 1
    ) => AnimEditingKit.El(symbol, tx, ty, layer, frame, a, b, c, d);

    public static AnimElement Matrix(string symbol, string layer, uint frame, AnimDecomposition d, float tx, float ty)
    {
        var (a, b, c, dd) = AnimMatrix.Compose(d);
        return El(symbol, layer, frame, tx, ty, a, b, c, dd);
    }

    /// <summary>
    /// The elements an export should keep, computed from the scene alone: hidden, unresolved, uncovered and degenerate elements are
    /// left out; a covered frame number is replaced by the covering frame's; a sheared element carries its shear-free matrix.
    /// </summary>
    public static List<ScmlWant> Wanted(
        AnimFrame frame,
        AnimExportScene scene,
        out int uncovered,
        out int degenerate,
        out int sheared
    )
    {
        uncovered = degenerate = sheared = 0;
        var list = new List<ScmlWant>();
        foreach (var el in frame.Elements)
        {
            if (scene.HiddenSymbols.Contains(el.SymbolHash) || scene.HiddenLayers.Contains(el.LayerHash))
                continue;
            var own = scene.Symbols.Resolve(el.SymbolHash) is { } resolved
                ? resolved.Symbol.Frames.FirstOrDefault(f => f.FrameNumber == el.SymbolFrame)
                    ?? resolved.Symbol.Frames.FirstOrDefault(f =>
                        f.FrameNumber <= el.SymbolFrame && el.SymbolFrame <= f.FrameNumber + Math.Max(f.Duration, 1u) - 1
                    )
                : null;
            if (own is null)
            {
                uncovered++;
                continue;
            }
            if (AnimMatrix.Decompose(el.A, el.B, el.C, el.D) is not { } d)
            {
                degenerate++;
                continue;
            }
            var (a, b, c, dd) = AnimMatrix.Compose(d with { SkewDegrees = 0 });
            bool isSheared =
                Math.Abs(a - el.A) > 1e-4f
                || Math.Abs(b - el.B) > 1e-4f
                || Math.Abs(c - el.C) > 1e-4f
                || Math.Abs(dd - el.D) > 1e-4f;
            if (isSheared)
                sheared++;
            list.Add(
                isSheared
                    ? new ScmlWant(
                        el.SymbolHash,
                        own.FrameNumber,
                        el.LayerHash,
                        scene.NameOf(el.LayerHash),
                        a,
                        b,
                        c,
                        dd,
                        el.Tx,
                        el.Ty
                    )
                    : new ScmlWant(
                        el.SymbolHash,
                        own.FrameNumber,
                        el.LayerHash,
                        scene.NameOf(el.LayerHash),
                        el.A,
                        el.B,
                        el.C,
                        el.D,
                        el.Tx,
                        el.Ty
                    )
            );
        }
        return list;
    }
}
