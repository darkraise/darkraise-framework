using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Selectors;

[Trait("Category", "Webview")]
public sealed class CssSelectorMatchingTests
{
    private const string Page = """
        <!DOCTYPE html><html><body>
        <div id="outer"><p id="para"><span id="leaf">x</span></p><a id="link" href="#leaf">l</a></div>
        <input id="box" type="checkbox"><input id="text"><select id="pick"><option id="o1">a</option><option id="o2">b</option></select>
        </body></html>
        """;

    [Fact]
    public void Hover_and_active_match_the_element_and_its_ancestors()
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        var context = new SelectorContext { Hovered = document.GetElementById("leaf"), Active = document.GetElementById("para") };

        Assert.Equal("html body outer para leaf", Ids(document, ":hover", context));
        Assert.Equal("html body outer para", Ids(document, ":active", context));
        Assert.Equal("", Ids(document, ":hover", SelectorContext.None));
    }

    [Fact]
    public void Focus_states_follow_the_focused_element()
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        var context = new SelectorContext { Focused = document.GetElementById("link") };

        Assert.Equal("link", Ids(document, ":focus", context));
        Assert.Equal("", Ids(document, ":focus-visible", context));
        Assert.Equal("html body outer link", Ids(document, ":focus-within", context));

        context.FocusVisible = true;
        Assert.Equal("link", Ids(document, ":focus-visible", context));
    }

    [Fact]
    public void Target_is_the_context_target()
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        Assert.Equal("leaf", Ids(document, ":target", new SelectorContext { Target = document.GetElementById("leaf") }));
        Assert.Equal("", Ids(document, ":target", SelectorContext.None));
    }

    // As Chrome 150 matches them.
    [Theory]
    [InlineData(":lang(en)", "b c")]
    [InlineData(":lang(en-US)", "b c")]
    [InlineData(":lang(e)", "")]
    [InlineData(":lang(sr-latn)", "e")]
    [InlineData(":lang(sr-RS)", "")]
    [InlineData(":dir(rtl)", "g h")]
    [InlineData(":not(:dir(ltr))", "g h")]
    [InlineData(":host", "")]
    [InlineData(":not(:host)", "html head body a b c d e g h i")]
    [InlineData(":is(::slotted(i), :host, #a)", "a")]
    [InlineData("::slotted(i), ::part(i)", "")]
    public void Languages_directions_and_shadow_hosts(string selector, string expected)
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<!doctype html><div id=a></div><div id=b lang=EN-us><i id=c></i><i id=d lang=''></i></div><p id=e lang=sr-Latn-RS></p>"
                + "<div id=g dir=RTL><i id=h></i><i id=i dir=auto>x</i></div>"
        );
        Assert.Equal(expected, Ids(document, selector, SelectorContext.None));
    }

    // As Chrome 150 matches them, א being a letter from right to left.
    [Theory]
    [InlineData("<p id=a dir=auto>א<b id=b>x</b><i id=c dir=ltr></i></p>", "a b")]
    [InlineData("<div dir=rtl><bdi id=a>x<b id=b></b></bdi><bdi id=c>א</bdi><bdi id=d></bdi></div>", "c")]
    [InlineData("<bdi id=a dir=foo>א</bdi><p id=b dir=auto>12</p>", "a")]
    [InlineData(
        "<div dir=rtl><input id=a type=tel><input id=b type=TEL dir=foo><input id=c><input id=d type=tel dir=auto value=א><input id=e dir=auto value=x><textarea id=f dir=auto>א</textarea></div>",
        "c d f"
    )]
    [InlineData("<div dir=rtl><svg id=a><g id=b dir=ltr></g></svg></div><svg id=c dir=rtl><g id=d></g></svg>", "a b")]
    public void A_direction_is_that_of_the_text_where_the_markup_leaves_it_to_the_text(string html, string rightToLeft)
    {
        HtmlDocument document = HtmlDocument.Parse("<!doctype html>" + html);
        Assert.Equal(rightToLeft, Ids(document, "[id]:dir(rtl)", SelectorContext.None));
        Assert.Equal(rightToLeft, Ids(document, "[id]:not(:dir(ltr))", new SelectorContext()));
    }

    [Fact]
    public void A_runtime_checkedness_replaces_the_markups_for_checkable_elements_only()
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        Assert.Equal("o1", Ids(document, ":checked", SelectorContext.None));

        var asked = new List<string>();
        var context = new SelectorContext
        {
            IsChecked = element =>
            {
                asked.Add(element.Id);
                return element.Id is "box" or "o2";
            },
        };
        Assert.Equal("box o2", Ids(document, ":checked", context));
        Assert.Equal(["box", "o1", "o2"], asked);
    }

    [Fact]
    public void Indeterminate_are_the_progress_bars_without_a_value_and_what_a_page_names()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<progress id=bare></progress><progress id=set value></progress><input id=box type=checkbox><b id=other></b>"
        );
        Assert.Equal("bare", Ids(document, ":indeterminate", SelectorContext.None));
        Assert.Equal("bare box", Ids(document, ":Indeterminate", new SelectorContext { IsIndeterminate = _ => true }));
    }

    [Fact]
    public void A_nested_rule_reads_its_selectors_relative_to_the_parent_rule()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<div class=a><p class=b>1</p><section><p class=b>2</p></section></div><p class=b>3</p><div class=c><p class=b>4</p></div>"
        );
        StyleSheet sheet = StyleSheet.Parse(".a, .c { .b {} > .b {} &:hover {} .x & {} & + p {} }");
        var outer = (CssStyleRule)sheet.Rules[0];
        CssSelector parent = CssSelector.ParseRule(outer.Prelude, parent: null)!;
        string[] nested = [.. outer.Rules.Cast<CssStyleRule>().Select(r => CssSelector.ParseRule(r.Prelude, parent)!.ToString())];

        Assert.Equal(["& .b", "& > .b", "&:hover", ".x &", "& + p"], nested);
        CssSelector descendant = CssSelector.ParseRule(((CssStyleRule)outer.Rules[0]).Prelude, parent)!;
        Assert.Equal("1 2 4", string.Join(" ", document.DescendantElements().Where(descendant.Matches).Select(e => e.InnerText)));
        CssSelector child = CssSelector.ParseRule(((CssStyleRule)outer.Rules[1]).Prelude, parent)!;
        Assert.Equal("1 4", string.Join(" ", document.DescendantElements().Where(child.Matches).Select(e => e.InnerText)));
        CssSelector sibling = CssSelector.ParseRule(((CssStyleRule)outer.Rules[4]).Prelude, parent)!;
        Assert.Equal("3", string.Join(" ", document.DescendantElements().Where(sibling.Matches).Select(e => e.InnerText)));
    }

    [Fact]
    public void The_nesting_selector_has_the_parent_lists_largest_specificity_and_no_pseudo_element()
    {
        CssSelector parent = Rule(".a, #b::before", parent: null);
        CssSelector nested = Rule("& .c", parent);
        CssSpecificity specificity = nested.Selectors[0].Specificity;
        Assert.Equal((0, 2, 0), (specificity.Ids, specificity.Classes, specificity.Types));

        CssSelector pseudoOnly = Rule("p::before", parent: null);
        HtmlDocument document = HtmlDocument.Parse("<p><i>x</i></p>");
        Assert.Empty(document.DescendantElements().Where(Rule("& i", pseudoOnly).Matches));
    }

    [Fact]
    public void A_deep_nest_of_rules_stays_valid_and_matches()
    {
        const int Levels = 40;
        CssSelector? selector = null;
        for (int level = 0; level < Levels; level++)
            selector = Rule($".l{level}", selector);
        Assert.Equal(Levels, selector!.Selectors[0].Size);

        var document = new HtmlDocument();
        HtmlNode parent = document;
        for (int level = 0; level < Levels; level++)
        {
            HtmlElement div = document.CreateElement("div");
            div.ClassName = $"l{level}";
            parent.AppendChild(div);
            parent = div;
        }
        Assert.Same(parent, document.DescendantElements().Single(selector.Matches));
    }

    [Fact]
    public void A_nesting_selector_that_doubles_per_level_is_refused_past_the_size_cap()
    {
        CssSelector? selector = Rule(".a", parent: null);
        int levels = 0;
        while (selector is not null && levels < 20)
        {
            selector = CssSelector.ParseRule(StyleRulePrelude("& &"), selector);
            levels++;
        }
        Assert.Null(selector);
        Assert.InRange(levels, 8, 10);
    }

    [Fact]
    public void Descendant_and_sibling_walks_do_not_retry_what_already_failed()
    {
        // Without the matcher's early stop, each of these walks tries every ancestor or sibling again for every one
        // below it: well past a minute here.
        var document = new HtmlDocument();
        HtmlNode parent = document;
        for (int depth = 0; depth < 3000; depth++)
        {
            HtmlElement div = document.CreateElement("div");
            parent.AppendChild(div);
            parent = div;
        }
        for (int i = 0; i < 3000; i++)
            parent.AppendChild(document.CreateElement("b"));
        parent.AppendChild(document.CreateElement("i"));

        Assert.Empty(document.QuerySelectorAll("span div div div div div div div div div div"));
        Assert.Empty(document.QuerySelectorAll("span ~ b ~ b ~ b ~ b ~ b ~ b ~ b ~ b ~ b"));
        Assert.Single(document.QuerySelectorAll("div div div div div div div div div div > i"));
        Assert.Single(document.QuerySelectorAll("b ~ b ~ b ~ b ~ b ~ b ~ b ~ b ~ i"));
    }

    [Fact]
    public void Nth_selectors_count_a_long_list_once()
    {
        // Counted from the start for every item, each selector takes 1.8e9 steps here.
        const int count = 60_000;
        var document = new HtmlDocument();
        HtmlElement list = document.CreateElement("ul");
        document.AppendChild(list);
        for (int i = 1; i <= count; i++)
        {
            HtmlElement item = document.CreateElement(i % 3 == 0 ? "b" : "i");
            item.Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (i % 2 == 0)
                item.ClassName = "even";
            list.AppendChild(item);
        }
        string First(string selector, int expected)
        {
            IReadOnlyList<HtmlElement> found = document.QuerySelectorAll(selector);
            Assert.Equal(expected, found.Count);
            return found[0].Id;
        }

        Assert.Equal("5", First(":nth-child(5n)", count / 5));
        Assert.Equal("1", First("ul > :nth-last-child(5n)", count / 5));
        Assert.Equal("6", First("b:nth-of-type(2n)", count / 6));
        Assert.Equal("3", First("b:nth-last-of-type(2n)", count / 6));
        Assert.Equal("10", First(":nth-child(5n of .even)", count / 10));
        Assert.Equal("2", First(":nth-last-child(5n of .even)", count / 10));
        // The walk back over the earlier siblings asks for indexes in descending order.
        Assert.Equal("7", First(":nth-child(6n of i, b) ~ *", count - 6));
    }

    [Fact]
    public void A_nested_rule_shares_its_parents_selector_list()
    {
        CssSelector parent = Rule(string.Join(",", Enumerable.Repeat("a", 20_000)), parent: null);
        IReadOnlyList<CssComponentValue> prelude = StyleRulePrelude("b");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            Assert.Null(CssSelector.ParseRule(prelude, parent));
        // A copy of the list per nested rule is 160 MB.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10_000_000);
    }

    [Fact]
    public void Lists_nested_in_lists_are_evaluated_once_per_element()
    {
        // Ten :is() levels, each joined to the next by a descendant combinator, over 60 nested divs: tried chain by
        // chain that is C(60, 10), about 7.5e10 chains.
        var document = new HtmlDocument();
        HtmlNode parent = document;
        for (int depth = 0; depth < 60; depth++)
        {
            HtmlElement div = document.CreateElement("div");
            parent.AppendChild(div);
            parent = div;
        }
        string selector = "span div";
        for (int level = 0; level < 10; level++)
            selector = $":is({selector}) div";

        Assert.Empty(document.QuerySelectorAll(selector));
        Assert.Equal(49, document.QuerySelectorAll(selector.Replace("span", "div", StringComparison.Ordinal)).Count);
    }

    [Fact]
    public void Has_reaches_siblings_and_their_descendants()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<h2 id=a></h2><div><p class=n></p></div><h2 id=b></h2><p class=n></p><h2 id=c></h2><span></span>"
        );
        Assert.Equal("a", Ids(document, "h2:has(~ div .n)", SelectorContext.None));
        Assert.Equal("b", Ids(document, "h2:has(+ .n)", SelectorContext.None));
        Assert.Equal("a b", Ids(document, "h2:has(~ .n, + div)", SelectorContext.None));
        Assert.Equal("c", Ids(document, "h2:not(:has(~ .n))", SelectorContext.None));
    }

    private static CssSelector Rule(string prelude, CssSelector? parent) =>
        CssSelector.ParseRule(StyleRulePrelude(prelude), parent)!;

    private static IReadOnlyList<CssComponentValue> StyleRulePrelude(string prelude) =>
        ((CssStyleRule)StyleSheet.Parse(prelude + " {}").Rules[0]).Prelude;

    private static string Ids(HtmlDocument document, string selector, SelectorContext context)
    {
        CssSelector parsed = CssSelector.Parse(selector);
        return string.Join(
            " ",
            document.DescendantElements().Where(e => parsed.Matches(e, context)).Select(e => e.Id.Length > 0 ? e.Id : e.LocalName)
        );
    }
}
