namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

[Trait("Category", "Corpus")]
public class ScmlBakerOracleTests
{
    [Fact]
    public void Bake_MatchesScmlExeOnTheObjectTimelineRules()
    {
        string scml = ScmlBakeKit.Project(string.Concat(ScmlBakeKit.RuleNames.Select(ScmlBakeKit.Rule)));

        var ours = ScmlBakeKit.Bake(scml).Anim;
        var klei = ScmlBakeKit.Klei(scml, "rules");

        Assert.Equal(ScmlBakeKit.RuleNames.Length, klei.Animations.Count);
        ScmlBakeKit.AssertSameAnim(ours, klei, bounds: false);
    }
}
