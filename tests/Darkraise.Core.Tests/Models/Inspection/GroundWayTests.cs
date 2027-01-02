using System.Numerics;
using Darkraise.Models.Inspection;

namespace Darkraise.Tests.Models.Inspection;

public sealed class GroundWayTests
{
    private const int Frames = 60;

    // 100 high, 60 frames in a second, walking to the right at 120: the foot that stands goes back 2 in each frame, and comes forward
    // through the air in the other half of the second.
    private static FootTrack Foot(string name, int behind, bool isTurned = false, float back = 2)
    {
        Vector3[][] frames =
        [
            .. Enumerable
                .Range(0, Frames + 1)
                .Select(frame =>
                {
                    int moment = (frame + behind) % Frames;
                    bool stands = moment <= Frames / 2;
                    float x = stands ? 30 - (back * moment) : 30 - (back * (Frames - moment));
                    float y = stands ? 0 : 8;
                    return new Vector3[] { new(x, y, 0), new(x + 10, y + 0.5f, 0) };
                }),
        ];
        if (isTurned)
            Array.Reverse(frames);
        return new FootTrack(name, frames);
    }

    private static FootTrack[] Both(bool isTurned = false, float back = 2) =>
        [Foot("left", 0, isTurned, back), Foot("right", Frames / 2, isTurned, back)];

    private static readonly Vector3 Right = new(120, 0, 0);

    [Fact]
    public void AWalkGoesAgainstItsGround_AndTheSameOneTurnedRoundGoesAlong()
    {
        GroundWay forwards = GroundWay.Of(Both(), Right, 60, 100);
        GroundWay backwards = GroundWay.Of(Both(isTurned: true), Right, 60, 100);

        Assert.Equal((0, 60), (forwards.With, forwards.Moments));
        Assert.True(forwards.Against > 50, $"{forwards}");
        Assert.Equal(0, forwards.Share);
        Assert.Equal(0, backwards.Against);
        Assert.Equal(1, backwards.Share);
        // Which way it goes is for the caller to say: to the left the turned one is right.
        Assert.Equal(0, GroundWay.Of(Both(isTurned: true), -Right, 60, 100).Share);
    }

    [Fact]
    public void AFigureThatStandsHigher_AndOneThatSlides_KeepTheirWay()
    {
        static Vector3[] Raised(IReadOnlyList<Vector3> points) => [.. points.Select(point => point + new Vector3(0, 5, 0))];
        FootTrack[] high = [.. Both().Select(foot => new FootTrack(foot.Name, [.. foot.Frames.Select(Raised)]))];

        Assert.Equal(0, GroundWay.Of(high, Right, 60, 100).Share);
        Assert.Equal(0, GroundWay.Of(high, Right, 60, 100, ground: 5).Share);
        // Too slow by a third is a slide and no other way.
        Assert.Equal(0, GroundWay.Of(Both(back: 1.3f), Right, 60, 100).Share);
    }

    [Fact]
    public void WhatStands_OrHasNoFeet_IsNotKnown_AndNeverGood()
    {
        FootTrack still = new("foot", [.. Enumerable.Range(0, 61).Select(_ => new Vector3[] { Vector3.Zero })]);

        Assert.Null(GroundWay.Of([still], Right, 60, 100).Share);
        Assert.Null(GroundWay.Of([], Right, 60, 100).Share);
        Assert.Null(GroundWay.Of(Both(), Vector3.Zero, 60, 100).Share);
        Assert.Null(new GroundWay(1, 0, 4).Share);
        Assert.Null(new GroundWay(3, 0, 60).Share);
        Assert.Equal(0.25, new GroundWay(3, 1, 8).Share);
        // Three that do not agree are no majority for either way; two that agree are enough.
        Assert.Null(new GroundWay(2, 1, 8).Share);
        Assert.Null(new GroundWay(1, 2, 8).Share);
        Assert.Equal(1, new GroundWay(0, 2, 8).Share);
    }

    [Fact]
    public void NumbersThatAreNone_AreLeftOutOrRefused()
    {
        FootTrack broken = new(
            "broken",
            [.. Enumerable.Range(0, 61).Select(_ => new Vector3[] { new(float.NaN, float.NaN, 0) })]
        );

        Assert.Equal(0, GroundWay.Of([broken, .. Both()], Right, 60, 100).Share);
        Assert.Throws<ArgumentOutOfRangeException>(() => GroundWay.Of(Both(), new Vector3(float.NaN, 0, 0), 60, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GroundWay.Of(Both(), Right, 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => GroundWay.Of(Both(), Right, 60, 0));
        Assert.Throws<ArgumentException>(() =>
            GroundWay.Of([new FootTrack("foot", [new Vector3[] { Vector3.Zero }, Array.Empty<Vector3>()])], Right, 60, 100)
        );
    }
}
