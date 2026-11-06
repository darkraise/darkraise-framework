namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim.Scml;

public class ScmlBakerBonesTests
{
    private static ScmlBakeResult BakeExtra(string name) => ScmlBakeKit.Bake(ScmlBakeKit.Project(ScmlBakeKit.Extra(name)));

    [Fact]
    public void Bones_FlattenParentFirst_AndMoveTheObjectsParentedToThem()
    {
        var animation = Assert.Single(BakeExtra("bones_flatten").Anim.Animations);

        Assert.Equal(4, animation.Frames.Count);
        // child bone in the world: position (10, 10), 90 degrees, scale 2; the object ends at (10, 12) turned 90 degrees at scale 2.
        ScmlBakeKit.AssertMatrix(Assert.Single(animation.Frames[0].Elements), 0, -2, 2, 0, 10, -12);
        Assert.Single(animation.Frames[1].Elements);
        Assert.Empty(animation.Frames[2].Elements); // the object timeline itself ends 25 ms after its only key
    }

    [Fact]
    public void Bones_AreNeverCut_TheFirstPoseHoldsBeforeTheFirstKeyAndTheLastPoseAfterTheLast()
    {
        var frames = BakeExtra("bones_sampling").Anim.Animations[0].Frames;

        Assert.Equal(8, frames.Count);
        float[] x = [0, 50, 100, 100, 100, 100, 100, 100];
        for (int f = 0; f < x.Length; f++)
            ScmlBakeKit.AssertMatrix(Assert.Single(frames[f].Elements), 1, 0, 0, 1, x[f], 0);
    }

    [Fact]
    public void ABonesOnlyAnimation_CompilesToEmptyFramesWithZeroBoxes()
    {
        var animation = Assert.Single(BakeExtra("bones_only").Anim.Animations);

        Assert.Equal(4, animation.Frames.Count);
        Assert.All(animation.Frames, f => Assert.Empty(f.Elements));
        Assert.All(animation.Frames, f => Assert.Equal((0f, 0f, 0f, 0f), (f.X, f.Y, f.Width, f.Height)));
    }

    [Fact]
    public void ABoneTimelineAbsentFromTheFirstMainlineKey_IsRefusedWithKleisMessage()
    {
        string xml = ScmlBakeKit.Project(
            "<animation id=\"0\" name=\"mb\" length=\"100\"><mainline><key id=\"0\" time=\"0\"><object_ref id=\"0\" timeline=\"1\" key=\"0\" z_index=\"0\" /></key></mainline>"
                + $"<timeline id=\"0\" name=\"arm\" object_type=\"bone\"><key id=\"0\" time=\"0\" spin=\"1\">{ScmlBakeKit.BoneKey()}</key></timeline>"
                + $"<timeline id=\"1\" name=\"o\"><key id=\"0\" time=\"0\" spin=\"1\">{ScmlBakeKit.Obj()}</key></timeline></animation>"
        );

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlBakeKit.Bake(xml));

        Assert.Equal("Bone 'arm' doesn't exist on first key frame.", ex.Message);
    }
}
