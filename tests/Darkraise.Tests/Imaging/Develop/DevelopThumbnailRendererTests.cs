using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopThumbnailRendererTests
{
    private static readonly DevelopSections AllSections = Enum.GetValues<DevelopSections>()
        .Aggregate(DevelopSections.None, (all, section) => all | section);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The corpus body's colour as LibRaw reports it, the same synthetic camera the .dfp raw tests
    /// use: a raw source renders through the camera matrix, which a rendered source never does.</summary>
    private static RawCameraColor SyntheticCamera() =>
        new(
            CamMul: [2.6526406f, 1.0f, 1.4023277f, 0f],
            PreMul: [2.6526406f, 0.93576473f, 1.4023277f, 0f],
            RgbCam: [1.7f, -0.7f, 0.05f, 0f, -0.2f, 1.5f, -0.3f, 0f, 0.02f, -0.4f, 1.4f, 0f],
            Make: "Sony",
            Model: "ILCE-6400"
        );

    private static DevelopTestHarness RenderedDocument(int width, int height)
    {
        var h = DevelopTestHarness.SingleLayerDocument(width, height);
        h.Document.SeedDevelopSourceForTests(new EmbeddedSource(h.Document.BaseRasterForTests()));
        return h;
    }

    /// <summary>A rendered source painted by <paramref name="paint"/>, one tile large at most.</summary>
    private static DevelopTestHarness PaintedDocument(int width, int height, Func<int, int, (byte B, byte G, byte R)> paint)
    {
        var h = DevelopTestHarness.SingleLayerDocument(width, height);
        var store = h.Engine.Store;
        var blank = TileSurface.CreateUniform(new SizeI(width, height), TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(blank, store);
        var tile = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (b, g, r) = paint(x, y);
            int o = (y * TileFormat.TileSize + x) * 4;
            tile[o] = b;
            tile[o + 1] = g;
            tile[o + 2] = r;
            tile[o + 3] = 0xFF;
        }
        var surface = writer.Complete(out var delta);
        h.Document.SeedDevelopSourceForTests(new EmbeddedSource(surface));
        delta.ReleaseAfters();
        delta.Dispose();
        return h;
    }

    private static DevelopTestHarness OrangeDocument() => PaintedDocument(256, 256, (_, _) => (0x30, 0x80, 0xD0));

    private static byte[] Pixels(ThumbnailBitmap? thumb) => thumb!.Bgra.ToArray();

    /// <summary>The oracle is the plan itself run over one pixel of the source grey: the source is uniform,
    /// so its box-downsample is that grey exactly, and the only thing between it and the thumbnail is the
    /// develop chain with the camera's matrix.</summary>
    [Fact]
    public async Task ARawThumbnail_IsTheSourceThroughTheCameraChain()
    {
        var camera = SyntheticCamera();
        using var h = DevelopTestHarness.SingleLayerDocument(512, 512);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource("C:/photos/IMG_0001.ARW", new string('a', 64), h.Document.BaseRasterForTests(), camera)
        );
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var thumb = await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct);

        Assert.NotNull(thumb);
        Assert.True(thumb.HasContent);
        Assert.Equal(64, thumb.Width);
        Assert.Equal(64, thumb.Height);
        var plan = CompiledDevelopPlan.Compile(
            DevelopParameters.Defaults,
            PixelDepth.Unorm8,
            Matrix3.SRgbToXyz,
            camera: new EmbeddedCameraColor(camera)
        );
        byte[] grey = [0x40, 0x40, 0x40, 0xFF];
        var expected = new byte[4];
        plan.ProcessRow(grey, expected);
        Assert.Equal(expected, thumb.Bgra.Span[..4].ToArray());
        Assert.NotEqual(grey, expected);
    }

    [Fact]
    public async Task AThumbnailKeepsTheSourceAspect()
    {
        using var h = RenderedDocument(512, 256);
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var thumb = await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct);

        Assert.Equal(64, thumb!.Width);
        Assert.Equal(32, thumb.Height);
    }

    [Fact]
    public async Task TheParametersReachThePixels()
    {
        using var h = RenderedDocument(256, 256);
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var plain = await renderer.RenderAsync(DevelopParameters.Defaults, 32, Ct);
        var brighter = await renderer.RenderAsync(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1 },
            },
            32,
            Ct
        );

        Assert.Equal(0x40, plain!.Bgra.Span[0]);
        Assert.True(brighter!.Bgra.Span[0] > 0x40, $"exposure did not brighten the thumbnail: {brighter.Bgra.Span[0]}");
    }

    [Fact]
    public async Task ARepeatedRequest_IsServedFromTheCache_AndTheSourceIsBuiltOnce()
    {
        using var h = RenderedDocument(256, 256);
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var p = DevelopParameters.Defaults with { Presence = new PresenceSettings { Vibrance = 30 } };

        var first = await renderer.RenderAsync(p, 48, Ct);
        var again = await renderer.RenderAsync(p with { }, 48, Ct);
        await renderer.RenderAsync(DevelopParameters.Defaults, 48, Ct);

        Assert.Same(first, again);
        Assert.Equal(2, renderer.RenderCount);
        Assert.Equal(1, renderer.SourceBuildCount);
    }

    [Fact]
    public async Task ACancelledRequest_Throws_AndLeavesNothingBehind()
    {
        using var h = RenderedDocument(256, 256);
        var renderer = new DevelopThumbnailRenderer(h.Document);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            renderer.RenderAsync(DevelopParameters.Defaults, 48, cts.Token)
        );

        Assert.Equal(0, renderer.RenderCount);
        Assert.NotNull(await renderer.RenderAsync(DevelopParameters.Defaults, 48, Ct));
    }

    [Fact]
    public async Task ADocumentWithNoDevelopState_HasNoThumbnail()
    {
        using var h = DevelopTestHarness.SingleLayerDocument(64, 64);
        var renderer = new DevelopThumbnailRenderer(h.Document);

        Assert.Null(await renderer.RenderAsync(DevelopParameters.Defaults, 32, Ct));
    }

    [Fact]
    public async Task ARequestLargerThanTheCachedSource_IsCappedAtIt()
    {
        using var h = RenderedDocument(1024, 512);
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var thumb = await renderer.RenderAsync(DevelopParameters.Defaults, 4096, Ct);

        Assert.Equal(DevelopThumbnailRenderer.SourceLongEdge, thumb!.Width);
        Assert.Equal(DevelopThumbnailRenderer.SourceLongEdge / 2, thumb.Height);
    }

    private static DevelopParameters Moved(DevelopSections section) =>
        section switch
        {
            DevelopSections.WhiteBalance => DevelopParameters.Defaults with
            {
                WhiteBalance = new WhiteBalanceSettings { Mode = WhiteBalanceMode.Custom, TemperatureK = 3200 },
            },
            DevelopSections.Tone => DevelopParameters.Defaults with { Tone = new ToneSettings { ExposureEv = 1 } },
            DevelopSections.Presence => DevelopParameters.Defaults with { Presence = new PresenceSettings { Saturation = -100 } },
            DevelopSections.ToneCurve => DevelopParameters.Defaults with { ToneCurve = new ToneCurveSettings { Lights = 60 } },
            DevelopSections.Hsl => DevelopParameters.Defaults with
            {
                Hsl = new HslSettings
                {
                    Red = new HslBand { Saturation = -100 },
                    Orange = new HslBand { Saturation = -100 },
                    Yellow = new HslBand { Saturation = -100 },
                },
            },
            DevelopSections.Detail => DevelopParameters.Defaults with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 100 } },
            },
            DevelopSections.Effects => DevelopParameters.Defaults with
            {
                Effects = new EffectsSettings { Vignette = new VignetteSettings { Amount = -80 } },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(section)),
        };

    private static DevelopParameters AllMoved() =>
        Moved(DevelopSections.WhiteBalance) with
        {
            Tone = Moved(DevelopSections.Tone).Tone,
            Presence = Moved(DevelopSections.Presence).Presence,
            ToneCurve = Moved(DevelopSections.ToneCurve).ToneCurve,
            Hsl = Moved(DevelopSections.Hsl).Hsl,
            Detail = Moved(DevelopSections.Detail).Detail,
            Effects = Moved(DevelopSections.Effects).Effects,
        };

    public static TheoryData<DevelopSections> EverySection() =>
        new(
            DevelopSections.WhiteBalance,
            DevelopSections.Tone,
            DevelopSections.Presence,
            DevelopSections.ToneCurve,
            DevelopSections.Hsl,
            DevelopSections.Effects
        );

    [Theory]
    [MemberData(nameof(EverySection))]
    public async Task ASwitchedOffSection_DoesNotAppearInTheThumbnail(DevelopSections section)
    {
        using var h = OrangeDocument();
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var untouched = Pixels(await renderer.RenderAsync(DevelopParameters.Defaults, 32, Ct));

        var on = Pixels(await renderer.RenderAsync(Moved(section), 32, Ct));
        var off = Pixels(await renderer.RenderAsync(Moved(section) with { DisabledSections = section }, 32, Ct));

        Assert.NotEqual(untouched, on);
        Assert.Equal(untouched, off);
    }

    /// <summary>Sharpening reads neighbours, which a thumbnail leaves out: the section renders the same
    /// switched on or off, so it cannot show in the thumbnail either way.</summary>
    [Fact]
    public async Task TheDetailSection_IsNotRenderedInAThumbnail_SwitchedOnOrOff()
    {
        using var h = OrangeDocument();
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var untouched = Pixels(await renderer.RenderAsync(DevelopParameters.Defaults, 32, Ct));

        var on = Pixels(await renderer.RenderAsync(Moved(DevelopSections.Detail), 32, Ct));
        var off = Pixels(
            await renderer.RenderAsync(Moved(DevelopSections.Detail) with { DisabledSections = DevelopSections.Detail }, 32, Ct)
        );

        Assert.Equal(untouched, on);
        Assert.Equal(untouched, off);
    }

    [Fact]
    public async Task SeveralSwitchedOffSections_LeaveOnlyTheOthers()
    {
        using var h = OrangeDocument();
        var renderer = new DevelopThumbnailRenderer(h.Document);
        const DevelopSections off = DevelopSections.WhiteBalance | DevelopSections.Hsl | DevelopSections.Effects;
        var all = AllMoved();
        var keptOnly = all with { WhiteBalance = new(), Hsl = new(), Effects = new() };

        var switched = Pixels(await renderer.RenderAsync(all with { DisabledSections = off }, 32, Ct));
        var expected = Pixels(await renderer.RenderAsync(keptOnly, 32, Ct));
        var everythingOn = Pixels(await renderer.RenderAsync(all, 32, Ct));
        var untouched = Pixels(await renderer.RenderAsync(DevelopParameters.Defaults, 32, Ct));
        var everythingOff = Pixels(await renderer.RenderAsync(all with { DisabledSections = AllSections }, 32, Ct));

        Assert.Equal(expected, switched);
        Assert.NotEqual(everythingOn, switched);
        Assert.NotEqual(untouched, switched);
        Assert.Equal(untouched, everythingOff);
    }

    [Fact]
    public async Task TheVignette_FallsOnTheThumbnailsOwnCorners()
    {
        using var h = OrangeDocument();
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var thumb = await renderer.RenderAsync(Moved(DevelopSections.Effects), 32, Ct);

        var bgra = thumb!.Bgra.Span;
        int corner = 0;
        int centre = (16 * 32 + 16) * 4;
        Assert.True(bgra[corner + 2] < bgra[centre + 2], $"corner {bgra[corner + 2]} not darker than centre {bgra[centre + 2]}");
    }

    [Fact]
    public async Task ARender_ChangesNeitherTheDocumentNorItsHistory()
    {
        using var h = OrangeDocument();
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var revision = h.Document.CurrentRevision;
        var parameters = revision.Develop!.Parameters;
        int historyChanges = 0;
        h.Document.History.Changed += (_, _) => historyChanges++;
        bool couldUndo = h.Document.History.CanUndo;
        var base0 = h.BaseRasterSurface();

        await renderer.RenderAsync(AllMoved(), 48, Ct);

        Assert.Same(revision, h.Document.CurrentRevision);
        Assert.Equal(parameters, h.Document.CurrentRevision.Develop!.Parameters);
        Assert.Equal(0, historyChanges);
        Assert.Equal(couldUndo, h.Document.History.CanUndo);
        Assert.Same(base0, h.BaseRasterSurface());
    }

    [Fact]
    public async Task AQuarterTurn_SwapsTheThumbnailAxes_AndRebuildsTheSource()
    {
        using var h = PaintedDocument(
            256,
            128,
            (x, _) => x < 128 ? ((byte)0x10, (byte)0x10, (byte)0x10) : ((byte)0xF0, (byte)0xF0, (byte)0xF0)
        );
        var renderer = new DevelopThumbnailRenderer(h.Document);

        var flat = await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct);
        await h.SetDevelopGeometryAsync(new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(0, 0)));
        var turned = await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct);

        Assert.Equal((64, 32), (flat!.Width, flat.Height));
        Assert.Equal((32, 64), (turned!.Width, turned.Height));
        Assert.Equal(2, renderer.SourceBuildCount);
        var bgra = turned.Bgra.Span;
        int top = (2 * 32 + 16) * 4;
        int bottom = (61 * 32 + 16) * 4;
        int left = (32 * 32 + 2) * 4;
        int right = (32 * 32 + 29) * 4;
        Assert.NotEqual(bgra[top], bgra[bottom]);
        Assert.Equal(bgra[left], bgra[right]);
    }

    /// <summary>Cancels the request while it is being asked for a profile, which the render does after its opening
    /// check and its source build, so only the develop loop's per-row check can stop it.</summary>
    private sealed class CancellingResolver(CancellationTokenSource cancel) : ICameraProfileResolver
    {
        public int Calls { get; private set; }

        public CameraProfileSelection? Resolve(string contentSha256, long? byteLength, string? make, string? model)
        {
            Calls++;
            cancel.Cancel();
            return null;
        }
    }

    [Fact]
    public async Task ACancellationArrivingMidRender_StopsItBetweenRows_AndCachesNothing()
    {
        using var cancel = new CancellationTokenSource();
        var resolver = new CancellingResolver(cancel);
        using var h = DevelopTestHarness.SingleLayerDocument(256, 256);
        h.Engine.CameraProfiles = resolver;
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource("C:/photos/IMG_0001.ARW", new string('a', 64), h.Document.BaseRasterForTests(), SyntheticCamera())
        );
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var asksForAProfile = DevelopParameters.Defaults with { CameraProfileId = new string('b', 64) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(asksForAProfile, 48, cancel.Token));

        Assert.Equal(1, resolver.Calls);
        Assert.Equal(0, renderer.RenderCount);
    }

    private static readonly Dictionary<string, byte> CornerGrey = new()
    {
        ["TL"] = 0x20,
        ["TR"] = 0x60,
        ["BL"] = 0xA0,
        ["BR"] = 0xE0,
    };

    /// <summary>The blue byte at the centre of each quadrant, where the box-shrunk thumbnail is a quadrant's grey.</summary>
    private static Dictionary<string, byte> Corners(ThumbnailBitmap? thumb)
    {
        var bgra = Pixels(thumb);
        int w = thumb!.Width;
        int height = thumb.Height;
        byte At(int x, int y) => bgra[(y * w + x) * 4];
        return new()
        {
            ["TL"] = At(w / 4, height / 4),
            ["TR"] = At(3 * w / 4, height / 4),
            ["BL"] = At(w / 4, 3 * height / 4),
            ["BR"] = At(3 * w / 4, 3 * height / 4),
        };
    }

    /// <summary>Which source corner shows at each corner of the oriented thumbnail, read off the forward maps in
    /// <c>DevelopGeometry.OrientationMatrix</c>.</summary>
    [Theory]
    [InlineData(DevelopOrientation.MirrorHorizontal, "TR", "TL", "BR", "BL")]
    [InlineData(DevelopOrientation.Rotate180, "BR", "BL", "TR", "TL")]
    [InlineData(DevelopOrientation.MirrorVertical, "BL", "BR", "TL", "TR")]
    [InlineData(DevelopOrientation.Transpose, "TL", "BL", "TR", "BR")]
    [InlineData(DevelopOrientation.Rotate90, "BL", "TL", "BR", "TR")]
    [InlineData(DevelopOrientation.Transverse, "BR", "TR", "BL", "TL")]
    [InlineData(DevelopOrientation.Rotate270, "TR", "BR", "TL", "BL")]
    public async Task EachOrientation_PutsTheSourceCornersWhereTheCanvasShowsThem(
        DevelopOrientation orientation,
        string topLeft,
        string topRight,
        string bottomLeft,
        string bottomRight
    )
    {
        using var h = PaintedDocument(
            256,
            128,
            (x, y) =>
            {
                byte grey = CornerGrey[(y < 64 ? "T" : "B") + (x < 128 ? "L" : "R")];
                return (grey, grey, grey);
            }
        );
        var renderer = new DevelopThumbnailRenderer(h.Document);
        var flat = Corners(await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct));
        Assert.Equal(4, flat.Values.Distinct().Count());

        await h.SetDevelopGeometryAsync(new DevelopGeometry(orientation, 0, new PointD(0, 0)));
        var oriented = Corners(await renderer.RenderAsync(DevelopParameters.Defaults, 64, Ct));

        Assert.Equal(
            new[] { flat[topLeft], flat[topRight], flat[bottomLeft], flat[bottomRight] },
            new[] { oriented["TL"], oriented["TR"], oriented["BL"], oriented["BR"] }
        );
    }
}
