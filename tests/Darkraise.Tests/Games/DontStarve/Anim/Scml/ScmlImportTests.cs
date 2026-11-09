namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

public sealed class ScmlImportTests
{
    private static readonly byte[] Red = [255, 0, 0, 255];
    private static readonly byte[] Green = [0, 255, 0, 255];
    private static readonly byte[] Blue = [0, 0, 255, 255];
    private static readonly byte[] White = [255, 255, 255, 255];

    private static Dictionary<string, byte[]> SolidImages() =>
        new()
        {
            ["a/a-0.png"] = SolidPng(20, 10, 255, 0, 0),
            ["a/a-1.png"] = SolidPng(20, 10, 0, 255, 0),
            ["b/b-0.png"] = SolidPng(16, 16, 0, 0, 255),
            ["b/b-5.png"] = SolidPng(8, 8, 255, 255, 255),
        };

    private static void AssertSolid(ScmlImportResult result, string symbol, uint number, int width, int height, byte[] rgba)
    {
        var pages = result.Pages.Select(p => (BuildPagePixels?)BuildPagePixels.FromKtex(p)).ToList();
        var frame = result
            .Build.Symbols.Single(s => s.NameHash == KleiHash.Of(symbol))
            .Frames.Single(f => f.FrameNumber == number);
        var image = BuildFrameImage.Extract(result.Build, frame, pages, 1f);
        Assert.Equal((width, height), (image.Width, image.Height));
        for (int i = 0; i < image.Premultiplied.Length; i++)
            Assert.True(
                Math.Abs(image.Premultiplied[i] - rgba[i % 4]) <= 2,
                $"{symbol}-{number} byte {i}: {image.Premultiplied[i]}"
            );
    }

    private static ScmlProject WithAnimationName(ScmlProject p, string name) =>
        p with
        {
            Entities = [p.Entities[0] with { Animations = [p.Entities[0].Animations[0] with { Name = name }] }],
        };

    private static ScmlProject WithTimelineName(ScmlProject p, string name) =>
        p with
        {
            Entities =
            [
                p.Entities[0] with
                {
                    Animations =
                    [
                        p.Entities[0].Animations[0] with
                        {
                            Timelines = [p.Entities[0].Animations[0].Timelines[0] with { Name = name }],
                        },
                    ],
                },
            ],
        };

    private static ScmlProject WithEntityName(ScmlProject p, string name) =>
        p with
        {
            Entities = [p.Entities[0] with { Name = name }],
        };

    private static ScmlProject WithFolderName(ScmlProject p, string name) =>
        p with
        {
            Folders = [p.Folders[0] with { Name = name }, .. p.Folders.Skip(1)],
        };

    private static ScmlProject WithFirstFileName(ScmlProject p, string name) =>
        p with
        {
            Folders =
            [
                p.Folders[0] with
                {
                    Files = [p.Folders[0].Files[0] with { Name = name }, .. p.Folders[0].Files.Skip(1)],
                },
                .. p.Folders.Skip(1),
            ],
        };

    [Fact]
    public void Compile_PlacesEveryFileAndThePagesDecodeToTheSourcePixels()
    {
        var result = Compile(OneAnimation(), SolidImages());

        Assert.Equal("herta", result.Build.Name);
        // scml.exe packs these four images on two pages too (32 x 32 and 32 x 16).
        Assert.Equal(new[] { "atlas-0.tex", "atlas-1.tex" }, result.Build.AtlasNames.ToArray());
        Assert.Equal(2, result.Pages.Count);
        Assert.All(result.Pages, page => Assert.Equal(KtexPixelFormat.Dxt5, page.Format));
        var animation = Assert.Single(result.Anim.Animations);
        Assert.Equal("idle", animation.Name);
        Assert.Equal(4, animation.Frames.Count);

        Assert.Equal(
            new[] { KleiHash.Of("a"), KleiHash.Of("b") }.Order().ToArray(),
            result.Build.Symbols.Select(s => s.NameHash).ToArray()
        );
        var b = result.Build.Symbols.Single(s => s.NameHash == KleiHash.Of("b")).Frames.OrderBy(f => f.FrameNumber).ToList();
        Assert.Equal(new uint[] { 0, 5 }, b.Select(f => f.FrameNumber).ToArray());
        Assert.All(b, f => Assert.Equal(1u, f.Duration));
        Assert.Equal((4f, 4f, 16f, 16f), (b[0].X, b[0].Y, b[0].Width, b[0].Height));
        Assert.Equal((0f, 0f, 8f, 8f), (b[1].X, b[1].Y, b[1].Width, b[1].Height));

        AssertSolid(result, "a", 0, 20, 10, Red);
        AssertSolid(result, "a", 1, 20, 10, Green);
        AssertSolid(result, "b", 0, 16, 16, Blue);
        AssertSolid(result, "b", 5, 8, 8, White);
    }

