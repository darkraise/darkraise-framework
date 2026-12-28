using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

// The trees are Chrome's.
public sealed class HtmlTreeConstructionTests
{
    private static void AssertFragment(string context, string markup, string expected) =>
        Assert.Equal(expected, HtmlParser.ParseFragmentInto(markup, new HtmlElement(context)).InnerHtml);

    [Theory]
    [InlineData("<p>x<hr>y", "<p>x</p><hr>y")]
    [InlineData("a<hr/><p>b</p><hr>", "a<hr><p>b</p><hr>")]
    [InlineData("<ul><li>a<hr><li>b</ul>", "<ul><li>a<hr></li><li>b</li></ul>")]
    [InlineData(
        "<select><optgroup><option>a<hr><option>b</select>",
        "<select><optgroup><option>a</option></optgroup><hr><option>b</option></select>"
    )]
    [InlineData("<keygen>a<bgsound>b", "<keygen></keygen>a<bgsound></bgsound>b")]
    public void An_element_without_content_ends_at_its_start_tag(string markup, string expected)
    {
        AssertFragment("div", markup, expected);
    }

    // The text before it opens the b again, inside the mi, which ends the foreign content: Chrome 150's tree.
    [Fact]
    public void Text_before_a_CDATA_section_decides_whether_it_is_one()
    {
        var body = HtmlParser.Parse("<!DOCTYPE html><math><mi><p><b></p>x<![CDATA[y]]>z").Body!;
        Assert.Equal("<math><mi><p><b></b></p><b>x<!--[CDATA[y]]-->z</b></mi></math>", body.InnerHtml);
        Assert.Equal("<svg>xyz</svg>", HtmlParser.Parse("<!DOCTYPE html><svg>x<![CDATA[y]]>z").Body!.InnerHtml);
    }

    [Fact]
    public void What_follows_a_separator_in_a_document_is_not_inside_it()
    {
        HtmlDocument document = HtmlParser.Parse("<body><h1>a</h1><hr><section><hr><p>b</p></section><footer>c</footer>");

        Assert.Equal(["h1", "hr", "section", "footer"], document.Body!.Children.Select(child => child.LocalName));
        Assert.Equal(["hr", "p"], document.Body.Children.ElementAt(2).Children.Select(child => child.LocalName));
    }

    [Theory]
    [InlineData("<a href=1>one<a href=2>two", "<a href=\"1\">one</a><a href=\"2\">two</a>")]
    [InlineData(
        "<ul><li><a href=1>one<li><a href=2>two</ul>",
        "<ul><li><a href=\"1\">one</a></li><li><a href=\"2\">two</a></li></ul>"
    )]
    [InlineData("<a>1<p><a>2</a>3", "<a>1</a><p><a></a><a>2</a>3</p>")]
    [InlineData("<a>1<object><a>2</object>3", "<a>1<object><a>2</a></object>3</a>")]
    [InlineData("<a>1<svg><a>2</a></svg>3", "<a>1<svg><a>2</a></svg>3</a>")]
    [InlineData("<nobr>a<nobr>b", "<nobr>a</nobr><nobr>b</nobr>")]
    public void A_link_ends_the_link_that_is_open(string markup, string expected)
    {
        AssertFragment("div", markup, expected);
    }

    [Theory]
    [InlineData("<b>1<i><span><div>2</b>3", "<b>1<i><span></span></i></b><i><div><b>2</b>3</div></i>")]
    [InlineData("<b><i><u><s><em><p>x</b>y", "<b><i><u><s><em></em></s></u></i></b><u><s><em><p><b>x</b>y</p></em></s></u>")]
    [InlineData("<p><b>1<p><img>2", "<p><b>1</b></p><p><b><img>2</b></p>")]
    [InlineData("<table><b><tr>1<td>2", "<b></b><b>1</b><table><tbody><tr><td>2</td></tr></tbody></table>")]
    public void Misnested_formatting_goes_on_in_what_follows(string markup, string expected)
    {
        AssertFragment("div", markup, expected);
    }

    [Theory]
    [InlineData("div", "<form>a<form><input></form>b</form>c", "<form>a<input></form>bc")]
    [InlineData("div", "<form><div><form>a</form>b</div>c", "<form><div>ab</div></form>c")]
    [InlineData("div", "<form>a</form><form>b", "<form>a</form><form>b</form>")]
    [InlineData("div", "<form><template><form>a</template><form>b", "<form><template><form>a</form></template>b</form>")]
    [InlineData("div", "<table><form><tr><td><form>a", "<table><form></form><tbody><tr><td>a</td></tr></tbody></table>")]
    [InlineData("form", "<form>a", "a")]
    public void A_form_does_not_nest(string context, string markup, string expected)
    {
        AssertFragment(context, markup, expected);
    }

