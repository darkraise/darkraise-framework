namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Codecs = Darkraise.Imaging.Codecs;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Render;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;

public class ScmlUpdateTests
{
    private sealed class PageAdapter(IReadOnlyList<BuildPagePixels> pages) : IAtlasPages
    {
        public KtexLevel? Page(int index) =>
            index >= 0 && index < pages.Count
                ? new KtexLevel(pages[index].Width, pages[index].Height, pages[index].Premultiplied)
                : null;
    }

    private sealed class MapSource(Dictionary<uint, ResolvedSymbol> map) : IAnimSymbolSource
    {
        public ResolvedSymbol? Resolve(uint symbolHash) => map.TryGetValue(symbolHash, out var r) ? r : null;
    }

    private static readonly Lazy<ScmlExportPlan> BaselinePlan = new(BuildBaseline);

    // A real export of symbol "arm" (frames 0 and 1) in bank "rig": the only way to hold a real ScmlRecord in a test.
    internal static ScmlExportPlan Baseline() => BaselinePlan.Value;

    private static ScmlExportPlan BuildBaseline()
    {
        var build = new BuildFile { Name = "fx" };
        var pages = new List<BuildPagePixels> { BuildEditKit.BlankPage(128, 64) };
        var arm = BuildEditKit.NewSymbol(build, "arm");
        BuildEditKit.PutFrame(build, pages, arm, 0, 0, 0, 0, 16, 16, 1, x: 3, y: -2);
        BuildEditKit.PutFrame(build, pages, arm, 1, 0, 16, 0, 16, 16, 2);
        var map = new Dictionary<uint, ResolvedSymbol>();
        foreach (var s in build.Symbols)
            map[s.NameHash] = new ResolvedSymbol(build, s, new PageAdapter(pages), "fx");
        var known = new Dictionary<uint, string>
        {
            [KleiHash.Of("arm")] = "arm",
            [KleiHash.Of("limb")] = "limb",
            [KleiHash.Of("rig")] = "rig",
        };
        var scene = new AnimExportScene(
            new MapSource(map),
            new HashSet<uint>(),
            new HashSet<uint>(),
            null,
            h => known.GetValueOrDefault(h)
        );
        var idle = new Animation
        {
            Name = "idle",
            Facing = (AnimFacing)255,
            BankHash = KleiHash.Of("rig"),
            FrameRate = 40,
        };
        idle.Frames.Add(AnimEditingKit.Frame(0, AnimEditingKit.El("arm", 6.3f, -8.7f, "limb", 0)));
        idle.Frames.Add(AnimEditingKit.Frame(0, AnimEditingKit.El("arm", 6.3f, -8.7f, "limb", 1)));
        return ScmlExport.Plan(scene, build, [idle], new AnimFile(), "rig");
    }

    internal static byte[] PngOf(int width, int height, byte[] straightRgba)
    {
        var bgra = (byte[])straightRgba.Clone();
        for (int i = 0; i + 3 < bgra.Length; i += 4)
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        return TestPng.Encode(bgra, new SizeI(width, height), TileFormat.Bgra8);
    }

    internal static byte[] Solid(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (r, g, b, a);
        return rgba;
    }

    internal static FramePixels Frame(int width, int height, byte[] straightRgba)
    {
        var premultiplied = (byte[])straightRgba.Clone();
        KtexPixels.Premultiply(premultiplied);
        return new FramePixels(width, height, premultiplied);
    }

    private static ScmlFile NamedFile(int id, string name, int width, int height, float pivotX = 0.5f, float pivotY = 0.5f) =>
        new(id, name, width, height, pivotX, pivotY, 0, 0);

    private static ScmlProject Project(params ScmlFolder[] folders) => new("b5", folders, []);

    private static ScmlExportImage Image(string symbol, uint frame) =>
        new($"{symbol}/{symbol}-{frame}.png", KleiHash.Of(symbol), frame);

    private static ScmlExportPlan Fresh(ScmlProject project, params ScmlExportImage[] images) =>
        Baseline() with
        {
            Project = project,
            Images = images,
        };

    private static ScmlProject WithFileName(ScmlProject project, string folder, int fileId, string name) =>
        project with
        {
            Folders =
            [
                .. project.Folders.Select(f =>
                    f.Name != folder
                        ? f
                        : f with
                        {
                            Files = [.. f.Files.Select(x => x.Id == fileId ? x with { Name = name } : x)],
                        }
                ),
            ],
        };

    private static byte[] Bytes(ScmlRecord record)
    {
        using var stream = new MemoryStream();
        record.Write(stream);
        return stream.ToArray();
    }

