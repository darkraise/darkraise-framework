using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopFollowsLayerMovesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DocumentCommand CommandFor(string key, LayerId baseId)
    {
        var ids = ImmutableArray.Create(baseId);
        return key switch
        {
            "move" => new MoveLayersCommand(ids, new PointI(-30, 17)),
            "flip" => new FlipLayersCommand(ids, FlipAxis.Vertical),
            "half" => new RotateLayersCommand(ids, RotationKind.Half),
            "quarter" => new RotateLayersCommand(ids, RotationKind.Cw90),
            "arbitrary" => new RotateLayersCommand(ids, RotationKind.Arbitrary, 8),
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
    }

    [Theory]
    [InlineData("move")]
    [InlineData("flip")]
    [InlineData("half")]
    [InlineData("quarter")]
    [InlineData("arbitrary")]
    public async Task AfterTheBaseLayerMoves_DevelopShowsWhatTheEditorShows(string key)
    {
        using var h = DevelopTestHarness.TexturedDocument(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        var result = await h.Document.ExecuteAsync(CommandFor(key, h.BaseLayerId), ct: Ct);
        Assert.True(result.Succeeded, result.Failure?.Message ?? key);
        var editor = DevelopFollowsGeometryTests.CanvasTiles(h.Document);

        await using var session = await h.Document.BeginDevelopAsync(Ct);
        DevelopFollowsGeometryTests.AssertOpaquePixelsAgree(
            editor,
            DevelopFollowsGeometryTests.CanvasTiles(h.Document)
        );
    }

    [Fact]
    public async Task MovingAnotherLayer_LeavesTheGeometryAlone()
    {
        using var h = DevelopTestHarness.DocumentWithLayerAbove(512, 384);
        await h.CommitDevelopAsync(DevelopParameters.Defaults);
        await h.Document.ExecuteAsync(
            new MoveLayersCommand(ImmutableArray.Create(h.TopLayerId), new PointI(5, 5)),
            ct: Ct
        );
        Assert.True(h.Document.CurrentRevision.Develop!.Geometry.IsIdentity);
    }
}
