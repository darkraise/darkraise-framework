using System.Collections.Immutable;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

public class QuestGameStateTests
{
    private static QuestGameState Sample() =>
        new()
        {
            Phase = QuestPhase.Location,
            LocationId = 3,
            ParamValues = [1, 2.5],
            ParamShow = [true, false],
            JumpedCount = ImmutableDictionary<int, int>.Empty.Add(7, 1),
            AleaState = [0.1, 0.2, 0.3, 1],
            AleaSeed = "seed",
        };

    [Fact]
    public void Equal_states_with_separate_collections_compare_equal()
    {
        var a = Sample();
        var b = Sample();
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a.Digest(), b.Digest());
    }

    [Fact]
    public void Any_field_change_breaks_equality()
    {
        var a = Sample();
        Assert.NotEqual(a, a with { ParamValues = [1, 2.6] });
        Assert.NotEqual(a, a with { JumpedCount = a.JumpedCount.SetItem(7, 2) });
        Assert.NotEqual(a, a with { ImageName = "x" });
        Assert.NotEqual(a, a with { PerformedJumps = [5] });
    }

    [Fact]
    public void Null_and_empty_names_digest_differently()
    {
        var a = Sample();
        Assert.NotEqual(a with { ImageName = null }, a with { ImageName = "" });
    }

    [Theory]
    [InlineData(5.0, "5")]
    [InlineData(-3.0, "-3")]
    [InlineData(-0.0, "0")]
    [InlineData(2.5, "2.5")]
    [InlineData(2000000000.0, "2000000000")]
    [InlineData(9007199254740993.0, "9007199254740992")]
    [InlineData(1152921504606846976.0, "1152921504606847000")]
    [InlineData(-1152921504606846976.0, "-1152921504606847000")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(1e21, "1e+21")]
    [InlineData(1.5e22, "1.5e+22")]
    [InlineData(0.1 + 0.2, "0.30000000000000004")]
    [InlineData(0.000001, "0.000001")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(123.456, "123.456")]
    public void JsNumber_formats_like_javascript(double value, string expected) => Assert.Equal(expected, JsNumber.Format(value));
}
