namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

public class ScmlBakerBoundsTests
{
    [Theory]
    [InlineData("bounds_offset", 0, 30f, -40f, -22f, 66f)] // centre (30, -40), size (10, 20): w = ceil(10 - 30) = -20, h = ceil(20 + 40) = 60, each x 1.1 rounded up
    [InlineData("bounds_union", 0, 50f, 0f, 66f, 22f)]
    [InlineData("matrix", 0, 65f, -50f, -5f, 77f)]
    [InlineData("bones_flatten", 0, 25f, -32f, 17f, 58f)]
    [InlineData("tween", 0, 0f, 0f, 11f, 22f)]
    [InlineData("tween", 1, 27.5f, 10f, -13f, 11f)]
    [InlineData("zero_only", 2, 0f, 0f, 0f, 0f)] // nothing drawn: a zero box (Klei leaves it uninitialised)
    public void Frame_BoundsFollowKleisExtendBoundingBoxLiterally(string name, int frame, float x, float y, float w, float h)
    {
        var f = ScmlBakeKit.Bake(ScmlBakeKit.Project(ScmlBakeKit.Xml(name))).Anim.Animations[0].Frames[frame];

        Assert.Equal(x, f.X, 1e-3f);
        Assert.Equal(y, f.Y, 1e-3f);
        Assert.Equal(w, f.Width, 1e-3f);
        Assert.Equal(h, f.Height, 1e-3f);
    }

    [Fact]
    public void Bounds_UseTheFrameNumberAsAnIndexIntoTheSymbolsFrameList()
    {
        // Frame number 1 of "mix" is the second file in the list (number 2: 30 x 40, build pivot (15, 20)).
        string xml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(
                0,
                "nc",
                50,
                [new("p", [(0, ScmlBakeKit.Obj(file: 1, pivotAttributes: ScmlBakeKit.MixPivot))])]
            ),
            ScmlBakeKit.NonContiguousFolders
        );

        var f = ScmlBakeKit.Bake(xml).Anim.Animations[0].Frames[0];

        Assert.Equal((15f, 20f, 17f, 22f), (f.X, f.Y, f.Width, f.Height));
    }

    [Fact]
    public void Bounds_SkipAnElementWhoseFrameNumberIsPastTheEnd_AndWarnOnce()
    {
        string xml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(
                0,
                "nc",
                50,
                [
                    new("p", [(0, ScmlBakeKit.Obj(file: 1, pivotAttributes: ScmlBakeKit.MixPivot))]),
                    new("q", [(0, ScmlBakeKit.Obj(file: 3, pivotAttributes: ScmlBakeKit.MixPivot))]),
                ]
            ),
            ScmlBakeKit.NonContiguousFolders
        );

        var r = ScmlBakeKit.Bake(xml);

        var frame = r.Anim.Animations[0].Frames[0];
        Assert.Equal(2, frame.Elements.Count); // the skipped element is still written
        Assert.Equal((15f, 20f, 17f, 22f), (frame.X, frame.Y, frame.Width, frame.Height)); // but does not extend the box
        Assert.Equal(
            new[] { "Frame 3 of animation symbol mix is being used by the animation but not defined by the build." },
            r.Warnings
        );
    }
}
