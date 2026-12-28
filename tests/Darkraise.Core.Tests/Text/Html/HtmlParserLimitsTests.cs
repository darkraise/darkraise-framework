using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlParserLimitsTests
{
    [Fact]
    public void The_defaults_are_the_documented_caps()
    {
        var options = new HtmlParserOptions();

        Assert.Equal(64 * 1024 * 1024, options.MaxInputLength);
        Assert.Equal(1_000_000, options.MaxNodes);
        Assert.Equal(256, options.MaxDepth);
        Assert.Equal(1024, options.MaxAttributesPerElement);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_cap_below_one_is_refused(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlParserOptions { MaxInputLength = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlParserOptions { MaxNodes = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlParserOptions { MaxDepth = value });
        Assert.Throws<ArgumentOutOfRangeException>(() => new HtmlParserOptions { MaxAttributesPerElement = value });
    }

    [Fact]
    public void A_parse_under_every_cap_reports_none()
    {
        var document = HtmlParser.Parse("<!DOCTYPE html><p class=a>text</p>");

        Assert.Equal(HtmlParseLimits.None, document.LimitsHit);
    }

    [Fact]
    public void Markup_past_the_input_length_is_ignored()
    {
        var document = HtmlParser.Parse("<p>abcdef</p>", new HtmlParserOptions { MaxInputLength = 6 });

        Assert.Equal("abc", document.Body!.InnerText);
        Assert.Equal(HtmlParseLimits.InputLength, document.LimitsHit);
    }

    [Fact]
    public void The_parse_stops_once_the_node_count_reaches_its_cap()
    {
        var markup = string.Concat(Enumerable.Repeat("<i>x</i>", 100));

        var document = HtmlParser.Parse(markup, new HtmlParserOptions { MaxNodes = 20 });

        // html, head and body come with the first tag; a token creates at most a few more.
        int nodes = document.Descendants().Count();
        Assert.InRange(nodes, 20, 24);
        Assert.Equal(HtmlParseLimits.Nodes, document.LimitsHit);
    }

    [Fact]
    public void An_element_opened_at_the_depth_cap_becomes_the_deepest_elements_sibling()
    {
        var document = HtmlParser.Parse(
            "<div id=a><div id=b><div id=c><div id=d>text</div></div></div></div>",
            new HtmlParserOptions { MaxDepth = 4 }
        );

        var a = document.GetElementById("a")!;
        Assert.Equal(["b", "c", "d"], a.Children.Select(child => child.Id).ToArray());
        Assert.Equal("text", document.GetElementById("d")!.InnerText);
        Assert.Equal(HtmlParseLimits.Depth, document.LimitsHit);
    }

    // A scope marker left behind by the element closed at the cap would hide <b> from its end tag.
    [Fact]
    public void A_template_closed_at_the_depth_cap_takes_its_scope_marker_with_it()
    {
        var document = HtmlParser.Parse(
            "<b><template><template></template><p id=p>x</b>y",
            new HtmlParserOptions { MaxDepth = 4 }
        );

        var p = document.GetElementById("p")!;
        Assert.Equal("y", Assert.IsType<HtmlTextNode>(p.LastChild).Text);
        Assert.Same(document.Body, p.ParentNode);
    }

    [Fact]
    public void The_end_tag_of_a_caption_closed_at_the_depth_cap_leaves_the_outer_cells_marker()
    {
        var document = HtmlParser.Parse(
            "<div><i><table><tr><td><table><caption><p></caption></table></td></tr></table></div>z",
            new HtmlParserOptions { MaxDepth = 10 }
        );

        var i = Assert.IsType<HtmlElement>(document.Body!.LastChild);
        Assert.Equal("i", i.LocalName);
        Assert.Equal("z", i.InnerText);
    }

    [Fact]
    public void Nesting_past_the_default_depth_keeps_every_element_within_the_cap()
    {
        const int levels = 1000;
        var markup = new StringBuilder();
        for (var i = 0; i < levels; i++)
        {
            markup.Append("<div>");
        }

        markup.Append("deep");

        var document = HtmlParser.Parse(markup.ToString());

        var divs = document.GetElementsByTagName("div");
        Assert.Equal(levels, divs.Count);
        Assert.InRange(divs.Max(div => div.Ancestors().Count()), 1, 256);
        Assert.Equal("deep", document.Body!.InnerText);
        Assert.Equal(HtmlParseLimits.Depth, document.LimitsHit);
    }

    [Fact]
    public void Attributes_past_the_cap_are_ignored()
    {
        var document = HtmlParser.Parse("<p id=p a=1 b=2 c=3 d=4>x</p>", new HtmlParserOptions { MaxAttributesPerElement = 3 });

        var p = document.GetElementById("p")!;
        Assert.Equal(["id", "a", "b"], p.Attributes.Select(attribute => attribute.Name).ToArray());
        Assert.Equal(HtmlParseLimits.Attributes, document.LimitsHit);
    }

    [Fact]
    public void Text_split_by_ignored_tags_merges_into_one_node()
    {
        const int runs = 20_000;
        var markup = "<p id=p>" + string.Concat(Enumerable.Repeat("a</x>", runs));

        var document = HtmlParser.Parse(markup);

        var p = document.GetElementById("p")!;
        Assert.Equal(1, p.ChildCount);
        Assert.Equal(new string('a', runs), ((HtmlTextNode)p.FirstChild!).Text);
    }

    [Fact]
    public void Text_moved_before_a_table_merges_whatever_stands_between_its_parts()
    {
        const int runs = 20_000;
        var markup = "<!DOCTYPE html><div>" + new string('x', runs) + "<table>";
        markup += string.Concat(Enumerable.Repeat("a<tr><td>b</td></tr>", runs));

        var document = HtmlParser.Parse(markup, new HtmlParserOptions { MaxNodes = runs * 4 });

        var text = (HtmlTextNode)document.Body!.FirstElementChild!.FirstChild!;
        Assert.Equal(new string('x', runs) + new string('a', runs), text.Text);
    }

    [Fact]
    public void Attributes_copied_with_a_formatting_element_count_as_nodes()
    {
        string attributes = string.Concat(Enumerable.Range(0, 500).Select(i => $" a{i}"));
        string markup = $"<p><b{attributes}></p>" + string.Concat(Enumerable.Repeat("<p>x</p>", 10_000));

        HtmlDocument document = HtmlParser.Parse(markup, new HtmlParserOptions { MaxNodes = 50_000 });

        Assert.Equal(HtmlParseLimits.Nodes, document.LimitsHit);
        Assert.InRange(document.Descendants().OfType<HtmlElement>().Sum(e => e.AttributeCount), 40_000, 51_000);
    }

    // Each paragraph opens the formatting elements left behind by the ones before it again.
    [Fact]
    public void Formatting_elements_that_all_differ_are_kept_only_up_to_the_depth_cap()
    {
        var markup = string.Concat(Enumerable.Range(0, 100).Select(i => $"<p><b id=b{i}>"));

        var document = HtmlParser.Parse(markup + "<p>end", new HtmlParserOptions { MaxDepth = 20 });

        var last = document.Descendants().OfType<HtmlTextNode>().Single(text => text.Text == "end");
        int open = 0;
        for (HtmlNode? node = last.ParentNode; node is HtmlElement { LocalName: "b" }; node = node.ParentNode)
            open++;
        Assert.InRange(open, 1, 20);
    }

    [Fact]
    public void The_caps_hit_are_reported_together()
    {
        var document = HtmlParser.Parse(
            "<p a=1 b=2><b><i>abcdefghijklmnop",
            new HtmlParserOptions
            {
                MaxInputLength = 24,
                MaxDepth = 4,
                MaxAttributesPerElement = 1,
            }
        );

        Assert.Equal(HtmlParseLimits.InputLength | HtmlParseLimits.Depth | HtmlParseLimits.Attributes, document.LimitsHit);
    }
}