    // The planner's view of a disk: file bytes by project-relative path (ignoring case), and the pixels a frame extracts to.
    private sealed class Case
    {
        public Dictionary<string, byte[]> Disk { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FramePixels> Pixels { get; } = [];
        public int PixelCalls;

        public ScmlUpdatePlan Plan(ScmlProject old, ScmlExportPlan fresh, int bound = 0, ScmlRecord? record = null) =>
            ScmlUpdate.Plan(
                old,
                path => Disk.GetValueOrDefault(path),
                fresh,
                image =>
                {
                    PixelCalls++;
                    return Pixels[image.RelativePath];
                },
                bound,
                record
            );
    }

    private static ScmlRecord RecordWith(string path, FramePixels pixels) =>
        new() { FrameHashes = new Dictionary<string, string> { [path] = ScmlRecord.PixelHash(pixels) } };

    [Fact]
    public void Plan_WritesAFreshName_WhenTheRecordHashDiffers_EvenWithinTheBound()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 25, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));
        var record = RecordWith("face/artist-art.png", Frame(16, 8, Solid(16, 8, 10, 20, 30)));

        var plan = c.Plan(old, fresh, bound: 172, record: record);

        Assert.Equal("face/face-3.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Equal(1, plan.FreshNames);
        Assert.Empty(plan.KeptHashes);
    }

    [Fact]
    public void Plan_KeepsTheArtistsFile_WhenTheRecordHashMatches_WhateverThePngHolds()
    {
        var c = new Case();
        var pixels = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 250, 0, 250));
        c.Pixels["face/face-3.png"] = pixels;
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh, bound: 0, record: RecordWith("face/artist-art.png", pixels));

        Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Empty(plan.ImagesToWrite);
        Assert.Equal(ScmlRecord.PixelHash(pixels), plan.KeptHashes["face/artist-art.png"]);
    }

    [Fact]
    public void Plan_FallsBackToTheBound_WhenTheRecordHasNoEntryForTheFile()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 25, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));
        var record = RecordWith("face/other.png", Frame(16, 8, Solid(16, 8, 1, 2, 3)));

        var plan = c.Plan(old, fresh, bound: 5, record: record);

        Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Equal(0, plan.FreshNames);
        Assert.Equal(ScmlRecord.PixelHash(Frame(16, 8, Solid(16, 8, 10, 25, 30))), plan.KeptHashes["face/artist-art.png"]);
    }

    [Fact]
    public void Plan_ComparesPivotsWithinATolerance()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8, 0.500004f, 0.499996f)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
    }

    [Theory]
    [InlineData("face")]
    [InlineData("/face")]
    public void Plan_KeepsTheArtistsFileWhenSizePivotAndPixelsMatch(string oldFolderName)
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        var old = Project(new ScmlFolder(0, oldFolderName, [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(7, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Equal(7, plan.Project.Folders[0].Id);
        Assert.Empty(plan.ImagesToWrite);
        Assert.Equal(0, plan.FreshNames);
        Assert.Same(fresh.Project.Entities, plan.Project.Entities);
    }

    [Theory]
    [InlineData(16, 8, 0.5f, 5, true)]
    [InlineData(16, 8, 0.5f, 6, false)]
    [InlineData(20, 8, 0.5f, 0, false)]
    [InlineData(16, 9, 0.5f, 0, false)]
    [InlineData(16, 8, 0.25f, 0, false)]
    public void Plan_AppliesTheContentRule(int oldWidth, int oldHeight, float oldPivotX, int delta, bool kept)
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(oldWidth, oldHeight, Solid(oldWidth, oldHeight, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, (byte)(20 + delta), 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", oldWidth, oldHeight, oldPivotX)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh, bound: 5);

        if (kept)
        {
            Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
            Assert.Empty(plan.ImagesToWrite);
            Assert.Equal(0, plan.FreshNames);
            return;
        }
        Assert.Equal("face/face-3.png", plan.Project.Folders[0].Files[0].Name);
        var write = Assert.Single(plan.ImagesToWrite);
        Assert.Equal("face/face-3.png", write.RelativePath);
        Assert.Equal(3u, write.Image.FrameNumber);
        Assert.Equal(1, plan.FreshNames);
    }

    [Fact]
    public void Plan_ChecksSizeAndPivotBeforeExtractingPixelsOrDecoding()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = [1, 2, 3];
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 20, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal(0, c.PixelCalls);
        Assert.Equal(1, plan.FreshNames);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Plan_TreatsAMissingOrDamagedPngAsChanged(bool present)
    {
        var c = new Case();
        if (present)
            c.Disk["face/artist-art.png"] = [1, 2, 3];
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal("face/face-3.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Equal(1, plan.FreshNames);
        Assert.Single(plan.ImagesToWrite);
    }

    [Fact]
    public void Plan_TreatsADecodedSizeThatDiffersFromTheFrameAsChanged()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(8, 8, Solid(8, 8, 10, 20, 30));
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh, bound: 255);

        Assert.Equal(1, plan.FreshNames);
    }

    [Fact]
    public void Plan_ComparesPremultipliedPixels_SoColourUnderZeroAlphaIsIgnored()
    {
        byte[] oldStraight = [50, 60, 70, 255, 200, 10, 10, 0, 200, 100, 50, 128];
        byte[] frameStraight = [50, 60, 70, 255, 0, 0, 0, 0, 200, 100, 50, 128];
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(3, 1, oldStraight);
        c.Pixels["face/face-3.png"] = Frame(3, 1, frameStraight);
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 3, 1)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 3, 1)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal("face/artist-art.png", plan.Project.Folders[0].Files[0].Name);
        Assert.Equal(0, plan.FreshNames);
    }

    [Fact]
    public void Plan_NeverReusesAPathThatExists()
    {
        var c = new Case();
        c.Disk["face/face-3.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Disk["face/face-3.2.png"] = [1, 2, 3];
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 200, 20, 30));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)]));
        var fresh = Fresh(Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)])), Image("face", 3));

        var plan = c.Plan(old, fresh);

        Assert.Equal("face/face-3.3.png", plan.Project.Folders[0].Files[0].Name);
        var write = Assert.Single(plan.ImagesToWrite);
        Assert.Equal("face/face-3.3.png", write.RelativePath);
        Assert.Equal("face/face-3.png", write.Image.RelativePath);
        Assert.Equal(1, plan.FreshNames);
    }

    [Fact]
    public void Plan_WritesAFrameTheOldProjectDoesNotNameAtItsR5Name_AndNeverOverAStrayFile()
    {
        var c = new Case();
        c.Disk["face/artist-art.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30));
        c.Disk["hair/hair-0.png"] = [1, 2, 3];
        c.Pixels["face/face-3.png"] = Frame(16, 8, Solid(16, 8, 10, 20, 30));
        c.Pixels["face/face-4.png"] = Frame(16, 8, Solid(16, 8, 1, 2, 3));
        c.Pixels["hair/hair-0.png"] = Frame(4, 4, Solid(4, 4, 9, 9, 9));
        var old = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/artist-art.png", 16, 8)]));
        var fresh = Fresh(
            Project(
                new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8), NamedFile(4, "face/face-4.png", 16, 8)]),
                new ScmlFolder(1, "hair", [NamedFile(0, "hair/hair-0.png", 4, 4)])
            ),
            Image("face", 3),
            Image("face", 4),
            Image("hair", 0)
        );

        var plan = c.Plan(old, fresh);

        Assert.Equal(["face/artist-art.png", "face/face-4.png"], plan.Project.Folders[0].Files.Select(f => f.Name));
        Assert.Equal(["hair/hair-0.2.png"], plan.Project.Folders[1].Files.Select(f => f.Name));
        Assert.Equal(["face/face-4.png", "hair/hair-0.2.png"], plan.ImagesToWrite.Select(w => w.RelativePath));
        Assert.Equal(0, plan.FreshNames);
    }

    [Fact]
    public void Plan_TreatsPathsThatDifferOnlyByCaseAsOnePath()
    {
        var c = new Case();
        c.Pixels["Face/Face-3.png"] = Frame(4, 4, Solid(4, 4, 1, 1, 1));
        c.Pixels["face/face-3.png"] = Frame(4, 4, Solid(4, 4, 2, 2, 2));
        var fresh = Fresh(
            Project(
                new ScmlFolder(0, "Face", [NamedFile(3, "Face/Face-3.png", 4, 4)]),
                new ScmlFolder(1, "face", [NamedFile(3, "face/face-3.png", 4, 4)])
            ),
            Image("Face", 3),
            Image("face", 3)
        );

        var plan = c.Plan(Project(), fresh);

        Assert.Equal(["Face/Face-3.png", "face/face-3.2.png"], plan.ImagesToWrite.Select(w => w.RelativePath));
    }

    [Fact]
    public void Plan_LeavesAFileWithoutAnImageAlone()
    {
        var c = new Case();
        c.Pixels["face/face-3.png"] = Frame(4, 4, Solid(4, 4, 1, 1, 1));
        var fresh = Fresh(
            Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 4, 4), NamedFile(9, "face/face-9.png", 0, 0)])),
            Image("face", 3)
        );

        var plan = c.Plan(Project(), fresh);

        Assert.Equal(["face/face-3.png", "face/face-9.png"], plan.Project.Folders[0].Files.Select(f => f.Name));
        Assert.Equal(["face/face-3.png"], plan.ImagesToWrite.Select(w => w.RelativePath));
        Assert.Equal(0, c.PixelCalls);
    }

    [Fact]
    public void Plan_MatchesAPaddingFileByItsFileId_NotByTheFrameItCopies()
    {
        var c = new Case();
        c.Disk["face/face-0.png"] = PngOf(4, 4, Solid(4, 4, 10, 20, 30));
        c.Disk["face/face-1.png"] = PngOf(4, 4, Solid(4, 4, 10, 20, 30));
        c.Pixels["face/face-0.png"] = Frame(4, 4, Solid(4, 4, 10, 20, 30));
        c.Pixels["face/face-1.png"] = Frame(4, 4, Solid(4, 4, 10, 20, 30));
        var files = new[] { NamedFile(0, "face/face-0.png", 4, 4), NamedFile(1, "face/face-1.png", 4, 4) };
        var old = Project(new ScmlFolder(0, "face", files));
        var fresh = Fresh(
            Project(new ScmlFolder(0, "face", files)),
            Image("face", 0),
            new ScmlExportImage("face/face-1.png", KleiHash.Of("face"), 0)
        );

        var plan = c.Plan(old, fresh);

        Assert.Equal(["face/face-0.png", "face/face-1.png"], plan.Project.Folders[0].Files.Select(f => f.Name));
        Assert.Empty(plan.ImagesToWrite);
        Assert.Equal(0, plan.FreshNames);
    }

    [Fact]
    public void Plan_CarriesTheFreshRecordRecomputedAgainstTheKeptNames()
    {
        var real = Baseline();
        var arm = real.Project.Folders.Single(f => f.Name == "arm");
        var first = arm.Files[0];
        var c = new Case();
        c.Disk["arm/artist.png"] = PngOf(first.Width, first.Height, Solid(first.Width, first.Height, 10, 20, 30));
        foreach (var image in real.Images)
        {
            var file = arm.Files.Single(f => f.Name == image.RelativePath);
            c.Pixels[image.RelativePath] = Frame(file.Width, file.Height, Solid(file.Width, file.Height, 10, 20, 30));
        }
        var old = WithFileName(real.Project, "arm", first.Id, "arm/artist.png");

        var plan = c.Plan(old, real);

        Assert.Equal("arm/artist.png", plan.Project.Folders.Single(f => f.Name == "arm").Files[0].Name);
        Assert.Equal(Bytes(real.Record.WithProject(plan.Project)), Bytes(plan.Record));
        Assert.NotEqual(Bytes(real.Record), Bytes(plan.Record));
    }

    [Fact]
    public void A_codec_fault_reaches_the_caller()
    {
        var disk = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["face/face-3.png"] = PngOf(16, 8, Solid(16, 8, 10, 20, 30)),
        };
        var project = Project(new ScmlFolder(0, "face", [NamedFile(3, "face/face-3.png", 16, 8)]));
        var fresh = Fresh(project, Image("face", 3));
        var registry = new Codecs.CodecRegistryBuilder().Add(new ThrowingCodec()).Build();

        Assert.Throws<Darkraise.Imaging.CodecFaultException>(() =>
            ScmlUpdate.Plan(
                project,
                path => disk.GetValueOrDefault(path),
                fresh,
                _ => Frame(16, 8, Solid(16, 8, 10, 25, 30)),
                0,
                null,
                registry
            )
        );
    }

    // Recognises a PNG and fails inside the codec, as a codec bug would.
    private sealed class ThrowingCodec : Codecs.IImageCodec
    {
        public Codecs.ImageFormatInfo Format { get; } = new("throwing", "THROWING", ["image/x-throwing"], [".throwing"]);
        public Codecs.CodecCapabilities Capabilities => Codecs.CodecCapabilities.Decode;
        public IReadOnlyList<Darkraise.Imaging.Pixels.PixelFormat> EncodeFormats => [];
        public Codecs.MetadataSupport MetadataSupport => Codecs.MetadataSupport.None;
        public int SniffLength => 8;

        public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]);

        public Codecs.ImageInfo Identify(Darkraise.IO.IByteSource source, Codecs.DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The codec failed.");

        public Codecs.ImageInfo Decode(
            Darkraise.IO.IByteSource source,
            Codecs.DecodeRequest request,
            Codecs.IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The codec failed.");

        public void Encode(
            IEnumerable<Codecs.EncodeFrame> frames,
            Stream output,
            Codecs.EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }
}
