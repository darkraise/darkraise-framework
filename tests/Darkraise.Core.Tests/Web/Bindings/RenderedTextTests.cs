namespace Darkraise.Tests.Web.Bindings;

// innerText and outerText. The texts are those that Chrome 150 gives for the same markup.
[Trait("Category", "Webview")]
public sealed class RenderedTextTests
{
    private static string Read(string html, string expression)
    {
        using Scripted.Page page = Scripted.Open($"<div id=h>{html}</div>");
        return page.Eval(expression);
    }

    [Theory]
    [InlineData("<div>a</div><div>b</div>", "a\nb")]
    [InlineData("<p>a</p><p>b</p>c", "a\n\nb\n\nc")]
    [InlineData("a<br>b", "a\nb")]
    [InlineData("  a   b\n c ", "a b c")]
    [InlineData("<b>a </b> <i> b</i>", "a b")]
    [InlineData("<div style=\"display:none\">a</div>b", "b")]
    [InlineData("<div style=\"visibility:hidden\">a<span style=\"visibility:visible\">b</span></div>c", "bc")]
    [InlineData("<table><tr><td>1<td>2<tr><td>3<td>4</table>after", "1\t2\n3\t4\nafter")]
    [InlineData("<table><caption>cap</caption><thead><tr><th>h</thead><tbody><tr><td>x</tbody></table>", "cap\nh\nx")]
    [InlineData("<pre>a  b\n c\n</pre>d", "a  b\n c\n\nd")]
    [InlineData("<div style=\"white-space:pre-line\">a  b \n  c</div>", "a b\nc")]
    [InlineData("<ul><li>a<li>b</ul>", "a\nb")]
    [InlineData("<span style=\"display:inline-block\">a</span><span style=\"display:inline-block\"> b </span>c", "abc")]
    [InlineData("<div style=\"text-transform:uppercase\">stra\u00dfe</div>", "STRASSE")]
    [InlineData("<div style=\"display:flex\"><span>a</span><span>b</span></div>", "a\nb")]
    [InlineData("a<div style=\"position:absolute\">b</div>c", "a\nb\nc")]
    [InlineData("a<div style=\"float:left\">b</div>c", "a\nb\nc")]
    [InlineData("<select><option>o1<option>o2</select>x", "o1\no2\nx")]
    [InlineData("<textarea>t</textarea>x", "x")]
    [InlineData("<input value=v>x", "x")]
    [InlineData("<button> go <b>now</b> </button>x", "go nowx")]
    [InlineData("<div><p></p>a<p></p></div>", "a")]
    [InlineData("<div>a</div><br><div>b</div>", "a\n\n\nb")]
    [InlineData("a <br> b", "a\nb")]
    [InlineData("<details><summary>s</summary>hid</details>", "s")]
    [InlineData("<div style=\"display:contents\">a<div>b</div></div>", "a\nb")]
    [InlineData("<p>a</p><div>b</div>", "a\n\nb")]
    [InlineData("<h1>t</h1>x", "t\nx")]
    [InlineData("a<hr>b", "a\nb")]
    [InlineData("a&nbsp; b", "a\u00a0 b")]
    [InlineData("<img alt=pic>x", "x")]
    [InlineData("<div hidden>a</div>", "")]
    [InlineData("<svg><text>s</text><title>tt</title></svg>x", "s\nx")]
    [InlineData("<div style=\"display:grid\"><i>a</i><i>b</i></div>", "a\nb")]
    [InlineData("<div style=\"display:inline-flex\">a</div>b", "ab")]
    [InlineData("a<wbr>b&shy;c&ZeroWidthSpace;d", "ab\u00adc\u200bd")]
    [InlineData("<q>a</q>", "a")]
    [InlineData("<div style=\"height:0;overflow:hidden\">a</div>b", "a\nb")]
    [InlineData("<div style=\"opacity:0\">a</div>b", "a\nb")]
    [InlineData("<div>a<span> </span></div><span>b</span>", "a\nb")]
    [InlineData("<div style=\"display:table-cell\">a</div><div style=\"display:table-cell\">b</div>", "a\tb")]
    [InlineData("<table><tr><td>1</td> <td></td></tr></table>x", "1\t\nx")]
    [InlineData("<ruby>a<rt>b</rt></ruby>", "ab")]
    [InlineData("<fieldset><legend>l</legend>f</fieldset>", "l\nf")]
    [InlineData("<div>a</div> <div>b</div>", "a\nb")]
    [InlineData("a <div>b</div>", "a\nb")]
    [InlineData("<select><optgroup label=g><option>o1</optgroup><option hidden>o2</select>", "o1\no2")]
    [InlineData("\n<span>\n a\n</span>\n", "a")]
    [InlineData("c <p style=\"display:inline-table\"></p>h", "c \n\nh")]
    [InlineData("x<p style=\"display:inline\">a</p>b", "x\n\na\n\nb")]
    [InlineData("a<select><option>o1<option>o2</select> b", "a\no1\no2\n b")]
    [InlineData("a <b style=\"display:table-cell\"></b> b", "ab")]
    [InlineData("<pre style=\"display:table-row\"> </pre>", "")]
    [InlineData("a<p style=\"display:table-row\"></p><div>b</div>", "a\nb")]
    [InlineData("<pre style=\"display:flex\"> <b>a</b> <b>b</b></pre>", "a\nb")]
    public void A_text_is_the_one_shown(string html, string expected) => Assert.Equal(expected, Read(html, "h.innerText"));

