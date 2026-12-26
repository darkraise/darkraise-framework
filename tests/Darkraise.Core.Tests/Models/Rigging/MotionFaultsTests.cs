using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rigging;

namespace Darkraise.Tests.Models.Rigging;

public sealed class MotionFaultsTests
{
    [Fact]
    public void Find_ALegThatComesThroughItsTube_IsNamedWithBothPartsDepthAndPlace()
    {
        MotionFaults faults = Find(LegInTube(tube: MovedFigure.Still).Build());

        // The tube's lining behind the leg comes into sight too, which is the same fault from the other side.
        PartMeeting met = faults.Poking[0];
        Assert.Equal(("leg", "tube"), (met.Part, met.Other));
        // The leg turns by 15 degrees at row 100, so its front is 0.26 dots farther out for every row below that; the
        // tube's skin is 4 dots in front of it, and near the tube's lower end, row 160, the leg is seen at rest already.
        Assert.InRange(met.Depth / MovedFigure.MetresPerDot, 7, 12);
        FigurePlace place = FigurePlace.Of(met.Place, MovedFigure.MetresPerDot, 200);
        Assert.InRange(place.Row, 140, 160);
        Assert.InRange(place.Y, -5.01, -4);
        Assert.Equal(0.5, met.Time, 3);
        Assert.InRange(faults.PokingShare, 0.002, 0.1);
        Assert.InRange(met.Share, faults.PokingShare * 0.8, faults.PokingShare);
        Assert.Equal((2, 0), (faults.Parts, faults.TornEdges));
    }

    [Fact]
    public void Find_ALegThatTakesItsTubeAlong_HasNoFault()
    {
        MotionFaults faults = Find(LegInTube(tube: MovedFigure.Swinging).Build());

        Assert.Empty(faults.Poking);
        Assert.Empty(faults.Sinking);
        Assert.Empty(faults.Torn);
        Assert.Equal((0, 0, 0), (faults.PokingShare, faults.SinkingShare, faults.TornEdges));
        Assert.Equal(1, faults.LongestStretch, 3);
    }

    [Fact]
    public void Find_TheSameFigureAsOneMesh_OrWithHairAsASecondNode_GivesTheSame()
    {
        MotionFaults parts = Find(WithHair().Build());
        MotionFaults one = Find(ModelPieces.TakeApart(WithHair().Build(("figure", [0, 1, 2]))));
        MotionFaults two = Find(ModelPieces.TakeApart(WithHair().Build(("body", [0, 1]), ("hair", [2]))));

        Assert.Equal("leg", parts.Poking[0].Part);
        Assert.StartsWith("figure#", one.Poking[0].Part, StringComparison.Ordinal);
        Assert.StartsWith("body#", two.Poking[0].Part, StringComparison.Ordinal);
        foreach (MotionFaults other in new[] { one, two })
        {
            Assert.Equal(parts.PokingShare, other.PokingShare, 6);
            Assert.Equal(parts.Poking[0].Depth, other.Poking[0].Depth, 6);
            Assert.Equal(parts.SinkingShare, other.SinkingShare, 6);
            Assert.Equal(3, other.Parts);
        }

        static MovedFigure WithHair() => LegInTube(tube: MovedFigure.Still).Ball("hair", MovedFigure.Still, 0, 0, 40, 12);
    }

    [Fact]
    public void Find_AHandThatSinksIntoAThigh_IsInTheSecondNumberAlone()
    {
        // The hand hangs 20 dots behind the thigh and swings into it.
        MotionFaults faults = Find(
            new MovedFigure { Pivot = (0, 20, 100), Swing = 17 }
                .Column("thigh", MovedFigure.Still, 0, 0, 10, 130, 200)
                .Ball("hand", MovedFigure.Swinging, 0, 20, 160, 4)
                .Build()
        );

        Assert.Empty(faults.Poking);
        Assert.Equal(0, faults.PokingShare);
        // And as much of the thigh is inside the hand.
        PartMeeting met = faults.Sinking[0];
        Assert.Equal(("hand", "thigh"), (met.Part, met.Other));
        Assert.True(met.Depth > 5 * MovedFigure.MetresPerDot, $"{met.Depth}");
        Assert.InRange(faults.SinkingShare, 0.005, 0.1);
    }

    [Fact]
    public void Find_ASleeveThatSwingsPastASkirt_IsNoFault()
    {
        // Half a dot beside the skirt, so that its inner side is hidden by it at rest and comes into sight in the swing.
        MotionFaults faults = Find(
            new MovedFigure { Pivot = (24.5, 0, 60), Swing = 40 }
                .Column("skirt", MovedFigure.Still, 0, 0, 20, 100, 200)
                .Column("sleeve", MovedFigure.Swinging, 24.5, 0, 4, 60, 150)
                .Build()
        );

        Assert.Empty(faults.Poking);
        Assert.Empty(faults.Sinking);
    }

    [Fact]
    public void Find_APointLeftBehind_Tears()
    {
        MotionFaults faults = Find(
            new MovedFigure { Swing = 30 }
                .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
                .LeaveBehind(0, -5, 180)
                .Build()
        );

        TornPart torn = Assert.Single(faults.Torn);
        Assert.Equal("leg", torn.Part);
        // The six edges round the point are torn, or as many of them as lead the way it was left behind.
        Assert.InRange(torn.Edges, 4, 6);
        Assert.Equal(torn.Edges, faults.TornEdges);
        Assert.InRange(torn.Stretch, 10, 40);
        Assert.Equal(torn.Stretch, faults.LongestStretch, 6);
        FigurePlace place = FigurePlace.Of(torn.Place, MovedFigure.MetresPerDot, 200);
        Assert.InRange(place.Row, 177, 183);
        Assert.Equal(0.5, torn.Time, 3);
        // One piece cannot come through another.
        Assert.Equal(1, faults.Parts);
    }

    [Fact]
    public void Find_AFigureLiftedOffTheGround_IsTold()
    {
        MotionFaults faults = Find(
            new MovedFigure { Lift = 0.5 }
                .Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200)
                .Build()
        );

        Assert.Equal(0, faults.Lowest.Metres, 6);
        Assert.Equal((0.005, 0.5), (Math.Round(faults.Highest.Metres, 6), Math.Round(faults.Highest.Time, 3)));
        Assert.Equal(0.005, faults.GroundGap, 6);
    }

    [Fact]
    public void Find_AFootThatGoesIntoTheGround_IsToldToo()
    {
        MotionFaults faults = Find(
            new MovedFigure { Lift = -0.7 }
                .Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200)
                .Build()
        );

        Assert.Equal((-0.007, 0.5), (Math.Round(faults.Lowest.Metres, 6), Math.Round(faults.Lowest.Time, 3)));
        Assert.Equal(0.007, faults.GroundGap, 6);
    }

    [Fact]
    public void Find_Stopped_Stops()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Model model = LegInTube(tube: MovedFigure.Still).Build();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            MotionFaults.Find(model, model.Animations[0], MovedFigure.MetresPerDot, stop.Token)
        );
    }

    private static MovedFigure LegInTube(int tube) =>
        new MovedFigure { Swing = 15 }
            .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
            .Tube("tube", tube, 8, 9, 90, 160);

    private static MotionFaults Find(Model model) => MotionFaults.Find(model, model.Animations[0], MovedFigure.MetresPerDot);
}
