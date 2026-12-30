using Darkraise.Text.Html.Sanitizing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlSanitizerTests
{
    [Theory]
    [InlineData("<p>One <b>two</b> &amp; three</p>", "<p>One <b>two</b> &amp; three</p>")]
    [InlineData("<h1 id=top>A</h1><a href=#top>up</a>", "<h1 id=\"user-content-top\">A</h1><a href=\"#user-content-top\">up</a>")]
    [InlineData("<img src=a.png alt='x \"y\"'>", "<img src=\"a.png\" alt=\"x &quot;y&quot;\" />")]
    [InlineData("<form><fieldset>one</fieldset></form>", "one")]
    [InlineData("<code class='language-cs x'>a</code><p class=x>b</p>", "<code class=\"language-cs\">a</code><p>b</p>")]
    [InlineData("<input type=checkbox checked onclick=x()>", "<input type=\"checkbox\" checked=\"\" disabled=\"\" />")]
    [InlineData("<input type=text value=x>", "")]
    [InlineData("a<!-- b -->c", "ac")]
    [InlineData("<p>a<o:p>b</o:p> <st1:City>c</st1:City></p>", "<p>ab c</p>")]
    [InlineData("a<object data=x><p>b</p></object><video src=x>c</video><select><option>d</select>e", "a<p>b</p>cde")]
    [InlineData("", "")]
    public void Harmless_html_stays(string html, string expected) => Assert.Equal(expected, HtmlSanitizer.Default.Sanitize(html));

    [Theory]
    [InlineData("<script>x()</script>a", "a")]
    [InlineData("<style>p{}</style>a", "a")]
    [InlineData("<iframe src=x></iframe>a", "a")]
    [InlineData("<svg><g onload=x()></g></svg>a", "a")]
    [InlineData("<math><mtext><b>x</b></mtext></math>a", "a")]
    [InlineData("<template><b>x</b></template>a", "a")]
    [InlineData("<p onclick=x() ONMOUSEOVER=y()>a</p>", "<p>a</p>")]
    [InlineData("<p style='color: red'>a</p>", "<p>a</p>")]
    [InlineData("<img srcset='x 2x' src=y>", "<img src=\"y\" />")]
    [InlineData("<noscript><p title=\"</noscript><img src=x onerror=x()>\"></noscript>", "")]
    [InlineData("&lt;script&gt;", "&lt;script&gt;")]
    public void What_runs_goes(string html, string expected) => Assert.Equal(expected, HtmlSanitizer.Default.Sanitize(html));

    [Theory]
    [InlineData("https://example.com/?a=1&amp;b", true)]
    [InlineData("MAILTO:a@b.c", true)]
    [InlineData("/a/b:c", true)]
    [InlineData("?a:b", true)]
    [InlineData("//example.com", true)]
    [InlineData("javascript:x()", false)]
    [InlineData("JaVaScRiPt:x()", false)]
    [InlineData(" &#1; javascript:x()", false)]
    [InlineData("java&#9;script:x()", false)]
    [InlineData("java&#10;script&#13;:x()", false)]
    [InlineData("&#106;avascript&colon;x()", false)]
    [InlineData("vbscript:x", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("data:image/png;base64,AAAA", false)]
    [InlineData("blob:x", false)]
    [InlineData("file:///etc", false)]
    public void Links_keep_the_addresses_that_run_nothing(string address, bool isKept) =>
        Assert.Equal(
            isKept,
            HtmlSanitizer.Default.Sanitize($"<a href=\"{address}\">x</a>").Contains("href", StringComparison.Ordinal)
        );

    [Theory]
    [InlineData("data:image/png;base64,AAAA", true)]
    [InlineData("data:image/webp,AAAA", true)]
    [InlineData("data:image/svg+xml,AAAA", false)]
    [InlineData("data:text/html,AAAA", false)]
    public void Pictures_may_be_in_their_address(string address, bool isKept)
    {
        string html = $"<img src=\"{address}\">";
        Assert.Equal(isKept, HtmlSanitizer.Default.Sanitize(html).Contains("src", StringComparison.Ordinal));
        var strict = new HtmlSanitizer(new HtmlSanitizerOptions { AllowDataImages = false });
        Assert.Equal("<img />", strict.Sanitize(html));
    }

    [Fact]
    public void Settings_say_what_stays()
    {
        var sanitizer = new HtmlSanitizer(
            new HtmlSanitizerOptions
            {
                AllowedTags = ["P", "a"],
                AllowedAttributes = ["class", "href"],
                AllowedSchemes = ["app"],
                AllowedStyles = ["color", "width"],
            }
        );

        Assert.Equal(
            "<p class=\"x\" style=\"color: rgb(1, 2, 3); width: 3px\">a</p>",
            sanitizer.Sanitize(
                "<p class=x id=y style='color: rgb(1, 2, 3); width:3px; height: 1px; width: expression(1); color: url(x)'><b>a</b></p>"
            )
        );
        Assert.Equal("<a href=\"app:x\">a</a><a>b</a>", sanitizer.Sanitize("<a href=app:x>a</a><a href=https://x>b</a>"));
    }

    [Fact]
    public void No_setting_keeps_what_runs()
    {
        var sanitizer = new HtmlSanitizer(
            new HtmlSanitizerOptions
            {
                AllowedTags = ["script", "style", "svg", "iframe", "form", "button", "p", "a", "x y"],
                AllowedAttributes = ["onclick", "srcdoc", "style", "http-equiv", "href", "action", "formaction"],
                AllowedSchemes = ["javascript", "data", "https"],
            }
        );

        Assert.Equal(
            "a<a>b</a>",
            sanitizer.Sanitize("<form action=https://x><button formaction=https://x>a</button></form><a href=javascript:x>b</a>")
        );
        Assert.Equal(
            "<p>a</p>",
            sanitizer.Sanitize("<script>1</script><svg></svg><iframe srcdoc=x></iframe><p onclick=x style=color:red>a</p>")
        );
    }

    [Theory]
    [InlineData("<p>a<table><b>x</table>&nbsp;<i>y")]
    [InlineData("<a href='x\"y&amp;lt;'>&amp;lt;</a>")]
    [InlineData("<pre>\n\na</pre><ruby>a<rt>b</ruby>")]
    [InlineData("<b><p>x</b>y</p>")]
    public void What_is_clean_does_not_change_again(string html)
    {
        string once = HtmlSanitizer.Default.Sanitize(html);
        Assert.Equal(once, HtmlSanitizer.Default.Sanitize(once));
    }
}
