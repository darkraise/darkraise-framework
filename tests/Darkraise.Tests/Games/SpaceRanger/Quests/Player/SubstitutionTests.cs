using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream src/test/09-substitution.ts, row for row.</summary>
public class SubstitutionTests
{
    private static readonly Dictionary<string, string> Player = new()
    {
        ["Ranger"] = "MyName",
        ["Player"] = "Player",
        ["FromPlanet"] = "FromPlanet",
        ["FromStar"] = "FromStar",
        ["ToPlanet"] = "ToPlanet",
        ["ToStar"] = "<ToStar>",
        ["Date"] = "Date",
        ["Day"] = "Day",
        ["Money"] = "Money",
        ["CurDate"] = "CurDate",
    };

    private static QuestParameter Param(params (int From, int To, string Text)[] ranges)
    {
        var p = new QuestParameter();
        foreach (var (from, to, text) in ranges)
            p.Ranges.Add(
                new QuestParameterRange
                {
                    From = from,
                    To = to,
                    Text = text,
                }
            );
        return p;
    }

    private static readonly QuestParameter[] Params =
    [
        Param((0, 20, "Param1valueString")),
        Param((0, 5, "Fial"), (5, 21, "Фиал"), (21, 26, "Bottle")),
        Param((30, 30, "Lol [d1]")),
    ];

    [Theory]
    [InlineData("", "")]
    [InlineData("lol kek", "lol kek")]
    [InlineData("У вас [p3] кредитов", "У вас <clr>30<clrEnd> кредитов")]
    [InlineData("Boo {2+3}", "Boo <clr>5<clrEnd>")]
    [InlineData("Boo {2+[10..20]}", "Boo <clr>17<clrEnd>")]
    [InlineData("Lol <Ranger><Ranger>", "Lol <clr>MyName<clrEnd><clr>MyName<clrEnd>")]
    [InlineData("Special char <ToStar>", "Special char <clr><ToStar><clrEnd>")]
    [InlineData("Diamond <>", "Diamond <clr>20<clrEnd>")]
    [InlineData("Один [d2]", "Один <clr>Фиал<clrEnd>")]
    [InlineData("Один [d2:25]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Один [d2:10+15]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Один [d2:{25}]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Один [d2:{10+15}]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Один [d2:[p1] + 15]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Один [d2:{[p1] + 15}]", "Один <clr>Bottle<clrEnd>")]
    [InlineData("Deep [d3]", "Deep <clr>Lol <clr>Param1valueString<clrEnd><clrEnd>")]
    [InlineData("Random [d1:[10..20]]", "Random <clr>Param1valueString<clrEnd>")]
    [InlineData("Random [d1:{[10..20]}]", "Random <clr>Param1valueString<clrEnd>")]
    [InlineData("Spaces [d2: { 6  -    3    }    ] ", "Spaces <clr>Fial<clrEnd> ")]
    [InlineData("Multiple [d1] [d1]", "Multiple <clr>Param1valueString<clrEnd> <clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d] [d1]", "Incorrect [d] <clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d:] [d1]", "Incorrect [d:] <clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d[d1]", "Incorrect [d<clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d:{3+5] [d1]", "Incorrect [d:{3+5] <clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d:4+] [d1]", "Incorrect [d:4+] <clr>Param1valueString<clrEnd>")]
    [InlineData("Incorrect [d:4+[[] [d1]", "Incorrect [d:4+[[] <clr>Param1valueString<clrEnd>")]
    [InlineData("Unknown param [d666]", "Unknown param <clr>UNKNOWN_PARAM<clrEnd>")]
    public void Substitutes_like_upstream(string input, string expected) =>
        Assert.Equal(
            expected,
            QuestSubstitution.Substitute(input, Player, [10, 20, 30], Params, new DeterministicRandom(5, 6, 7), 1)
        );

    [Fact]
    public void A_self_referencing_range_text_stops_at_the_depth_cap()
    {
        var loop = Param((0, 100, "again [d1]"));
        var ex = Assert.Throws<QuestPlayException>(() =>
            QuestSubstitution.Substitute("[d1]", Player, [10], [loop], new DeterministicRandom(), null)
        );
        Assert.Contains("32", ex.Message);
    }

    [Fact]
    public void A_failing_formula_is_a_play_error_naming_the_formula()
    {
        var ex = Assert.Throws<QuestPlayException>(() =>
            QuestSubstitution.Substitute("x {[p9] + 1}", Player, [10], Params, new DeterministicRandom(), null)
        );
        Assert.Contains("[p9] + 1", ex.Message);
    }
}
