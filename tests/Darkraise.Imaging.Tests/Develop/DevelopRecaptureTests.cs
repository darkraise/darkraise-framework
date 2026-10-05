using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopRecaptureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Brighter =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.5 },
        };

    [Fact]
    public async Task AfterImageSize_EntryRecapturesTheResizedBase()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(
            new ResizeImageCommand(new SizeI(256, 192), ResampleFilter.Bicubic),
            ct: Ct
        );

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var state = h.Document.CurrentRevision.Develop!;
        Assert.True(h.Document.LastDevelopEntryRecaptured);
        Assert.Equal(new SizeI(256, 192), state.Source.Pixels.Size);
        Assert.Equal(DevelopParameters.Defaults, state.Parameters);
        Assert.True(state.Geometry.IsIdentity);
        Assert.IsType<EmbeddedSource>(state.Source);
    }

    [Fact]
    public async Task AComposedCommandAfterAReshapeItCannotFollow_StillRecapturesOnEntry()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(
            new ResizeImageCommand(new SizeI(256, 192), ResampleFilter.Bicubic),
            ct: Ct
        );
        await h.Document.ExecuteAsync(new RotateCanvasCommand(RotationKind.Cw90), ct: Ct);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        var state = h.Document.CurrentRevision.Develop!;
        Assert.True(h.Document.LastDevelopEntryRecaptured);
        Assert.Equal(new SizeI(192, 256), state.Source.Pixels.Size);
        Assert.True(state.Geometry.IsIdentity);
    }

    [Fact]
    public async Task AfterADepthConversion_EntryRecaptures_AndThePreviewRenders()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc16), ct: Ct);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        Assert.True(h.Document.LastDevelopEntryRecaptured);
        Assert.Equal(
            PixelDepth.Unorm16,
            h.Document.CurrentRevision.Develop!.Source.Pixels.Format.Depth
        );
        Assert.Equal(
            256 * 256 * 8,
            DevelopTestHarness.PreviewTileOf(h.Document, new TileIndex(0, 0)).Length
        );
    }

    [Fact]
    public async Task AfterADepthConversionDown_EntryRecaptures()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.Document.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc16), ct: Ct);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(new ConvertDepthCommand(ColorDepth.Bpc8), ct: Ct);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        Assert.True(h.Document.LastDevelopEntryRecaptured);
        Assert.Equal(
            PixelDepth.Unorm8,
            h.Document.CurrentRevision.Develop!.Source.Pixels.Format.Depth
        );
    }

    [Fact]
    public async Task AReopenedFileWhoseBaseShapeDisagrees_Recaptures()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        string section =
            await DevelopTestHarness.ReadManifestDevelopAsync(path)
            ?? throw new InvalidOperationException("no develop section was written");
        await DevelopTestHarness.SetManifestDevelopAsync(
            path,
            section.Replace("\"width\":512", "\"width\":500", StringComparison.Ordinal)
        );

        var reopened = await h.OpenAsync(path);
        await using var session = await reopened.BeginDevelopAsync(Ct);
        Assert.True(reopened.LastDevelopEntryRecaptured);
    }

    [Fact]
    public async Task AnUnrecordedMoveOfTheBase_Recaptures()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.MoveBaseLayerToAsync(new PointI(13, 7));

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        Assert.True(h.Document.LastDevelopEntryRecaptured);
    }

    [Fact]
    public async Task AFirstEntry_IsNotARecapture()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await using var session = await h.Document.BeginDevelopAsync(Ct);
        Assert.False(h.Document.LastDevelopEntryRecaptured);
    }

    [Theory]
    [InlineData("crop")]
    [InlineData("crop-straighten")]
    [InlineData("rotate-arbitrary")]
    [InlineData("flip")]
    public async Task AComposedState_IsNotRecaptured_NorAfterAReopen(string key)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(DevelopFollowsGeometryTests.CommandFor(key), ct: Ct);

        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            Assert.False(h.Document.LastDevelopEntryRecaptured);
            Assert.Equal(Brighter, h.Document.CurrentRevision.Develop!.Parameters);
        }

        string path = h.TempDfpPath();
        await h.SaveAsync(path);
        var reopened = await h.OpenAsync(path);
        await using var again = await reopened.BeginDevelopAsync(Ct);
        Assert.False(reopened.LastDevelopEntryRecaptured);
        Assert.Equal(Brighter, reopened.CurrentRevision.Develop!.Parameters);
    }

    [Fact]
    public async Task UndoingAComposedCommand_IsNotRecaptured()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.Document.ExecuteAsync(
            DevelopFollowsGeometryTests.CommandFor("crop-straighten"),
            ct: Ct
        );
        await h.UndoAsync();

        await using (var session = await h.Document.BeginDevelopAsync(Ct))
        {
            Assert.False(h.Document.LastDevelopEntryRecaptured);
            Assert.True(h.Document.CurrentRevision.Develop!.Geometry.IsIdentity);
        }

        var redo = await h.Document.History.RedoAsync(Ct);
        Assert.True(redo.Succeeded, redo.Failure?.Message ?? "redo failed");
        await using var again = await h.Document.BeginDevelopAsync(Ct);
        Assert.False(h.Document.LastDevelopEntryRecaptured);
        Assert.False(h.Document.CurrentRevision.Develop!.Geometry.IsIdentity);
    }

    [Fact]
    public async Task TheFlag_IsResetByTheNextEntry()
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(Brighter);
        await h.MoveBaseLayerToAsync(new PointI(13, 7));
        await using (var first = await h.Document.BeginDevelopAsync(Ct))
            Assert.True(h.Document.LastDevelopEntryRecaptured);
        await using var second = await h.Document.BeginDevelopAsync(Ct);
        Assert.False(h.Document.LastDevelopEntryRecaptured);
    }
}
