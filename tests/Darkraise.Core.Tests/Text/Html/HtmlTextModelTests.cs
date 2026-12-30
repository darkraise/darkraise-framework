using System.Globalization;
using System.Text;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Tests.Text.Html;

public class HtmlTextModelTests
{
    private static readonly string[] Texts = ["a & b", "1 < 2 > 0", "&amp;", "&lt;b&gt;", "\"q\" 'a'"];

    private const string RawSource = "if (a < b && c) x(\"<p>&amp;\");";

    // noscript is left out: parsed alone it goes into head, where the tree builder closes it at its first text (register row 10).
    private static readonly string[] EscapedTextElements = ["p", "pre", "title", "textarea"];

    private static readonly string[] RawElements = ["script", "style", "xmp", "iframe", "noembed", "noframes"];

    private static readonly string[] PlainDocuments =
    [
        "<!DOCTYPE html><html><head><title>Plain title</title></head><body><p id=\"t\">plain text</p></body></html>",
        "<html><head></head><body><div class=\"a b\"><pre id=\"t\">line one</pre><br><input disabled></div></body></html>",
        "<html><head><style>p { color: red; }</style></head><body><textarea id=\"t\">note</textarea><!-- c --></body></html>",
        "<html><head></head><body><ul><li id=\"t\">one</li><li>two</li></ul><a href=\"/x?q=1\" title='it'>l</a></body></html>",
        "<html><head></head><body><xmp id=\"t\">plain</xmp></body></html>",
    ];

    private static readonly (string Document, string Path, string Markup)[] PlainBaseline =
    [
        (
            "1",
            "Document",
            """<!DOCTYPE html><html><head><title>Plain title</title></head><body><p id="t">plain text</p></body></html>"""
        ),
        ("1", "Element", """<p id="t">plain text</p>"""),
        ("1", "Inner", """plain text"""),
        ("1", "Text", """plain text"""),
        (
            "2",
            "Document",
            """<html><head></head><body><div class="a b"><pre id="t">line one</pre><br><input disabled></div></body></html>"""
        ),
        ("2", "Element", """<pre id="t">line one</pre>"""),
        ("2", "Inner", """line one"""),
        ("2", "Text", """line one"""),
        (
            "3",
            "Document",
            """<html><head><style>p { color: red; }</style></head><body><textarea id="t">note</textarea><!-- c --></body></html>"""
        ),
        ("3", "Element", """<textarea id="t">note</textarea>"""),
        ("3", "Inner", """note"""),
        ("3", "Text", """note"""),
        (
            "4",
            "Document",
            """<html><head></head><body><ul><li id="t">one</li><li>two</li></ul><a href="/x?q=1" title="it">l</a></body></html>"""
        ),
        ("4", "Element", """<li id="t">one</li>"""),
        ("4", "Inner", """one"""),
        ("4", "Text", """one"""),
        ("5", "Document", """<html><head></head><body><xmp id="t">plain</xmp></body></html>"""),
        ("5", "Element", """<xmp id="t">plain</xmp>"""),
        ("5", "Inner", """plain"""),
        ("5", "Text", """plain"""),
    ];

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static IEnumerable<string> StableDocuments()
    {
        yield return "<!DOCTYPE html><html><head><title>Plain title</title></head><body><p>plain text</p></body></html>";
        foreach (var text in Texts)
        {
            var e = Escape(text);
            yield return $"<html><head><title>{e}</title></head><body><p>{e}</p><pre>{e}</pre><textarea>{e}</textarea></body></html>";
        }

        yield return $"<html><head><script>{RawSource}</script><style>{RawSource}</style></head><body><xmp>{RawSource}</xmp></body></html>";
        yield return "<html><head></head><body><a href=\"x?a=1&amp;b=2\" title='say \"hi\"'>l</a><input disabled></body></html>";
        yield return "<html><head></head><body><!-- a comment --><p>after</p></body></html>";
    }

    private static HtmlElement HostElement(string name)
    {
        var source =
            name == "title"
                ? "<html><head><title>x</title></head><body></body></html>"
                : $"<html><head></head><body><{name}>x</{name}></body></html>";
        return HtmlParser.Parse(source).GetElementsByTagName(name)[0];
    }

    private static HtmlElement FirstElement(string source, string name) => HtmlParser.Parse(source).GetElementsByTagName(name)[0];

    private static HtmlTextNode SingleText(HtmlElement element) => Assert.IsType<HtmlTextNode>(Assert.Single(element.ChildNodes));

