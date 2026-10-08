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
    public void JsNumber_formats_like_javascript(double value, string expected) => Assert.Equal(expected, JsNumber.Format(value));
}
