using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// dir=auto and bdi: the first letter with a direction of its own. The answers are Chrome 150's for the same markup, א and ב
// being the letters from right to left.
[Trait("Category", "Webview")]
public sealed class AutoDirectionTests
{
    private static string Of(StyleEngine engine, HtmlDocument document, string id = "x")
    {
        ComputedStyle style = engine.GetComputedStyle(document.GetElementById(id)!);
        return $"{style.GetPropertyValue("direction")} {style.GetPropertyValue("unicode-bidi")}";
    }

    [Theory]
    [InlineData("<p id=x dir=auto>אב a</p>", "rtl isolate")]
    [InlineData("<p id=x dir=AUTO>אב</p>", "rtl isolate")]
    [InlineData("<p id=x dir=auto>12 a א</p>", "ltr isolate")]
    [InlineData("<p id=x dir=auto>12\u2029אב</p>", "rtl isolate")]
    [InlineData("<p id=x dir=auto>\u061Cab</p>", "rtl isolate")]
    [InlineData("<p id=x dir=auto>\u200Eאב</p>", "ltr isolate")]
    [InlineData("<p id=x dir=auto>\u202Bab\u202C</p>", "ltr isolate")]
    [InlineData("<p id=x dir=auto>\u2067אב\u2069 ab</p>", "rtl isolate")]
    [InlineData("<p id=x dir=auto>\U0001E900a</p>", "rtl isolate")]
    [InlineData("<div dir=rtl><p id=x dir=auto></p></div>", "ltr isolate")]
    [InlineData("<div dir=rtl><p id=x dir=auto>12</p></div>", "ltr isolate")]
    [InlineData("<div dir=rtl><bdi id=x>abc</bdi></div>", "ltr isolate")]
    [InlineData("<bdi id=x>אב</bdi>", "rtl isolate")]
    [InlineData("<bdi id=x dir=foo>אב</bdi>", "rtl isolate")]
    [InlineData("<bdi id=x dir=ltr>אב</bdi>", "ltr isolate")]
    [InlineData("<bdo id=x dir=auto>אב</bdo>", "rtl isolate-override")]
    [InlineData("<svg id=x dir=auto><text>אב</text></svg>", "ltr isolate")]
    public void The_first_strong_letter_gives_the_direction(string html, string expected)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        Assert.Equal(expected, Of(new StyleEngine(document), document));
    }

    [Theory]
    [InlineData("<bdi>אב</bdi>", "ltr")]
    [InlineData("<script type=x>אב</script>", "ltr")]
    [InlineData("<style>אב</style>", "ltr")]
    [InlineData("<textarea>אב</textarea>", "ltr")]
    [InlineData("<b dir=ltr>אב</b>", "ltr")]
    [InlineData("<b dir=auto>אב</b>", "ltr")]
    [InlineData("<input value='אב'>", "ltr")]
    [InlineData("<!--אב-->", "ltr")]
    [InlineData("<b dir=foo>אב</b>", "rtl")]
    [InlineData("<b dir=''>אב</b>", "rtl")]
    [InlineData("<b><i>אב</i></b>", "rtl")]
    [InlineData("<b style='display:none'>אב</b>", "rtl")]
    [InlineData("<select><option>אב</option></select>", "rtl")]
    [InlineData("<button>אב</button>", "rtl")]
    [InlineData("<svg><text>אב</text></svg>", "rtl")]
    public void Some_elements_inside_are_not_asked(string inner, string expected)
    {
        HtmlDocument document = HtmlDocument.Parse($"<p id=x dir=auto>{inner}a</p>");
        Assert.Equal(expected + " isolate", Of(new StyleEngine(document), document));
    }

    [Theory]
    [InlineData("<textarea id=x dir=auto>אב</textarea>", "rtl plaintext")]
    [InlineData("<pre id=x dir=auto>ab\nאב</pre>", "ltr plaintext")]
    [InlineData("<input id=x dir=auto value='אב'>", "rtl isolate")]
    [InlineData("<input id=x type=search dir=auto value='אב'>", "rtl plaintext")]
    [InlineData("<input id=x type=button dir=auto value='אב'>", "rtl isolate")]
    [InlineData("<input id=x type=checkbox dir=auto value='אב'>", "ltr isolate")]
    [InlineData("<input id=x dir=auto placeholder='אב'>", "ltr isolate")]
    [InlineData("<div dir=rtl><input id=x type=tel></div>", "ltr normal")]
    [InlineData("<div dir=rtl><input id=x type=tel dir=foo></div>", "ltr normal")]
    [InlineData("<div dir=rtl><input id=x type=number></div>", "rtl normal")]
    public void A_field_asks_its_value(string html, string expected)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        Assert.Equal(expected, Of(new StyleEngine(document), document));
    }

    [Fact]
    public void A_change_anywhere_in_the_text_asks_again()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<p id=x dir=auto><b id=b>12</b> <i id=i dir=rtl>א</i>a</p><p id=y dir=auto><bdi id=z>א</bdi></p><input id=f dir=auto>"
        );
        var engine = new StyleEngine(document);
        Assert.Equal("ltr isolate", Of(engine, document));

        document.GetElementById("b")!.FirstChild!.NodeValue = "ב";
        Assert.Equal("rtl isolate", Of(engine, document));
        document.GetElementById("b")!.RemoveChild(document.GetElementById("b")!.FirstChild!);
        Assert.Equal("ltr isolate", Of(engine, document));
        document.GetElementById("i")!.RemoveAttribute("dir");
        Assert.Equal("rtl isolate", Of(engine, document));
        document.GetElementById("b")!.AppendChild(document.CreateTextNode("a"));
        Assert.Equal("ltr isolate", Of(engine, document));

        Assert.Equal("ltr isolate", Of(engine, document, "y"));
        document.GetElementById("z")!.SetAttribute("dir", "foo");
        Assert.Equal("ltr isolate", Of(engine, document, "y"));
        document.GetElementById("f")!.SetAttribute("value", "א");
        Assert.Equal("rtl isolate", Of(engine, document, "f"));
    }

    [Theory]
    [InlineData("<p id=x dir=auto><i id=text>12</i> <b id=b>c</b></p>", "b:dir(rtl)")]
    [InlineData("<p id=x dir=auto><i id=text>12</i></p><b id=b>c</b>", "p:dir(rtl) + b")]
    [InlineData("<div><bdi id=x><i id=text>12</i></bdi></div><b id=b>c</b>", "div:has(:dir(rtl)) + b")]
    [InlineData("<div style='display:none'><p dir=auto><i id=text>12</i></p></div><b id=b>c</b>", "div:has(:dir(rtl)) + b")]
    public void A_change_of_the_text_asks_the_rules_that_tell_directions_again(string html, string selector)
    {
        HtmlDocument document = HtmlDocument.Parse($"<style>{selector} {{ width: 9px }}</style>{html}");
        var engine = new StyleEngine(document);
        HtmlElement b = document.GetElementById("b")!;
        Assert.Equal("auto", engine.GetComputedStyle(b).GetPropertyValue("width"));

        document.GetElementById("text")!.FirstChild!.NodeValue = "א";
        Assert.Equal("9px", engine.GetComputedStyle(b).GetPropertyValue("width"));
        document.GetElementById("text")!.FirstChild!.NodeValue = "a";
        Assert.Equal("auto", engine.GetComputedStyle(b).GetPropertyValue("width"));
    }

    [Fact]
    public void A_changed_value_asks_the_rules_that_tell_directions_again()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<style>input:dir(rtl) + b { width: 9px }</style><input id=f dir=auto><b id=b>c</b>"
        );
        var engine = new StyleEngine(document);
        HtmlElement b = document.GetElementById("b")!;
        Assert.Equal("auto", engine.GetComputedStyle(b).GetPropertyValue("width"));

        document.GetElementById("f")!.SetAttribute("value", "א");
        Assert.Equal("9px", engine.GetComputedStyle(b).GetPropertyValue("width"));
    }

    // A script can run out of time in the walk that looks for the element with dir=auto.
    [Fact]
    public void A_change_whose_walk_is_ended_early_still_restyles_what_changed()
    {
        HtmlDocument document = HtmlDocument.Parse(
            "<style>.r { color: red } .r * { width: 9px }</style><p dir=auto>12<b id=b></b></p>"
        );
        var meter = new EndingMeter();
        var engine = new StyleEngine(document) { Context = { Meter = meter } };
        HtmlElement b = document.GetElementById("b")!;
        Assert.Equal("ltr normal", Of(engine, document, "b"));

        HtmlElement added = document.CreateElement("i");
        meter.Ends = true;
        Assert.Throws<TimeoutException>(() => b.AppendChild(added));
        Assert.Throws<TimeoutException>(() => b.SetAttribute("dir", "rtl"));
        meter.Ends = false;

        Assert.Equal("rtl isolate", Of(engine, document, "b"));
        b.SetAttribute("class", "r");
        Assert.Equal("9px", engine.GetComputedStyle(added).GetPropertyValue("width"));
    }

    private sealed class EndingMeter : ISelectorMeter
    {
        public bool Ends { get; set; }

        public void Step(int count)
        {
            if (Ends)
                throw new TimeoutException();
        }

        public void Allocate(long bytes) { }
    }

    [Fact]
    public void Letters_from_left_to_right_leave_no_trace()
    {
        HtmlDocument document = HtmlDocument.Parse("<p>a</p><p dir=auto>a</p><p dir=auto>b</p><bdi>c</bdi>");
        var engine = new StyleEngine(document);
        ComputedStyle[] styles = [.. document.DocumentElement!.DescendantElements().Select(e => engine.GetComputedStyle(e))];

        Assert.False(engine.HasFlow);
        Assert.Same(styles[^3], styles[^2]);
    }

    // A page can say dir on each of its paragraphs.
    [Theory]
    [InlineData("ltr")]
    [InlineData("rtl")]
    public void A_direction_it_has_already_leaves_an_element_its_shared_style(string dir)
    {
        HtmlDocument document = HtmlDocument.Parse($"<div dir={dir}><p id=a dir={dir}>a</p><p id=b dir={dir}>b</p></div>");
        var engine = new StyleEngine(document);

        ComputedStyle style = engine.GetComputedStyle(document.GetElementById("a")!);
        Assert.Equal(dir, style.GetPropertyValue("direction"));
        Assert.Same(style, engine.GetComputedStyle(document.GetElementById("b")!));
    }

    [Fact]
    public void Nested_elements_read_each_letter_once()
    {
        const int Depth = 200;
        const int Letters = 64 * 1000;
        string digits = new('1', Letters);
        long Steps(string attribute)
        {
            HtmlDocument document = HtmlDocument.Parse(
                string.Concat(Enumerable.Repeat($"<div {attribute}>", Depth)) + digits + "</div>"
            );
            var counter = new LogicalPropertyTests.Counter();
            var engine = new StyleEngine(document);
            engine.Context.Meter = counter;
            engine.GetComputedStyle(document.DocumentElement!);
            return counter.Steps;
        }

        long read = Steps("dir=auto") - Steps("title=auto");
        Assert.InRange(read, Letters / 64, Letters / 64 + 40 * Depth);
    }
}
