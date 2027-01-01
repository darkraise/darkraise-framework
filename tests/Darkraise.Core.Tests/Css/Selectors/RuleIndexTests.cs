using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Selectors;

[Trait("Category", "Webview")]
public sealed class RuleIndexTests
{
    private const string Page =
        "<div id=a class='x y'><p class=x>1</p><p id=b class='y z'><i class=z>2</i></p></div><div id=c><b class='x z'>3</b><u>4</u></div>";

    private static readonly string[] Parts =
    [
        ".x",
        ".y",
        ".z",
        "#a",
        "#b",
        "p",
        "i",
        "b",
        "*",
        ":first-child",
        "[class]",
        ":hover",
    ];

    private static string Compound(Random random, int depth) =>
        random.Next(depth > 2 ? 3 : 7) switch
        {
            < 3 => Parts[random.Next(Parts.Length)],
            3 => $":is({List(random, depth + 1)})",
            4 => $":where({List(random, depth + 1)}){Parts[random.Next(3)]}",
            5 => $":where({List(random, depth + 1)}):is({List(random, depth + 1)})",
            _ => $":not({List(random, depth + 1)})",
        };

    private static string List(Random random, int depth) =>
        string.Join(
            ", ",
            Enumerable
                .Range(0, random.Next(1, depth == 1 && random.Next(9) == 0 ? 40 : 4))
                .Select(_ => (random.Next(3) == 0 ? "div " : "") + Compound(random, depth))
        );

    private static List<CascadeRule> Candidates(StyleEngine engine, HtmlElement element)
    {
        var found = new List<CascadeRule>();
        engine.Rules.CollectCandidates(element, CssPseudoElement.None, withContent: false, RuleReach.Tree, found);
        return [.. found.Where(rule => rule.Origin == CssOrigin.Author)];
    }

    [Fact]
    public void An_element_is_given_each_rule_that_matches_it_once()
    {
        var random = new Random(5);
        for (int round = 0; round < 300; round++)
        {
            string css = string.Concat(
                Enumerable
                    .Range(0, 6)
                    .Select(_ => $"{List(random, 0)} {{ left: 1px; &{Parts[random.Next(3)]}, & {{ top: 1px }} }} ")
            );
            HtmlDocument document = HtmlDocument.Parse($"<style>{css}</style>{Page}");
            using var engine = new StyleEngine(document);
            engine.Update();
            foreach (HtmlElement element in document.DescendantElements())
            {
                List<CascadeRule> found = Candidates(engine, element);
                Assert.Equal(found.Count, found.Distinct().Count());
                Assert.Equal(
                    engine.Rules.InOrder.Count(rule =>
                        rule.Origin == CssOrigin.Author && SelectorMatcher.Matches(rule.Selector, element, engine.Context)
                    ),
                    found.Count(rule => SelectorMatcher.Matches(rule.Selector, element, engine.Context))
                );
            }
        }
    }

    [Theory]
    [InlineData(":is(.x, #b) { left: 0 }", "a", 1)]
    [InlineData(":is(.x, #b) { left: 0 }", "c", 0)]
    [InlineData(":where(div, .x.y) { left: 0 }", "a", 1)]
    [InlineData(":where(p, :is(.z, .k)) { left: 0 }", "c", 0)]
    [InlineData(".z, .y { & { left: 0 } }", "c", 0)]
    [InlineData(":is(.z, :hover) { left: 0 }", "c", 1)]
    [InlineData(":not(.z) { left: 0 }", "c", 1)]
    public void A_rule_of_a_list_is_asked_where_the_list_names_the_element(string css, string id, int count)
    {
        HtmlDocument document = HtmlDocument.Parse($"<style>{css}</style>{Page}");
        using var engine = new StyleEngine(document);
        engine.Update();
        Assert.Equal(count, Candidates(engine, document.GetElementById(id)!).Count);
    }
}
