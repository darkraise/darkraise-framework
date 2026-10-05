using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopFollowsGeometryTests
{
    private const int S = TileFormat.TileSize;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static DocumentCommand CommandFor(string key) =>
        key switch
        {
            "crop" => new CropCommand(
                new RectD(37, 21, 300, 200),
                0,
                false,
                ResampleFilter.Bicubic
            ),
            "crop-delete" => new CropCommand(
                new RectD(37, 21, 300, 200),
                0,
                true,
                ResampleFilter.Bicubic
            ),
            "crop-straighten" => new CropCommand(
                new RectD(60, 50, 300, 200),
                5,
                false,
                ResampleFilter.Bicubic
            ),
            "rotate-90" => new RotateCanvasCommand(RotationKind.Cw90),
            "rotate-180" => new RotateCanvasCommand(RotationKind.Half),
            "rotate-arbitrary" => new RotateCanvasCommand(RotationKind.Arbitrary, 10),
            "flip" => new FlipCanvasCommand(FlipAxis.Horizontal),
            "canvas-size" => new ResizeCanvasCommand(
                new SizeI(640, 512),
                CanvasAnchor.Center,
                null
            ),
            // The base layer of a TexturedDocument is layer 1.
            "layer-flip" => new FlipLayersCommand(
                System.Collections.Immutable.ImmutableArray.Create(new LayerId(1)),
                FlipAxis.Vertical
            ),
            "layer-half" => new RotateLayersCommand(
                System.Collections.Immutable.ImmutableArray.Create(new LayerId(1)),
                RotationKind.Half
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };

    internal static byte[][] CanvasTiles(Document document)
    {
        var canvas = document.CurrentRevision.CanvasSize;
        var tiles = new List<byte[]>();
        for (int ty = 0; ty * S < canvas.Height; ty++)
        for (int tx = 0; tx * S < canvas.Width; tx++)
            tiles.Add(DevelopTestHarness.PreviewTileOf(document, new TileIndex(tx, ty)));
        return [.. tiles];
    }

    internal static void AssertOpaquePixelsAgree(byte[][] expected, byte[][] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        int compared = 0;
        for (int t = 0; t < expected.Length; t++)
        for (int i = 0; i < expected[t].Length; i += 4)
        {
            if (expected[t][i + 3] != 255 || actual[t][i + 3] != 255)
                continue;
            compared++;
            Assert.True(
                expected[t].AsSpan(i, 4).SequenceEqual(actual[t].AsSpan(i, 4)),
                $"tile {t} byte {i}: editor and Develop disagree"
            );
        }
        Assert.True(compared > 1000, "too few opaque pixels were compared to mean anything");
    }

    [Theory]
    [InlineData("crop")]
    [InlineData("crop-delete")]
    [InlineData("crop-straighten")]
    [InlineData("rotate-90")]
    [InlineData("rotate-180")]
    [InlineData("rotate-arbitrary")]
    [InlineData("flip")]
    [InlineData("canvas-size")]
    public async Task AfterAnEditorCommand_DevelopShowsWhatTheEditorShows(string key)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        var result = await h.Document.ExecuteAsync(CommandFor(key), ct: Ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? key);
        var editor = CanvasTiles(h.Document);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        AssertOpaquePixelsAgree(editor, CanvasTiles(h.Document));
    }

    [Theory]
    [InlineData("crop")]
    [InlineData("crop-delete")]
    [InlineData("crop-straighten")]
    [InlineData("rotate-90")]
    [InlineData("rotate-180")]
    [InlineData("rotate-arbitrary")]
    [InlineData("flip")]
    [InlineData("canvas-size")]
    public async Task OnAFirstEntryAfterAnEditorCommand_DevelopShowsWhatTheEditorShows(string key)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        var result = await h.Document.ExecuteAsync(CommandFor(key), ct: Ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? key);
        var editor = CanvasTiles(h.Document);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        AssertOpaquePixelsAgree(editor, CanvasTiles(h.Document));
    }

    [Fact]
    public async Task ACrop_ComposesItsOffsetAndRecordsTheBaseShape()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(CommandFor("crop-delete"), ct: Ct);

        var state = h.Document.CurrentRevision.Develop!;
        Assert.Equal(
            new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(-37, -21)),
            state.Geometry
        );
        var baseLayer = (RasterLayer)h.Document.CurrentRevision.Root.Children[0];
        Assert.Equal(DevelopBaseShape.Of(baseLayer), state.BaseShape);
    }

    [Fact]
    public async Task ARotationThereAndBack_ReturnsToIdentity()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), ct: Ct);
        Assert.Equal(
            DevelopOrientation.Rotate90,
            h.Document.CurrentRevision.Develop!.Geometry.Orientation
        );
        await h.Document.ExecuteAsync(new RotateCanvasCommand(RotationKind.Ccw90), ct: Ct);
        Assert.True(h.Document.CurrentRevision.Develop!.Geometry.IsIdentity);
    }

    [Fact]
    public async Task AQuarterTurnOfASquareCanvas_IsFollowed()
    {
        // Spec §1.3's square-canvas row: the sizes still match, so only composition can catch it.
        using var h = DevelopTestHarness.TexturedDocument(384, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), ct: Ct);
        var editor = CanvasTiles(h.Document);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        AssertOpaquePixelsAgree(editor, CanvasTiles(h.Document));
    }

    [Fact]
    public async Task ADocumentWithoutDevelop_IsUntouched()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.Document.ExecuteAsync(CommandFor("crop"), ct: Ct);
        Assert.Null(h.Document.CurrentRevision.Develop);
    }
}
