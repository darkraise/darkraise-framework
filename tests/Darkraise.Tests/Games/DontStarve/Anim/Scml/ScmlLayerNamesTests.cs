namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;

public class ScmlLayerNamesTests
{
    [Theory]
    [InlineData("leg_0", "leg")]
    [InlineData("hat1", "ha")]
    [InlineData("face_0_0", "face")]
    [InlineData("headbase_hat_0_1", "headbase_hat")]
    [InlineData("arm_0_2", "arm")]
    [InlineData("x10", "x")]
    [InlineData("0leg", "0leg")]
    [InlineData("1leg", "1leg")]
    [InlineData("0", "0")]
    [InlineData("a0", "")]
    [InlineData("x/y_1", "y")]
    [InlineData("arm/leg_0", "leg")]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    public void Cut_AppliesKleisTwoCutsThenTakesThePartAfterTheLastSlash(string timeline, string expected) =>
        Assert.Equal(expected, ScmlLayerNames.Cut(timeline));

    [Fact]
    public void Cut_OfNoName_IsEmpty() => Assert.Equal("", ScmlLayerNames.Cut(null));

    [Theory]
    [InlineData("walk_up", "walk", (byte)2)]
    [InlineData("walk_down", "walk", (byte)8)]
    [InlineData("walk_side", "walk", (byte)5)]
    [InlineData("walk_left", "walk", (byte)4)]
    [InlineData("walk_right", "walk", (byte)1)]
    [InlineData("walk_upside", "walk", (byte)48)]
    [InlineData("walk_downside", "walk", (byte)192)]
    [InlineData("walk_upleft", "walk", (byte)32)]
    [InlineData("walk_upright", "walk", (byte)16)]
    [InlineData("walk_downleft", "walk", (byte)128)]
    [InlineData("walk_downright", "walk", (byte)64)]
    [InlineData("walk_45s", "walk", (byte)240)]
    [InlineData("walk_90s", "walk", (byte)15)]
    [InlineData("idle", "idle", (byte)255)]
    [InlineData("up", "up", (byte)255)]
    [InlineData("walk_UP", "walk_UP", (byte)255)]
    [InlineData("a_up_side", "a_up", (byte)5)]
    [InlineData("_up", "", (byte)2)]
    public void Facing_StripsTheFirstMatchingSuffixOfBuildAnimationPy(string animation, string name, byte facing) =>
        Assert.Equal((name, (AnimFacing)facing), ScmlLayerNames.Facing(animation));
}
