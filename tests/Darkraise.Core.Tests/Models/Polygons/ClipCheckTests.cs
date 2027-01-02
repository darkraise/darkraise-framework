using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Inspection;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Inspection;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>The step that looks at a clip, and the moments in which feet stand.</summary>
public sealed class ClipCheckTests
{
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 0, 0)]
    [InlineData(0.6f, 0, 1.2)]
    [InlineData(1, 0.05f, 1)]
    [InlineData(1, -0.05f, 1)]
    [InlineData(-1, 0, 1)]
    public void StandingMoments_AreAsLongTogetherAsTheContactOfTheFootFacts(float pace, float hung, double speed)
    {
        Model model = Figures.Walker(pace, hung);
        ModelAnimation clip = model.Animations[0];
        foreach (double perSecond in (double[])[60, 24])
        {
            var facts = FootFacts.Of(model, clip, null, speed, perSecond: perSecond);

            var standing = StandingMoments.Of(model, clip, speed, perSecond);

            Assert.Equal(facts.Feet.Select(foot => foot.Name), standing.Feet.Select(foot => foot.Name));
            foreach ((FootMeasure told, StandingFoot foot) in facts.Feet.Zip(standing.Feet))
            {
                Assert.Equal(told.ContactSeconds, foot.Stands.Count(stands => stands) / standing.PerSecond, 9);
                Assert.Equal(told.ContactSeconds, standing.SpansOf(foot).Sum(span => span.To - span.From), 9);
                if (facts.Speed == 0)
                    Assert.Equal(told.MeanSlide, foot.Strays, 6);
            }
        }
    }

    [Fact]
    public void StandingMoments_TellWhen()
    {
        Model model = Figures.Walker();

        var standing = StandingMoments.Of(model, model.Animations[0], 1);

        Assert.Equal([(0.0, 0.5)], Rounded("foot.L"));
        Assert.Equal([(0.5, 1.0)], Rounded("foot.R"));
        Assert.Equal(0, standing.LongestInTheAir);
        // A clip whose feet never go back at that speed has nothing that stands.
        Model back = Figures.Walker(-1);
        Assert.True(StandingMoments.Of(back, back.Animations[0], 1).LongestInTheAir > 0.4);

        IEnumerable<(double, double)> Rounded(string name) =>
            standing
                .SpansOf(standing.Feet.Single(foot => foot.Name == name))
                .Where(span => span.To - span.From > 0.05)
                .Select(span => (Math.Round(span.From, 1), Math.Round(span.To, 1)));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0.8f, 0)]
    [InlineData(1, 0.06f)]
    [InlineData(1, -0.04f)]
    public void Check_SaysWhatTheTakenChecksSayOfTheModel(float pace, float hung)
    {
        Model model = Figures.Walker(pace, hung);
        var feet = FootFacts.Of(model, model.Animations[0], null, 1);
        LoopFacts loop = LoopInspection.Of(model, model.Animations[0]);

        var found = ClipCheck.Of(Open(model), "walk", 1);

        Assert.Empty(found.Notes);
        Assert.Equal(1.6, found.Height, 5);
        Assert.Equal((loop.IsClosed, loop.IsStill), (found.Loop.IsClosed, found.Loop.IsStill));
        Assert.Equal(loop.Ratio, found.Loop.Ratio, 3);
        Assert.Equal(feet.MeanSlide, found.Feet.MeanSlide, 4);
        Assert.Equal(feet.WorstSlide, found.Feet.WorstSlide, 4);
        Assert.Equal(feet.Depth, found.Feet.Depth, 5);
        Assert.Equal(feet.Lift, found.Feet.Lift, 5);
        Assert.Equal(Math.Max(0, -hung) / 1.6, found.Feet.Depth, 4);
        Assert.Equal(hung, found.Skin.Lowest.Metres, 4);
        Assert.Equal((0, null), (found.Skin.TornEdges, found.TornAt));
    }

    [Fact]
    public void AnOpenLoop_AndASeam_AreTold_WithTheBone()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*");

        var found = ClipCheck.Of(mesh, "step");

        Assert.False(found.Loop.IsClosed);
        Assert.True(found.Loop.Ratio > 1, $"{found.Loop.Ratio}");
        Assert.Contains(found.Loop.Node, (string?[])["hip", "knee"]);
        // The leg's lowest bone is its toe, and no name says that it is a foot.
        Assert.Contains("no bone has 'foot' in its name; the lowest were taken for feet", Assert.Single(found.Notes));
    }

    [Fact]
    public void AClipThatWalksTheOtherWay_IsToldSo() =>
        Assert.Contains("the clip walks the other way", Assert.Single(ClipCheck.Of(Open(Figures.Walker(-1)), "walk", 1).Notes));

    [Fact]
    public void AClipThatCarriesTheFigureAlong_IsMeasuredByItsOwnWay()
    {
        ClipSource source = new TwoLegs().Clip(31, (_, _) => null, frame => new(0, -frame / 30.0, 0));

        var found = ClipCheck.Of(TwoLegs.Body(source.Skin).With(clips: [source.Clip]), "made", 3);

        Assert.Equal(1, found.Feet.Speed, 3);
        Assert.Contains("carries the figure along by itself, 1 metres a second, which was taken in place of 3", found.Notes[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HowFarAStandingFootStrays_IsAShareOfTheHeight_EvenWhenTheHipsGoAlong(bool falls)
    {
        // Both feet creep forwards by 6 cm; when it falls the hips and all else go back by half a metre at the same time.
        ClipSource source = new TwoLegs().Clip(31, (_, _) => null, frame => new(0, (falls ? 0.5 : -0.06) * frame / 30, 0));
        PolygonClip clip = source.Clip;
        if (falls)
            clip = clip with { Motions = [.. clip.Motions.Select(motion => IsFoot(motion.Bone) ? Creep(motion) : motion)] };
        PolygonMesh mesh = TwoLegs.Body(source.Skin).With(clips: [clip]);

        var found = ClipCheck.Of(mesh, "made");

        Assert.All(found.Standing.Feet, foot => Assert.Equal(0.06 / found.Height, foot.Strays, 4));
        Assert.All(found.Standing.Feet, foot => Assert.Equal(1, foot.Share, 2));
        // The taken check tells the slide by the speed that the hips have, when they have one.
        Assert.Equal(falls ? 0.5 : 0, found.Feet.Speed, 3);
        Assert.Equal(!falls, Math.Abs(found.Feet.MeanSlide - (0.06 / found.Height)) < 0.0001);

        bool IsFoot(int bone) =>
            ((string[])["Foot", "Toe"]).Any(part => source.Skin.Bones[bone].Name.Contains(part, StringComparison.Ordinal));
        PolygonMotion Creep(PolygonMotion motion) =>
            motion with
            {
                Places = Enumerable
                    .Range(0, clip.Frames)
                    .Select(frame => source.Skin.Bones[motion.Bone].Place - new Vector3(0, 0.06f * frame / 30, 0))
                    .ToArray(),
            };
    }

    [Fact]
    public void AnEdgeThatTears_IsTold_WithABoneNearIt()
    {
        var found = ClipCheck.Of(Open(Figures.Walker(4, wrong: 0)), "walk", 4);

        Assert.True(found.Skin.TornEdges > 0);
        Assert.Contains(found.TornAt, (string?[])["foot.L", "hips"]);
    }

    [Fact]
    public void InAFile_ItLeavesTheMeshAlone_AndTheWorkHasWhatItFound()
    {
        PolygonMesh mesh = Open(Figures.Walker());
        var work = new PolygonWork(mesh);

        foreach (
            PolygonStep step in StepsOf(
                mesh,
                """{ "do": "check", "clip": "walk", "speed": 1 }, { "do": "check", "clip": "walk" }"""
            )
        )
            work.Do(step);

        Assert.Same(mesh, work.Mesh);
        Assert.Equal([1.0, 0], work.Checks.Select(check => check.Feet.Speed));
        Assert.Equal("walk", work.Checks[0].Clip.Name);
        // Without a speed a foot that goes back slides.
        Assert.True(work.Checks[1].Feet.MeanSlide > 0.1);

        string said = Assert.Throws<MalformedFileException>(() => StepsOf(mesh, """{ "do": "check", "clip": "wlk" }""")).Message;
        Assert.Contains("steps[0].clip: there is no clip 'wlk'; the nearest is 'walk'", said);
        Assert.Contains("'walk'", Assert.Throws<MalformedFileException>(() => new CheckStep("run", 0).Run(mesh)).Message);
        Assert.Contains(
            PolygonSkin.None,
            Assert.Throws<MalformedFileException>(() => new CheckStep("run", 0).Run(Grid(1, 1))).Message
        );
    }

    [Fact]
    public void ItStops_WhenItIsToldTo()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ClipCheck.Of(Open(Figures.Walker()), "walk", 1, stop.Token));
    }

    private static PolygonMesh Open(Model model) => PolygonModel.Open(model, options: new PolygonModelOptions { Clips = ["*"] });
}