    [Theory]
    [InlineData("<div style='display:none' id=e>a <b>b</b><p>c</p></div>", "a bc")]
    [InlineData("<div style='display:none'><p id=e> q  <b>r</b></p></div>", " q  r")]
    [InlineData("<style id=e>x{}</style>", "x{}")]
    [InlineData("<select id=e><option> a  b<option>c</select>", "a b\nc")]
    [InlineData("<select><option id=e> a  b<option>c</select>", " a  b")]
    [InlineData("<textarea id=e>tt</textarea>", "")]
    [InlineData("<button id=e> x </button>", "x")]
    [InlineData("<table><tr id=e><td> 1<td>2</table>", "1\t2")]
    [InlineData("<table><tr><td id=e> 1<td>2</table>", "1")]
    [InlineData("<p>a <i id=e> b </i> c</p>", "b ")]
    [InlineData("<p>a<i id=e> b </i></p>", " b")]
    [InlineData("<p>a<i id=e> b </i><br>c</p>", " b")]
    [InlineData("<p><img><i id=e> b </i><img></p>", " b ")]
    public void A_text_of_an_element_inside_follows_what_stands_around_it(string html, string expected)
    {
        Assert.Equal(expected, Read(html, "document.getElementById('e').innerText"));
        Assert.Equal(expected, Read(html, "document.getElementById('e').outerText"));
    }

    [Fact]
    public void An_element_outside_the_page_gives_all_its_text() =>
        Assert.Equal(
            "a b",
            Read(
                "",
                "(() => { const d = document.createElement('div'); d.innerHTML = '<p>a</p> <p>b</p>'; return d.innerText })()"
            )
        );

    // Of what the host holds, only what a slot shows; what its shadow tree holds is not its text.
    [Fact]
    public void A_shadow_trees_text_is_left_out() =>
        Assert.Equal(
            "x",
            Read(
                "<div id=s>light<b slot=x>x</b></div>",
                "(s.attachShadow({ mode: 'open' }).innerHTML = 'shadow <slot name=x></slot><p>z</p>', s.innerText)"
            )
        );

    [Fact]
    public void Outer_text_takes_the_place_of_the_element_and_joins_the_texts_around()
    {
        Assert.Equal("ax<br>yc 3", Read("a<i id=i>b</i>c", "(i.outerText = 'x\\ny', h.innerHTML + ' ' + h.childNodes.length)"));
        Assert.Equal("a 1", Read("a<i id=i>b</i>", "(i.outerText = '', h.innerHTML + ' ' + h.childNodes.length)"));
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "NoModificationAllowedError: Failed to set the 'outerText' property on 'HTMLElement': The element has no parent.",
            page.Throws("document.createElement('div').outerText = 'x'")
        );
    }

    // Each step into a tree counts, and nothing calls itself.
    [Fact]
    public void A_deep_tree_is_read_without_nesting()
    {
        using Scripted.Page page = Scripted.Open("<div id=h></div>");
        page.Do(
            "let at = h; for (let i = 0; i < 3000; i++) at = at.appendChild(document.createElement('b')); at.textContent = 'end'"
        );
        Assert.Equal("end", page.Eval("h.innerText"));
    }
}