    private static string BaselineFor(string document, PathResult result)
    {
        foreach (var row in PlainBaseline)
        {
            if (row.Document == document && row.Path == result.Path)
            {
                return row.Markup;
            }
        }

        foreach (var row in PlainBaseline)
        {
            if (row.Document == document && row.Path == result.Kind.ToString())
            {
                return row.Markup;
            }
        }

        throw new InvalidOperationException($"No baseline for document {document}, path {result.Path}.");
    }

    [Fact]
    public void Documents_without_special_characters_are_written_as_before()
    {
        var failures = new List<string>();
        for (var i = 0; i < PlainDocuments.Length; i++)
        {
            var number = (i + 1).ToString(CultureInfo.InvariantCulture);
            var element = HtmlParser.Parse(PlainDocuments[i]).GetElementById("t")!;
            foreach (var result in HtmlSerialisationPaths.All(element))
            {
                var expected = BaselineFor(number, result);
                if (expected != result.Markup)
                {
                    failures.Add($"document {number}, {result.Path}: expected {expected} but got {result.Markup}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData("</script>")]
    [InlineData("</SCRIPT >")]
    [InlineData("</script/>")]
    public void A_script_ends_at_its_end_tag(string endTag)
    {
        var doc = HtmlParser.Parse($"<body><script>var x = 1;{endTag}<p>after</p></body>");
        var script = doc.GetElementsByTagName("script")[0];

        Assert.Equal("var x = 1;", SingleText(script).Text);
        var next = Assert.IsType<HtmlElement>(script.NextSibling);
        Assert.Equal("p", next.LocalName);
        Assert.Equal("after", next.InnerText);
    }

    [Theory]
    [InlineData("<style>a <i>b</i></style>", "style", "a <i>b</i>")]
    [InlineData("<script>x = '<b>';</script>", "script", "x = '<b>';")]
    [InlineData("<textarea><b>x</b></textarea>", "textarea", "<b>x</b>")]
    [InlineData("<xmp><xmp></xmp>", "xmp", "<xmp>")]
    [InlineData("<title>a </titlex> b</title>", "title", "a </titlex> b")]
    [InlineData("<iframe src=x><p>a &amp; <b>b</iframe>", "iframe", "<p>a &amp; <b>b")]
    [InlineData("<noframes><p>a</noframes>", "noframes", "<p>a")]
    [InlineData("<noembed><p>a</noembed>", "noembed", "<p>a")]
    public void A_less_than_sign_in_raw_text_is_kept(string source, string name, string expected)
    {
        Assert.Equal(expected, SingleText(FirstElement(source, name)).Text);
    }

    [Theory]
    [InlineData("<style>a <b", "style", "a <b")]
    [InlineData("<script>x</scr", "script", "x</scr")]
    [InlineData("<title>t<", "title", "t<")]
    [InlineData("<xmp>x</xmp", "xmp", "x</xmp")]
    [InlineData("<xmp>x</xmp y", "xmp", "x")]
    [InlineData("<textarea>x</", "textarea", "x</")]
    public void Raw_text_at_the_end_of_input_is_kept_as_written(string source, string name, string expected)
    {
        Assert.Equal(expected, SingleText(FirstElement(source, name)).Text);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("textarea")]
    public void Title_and_textarea_text_is_decoded(string name)
    {
        var element = FirstElement($"<{name}>A &amp; B</{name}>", name);
        var text = SingleText(element);

        Assert.Equal("A & B", text.Text);
        Assert.Equal("A & B", element.InnerText);
        Assert.Equal("A & B", text.ToString());
        foreach (var result in HtmlSerialisationPaths.All(element))
        {
            if (result.Kind == MarkupKind.Document)
            {
                Assert.Contains($"<{name}>A &amp; B</{name}>", result.Markup);
            }
        }
    }

    [Fact]
    public void Inner_text_is_not_decoded_twice()
    {
        var p = FirstElement("<p>&amp;lt;</p>", "p");

        Assert.Equal("&lt;", p.InnerText);
        Assert.Equal("&lt;", SingleText(p).InnerText);
    }

    [Fact]
    public void Text_given_through_the_api_survives_writing_and_parsing()
    {
        var failures = new List<string>();
        foreach (var name in EscapedTextElements)
        {
            foreach (var text in Texts)
            {
                var element = HostElement(name);
                SingleText(element).Text = text;
                foreach (var result in HtmlSerialisationPaths.All(element))
                {
                    var reparsed = HtmlSerialisationPaths.Reparse(result, name);
                    var children = reparsed.ChildNodes.ToList();
                    if (children.Count != 1 || children[0] is not HtmlTextNode node || node.Text != text)
                    {
                        failures.Add($"{name}, {text}, {result.Path}: {reparsed.InnerHtml}");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Raw_text_is_parsed_and_written_unchanged()
    {
        foreach (var name in RawElements)
        {
            var doc = HtmlParser.Parse($"<html><head></head><body><{name}>{RawSource}</{name}><p>after</p></body></html>");
            var element = doc.GetElementsByTagName(name)[0];

            Assert.Equal(RawSource, SingleText(element).Text);
            Assert.Equal("after", doc.GetElementsByTagName("p")[0].InnerText);
            foreach (var result in HtmlSerialisationPaths.All(element))
            {
                if (result.Kind is MarkupKind.Document or MarkupKind.Element)
                {
                    Assert.Contains($"<{name}>{RawSource}</{name}>", result.Markup);
                }
                else
                {
                    Assert.Equal(RawSource, result.Markup);
                }
            }
        }
    }

    public static TheoryData<string, string, bool> OwnEndTags()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var name in RawElements)
        {
            foreach (var terminator in new[] { "\t", "\n", "\f", "\r", " ", "/", ">" })
            {
                data.Add(name, terminator, false);
                data.Add(name, terminator, true);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(OwnEndTags))]
    public void Raw_text_holding_its_own_end_tag_is_refused(string name, string terminator, bool upper)
    {
        var (doc, element) = RawElementInBody(name);
        element.AppendChild(doc.CreateTextNode($"x</{(upper ? name.ToUpperInvariant() : name)}{terminator}<b>y</b>"));

        foreach (var path in HtmlSerialisationPaths.Deferred(doc, element).Where(p => !p.IsToString))
        {
            var exception = Assert.Throws<HtmlDomException>(() => path.Write());
            Assert.Equal(OwnEndTagMessage(name), exception.Message);
        }
    }

    [Theory]
    [InlineData("<!--<script></script>-->")]
    [InlineData("a<!--<SCRIPT x></script >b--></scripts>")]
    [InlineData("<!-- <script")]
    [InlineData("<!--><script>")]
    public void A_script_that_reads_back_the_same_is_written(string content)
    {
        var doc = HtmlParser.Parse("<body></body>");
        var script = doc.CreateElement("script");
        script.AppendChild(doc.CreateTextNode(content));
        doc.Body!.AppendChild(script);
        doc.Body.AppendChild(doc.CreateElement("i"));

        Assert.Equal($"<script>{content}</script><i></i>", doc.Body.InnerHtml);
        var read = HtmlParser.Parse(doc.ToHtml()).Body!;
        Assert.Equal(content, ((HtmlElement)read.FirstChild!).InnerText);
        Assert.Equal("i", ((HtmlElement)read.LastChild!).LocalName);
    }

    [Theory]
    [InlineData("<!--<script>")]
    [InlineData("<!--</script>-->")]
    [InlineData("<!--<script></script></script>")]
    [InlineData("</script><!--<script></script>-->")]
    [InlineData("<!--<script>--></script>")]
    public void A_script_that_would_end_elsewhere_is_refused(string content)
    {
        var (doc, element) = RawElementInBody("script");
        element.AppendChild(doc.CreateTextNode(content));
        Assert.Equal(OwnEndTagMessage("script"), Assert.Throws<HtmlDomException>(() => doc.Body!.InnerHtml).Message);
    }

    public static TheoryData<string, string> SplitEndTags()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in RawElements)
        {
            data.Add(name, "split text");
            data.Add(name, "comment");
            data.Add(name, "nested element");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SplitEndTags))]
    public void A_split_end_tag_is_refused(string name, string shape)
    {
        var (doc, element) = RawElementInBody(name);
        switch (shape)
        {
            case "split text":
                element.AppendChild(doc.CreateTextNode("</" + name[..2]));
                element.AppendChild(doc.CreateTextNode(name[2..] + ">"));
                break;
            case "comment":
                element.AppendChild(doc.CreateComment($"</{name}>"));
                break;
            default:
                element.AppendChild(doc.CreateElement(name));
                break;
        }

        foreach (var path in HtmlSerialisationPaths.Deferred(doc, element).Where(p => p.IsWholeElement && !p.IsToString))
        {
            var exception = Assert.Throws<HtmlDomException>(() => path.Write());
            Assert.Equal(OwnEndTagMessage(name), exception.Message);
        }
    }

    [Fact]
    public void Raw_text_with_another_character_after_the_name_is_written()
    {
        const string source = "a = \"</scriptx>\";";
        var (doc, element) = RawElementInBody("script");
        element.AppendChild(doc.CreateTextNode(source));

        foreach (var result in HtmlSerialisationPaths.All(element))
        {
            if (result.Kind is MarkupKind.Document or MarkupKind.Element)
            {
                Assert.Contains($"<script>{source}</script>", result.Markup);
            }
            else
            {
                Assert.Equal(source, result.Markup);
            }

            var reparsed = HtmlParser.Parse(HtmlSerialisationPaths.Wrap(result, "script")).GetElementsByTagName("script");
            Assert.Single(reparsed);
            Assert.Equal(source, SingleText(reparsed[0]).Text);
        }
    }

    [Fact]
    public void ToString_of_refused_raw_text_does_not_throw()
    {
        var (doc, element) = RawElementInBody("script");
        element.AppendChild(doc.CreateTextNode("</script><b>"));

        Assert.Contains("&lt;/script&gt;&lt;b&gt;", doc.ToString());
        Assert.Contains("&lt;/script&gt;&lt;b&gt;", element.ToString());

        var (_, withComment) = RawElementInBody("script");
        var comment = (HtmlComment)withComment.AppendChild(withComment.OwnerDocument!.CreateComment("</script>"));
        Assert.Contains("&lt;/script&gt;", comment.ToString());
    }

    [Fact]
    public void OuterHtml_of_a_comment_holding_its_raw_parents_end_tag_throws()
    {
        var (doc, element) = RawElementInBody("script");
        var refused = (HtmlComment)element.AppendChild(doc.CreateComment("</script>"));
        var accepted = (HtmlComment)doc.Body!.AppendChild(doc.CreateComment("</script>"));

        var thrown = Assert.Throws<HtmlDomException>(() => refused.OuterHtml);
        Assert.Equal(OwnEndTagMessage("script"), thrown.Message);
        Assert.Equal("<!--</script>-->", accepted.OuterHtml);
    }

    private static (HtmlDocument Doc, HtmlElement Element) RawElementInBody(string name)
    {
        var doc = HtmlParser.Parse("<body></body>");
        var element = doc.CreateElement(name);
        doc.Body!.AppendChild(element);
        return (doc, element);
    }

    private static string OwnEndTagMessage(string name) =>
        $"The content of a <{name}> element contains its own end tag and cannot be written as raw text.";

    [Fact]
    public void Reserialising_a_parsed_document_is_stable()
    {
        Func<HtmlDocument, string>[] writers = [doc => HtmlWriter.Write(doc), doc => doc.ToHtml(), doc => doc.OuterHtml];
        foreach (var write in writers)
        {
            foreach (var source in StableDocuments())
            {
                var once = write(HtmlParser.Parse(source));
                var twice = write(HtmlParser.Parse(once));

                Assert.Equal(once, twice);
            }
        }
    }

    [Fact]
    public void Escaped_markup_in_text_is_never_written_as_markup()
    {
        var p = FirstElement("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>", "p");
        var failures = new List<string>();
        foreach (var result in HtmlSerialisationPaths.All(p))
        {
            var reparsed = HtmlSerialisationPaths.Reparse(result, "p");
            if (!result.Markup.Contains("&lt;script&gt;") || reparsed.OwnerDocument!.GetElementsByTagName("script").Count != 0)
            {
                failures.Add($"{result.Path}: {result.Markup}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Attribute_values_survive_writing_and_parsing()
    {
        var failures = new List<string>();
        foreach (var text in Texts)
        {
            var element = HostElement("p");
            element.SetAttribute("data-v", text);
            var results = HtmlSerialisationPaths
                .All(element)
                .Where(r => r.Kind is MarkupKind.Document or MarkupKind.Element)
                .Append(
                    new PathResult(
                        "HtmlWriter.Write(element, single quotes)",
                        MarkupKind.Element,
                        HtmlWriter.Write(element, new HtmlWriterOptions { AttributeQuoteChar = '\'' })
                    )
                );
            foreach (var result in results)
            {
                var value = HtmlSerialisationPaths.Reparse(result, "p").GetAttribute("data-v");
                if (value != text)
                {
                    failures.Add($"{text}, {result.Path}: {value}");
                }
            }

            var escaped = Escape(text).Replace("\"", "&quot;");
            Assert.Equal($"data-v=\"{escaped}\"", element.GetAttributeNode("data-v")!.ToString());
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.Equal("hidden=\"\"", new HtmlAttribute("hidden").ToString());
    }

    [Fact]
    public void A_document_100000_levels_deep_is_written()
    {
        const int depth = 100_000;
        var doc = HtmlParser.Parse("<body></body>");
        var body = doc.Body!;
        body.AppendChild(DivChainBottomUp(doc, depth));

        using var stream = new MemoryStream();
        doc.Save(stream);
        string[] outputs = [doc.ToHtml(), body.OuterHtml, body.InnerHtml, Encoding.UTF8.GetString(stream.ToArray())];

        foreach (var output in outputs)
        {
            Assert.Equal(depth, Occurrences(output, "<div>"));
            Assert.Equal(depth, Occurrences(output, "</div>"));
        }
    }

    [Fact]
    public void Indented_output_of_a_deep_document_stays_linear()
    {
        var doc = HtmlParser.Parse("<body></body>");
        doc.Body!.AppendChild(DivChainBottomUp(doc, 5_000));

        var output = HtmlWriter.Write(doc, new HtmlWriterOptions { Indent = true });

        Assert.InRange(output.Length, 1, 41_120_000);
    }

    private static HtmlElement DivChainBottomUp(HtmlDocument doc, int count)
    {
        var outer = doc.CreateElement("div");
        for (var i = 1; i < count; i++)
        {
            var parent = doc.CreateElement("div");
            parent.AppendChild(outer);
            outer = parent;
        }

        return outer;
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (
            var at = text.IndexOf(value, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal)
        )
        {
            count++;
        }

        return count;
    }

    [Fact]
    public void References_without_a_semicolon_follow_the_html_rule()
    {
        var link = FirstElement("<a href=\"?q=x&lang=en&copy=1&amp;z=2\">l</a>", "a");
        Assert.Equal("?q=x&lang=en&copy=1&z=2", link.GetAttribute("href"));
        Assert.Contains("href=\"?q=x&amp;lang=en&amp;copy=1&amp;z=2\"", link.OuterHtml);

        Assert.Equal("&lang=en", FirstElement("<p>&lang=en</p>", "p").InnerText);
        Assert.Equal("©right", FirstElement("<p>&copyright</p>", "p").InnerText);
        Assert.Equal("&copyright", FirstElement("<a href=\"&copyright\">l</a>", "a").GetAttribute("href"));
        Assert.Equal("¬it; ∉", FirstElement("<p>&notit; &notin;</p>", "p").InnerText);
        Assert.Equal("© 2026", FirstElement("<p>&copy 2026</p>", "p").InnerText);
        Assert.Equal("\u27E8", FirstElement("<p>&lang;</p>", "p").InnerText);
        Assert.Equal("&amp=1", FirstElement("<a href=\"&amp=1\">l</a>", "a").GetAttribute("href"));
        Assert.Equal("©=1", FirstElement("<a href=\"&copy;=1\">l</a>", "a").GetAttribute("href"));
        Assert.Equal("© 2026 &lang=en", FirstElement("<title>&copy 2026 &lang=en</title>", "title").InnerText);
    }

    [Theory]
    [InlineData("&Dcaron;&HilbertSpace;", "Ďℋ")]
    [InlineData("&ngE;", "≧̸")]
    [InlineData("&AMP&LT", "&<")]
    [InlineData("&#x41;&#65&#X42;", "AAB")]
    [InlineData("&#; &#x; &#Xg", "&#; &#x; &#Xg")]
    [InlineData("&#99999999999999999999;&#0;&#xD800;", "\uFFFD\uFFFD\uFFFD")]
    [InlineData("&nosuchname;", "&nosuchname;")]
    public void Characters_are_read_as_html_has_them(string html, string text) =>
        Assert.Equal(text, FirstElement($"<p>{html}</p>", "p").InnerText);

    [Fact]
    public void The_names_of_older_html_are_decoded_without_a_semicolon()
    {
        var names = NamedReferences.NamesWithoutSemicolon;
        Assert.Equal(106, names.Count);
        foreach (var name in new[] { "amp", "AMP", "lt", "gt", "quot", "nbsp", "copy", "yuml" })
        {
            Assert.Contains(name, names);
        }

        Assert.DoesNotContain("lang", names);
        Assert.DoesNotContain("apos", names);
        Assert.True(names.IsSubsetOf(NamedReferences.Texts.Keys));
        Assert.Equal(2125, HtmlConstants.NamedEntities.Count);
        Assert.Equal(252, XhtmlEntities.Names.Count());
        Assert.True(XhtmlEntities.Names.All(name => NamedReferences.Texts[name].Length == 1));
    }
}
