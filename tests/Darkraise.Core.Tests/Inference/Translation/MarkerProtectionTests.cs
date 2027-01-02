using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Translation;

namespace Darkraise.Tests.Inference.Translation;

public sealed class MarkerProtectionTests
{
    private static readonly Dictionary<string, int> Markers = new()
    {
        ["⦃T0⦄"] = 10,
        ["⦃T1⦄"] = 11,
        ["⦃T2⦄"] = 12,
        ["⦃V0⦄"] = 20,
        ["⦃V1⦄"] = 21,
        ["⦃V2⦄"] = 22,
    };

    private static readonly MarkerProtection Protection = new(
        SpaceRangerText.Placeholders,
        SpaceRangerText.FormatTags,
        SpaceRangerText.Formulas,
        Markers
    );

    [Fact]
    public void Each_kind_is_counted_alone_and_the_outer_token_holds_the_inner_one()
    {
        Assert.Equal(
            [("<clr>", true), ("<Player>", false), ("[d1:<clr>]", false), ("<clrEnd>", true)],
            Find("<clr>Я <Player> [d1:<clr>]<clrEnd>")
        );
        Assert.Equal([10, 20, 21, 11], Protection.ChooseMarkers(Whole("<clr>Я <Player> [d1:<clr>]<clrEnd>"))!);
        Assert.Equal([20, 21, 22], Protection.ChooseMarkers(Whole("<A> <A> <A>"))!);
        Assert.Null(Protection.ChooseMarkers(Whole("<A> <A> <A> <A>")));

        static IEnumerable<(string, bool)> Find(string text) =>
            Protection.Find(text).Select(token => (text.Substring(token.Start, token.Length), token.IsTag));
    }

    [Fact]
    public void A_formula_has_a_marker_of_its_own_if_the_model_knows_one()
    {
        const string text = "Ещё {[p1]+1} из [p2]";
        MarkerProtection knows = new(
            SpaceRangerText.Placeholders,
            SpaceRangerText.FormatTags,
            SpaceRangerText.Formulas,
            new Dictionary<string, int>(Markers) { ["⦃F0⦄"] = 30 }
        );

        Assert.Equal([30, 20], knows.ChooseMarkers(new Passage(text, 0, text.Length, knows.Find(text)))!);
        Assert.Equal([20, 21], Protection.ChooseMarkers(Whole(text))!);
    }

    [Fact]
    public void Empty_matches_are_no_tokens()
    {
        MarkerProtection protection = new(new Regex("x*"), null, null, Markers);

        Assert.Equal([new KeptToken(1, 2, TokenKind.Value)], protection.Find("axxb"));
        Assert.True(protection.AreKept("axxb", "bxxa"));
    }

    [Theory]
    [InlineData("<s={><>s}", "<s={> <>")]
    [InlineData("{<a}><Player>", "{<a} <Player>")]
    [InlineData("<a={><b={>c}[p1]", "<a={> <b={> [p1]")]
    public void A_token_that_another_overlaps_hides_none_behind_it(string text, string tokens) =>
        Assert.Equal(tokens, string.Join(' ', Protection.Find(text).Select(token => text.Substring(token.Start, token.Length))));

    [Fact]
    public void A_pattern_that_reads_from_right_to_left_is_refused() =>
        Assert.Throws<ArgumentException>(() =>
            new MarkerProtection(new Regex("x", RegexOptions.RightToLeft), null, null, Markers)
        );

    // The source, what the model writes, and the translation.
    [Theory]
    [InlineData("Привет, <Player>!", "Hello, {0}!", "Hello, <Player>!")]
    [InlineData("<Player> привёз <0> тонн руды", "{0} brought {1} tons of ore", "<Player> brought <0> tons of ore")]
    [InlineData("<Player>, здравствуй", "Hello, {0}", "Hello, <Player>")]
    [InlineData("Здравствуй, <Player>", "{0}, hello", "<Player>, hello")]
    [InlineData("Здравствуй, <Player>", "{0} hello", "<Player> hello")]
    [InlineData("Ждёт <clr>приказа<clrEnd>, потом летит", "It {0} waits {1} , then flies", "It <clr>waits<clrEnd>, then flies")]
    [InlineData("Ждёт <clr>приказа<clrEnd>. Летит", "It waits {0} for {1} orders", "It waits <clr>for<clrEnd> orders")]
    [InlineData("Первая<br>вторая", "First {0} second", "First<br>second")]
    [InlineData("Первая <br> вторая", "First {0} second", "First <br> second")]
    [InlineData("Цена <0>-<1> кр.", "Price {0} - {1} cr.", "Price <0>-<1> cr.")]
    [InlineData("Корабль «<Ship>» готов", "The ship \" {0} \" is ready", "The ship \"<Ship>\" is ready")]
    [InlineData("Корабль \"<Ship>\" готов", "The ship \" {0} \" is ready", "The ship \"<Ship>\" is ready")]
    [InlineData("Корабль \"<Ship>\" готов", "The ship {0} is ready", "The ship <Ship> is ready")]
    [InlineData("День:\u00A0\u00A0<Player>  <0>\tздесь", "Day {0}{1}here", "Day\u00A0\u00A0<Player>  <0>\there")]
    [InlineData("<clr><Player><clrEnd> здесь", "{0} {1} {2} is here", "<clr><Player><clrEnd> is here")]
    public void Spaces_beside_a_token_are_those_of_the_source_as_far_as_the_translation_allows(
        string source,
        string written,
        string expected
    )
    {
        Passage passage = Whole(source);
        int[] markers = Protection.ChooseMarkers(passage)!;
        List<MarianPart> parts = [];
        foreach (string piece in Regex.Split(written, @"(\{\d\})"))
            parts.Add(piece.StartsWith('{') ? new("", markers[piece[1] - '0']) : new(piece));

        Assert.Equal(expected, MarkerProtection.Restore(passage, markers, parts));
    }

    [Fact]
    public void A_translation_needs_each_marker_once_and_the_tags_in_their_order()
    {
        Passage passage = Whole("<clr>Я<clrEnd> <Player> и <Ranger>");

        Assert.NotNull(Restore(10, 11, 20, 21));
        Assert.NotNull(Restore(21, 10, 20, 11));
        Assert.Null(Restore(11, 10, 20, 21));
        Assert.Null(Restore(10, 11, 20));
        Assert.Null(Restore(10, 11, 20, 20));
        Assert.Null(Restore(10, 11, 20, 21, 21));
        Assert.Null(Restore(10, 11, 20, 21, 22));

        string? Restore(params int[] written) =>
            MarkerProtection.Restore(
                passage,
                Protection.ChooseMarkers(passage)!,
                [new("I"), .. written.Select(marker => new MarianPart("", marker))]
            );
    }

    [Fact]
    public void Tokens_are_kept_when_they_are_the_same_and_the_tags_in_order()
    {
        Assert.True(Protection.AreKept("<A><clr><B><br>", "<B><clr> <A> <br>"));
        Assert.False(Protection.AreKept("<A><clr><br>", "<A><br><clr>"));
        Assert.False(Protection.AreKept("<A><A><B>", "<A><B><B>"));
        Assert.False(Protection.AreKept("<A>", "<a>"));
        Assert.False(Protection.AreKept("A", "[p1]"));
    }

    private static Passage Whole(string text) => new(text, 0, text.Length, Protection.Find(text));
}
