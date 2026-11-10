namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim.Scml;

[Trait("Category", "Corpus")]
public class ScmlBakerBonesOracleTests
{
    [Fact]
    public void Bake_MatchesScmlExeIncludingBonesAndFrameBounds()
    {
        string scml = ScmlBakeKit.Project(
            string.Concat(ScmlBakeKit.RuleNames.Select(ScmlBakeKit.Rule))
                + string.Concat(ScmlBakeKit.ExtraNames.Select(ScmlBakeKit.Extra))
        );

        var ours = ScmlBakeKit.Bake(scml).Anim;
        var klei = ScmlBakeKit.Klei(scml, "rules-bones");

        Assert.Equal(ScmlBakeKit.RuleNames.Length + ScmlBakeKit.ExtraNames.Length, klei.Animations.Count);
        ScmlBakeKit.AssertSameAnim(ours, klei, bounds: true);
    }

    [Fact]
    public void Bake_MatchesScmlExeOnNonContiguousFrameNumbers()
    {
        // Frame numbers 1, 2 and 3; only numbers 1 and 2 are drawn, so Klei skips nothing (it would print a broken warning).
        string scml = ScmlBakeKit.Project(
            ScmlBakeKit.AnimationXml(
                0,
                "nc",
                50,
                [
                    new("p", [(0, ScmlBakeKit.Obj(file: 1, pivotAttributes: ScmlBakeKit.MixPivot))]),
                    new("q", [(0, ScmlBakeKit.Obj(file: 2))]),
                ]
            ),
            ScmlBakeKit.NonContiguousFolders
        );

        var ours = ScmlBakeKit.Bake(scml).Anim;
        var klei = ScmlBakeKit.Klei(scml, "noncontiguous", ScmlBakeKit.NonContiguousImages);

        ScmlBakeKit.AssertSameAnim(ours, klei, bounds: true);
    }

    [Fact]
    public void AMissingBone_IsRefusedByScmlExeWithTheSameCause()
    {
        string scml = ScmlBakeKit.Project(
            "<animation id=\"0\" name=\"mb\" length=\"100\"><mainline><key id=\"0\" time=\"0\"><object_ref id=\"0\" timeline=\"1\" key=\"0\" z_index=\"0\" /></key></mainline>"
                + $"<timeline id=\"0\" name=\"arm\" object_type=\"bone\"><key id=\"0\" time=\"0\" spin=\"1\">{ScmlBakeKit.BoneKey()}</key></timeline>"
                + $"<timeline id=\"1\" name=\"o\"><key id=\"0\" time=\"0\" spin=\"1\">{ScmlBakeKit.Obj()}</key></timeline></animation>"
        );

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlBakeKit.Bake(scml));
        var run = ScmlBakeKit.KleiRun(scml, "missing-bone");

        Assert.NotEqual(0, run.ExitCode);
        Assert.Null(run.ZipPath);
        Assert.Contains("ERROR: " + ex.Message, run.Output);
    }
}