    [Fact]
    public void Compile_RefusesImagesPastTheCombinedDecodedCap_NamingTheFile()
    {
        // SolidImages decode to 20x10, 20x10, 16x16 and 8x8 RGBA: 2,880 bytes together.
        ScmlImportResult Run(long cap) =>
            ScmlImport.Compile(
                OneAnimation(),
                "herta.scml",
                path => SolidImages().TryGetValue(path, out var bytes) ? bytes : null,
                null,
                new ScmlImportOptions(MaxDecodedImageBytes: cap),
                CancellationToken.None
            );

        Assert.Equal(2, Run(2880).Pages.Count);
        var ex = Assert.Throws<ScmlFormatException>(() => Run(2879));
        Assert.Matches(
            @"^Image '[^']+\.png' in herta\.scml could not be read: the project's images take more than 2,879 bytes decoded\.$",
            ex.Message
        );
        Assert.Equal(512L << 20, new ScmlImportOptions().MaxDecodedImageBytes);
    }

    [Fact]
    public void Compile_PacksFilesWithOneBaseNameAsOneImageAndWarns()
    {
        var folders = new[]
        {
            Folder(0, "face", SFile(0, "face/a.png", 10, 10)),
            Folder(1, "hair", SFile(0, "hair/a.png", 10, 10)),
        };
        var project = Project(
            folders,
            Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))))
        );
        var images = new Dictionary<string, byte[]>
        {
            ["face/a.png"] = SolidPng(10, 10, 255, 0, 0),
            ["hair/a.png"] = SolidPng(10, 10, 0, 255, 0),
        };

        var result = Compile(project, images);

        Assert.Contains("face/a.png and hair/a.png share a file name; Klei's compiler uses one image for both.", result.Warnings);
        AssertSolid(result, "face", 0, 10, 10, Red);
        AssertSolid(result, "hair", 0, 10, 10, Red);
        var uv = result
            .Build.Symbols.Select(s =>
                result
                    .Build.Vertices.Skip((int)s.Frames[0].VertexStart)
                    .Take((int)s.Frames[0].VertexCount)
                    .Select(v => (v.U, v.V, v.W))
                    .ToList()
            )
            .ToList();
        Assert.Equal(uv[0], uv[1]);
    }

    [Fact]
    public void Compile_UsesTheScmlSizeWhenThePngDiffers()
    {
        var project = Project(
            [Folder(0, "face", SFile(0, "face/face-3.png", 116, 92))],
            Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))))
        );
        var images = new Dictionary<string, byte[]> { ["face/face-3.png"] = SolidPng(120, 90, 255, 0, 0) };

        var result = Compile(project, images);

        Assert.Contains(
            "face/face-3.png is 120 × 90 but herta.scml says 116 × 92; the frame uses the SCML's size.",
            result.Warnings
        );
        var frame = result.Build.Symbols.Single().Frames.Single();
        Assert.Equal((116f, 92f), (frame.Width, frame.Height));
        var verts = result.Build.Vertices.Skip((int)frame.VertexStart).Take((int)frame.VertexCount).ToList();
        Assert.Equal(frame.X - 58.0, verts.Min(v => (double)v.X), 3);
        Assert.Equal(frame.X - 58.0 + 120, verts.Max(v => (double)v.X), 3);
        Assert.Equal(frame.Y - 46.0, verts.Min(v => (double)v.Y), 3);
        Assert.Equal(frame.Y - 46.0 + 90, verts.Max(v => (double)v.Y), 3);
    }

    [Fact]
    public void Compile_ComposeOnlyKeepsTheGeometryAndDropsThePages()
    {
        var full = Compile(OneAnimation(), SolidImages());
        var compose = Compile(OneAnimation(), SolidImages(), composeOnly: true);

        Assert.Empty(compose.Pages);
        Assert.Equal(full.Build.AtlasNames.ToArray(), compose.Build.AtlasNames.ToArray());
        Assert.Equal(full.Build.Vertices, compose.Build.Vertices);
        Assert.Equal(
            full.Build.Symbols.SelectMany(s =>
                    s.Frames.Select(f =>
                        (s.NameHash, f.FrameNumber, f.Duration, f.X, f.Y, f.Width, f.Height, f.VertexStart, f.VertexCount)
                    )
                )
                .ToArray(),
            compose
                .Build.Symbols.SelectMany(s =>
                    s.Frames.Select(f =>
                        (s.NameHash, f.FrameNumber, f.Duration, f.X, f.Y, f.Width, f.Height, f.VertexStart, f.VertexCount)
                    )
                )
                .ToArray()
        );
    }

    [Fact]
    public void Compile_ComposeOnlyNamesEveryPageItWouldPack()
    {
        var folders = new[]
        {
            Folder(0, "x", SFile(0, "x/x-0.png", 1500, 1500)),
            Folder(1, "y", SFile(0, "y/y-0.png", 1500, 1500)),
            Folder(2, "z", SFile(0, "z/z-0.png", 1500, 1500)),
        };
        var project = Project(
            folders,
            Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))))
        );
        var blank = SolidPng(1500, 1500, 0, 0, 0, 0);
        var images = folders.SelectMany(f => f.Files).ToDictionary(f => f.Name, _ => blank);

        var result = Compile(project, images, composeOnly: true);

        Assert.Equal(new[] { "atlas-0.tex", "atlas-1.tex", "atlas-2.tex" }, result.Build.AtlasNames.ToArray());
        Assert.Empty(result.Pages);
    }

    [Fact]
    public void Compile_ComposeOnlyAcceptsAnImagePastTheAtlasLimit()
    {
        var folders = new[] { Folder(0, "x", SFile(0, "x/x-0.png", 117, 2424)) };
        var project = Project(
            folders,
            Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "l", TKey(0, 0, Obj(0, 0)))))
        );
        var images = new Dictionary<string, byte[]> { ["x/x-0.png"] = SolidPng(117, 2424, 0, 0, 0, 0) };

        var result = Compile(project, images, composeOnly: true);

        Assert.Empty(result.Pages);
        var frame = Assert.Single(Assert.Single(result.Build.Symbols).Frames);
        Assert.Equal((117u, 2424u), ((uint)frame.Width, (uint)frame.Height));
        Assert.StartsWith("Image 'x/x-0.png' in ", Refusal(() => Compile(project, images)));
    }

    [Fact]
    public void Compile_RefusesWhatKleiRefuses()
    {
        var project = OneAnimation();

        var missing = SolidImages();
        missing.Remove("b/b-5.png");
        Assert.Equal("Missing image 'b/b-5.png' referenced by herta.scml.", Refusal(() => Compile(project, missing)));

        foreach (
            string path in new[] { "../outside.png", "a/../../outside.png", "/outside.png", "C:/outside.png", @"..\outside.png" }
        )
        {
            var escaping = WithFirstFileName(project, path);
            var images = ImagesFor(escaping);
            Assert.Equal(
                $"Image path '{path}' in herta.scml leaves the project folder.",
                Refusal(() => Compile(escaping, images))
            );
        }

        var jpg = WithFirstFileName(project, "a/a-0.jpg");
        Assert.Equal(
            "herta.scml names a/a-0.jpg; Klei's compiler reads only PNG images.",
            Refusal(() => Compile(jpg, ImagesFor(jpg)))
        );

        const string noAnimation =
            "herta.scml has no animation longer than 25 ms with a timeline; Klei's compiler writes no zip for it.";
        var noEntity = Project(StandardFolders());
        Assert.Equal(noAnimation, Refusal(() => Compile(noEntity, SolidImages())));
        var brief = OneAnimation(length: 25);
        Assert.Equal(noAnimation, Refusal(() => Compile(brief, SolidImages())));
        var withoutImage = SolidImages();
        withoutImage.Remove("b/b-5.png");
        Assert.Equal("Missing image 'b/b-5.png' referenced by herta.scml.", Refusal(() => Compile(brief, withoutImage)));

        var rows = new (ScmlProject Project, string Kind)[]
        {
            (WithAnimationName(project, "прыжок"), "an animation"),
            (WithFolderName(project, "прыжок"), "a symbol"),
            (WithTimelineName(project, "прыжок"), "a layer"),
            (WithEntityName(project, "прыжок"), "an entity"),
        };
        foreach (var (row, kind) in rows)
            Assert.Equal(
                $"herta.scml names {kind} 'прыжок'; Klei's compiler accepts only ASCII names.",
                Refusal(() => Compile(row, ImagesFor(row)))
            );
    }

    [Fact]
    public void ImagePathRefusal_IsLexicalAndAllowsDotDotThatStaysInside()
    {
        Assert.Null(ScmlImport.ImagePathRefusal("herta.scml", "a/../b.png"));
        Assert.Null(ScmlImport.ImagePathRefusal("herta.scml", "face/face-3.png"));
        Assert.Null(ScmlImport.ImagePathRefusal("herta.scml", "./a.png"));
        foreach (
            string path in new[]
            {
                "../x.png",
                "a/../../x.png",
                "/x.png",
                "C:/x.png",
                @"C:\x.png",
                @"..\x.png",
                @"\\server\share\x.png",
            }
        )
            Assert.Equal(
                $"Image path '{path}' in herta.scml leaves the project folder.",
                ScmlImport.ImagePathRefusal("herta.scml", path)
            );
    }

    [Fact]
    public void Compile_RefusesProjectsOverTheFrameAndElementCaps()
    {
        var frames = OneAnimation(length: 2_600_000);
        string frameMessage = Refusal(() => Compile(frames, ImagesFor(frames)));
        Assert.StartsWith("herta.scml has ", frameMessage);
        Assert.EndsWith("frames; the most a project may have is 100,000.", frameMessage);

        var lines = Enumerable.Range(0, 4001).Select(i => Line(i, "t" + i, TKey(0, 0, Obj(0, 0)))).ToArray();
        var elements = Single(Clip(0, "wide", 25_000, true, [MKey(0, 0)], lines));
        string elementMessage = Refusal(() => Compile(elements, ImagesFor(elements)));
        Assert.StartsWith("herta.scml would make ", elementMessage);
        Assert.EndsWith("elements; the most a project may have is 4,000,000.", elementMessage);
    }

    private const string Skeleton = """
        <spriter_data scml_version="1.0" generator="BrashMonkey Spriter" generator_version="b5">
          <folder id="0" name="a"><file id="0" name="a/a-0.png" width="4" height="4"/></folder>
          <entity id="0" name="e"><animation id="0" name="idle" length="100">
            <mainline><key id="0" time="0"/></mainline>
            <timeline id="0" name="l"><key id="0" spin="1"><object folder="0" file="0"/></key></timeline>
          </animation></entity>
        </spriter_data>
        """;

    private static ScmlProject Read(string xml) => ScmlReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "herta.scml");

    [Fact]
    public void ReaderRefusals_ReachTheCallerBeforeAnyImportWork()
    {
        const string dtd = """
            <?xml version="1.0"?>
            <!DOCTYPE spriter_data [<!ENTITY e SYSTEM "file:///nonexistent">]>
            <spriter_data scml_version="1.0" generator="BrashMonkey Spriter" generator_version="b5">&e;</spriter_data>
            """;
        Assert.Equal("herta.scml uses a DTD, which is not allowed.", Refusal(() => Read(dtd)));

        Assert.Equal(
            "herta.scml is larger than 64 MB.",
            Refusal(() => ScmlReader.Read(new SparseStream(ScmlReader.MaxBytes + 1), "herta.scml"))
        );

        // Spriter omits time on a first key, so only a later key without one is malformed.
        string noTime = Skeleton.Replace(
            """<mainline><key id="0" time="0"/>""",
            """<mainline><key id="0" time="0"/><key id="1"/>"""
        );
        Assert.NotEqual(Skeleton, noTime);
        string message = Refusal(() => Read(noTime));
        Assert.StartsWith("herta.scml line ", message);
        Assert.EndsWith("the key has no time.", message);
    }

    [Fact]
    public void Compile_StopsWhenCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            ScmlImport.Compile(
                OneAnimation(),
                "herta.scml",
                p => SolidImages().GetValueOrDefault(p),
                null,
                new ScmlImportOptions(),
                cts.Token
            )
        );
    }
}
