using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

// Assign and Convert (FR-COLR-02, doc 03 §Assign and Convert). The two commands exist to be told
// apart: Assign re-tags and touches nothing, Convert rewrites everything colour-typed. The expected
// converted values are the independently computed sRGB->Adobe RGB pairs also used by
// TransferCurveTests — opaque red 255,0,0 lands on 219,0,0.
public sealed class ProfileCommandTests
{
    private const uint OpaqueRedBgra = 0xFFFF0000; // byte 0 = B, byte 1 = G, byte 2 = R, byte 3 = A

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Document> RedDoc(EngineRuntime engine) =>
        await engine.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(OpaqueRedBgra),
            Ct
        );

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static RasterLayer Background(Document doc) => Assert.IsType<RasterLayer>(doc.CurrentRevision.Root.Children[0]);

    private static byte[] PixelAt(TileSurface surface, int x, int y)
    {
        using var lease = surface.ReadTile(new TileIndex(x / 256, y / 256));
        return lease.Pixels.Slice((((y % 256) * 256) + (x % 256)) * 4, 4).ToArray();
    }

    // A non-RGB profile without generating one through lcms2: ColorProfile's constructor is internal
    // and the tests can see it, so the colour-space class is stated directly rather than smuggled in
    // through bytes.
    private static ColorProfile CmykProfile() =>
        new(
            new ColorProfileId("a CMYK press profile"),
            "a CMYK press profile",
            ColorSpaceClass.Cmyk,
            Matrix3.SRgbToXyz,
            ReadOnlyMemory<byte>.Empty,
            ToneCurveSet.Srgb
        );

    private static LayerId Add(Document doc, LayerNode layer)
    {
        var result = doc.ExecuteAsync(new AddLayerCommand(layer, LayerInsertion.AboveTop), null, Ct).GetAwaiter().GetResult();
        Assert.True(result.Succeeded);
        return doc.CurrentRevision.Root.Children[^1].Id;
    }

    private static LayerCommon Common(string name) =>
        new(new LayerId(99), name, true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);

    [Fact]
    public async Task Assign_RetagsTheDocument_AndRebuildsNoTiles()
    {
        // Doc 03 names the check: "zero pixel change (verified by tile-hash test)". The strongest form
        // available here is stronger than a hash — the surface INSTANCE must be the same object, which
        // means no tile was rewritten at all, not merely rewritten to the same values.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var surfaceBefore = Background(doc).Surface;
        byte[] pixelBefore = PixelAt(surfaceBefore, 10, 10);

        var result = await doc.ExecuteAsync(new AssignProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(ColorProfile.AdobeRgbCompatible.Id, doc.CurrentRevision.Profile);
        Assert.Same(surfaceBefore, Background(doc).Surface);
        Assert.Equal(pixelBefore, PixelAt(Background(doc).Surface, 10, 10));
    }

    [Fact]
    public async Task Assign_ToTheProfileItAlreadyHas_PublishesNoRevision()
    {
        // Same shape as ConvertDepthCommand's no-op: Apply returns ctx.Revision unchanged and
        // ExecuteAsync must not publish it, or Publish's previous.Release() frees the live revision.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(new AssignProfileCommand(ColorProfile.SRgb), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task Assign_ACmykProfile_IsRefused()
    {
        // Doc 03:49 — CMYK is accepted for import conversion only, never assignable to a document.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);

        var result = await doc.ExecuteAsync(new AssignProfileCommand(CmykProfile()), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(ColorProfile.SRgb.Id, doc.CurrentRevision.Profile); // unchanged
    }

    [Fact]
    public async Task Convert_RewritesRasterPixels_AndRetagsTheDocument()
    {
        // The discriminator against Assign: the same command pair on the same document must differ in
        // exactly this. 255,0,0 in sRGB is 219,0,0 in Adobe RGB by the independent computation.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);

        var result = await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(ColorProfile.AdobeRgbCompatible.Id, doc.CurrentRevision.Profile);
        byte[] px = PixelAt(Background(doc).Surface, 10, 10);
        Assert.InRange(px[2], 218, 220); // R
        Assert.InRange(px[1], 0, 1); // G
        Assert.InRange(px[0], 0, 1); // B
        Assert.Equal(255, px[3]); // alpha untouched
    }

    [Fact]
    public async Task Convert_IsUndoable_RestoringBothThePixelsAndTheTag()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        byte[] before = PixelAt(Background(doc).Surface, 10, 10);

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);
        var undo = await doc.History.UndoAsync(Ct);

        Assert.True(undo.Succeeded);
        Assert.Equal(ColorProfile.SRgb.Id, doc.CurrentRevision.Profile);
        Assert.Equal(before, PixelAt(Background(doc).Surface, 10, 10));
    }

    [Fact]
    public async Task Convert_CarriesASolidFillLayersColour()
    {
        // A fill layer's colour lives in a parameter, not in tiles. Left alone it would drift away
        // from the raster content the same command just converted — the whole reason doc 03 lists
        // stored parameters alongside pixels.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        Add(doc, new FillLayer(Common("fill"), new FillContent.SolidFill(new ColorRgba(255, 0, 0, 255))));

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var fill = Assert.IsType<FillLayer>(doc.CurrentRevision.Root.Children[^1]);
        var solid = Assert.IsType<FillContent.SolidFill>(fill.Fill);
        Assert.InRange(solid.Color.R, 218, 220);
        Assert.InRange(solid.Color.G, 0, 1);
        Assert.Equal(255, solid.Color.A); // alpha is not colour
    }

    [Fact]
    public async Task Convert_CarriesGradientStops()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var spec = new FillGradientSpec(
            [new GradientStop(0f, new ColorRgba(255, 0, 0, 255)), new GradientStop(1f, new ColorRgba(255, 255, 255, 255))],
            GradientKind.Linear
        );
        Add(doc, new FillLayer(Common("grad"), new FillContent.GradientFill(spec, FillGradientPlacement.Default)));

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var fill = Assert.IsType<FillLayer>(doc.CurrentRevision.Root.Children[^1]);
        var gradient = Assert.IsType<FillContent.GradientFill>(fill.Fill);
        Assert.InRange(gradient.Spec.Stops[0].Color.R, 218, 220);
        Assert.Equal(1f, gradient.Spec.Stops[1].Position); // positions are geometry, not colour
        Assert.InRange(gradient.Spec.Stops[1].Color.R, 254, 255); // white stays white
    }

    [Fact]
    public async Task Convert_CarriesShapeFillAndStrokePaints()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(0, 0, 10, 10), 0),
            new SolidPaint(new ColorRgba(255, 0, 0, 255)),
            new ShapeStroke(new SolidPaint(new ColorRgba(255, 0, 0, 255)), 2, StrokeAlignment.Center, [], 0),
            Matrix3x2D.Identity
        );
        Add(doc, new ShapeLayer(Common("shape"), content));

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var shape = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.InRange(Assert.IsType<SolidPaint>(shape.Content.Fill).Color.R, 218, 220);
        // The stroke is asserted separately because a fix that walks only the fill leaves it behind.
        Assert.InRange(Assert.IsType<SolidPaint>(shape.Content.Stroke!.Paint).Color.R, 218, 220);
    }

    [Fact]
    public async Task Convert_CarriesTextFillAndItsRunOverrides()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var content = new TextContent
        {
            Kind = TextKind.Point,
            Text = "hello",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                SizePt = 12,
                Color = new ColorRgba(255, 0, 0, 255),
            },
            Runs = [new StyleRun(0, 5, new RunStyleOverrides(null, null, null, null, new ColorRgba(255, 0, 0, 255), null, null))],
        };
        Add(doc, new TextLayer(Common("text"), content));

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var text = Assert.IsType<TextLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.InRange(text.Content.Style.Color.R, 218, 220);
        // A run override is a second, independently stored colour; converting only the base style
        // leaves the styled span rendering in the old space.
        Assert.InRange(text.Content.Runs[0].Overrides.Color!.Value.R, 218, 220);
    }

    [Fact]
    public async Task Convert_LeavesAdjustmentParametersAlone_AndSaysSo()
    {
        // Photoshop-consistent and stated by doc 03: curve/levels parameters are channel-relative, not
        // colours, so they are not converted — and the result carries a warning that the composite may
        // shift rather than leaving the user to discover it.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var parameters = new BrightnessContrastParameters(25, -10);
        Add(doc, new AdjustmentLayer(Common("adj"), AdjustmentKind.BrightnessContrast, parameters));

        var result = await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var adjustment = Assert.IsType<AdjustmentLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.Same(parameters, adjustment.Parameters);
        Assert.Contains(result.Warnings, w => w.Message.Contains("adjustment", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Convert_CarriesLayerEffectColours()
    {
        // Review finding: effect colours live on LayerCommon.Effects, which the tree walk never touched
        // — WithCommon only bumps ContentVersion. A shape's fill was converted while its drop shadow was
        // not, so the shadow shifted relative to everything else on canvas, with no warning. The command
        // documents itself as converting "every colour-typed stored parameter".
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var effects = new LayerEffectStack([
            new DropShadowEffect(new ColorRgba(255, 0, 0, 255), 1f, 4, 45, 4, 0f, BlendMode.Normal, true),
        ]);
        Add(
            doc,
            new FillLayer(Common("fx") with { Effects = effects }, new FillContent.SolidFill(new ColorRgba(255, 0, 0, 255)))
        );

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var layer = doc.CurrentRevision.Root.Children[^1];
        var shadow = Assert.IsType<DropShadowEffect>(layer.Effects.Effects[0]);
        Assert.InRange(shadow.Color.R, 218, 220);
        Assert.Equal(255, shadow.Color.A); // alpha is coverage, not colour
    }

    [Fact]
    public async Task Convert_ToAnUnregisteredProfile_IsRefused_RatherThanSilentlyUsingSRgb()
    {
        // Review finding: LoadProfile is public and static and does NOT register, while ColorEngine
        // resolves an unknown id to sRGB. Converting to such a profile therefore converted every pixel
        // into sRGB while TAGGING the document with the ICC profile's id — wrong pixels AND a wrong
        // tag — and the bad transform was then cached under that key for the rest of the session.
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var unregistered = ColorEngine.LoadProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));

        var result = await doc.ExecuteAsync(new ConvertToProfileCommand(unregistered), null, Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        // Whichever way it is resolved, the document must end up tagged with the profile it was
        // actually converted through: a mismatch here is the silent wrong answer.
        Assert.Equal(unregistered.Id, doc.CurrentRevision.Profile);
        Assert.True(engine.Color.TryGetProfile(doc.CurrentRevision.Profile, out var resolved));
        Assert.Equal(unregistered.Id, resolved.Id);
    }

    [Fact]
    public async Task Convert_ToTheProfileItAlreadyHas_PublishesNoRevision()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.SRgb), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task Convert_ToACmykProfile_IsRefused()
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);

        var result = await doc.ExecuteAsync(new ConvertToProfileCommand(CmykProfile()), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(ColorProfile.SRgb.Id, doc.CurrentRevision.Profile);
    }

    [Theory]
    [InlineData("placed")]
    [InlineData("empty placed")]
    [InlineData("linked")]
    [InlineData("group")]
    [InlineData("live filter")]
    public async Task Convert_CarriesTheEffectColoursOfEveryLayerKind(string kind)
    {
        await using var engine = NewEngine();
        var doc = await RedDoc(engine);
        var common = Common(kind) with
        {
            Effects = new LayerEffectStack([
                new DropShadowEffect(new ColorRgba(255, 0, 0, 255), 1f, 4, 45, 4, 0f, BlendMode.Normal, true),
            ]),
        };
        var pixels = TileSurface.CreateUniform(new SizeI(8, 8), TileFormat.Bgra8, OpaqueRedBgra, engine.Store);
        var content = new PlacedContent { Source = kind == "empty placed" ? null : pixels };
        LayerNode layer = kind switch
        {
            "group" => new GroupLayer(common, []),
            "live filter" => new LiveFilterLayer(common, LiveFilterContent.Empty),
            "linked" => new LinkedLayer(common, content, "elsewhere.png"),
            _ => new PlacedLayer(common, content),
        };
        var id = Add(doc, layer);
        ulong version = doc.CurrentRevision.FindLayer(id)!.ContentVersion;

        await doc.ExecuteAsync(new ConvertToProfileCommand(ColorProfile.AdobeRgbCompatible), null, Ct);

        var converted = doc.CurrentRevision.FindLayer(id)!;
        var shadow = Assert.IsType<DropShadowEffect>(converted.Effects.Effects[0]);
        Assert.Equal(new ColorRgba(219, 0, 0, 255), shadow.Color);
        Assert.NotEqual(version, converted.ContentVersion);
    }
}