    [Theory]
    [InlineData("<button>a<button>b", "<button>a</button><button>b</button>")]
    [InlineData("<p><button>a</p>b", "<p><button>a<p></p>b</button></p>")]
    [InlineData("<p><button><div>a</div>b", "<p><button><div>a</div>b</button></p>")]
    [InlineData("a<col>b<frame>c<head>d", "abcd")]
    [InlineData("<span/>a<b/>b", "<span>a<b>b</b></span>")]
    [InlineData("<image src=x>a", "<img src=\"x\">a")]
    [InlineData("<ruby>a<rt>b<rp>c</ruby>", "<ruby>a<rt>b</rt><rp>c</rp></ruby>")]
    [InlineData("<ruby><rb>a<rtc>b<rt>c<rb>d", "<ruby><rb>a</rb><rtc>b<rt>c</rt></rtc><rb>d</rb></ruby>")]
    [InlineData("<li>a<ul></li>b", "<li>a<ul>b</ul></li>")]
    [InlineData("<table><caption><object></table>a", "<table><caption><object></object></caption></table>a")]
    [InlineData("<table><caption>a</thead></tr>b</table>c", "<table><caption>ab</caption></table>c")]
    public void A_tag_follows_its_own_rule(string markup, string expected)
    {
        AssertFragment("div", markup, expected);
    }

    [Theory]
    [InlineData("<svg><g/><hr>a</svg>b", "<svg><g></g></svg><hr>ab")]
    [InlineData("<div><svg><rect></div>x", "<div><svg><rect></rect></svg></div>x")]
    [InlineData("<svg><g><path></svg>x", "<svg><g><path></path></g></svg>x")]
    [InlineData("<svg><font>a</font><font size=1>b", "<svg><font>a</font></svg><font size=\"1\">b</font>")]
    [InlineData("<svg><td>a</td><button><button>", "<svg><td>a</td><button><button></button></button></svg>")]
    [InlineData("<svg><foreignobject><p>a<p>b", "<svg><foreignobject><p>a</p><p>b</p></foreignobject></svg>")]
    [InlineData("<math><mspace/><mi>a<b>b</b></mi><p>c", "<math><mspace></mspace><mi>a<b>b</b></mi></math><p>c</p>")]
    [InlineData("<table><svg><p>a", "<svg></svg><p>a</p><table></table>")]
    public void An_html_tag_ends_foreign_content(string markup, string expected)
    {
        AssertFragment("div", markup, expected);
    }

    [Fact]
    public void Foreign_elements_are_told_from_html_ones()
    {
        HtmlDocumentFragment fragment = HtmlParser.ParseFragmentInto(
            "<svg><title><i></i></title><g></g></svg><math><mi><u></u></mi></math>",
            new HtmlElement("div")
        );

        var elements = fragment.Descendants().OfType<HtmlElement>().ToList();
        Assert.Equal(["svg", "title", "g"], elements.Where(element => element.IsSvg).Select(element => element.LocalName));
        Assert.Equal(["math", "mi"], elements.Where(element => element.IsMathMl).Select(element => element.LocalName));

        var svg = new HtmlElement("svg") { IsSvg = true };
        Assert.True(((HtmlElement)HtmlParser.ParseFragmentInto("<path/>", svg).FirstChild!).IsSvg);
        Assert.False(((HtmlElement)HtmlParser.ParseFragmentInto("<p>", svg).FirstChild!).IsSvg);
    }

    [Fact]
    public void An_object_closed_by_its_cell_takes_its_scope_marker_with_it()
    {
        AssertFragment(
            "div",
            "<i><table><tr><td><object><td><object></table>a</i>b",
            "<i><table><tbody><tr><td><object></object></td><td><object></object></td></tr></tbody></table>a</i>b"
        );
    }

    [Fact]
    public void A_style_in_svg_holds_markup_and_is_written_escaped()
    {
        AssertFragment("div", "<svg><style>a &gt; b<i></i></style></svg>", "<svg><style>a &gt; b</style></svg><i></i>");
    }

    // As Chrome 150 builds them.
    [Theory]
    [InlineData("</br><frameset><p>x", "<body><br><p>x</p></body>")]
    [InlineData("<p><b></p></br>x", "<body><p><b></b></p><b><br>x</b></body>")]
    [InlineData(
        "</head><noscript><img></noscript><body class=a><p>x",
        "<body class=\"a\"><noscript><img></noscript><p>x</p></body>"
    )]
    [InlineData("<body><template><col>y z</template>x", "<body><template><col> </template>x</body>")]
    [InlineData("<main><template></template></main><frameset>", "<body><main><template></template></main></body>")]
    [InlineData("<object></body><!--c-->x", "<body><object><!--c-->x</object></body>")]
    [InlineData(
        "<table><template><caption>a</caption></table>b</template></table>c",
        "<body><table><template><caption>a</caption>b</template></table>c</body>"
    )]
    public void Misplaced_tags_leave_the_body_as_Chrome_builds_it(string markup, string body)
    {
        HtmlDocument document = HtmlParser.Parse("<!DOCTYPE html>" + markup);

        Assert.Equal(body, document.Body!.OuterHtml);
    }
}
