using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// What a document's sheets and styles may keep: past it the rest is left out and named, and a page's scripts are told of it.
[Trait("Category", "Webview")]
public sealed class CssBudgetTests
{
    private static string Rules(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $".a{i}{{--v{i}:1}}"));

    [Fact]
    public void A_sheet_too_large_is_cut_and_read_again_when_there_is_room()
    {
        var sheet = new ParsedSheet(Rules(200));
        var small = new CssBudget(50_000, meter: null);
        StyleSheet cut = sheet.Read(small);
        Assert.Equal(CssLimitHits.Memory, cut.LimitHits);
        Assert.InRange(cut.Rules.Count, 10, 199);
        Assert.Same(StyleSheet.LeftOut, new ParsedSheet("a{}").Read(small));

        Assert.Same(cut, sheet.Read(new CssBudget(50_000, meter: null)));
        var large = new CssBudget(1_000_000, meter: null);
        StyleSheet whole = sheet.Read(large);
        Assert.Equal((CssLimitHits.None, 200), (whole.LimitHits, whole.Rules.Count));
        long taken = large.Taken;
        Assert.InRange(taken, 2 * sheet.Text.Length, 1_000_000);
        Assert.Same(whole, sheet.Read(large));
        Assert.Equal(2 * taken, large.Taken);
    }

    [Theory]
    [InlineData("a{background:none;border:0;font:inherit}")]
    [InlineData("a,a,a,a,a,a{top:0}")]
    [InlineData("a{grid-template-columns:1px 2px 3px 4px 5px 6px 7px 8px}")]
    [InlineData("a{b:c;&:hover .d > .e + .f{top:0}}")]
    public void Rules_past_the_budget_are_left_out_and_reported_once(string rule)
    {
        var issues = new CssIssueLog();
        var input = new CssSheetInput(
            StyleSheet.Parse(string.Concat(Enumerable.Repeat(rule, 500))),
            CssOrigin.Author,
            MediaQueryList.All,
            null,
            0,
            0
        );
        var reading = new CssBudget(50_000, meter: null);
        CascadeRuleSet rules = CascadeRuleSet.Build([input], CssMedia.Default, null, issues, reading: reading);
        Assert.True(reading.IsSpent);
        Assert.InRange(rules.RuleCount, 1, 400);
        Assert.Equal(1, Assert.Single(issues.Items, i => i.Kind == CssIssueKind.SheetLimit).Count);
    }

    [Fact]
    public void Sheets_count_against_the_scripts_that_make_them()
    {
        HtmlDocument document = HtmlDocument.Parse("<p>a</p>");
        using var engine = new StyleEngine(document);
        engine.Update();
        long before = engine.HeldBytes(long.MaxValue);
        long told = 0;
        engine.Kept = bytes => told += bytes;
        HtmlElement style = document.CreateElement("style");
        style.AppendChild(document.CreateTextNode(".z{" + string.Concat(Enumerable.Repeat("--v:1;", 2000)) + "}"));
        document.Head!.AppendChild(style);
        engine.Update();
        long held = engine.HeldBytes(long.MaxValue) - before;
        Assert.InRange(held, 2000 * 300, 2000 * 1000);
        Assert.True(told >= held);
        document.Head.RemoveChild(style);
        engine.Update();
        Assert.InRange(engine.HeldBytes(long.MaxValue), 0, before);
    }

    // The root gets another table at each change, and the element that came before it keeps the one it has a change of.
    [Fact]
    public void Tables_of_custom_properties_that_elements_keep_are_counted()
    {
        string root = string.Concat(Enumerable.Range(0, 400).Select(i => $"--v{i}:{i}px;"));
        HtmlDocument document = HtmlDocument.Parse($"<style>:root{{{root}}}</style>");
        using var engine = new StyleEngine(document);
        engine.Update();
        long before = engine.HeldBytes(long.MaxValue);
        for (int i = 0; i < 100; i++)
        {
            document.DocumentElement!.SetAttribute("style", $"margin-top:{i % 2}px");
            HtmlElement child = document.CreateElement("i");
            child.SetAttribute("style", "--own:1");
            document.DocumentElement.AppendChild(child);
            engine.Update();
        }
        Assert.InRange(engine.HeldBytes(long.MaxValue) - before, 100 * 400 * 48, 100 * 400 * 100);
    }

    [Fact]
    public void Elements_past_the_most_styles_are_not_shown()
    {
        HtmlDocument document = HtmlDocument.Parse(
            string.Concat(Enumerable.Range(0, 300).Select(i => $"<p style='margin-top:{i}px'>a</p>"))
        );
        using var engine = new StyleEngine(document) { MaxStyleBytes = 200_000 };
        HtmlElement[] all = [.. document.Body!.DescendantElements()];
        Assert.Equal("block", engine.GetComputedStyle(all[0]).GetPropertyValue("display"));
        Assert.Equal("none", engine.GetComputedStyle(all[^1]).GetPropertyValue("display"));
        Assert.Same(engine.GetComputedStyle(all[^1]), engine.GetComputedStyle(all[^2]));
        Assert.Equal(1, Assert.Single(engine.Issues, i => i.Kind == CssIssueKind.StyleSize).Count);
    }

    [Fact]
    public void Pseudo_elements_of_elements_that_share_a_style_share_theirs()
    {
        HtmlDocument document = HtmlDocument.Parse("<style>i::before{content:'a'}</style><i></i><i></i><i class=b></i>");
        using var engine = new StyleEngine(document);
        HtmlElement[] all = [.. document.Body!.DescendantElements()];
        ComputedStyle before = engine.GetComputedStyle(all[0], "::before");
        Assert.Same(before, engine.GetComputedStyle(all[1], "::before"));
        Assert.NotSame(before, engine.GetComputedStyle(all[1], "::after"));
    }

    // The picture chosen from a set keeps all of them.
    [Fact]
    public void The_pictures_of_a_set_count_with_the_one_that_is_shown()
    {
        string other = new('x', 10_000);
        var set = new CssImageSet([
            new(new CssUrl("a.png"), 1, "1x", null),
            new(new CssUrl(other), 2, "2x", null),
            new(new CssUrl("b.png"), 3, "3x", other),
        ]);

        Assert.InRange(CssMemory.Of(set.Choose(1)), 40_000, 42_000);
    }

    [Fact]
    public void Names_for_the_glyphs_of_many_families_are_counted()
    {
        string names = string.Concat(Enumerable.Range(0, 100).Select(i => $"n{i}:1;"));
        long one = Taken("A");
        Assert.Equal(one, Taken(string.Join(',', Enumerable.Repeat("A", 500))));
        Assert.Equal(one, Taken("A,a"));
        Assert.InRange(
            Taken(string.Join(',', Enumerable.Range(0, 500).Select(i => $"A{i}"))) - one,
            499 * 100 * 32,
            long.MaxValue
        );

        long Taken(string families)
        {
            var input = new CssSheetInput(
                StyleSheet.Parse($"@font-feature-values {families}{{@styleset{{{names}}}}}"),
                CssOrigin.Author,
                MediaQueryList.All,
                null,
                0,
                0
            );
            var reading = new CssBudget(100_000_000, meter: null);
            CascadeRuleSet.Build([input], CssMedia.Default, null, new CssIssueLog(), reading: reading);
            return reading.Taken;
        }
    }
}
