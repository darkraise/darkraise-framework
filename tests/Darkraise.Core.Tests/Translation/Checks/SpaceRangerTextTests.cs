using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Quests.Player;
using Darkraise.Games.SpaceRanger.Translation;

namespace Darkraise.Tests.Translation.Checks;

public sealed class SpaceRangerTextTests
{
    [Theory]
    [InlineData("<br>")]
    [InlineData("<BR>")]
    [InlineData("<clr>")]
    [InlineData("<clrEnd>")]
    [InlineData("<ClrEND>")]
    [InlineData("<color=0,128,255>")]
    [InlineData("<Color=red>")]
    [InlineData("</color>")]
    [InlineData("<fix>")]
    [InlineData("</fix>")]
    [InlineData("<format=left,3>")]
    [InlineData("<td=120>")]
    [InlineData("<font size=3>")]
    [InlineData("</b>")]
    public void A_tag_of_the_form_is_only_a_format_tag(string tag)
    {
        var text = $"Before {tag}after";

        Assert.Equal([tag], Found(SpaceRangerText.FormatTags, text));
        Assert.Empty(Found(SpaceRangerText.Placeholders, text));
        Assert.Equal([tag], Found(SpaceRangerText.ProtectedText, text));
    }

    [Theory]
    [InlineData("<>")]
    [InlineData("<0>")]
    [InlineData("<12>")]
    [InlineData("<Value1>")]
    [InlineData("<first_name>")]
    [InlineData("<First Name>")]
    [InlineData("<colors>")]
    [InlineData("<break>")]
    [InlineData("[sum2]")]
    [InlineData("[2..9]")]
    [InlineData("[p1]")]
    [InlineData("[p24]")]
    [InlineData("[d3]")]
    [InlineData("[d3:5]")]
    [InlineData("[d3:[p1]+1]")]
    [InlineData("[d12:([p1]*[p2]) mod [5..[p3]]]")]
    [InlineData("[d1:<clr>]")]
    [InlineData("{2*3}")]
    [InlineData("{[p1]*2 > [p2]}")]
    [InlineData("{[p1]<[p2]}")]
    public void A_value_is_only_a_placeholder(string value)
    {
        var text = $"Before {value}, after";

        Assert.Equal([value], Found(SpaceRangerText.Placeholders, text));
        Assert.Equal([value], Found(SpaceRangerText.ProtectedText, text));
    }

    [Fact]
    public void Every_key_of_the_quest_player_is_a_placeholder() =>
        Assert.All(QuestSubstitution.PlayerKeys, key =>
            Assert.Equal([$"<{key}>"], Found(SpaceRangerText.Placeholders, $"<{key}>"))
        );

    [Theory]
    [InlineData("1 < 2")]
    [InlineData("<unclosed")]
    [InlineData("<Далее>")]
    [InlineData("[1]")]
    [InlineData("[1..]")]
    [InlineData("[p]")]
    [InlineData("[P1]")]
    [InlineData("[p1:2]")]
    [InlineData("[d:1]")]
    [InlineData("[d1:")]
    [InlineData("[d1:(2+3)")]
    [InlineData("{unclosed")]
    public void Other_text_is_not_protected(string text) => Assert.Empty(Found(SpaceRangerText.ProtectedText, text));

    [Fact]
    public void Parts_beside_each_other_are_found_alone()
    {
        const string text = "<clr><Player><clrEnd>[d1:[p1]][p2]{1}<br><>";

        Assert.Equal(["<Player>", "[d1:[p1]]", "[p2]", "{1}", "<>"], Found(SpaceRangerText.Placeholders, text));
        Assert.Equal(["<clr>", "<clrEnd>", "<br>"], Found(SpaceRangerText.FormatTags, text));
        Assert.Equal(
            ["<clr>", "<Player>", "<clrEnd>", "[d1:[p1]]", "[p2]", "{1}", "<br>", "<>"],
            Found(SpaceRangerText.ProtectedText, text)
        );
    }

    [Fact]
    public void An_unclosed_formula_leaves_what_it_holds() =>
        Assert.Equal(["[p1]", "[d2]", "[p3]"], Found(SpaceRangerText.ProtectedText, "[d1:[p1]+[d2] and [p3]"));

    [Fact]
    public void A_formula_has_any_number_of_parameters()
    {
        var formula = $"[d1:({string.Join('+', Enumerable.Range(1, 2000).Select(i => $"[p{i}]"))})*[2..[p1]]]";

        Assert.Equal([formula], Found(SpaceRangerText.ProtectedText, $"Before {formula} after"));
        Assert.Equal([formula], Found(SpaceRangerText.Placeholders, $"Before {formula} after"));
    }

    // A pattern without a limit on the pieces of a formula takes minutes for this text.
    [Theory]
    [InlineData("[d1:", 0)]
    [InlineData("[d1:[p1]+", 1)]
    [InlineData("[d1:[1", 0)]
    public async Task A_long_text_of_unclosed_formulas_does_not_hang(string piece, int found)
    {
        var text = string.Concat(Enumerable.Repeat(piece, 800_000 / piece.Length));

        var count = Task.Run(() => SpaceRangerText.ProtectedText.Count(text), TestContext.Current.CancellationToken);

        Assert.Equal(
            found * (800_000 / piece.Length),
            await count.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken)
        );
    }

    private static string[] Found(Regex pattern, string text) => [.. pattern.Matches(text).Select(match => match.Value)];
}
