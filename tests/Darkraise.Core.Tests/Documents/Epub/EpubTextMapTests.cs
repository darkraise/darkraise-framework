using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubTextMapTests
{
    [Theory]
    [InlineData("<p>One</p><p>Two</p>", "One|Two")]
    [InlineData("<div>One<p>Two</p>Three</div>", "One|Two|Three")]
    [InlineData("<ul><li>One</li><li><b>Two</b> three</li></ul>", "One|Two three")]
    [InlineData("<p>\n  One\r\n\t two <i> three</i> </p>", "One two three")]
    [InlineData("<p>One<br/>two <br />\n three</p>", "One two three")]
    [InlineData("<p>One</p><hr/>Two", "One|Two")]
    [InlineData("<p>One<!-- <p>no</p> --> two<?php <p> ?> three</p>", "One two three")]
    [InlineData("<p>hy\u00ADphen&shy;at&#173;ed</p>", "hyphenated")]
    [InlineData("<p>a&amp;b &lt;c&gt; &quot;d&quot; caf&eacute; &#1078;&#x1F600;</p>", "a&b <c> \"d\" café ж\U0001F600")]
    [InlineData("<p>a&nbsp;b&#32;&#10; c</p>", "a\u00A0b c")]
    [InlineData("<p><![CDATA[a <b> &amp;  c]]> d</p>", "a <b> &amp; c d")]
    [InlineData("<p>&#0;&#xD800;&#99999999999;</p>", "\uFFFD\uFFFD\uFFFD")]
    [InlineData("<p title=\"a > b\">One</p>", "One")]
    [InlineData("<h:p xmlns:h=\"x\">One</h:p><h:p>Two</h:p>", "One|Two")]
    public void Each_block_is_a_passage_of_plain_text(string body, string expected) =>
        Assert.Equal(expected, string.Join('|', Read(body).Passages.Select(passage => passage.Text)));

    [Theory]
    [InlineData("<pre>a <b>b</b></pre><p>One</p>", "One")]
    [InlineData("<p>One<script>var a = '<![CDATA[</script>]]>';</script> two<style>p { }</style></p>", "One two")]
    [InlineData("<p>Call <code>f<b>o</b><code>o</code></code> now.</p>", "Call \uFFFC now.")]
    [InlineData("<p>See <svg:svg xmlns:svg=\"x\"><svg:text>a</svg:text></svg:svg> and <math/>.</p>", "See \uFFFC and \uFFFC.")]
    [InlineData("<p><img src=\"t.png\" alt=\"T\"/>he &own; end</p>", "\uFFFChe \uFFFC end")]
    [InlineData("<p><img src=\"t.png\" alt=\"T\"/></p><p>&nbsp;</p><p> <br/> </p>", "")]
    public void What_is_no_text_is_left_out(string body, string expected) =>
        Assert.Equal(expected, string.Join('|', Read(body).Passages.Select(passage => passage.Text)));

    [Theory]
    [InlineData("<p>One <b>two</p><p>three</b></p></div><p>four", "One two|three|four")]
    [InlineData("<P>One</P><P>two <BR>three</P>", "One|two three")]
    [InlineData("<p>a < b && c <3 AT&T <", "a < b && c <3 AT&T <")]
    [InlineData("<p>One <a href=\"x</p><p>two</p>", "One <a href=\"x|two")]
    [InlineData("<p>One <code>two</p><p>three</p>", "One \uFFFC|three")]
    [InlineData("<p>One <!-- two", "One")]
    [InlineData("<p>One <![CDATA[two", "One two")]
    [InlineData("<p>One<", "One<")]
    [InlineData("<p>One</", "One</")]
    [InlineData("<p>One &#x; &; &#", "One &#x; &; &#")]
    [InlineData("<p>He <a title=\"a<b\" href='x>y<z'>goes</a>.</p>", "He goes.")]
    [InlineData("<p>One <a href=\"x>two</a> \"three\"</p>", "One <a href=\"x>two \"three\"")]
    [InlineData("<p>He&nbsp goes&shy, AT&amp;T&copy.</p>", "He\u00A0 goes, AT&T\u00A9.")]
    public void A_document_need_not_be_well_formed(string body, string expected)
    {
        byte[] document = Encoding.UTF8.GetBytes(body);
        EpubTextMap map = EpubTextMap.Read(document);

        Assert.Equal(expected, string.Join('|', map.Passages.Select(passage => passage.Text)));
        Assert.Equal(document, map.Apply([]));
    }

    [Theory]
    [InlineData("<p>One</p>", "en")]
    [InlineData("<p lang=\"fr\">Un</p>", "fr")]
    [InlineData("<p lang=\"fr\" xml:lang=\"fr-CA\">Un</p>", "fr-CA")]
    [InlineData("<p xml:lang=\"\">?</p>", null)]
    [InlineData("<div xml:lang='de'><p>Eins</p></div>", "de")]
    [InlineData("<p>He said <i xml:lang=\"la\">sic</i>.</p>", "en")]
    [InlineData("<p><i xml:lang=\"la\">Sic</i> he said.</p>", "en")]
    [InlineData("<p> <span lang=\"fr\">Un <b>deux</b></span> </p>", "fr")]
    public void A_passage_has_the_language_in_force(string body, string? expected) =>
        Assert.Equal(expected, Assert.Single(Read(body).Passages).Language);

    [Fact]
    public void A_document_without_a_language_gives_none() =>
        Assert.Null(Assert.Single(EpubTextMap.Read("<html><body><p>One</p></body></html>"u8).Passages).Language);

    [Theory]
    // Inside one text, and over a tag.
    [InlineData("<p>He go home.</p>", "go", "goes", "<p>He goes home.</p>")]
    [InlineData("<p>He <i>go</i> home.</p>", "go", "goes", "<p>He <i>goes</i> home.</p>")]
    [InlineData("<p>a <i>lot</i> of</p>", "a lot", "many", "<p>many<i></i> of</p>")]
    [InlineData("<p>un<i>a<b>ble</b>s</i> to</p>", "unables", "unable", "<p>unable<i><b></b></i> to</p>")]
    [InlineData("<p>one<!-- c --> two<br/>three four</p>", "two three", "2 3", "<p>one<!-- c --> 2 3<br/> four</p>")]
    [InlineData("<p>use <code>x</code> it</p>", "use \uFFFC it", "take", "<p>take<code>x</code></p>")]
    // Entities and what is escaped.
    [InlineData("<p>caf&eacute; &amp; bar</p>", "café", "Café", "<p>Café &amp; bar</p>")]
    [InlineData("<p>caf&eacute; &amp; bar</p>", "&", "<and>", "<p>caf&eacute; &lt;and&gt; bar</p>")]
    [InlineData("<p>&#x1F600; ok</p>", "\U0001F600", "\U0001F601", "<p>\U0001F601 ok</p>")]
    [InlineData("<p>&own; en</p>", "\uFFFC en", "end", "<p>end&own;</p>")]
    [InlineData("<p>a&#32;\n b</p>", " ", "", "<p>ab</p>")]
    // CDATA
    [InlineData("<p><![CDATA[a & b]]></p>", "a & b", "a < b", "<p><![CDATA[a < b]]></p>")]
    [InlineData("<p>x<![CDATA[y & z]]></p>", "xy", "&", "<p>&amp;<![CDATA[ & z]]></p>")]
    [InlineData("<p><![CDATA[abc]]></p>", "b", "]]>", "<p><![CDATA[a]]]]><![CDATA[>c]]></p>")]
    [InlineData("<p><![CDATA[a]]x> b]]></p>", "x", "", "<p><![CDATA[a]]]]><![CDATA[> b]]></p>")]
    [InlineData("<p><![CDATA[a]x]> b]]></p>", "x", "", "<p><![CDATA[a]]]]><![CDATA[> b]]></p>")]
    [InlineData("<p><![CDATA[ab]]></p>", "b", "]]", "<p><![CDATA[a]]]]></p>")]
    [InlineData("<p>a]]x> b</p>", "x", "", "<p>a]]&gt; b</p>")]
    // Soft hyphens and white space
    [InlineData("<p>hy\u00ADphen&shy;at\u00ADed\u00AD.</p>", "hyphenated", "split", "<p>split\u00AD.</p>")]
    [InlineData("<p>hy\u00ADphen\u00ADate it</p>", " it", "", "<p>hy\u00ADphen\u00ADate</p>")]
    [InlineData("<p>one\n   two <i> three</i></p>", "one two", "1", "<p>1 <i> three</i></p>")]
    [InlineData("<p>one \n <i>\n two</i></p>", " two", "-two", "<p>one-two<i></i></p>")]
    // Signs that are not escaped
    [InlineData("<p>a & am;p b", "am;", "a", "<p>a &amp; ap b")]
    [InlineData("<p>a < b & c", " b", "b", "<p>a &lt;b &amp; c")]
    [InlineData("<p>a & b</p>", "&", "and", "<p>a and b</p>")]
    [InlineData(
        "<p>He go <a title=\"a<b\" href=\"x\">home</a>.</p>",
        "go",
        "goes",
        "<p>He goes <a title=\"a<b\" href=\"x\">home</a>.</p>"
    )]
    [InlineData("<p>He&nbsp go &copy.</p>", "go", "goes", "<p>He\u00A0 goes \u00A9.</p>")]
    [InlineData("<p>He&nbsp go</p>", "\u00A0 ", " ", "<p>He go</p>")]
    // A character that XML does not allow
    [InlineData("<p>one</p>", "one", "t\u0001w\uD800o", "<p>two</p>")]
    public void An_edit_changes_only_characters_of_the_text(string body, string find, string replacement, string expected)
    {
        EpubTextMap map = EpubTextMap.Read(Encoding.UTF8.GetBytes(body));
        int start = map.Passages[0].Text.IndexOf(find, StringComparison.Ordinal);

        byte[] changed = map.Apply([new(0, start, find.Length, replacement)]);

        Assert.Equal(expected, Encoding.UTF8.GetString(changed));
    }

    // The quote of the edit would end the value of an attribute, and the sign before it begin a tag.
    [Theory]
    [InlineData("<e != '><li>a' \"<>\">", "&lt;e != '><li>\"b\" a' \"&lt;>\">")]
    [InlineData("<pre><e x=\"</pre><p>a> b</p>", "<pre><e x=\"</pre><p>\"b\" a> b</p>")]
    public void An_edit_makes_no_tag_of_a_sign_before_it(string body, string expected)
    {
        EpubTextMap map = EpubTextMap.Read(Encoding.UTF8.GetBytes(body));

        byte[] changed = map.Apply([new(map.Passages.Count - 1, 0, 0, "\"b\" ")]);

        Assert.Equal(expected, Encoding.UTF8.GetString(changed));
        string[] texts = [.. map.Passages.Select(passage => passage.Text)];
        texts[^1] = "\"b\" " + texts[^1];
        Assert.Equal(texts, EpubTextMap.Read(changed).Passages.Select(passage => passage.Text));
    }

    [Theory]
    [InlineData("<p><b>one</b> two</p>", 0, "x ", "<p><b>x one</b> two</p>")]
    [InlineData("<p><b>one</b> two</p>", 3, ",", "<p><b>one,</b> two</p>")]
    [InlineData("<p>one \n <b> two</b></p>", 4, "x ", "<p>one \n <b> x two</b></p>")]
    [InlineData("<p>one </p>", 3, ".", "<p>one. </p>")]
    [InlineData("<p>a<code>b</code></p>", 2, ".", "<p>a<code>b</code>.</p>")]
    [InlineData("<p><![CDATA[one]]> two</p>", 3, "&", "<p><![CDATA[one&]]> two</p>")]
    [InlineData("<p><![CDATA[one]]></p>", 0, "&", "<p><![CDATA[&one]]></p>")]
    public void An_insertion_goes_behind_the_character_before_it(string body, int start, string text, string expected) =>
        Assert.Equal(
            expected,
            Encoding.UTF8.GetString(EpubTextMap.Read(Encoding.UTF8.GetBytes(body)).Apply([new(0, start, 0, text)]))
        );

    [Fact]
    public void Several_edits_are_applied_in_any_order()
    {
        EpubTextMap map = EpubTextMap.Read("<p>one two</p><p>three <b>four</b></p>"u8);

        byte[] changed = map.Apply([
            new(1, 6, 4, "4"),
            new(0, 3, 1, "-"),
            new(1, 0, 5, "3"),
            new(0, 3, 0, "!"),
            new(0, 0, 3, "1"),
        ]);

        Assert.Equal("<p>1!-two</p><p>3 <b>4</b></p>", Encoding.UTF8.GetString(changed));
        Assert.Equal("<p>one two</p><p>three <b>four</b></p>"u8.ToArray(), map.Apply([]));
    }

    [Fact]
    public void An_edit_that_does_not_fit_is_refused()
    {
        EpubTextMap map = EpubTextMap.Read("<p>one \U0001F600</p>"u8);
        EpubTextEdit[][] wrong =
        [
            [new(1, 0, 1, "")],
            [new(-1, 0, 1, "")],
            [new(0, -1, 1, "")],
            [new(0, 0, -1, "")],
            [new(0, 5, 2, "")],
            [new(0, int.MaxValue, int.MaxValue, "")],
            [new(0, 5, 0, "x")],
            [new(0, 4, 1, "x")],
            [new(0, 0, 2, "x"), new(0, 1, 1, "y")],
            [new(0, 0, 2, "x"), new(0, 1, 0, "y")],
            [new(0, 0, 1, null!)],
            [new(0, 0, 1, "\uFFFC")],
        ];

        Assert.All(wrong, edits => Assert.Throws<ArgumentException>(() => map.Apply(edits)));
    }

    [Fact]
    public void Random_edits_give_the_text_that_was_asked_for()
    {
        var random = new Random(27);
        string[] pieces =
        [
            "word",
            "two words",
            " ",
            "\n ",
            "<i>",
            "</i>",
            "<b>x</b>",
            "&amp;",
            "&#x1F600;",
            "&eacute;",
            "\u00AD",
            "&shy;",
            "<br/>",
            "<code>c</code>",
            "<![CDATA[]] <&> ]]>",
            "]]",
            "<!-- c -->",
            "&unknown;",
            "\U0001F601",
            "<img/>",
            ".",
            "<![CDATA[]]]>",
        ];
        for (int run = 0; run < 3000; run++)
        {
            // The last letter is never edited: a passage without text would not be in the list.
            string content = Balance(Enumerable.Range(0, random.Next(1, 14)).Select(_ => pieces[random.Next(pieces.Length)]));
            string source =
                $"<!DOCTYPE r [<!ENTITY unknown \"u\"><!ENTITY eacute \"e\"><!ENTITY shy \"\">]><r><p>a{content}z</p></r>";
            EpubTextMap map = EpubTextMap.Read(Encoding.UTF8.GetBytes(source));
            string text = Assert.Single(map.Passages).Text;
            int start = Place(random.Next(text.Length)),
                end = Place(random.Next(start, text.Length));
            string replacement = random.Next(4) switch
            {
                0 => "",
                1 => "]]>",
                2 => "<x>&",
                _ => "new",
            };

            string changed = Encoding.UTF8.GetString(map.Apply([new(0, start, end - start, replacement)]));

            // What is no text stays, so it stands behind the replacement.
            string kept = string.Concat(text[start..end].Where(one => one == '\uFFFC'));
            string expected = text[..start] + replacement + kept + text[end..];
            string actual = string.Concat(EpubTextMap.Read(Encoding.UTF8.GetBytes(changed)).Passages.Select(one => one.Text));
            Assert.True(Squeeze(expected) == Squeeze(actual), $"{source}\n{changed}\n{expected}\n{actual}");
            Assert.Equal(Markup(source), Markup(changed));

            int Place(int index) => index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) ? index - 1 : index;
        }

        // The spaces of kept line breaks are compared as no spaces.
        static string Squeeze(string text) => text.Replace(" ", "");

        static string Balance(IEnumerable<string> pieces)
        {
            var text = new StringBuilder();
            int open = 0;
            foreach (string piece in pieces)
            {
                open += piece switch
                {
                    "<i>" => 1,
                    "</i>" => -1,
                    _ => 0,
                };
                if (open < 0)
                    open = 0;
                else
                    text.Append(piece);
            }

            return text.Insert(text.Length, "</i>", open).ToString();
        }

        static string Markup(string source)
        {
            using var reader = System.Xml.XmlReader.Create(
                new StringReader(source),
                new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Parse }
            );
            return string.Join(
                '|',
                XDocument
                    .Load(reader)
                    .DescendantNodes()
                    .Where(node => node is not XText)
                    .Select(node => node is XElement element ? element.Name.LocalName : node.ToString())
            );
        }
    }

    [Theory]
    [InlineData("utf-8", true)]
    [InlineData("utf-8", false)]
    [InlineData("utf-16", true)]
    [InlineData("utf-16", false)]
    [InlineData("utf-16BE", true)]
    [InlineData("utf-16BE", false)]
    public void The_encoding_and_its_mark_stay(string name, bool hasMark)
    {
        Encoding encoding = Encoding.GetEncoding(name);
        byte[] mark = hasMark ? encoding.GetPreamble() : [];
        byte[] document = [.. mark, .. encoding.GetBytes("<p>Дети \U0001F600</p>\r\n")];
        EpubTextMap map = EpubTextMap.Read(document);

        Assert.Equal("Дети \U0001F600", Assert.Single(map.Passages).Text);
        Assert.Equal(document, map.Apply([]));
        Assert.Equal([.. mark, .. encoding.GetBytes("<p>Да \U0001F600</p>\r\n")], map.Apply([new(0, 0, 4, "Да")]));
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void A_document_in_UTF_16_that_begins_with_text_after_an_edit_gets_a_mark(string name)
    {
        Encoding encoding = Encoding.GetEncoding(name);

        byte[] changed = EpubTextMap.Read(encoding.GetBytes("< a")).Apply([new(0, 0, 0, "b ")]);

        Assert.Equal([.. encoding.GetPreamble(), .. encoding.GetBytes("b &lt; a")], changed);
        Assert.Equal("b < a", Assert.Single(EpubTextMap.Read(changed).Passages).Text);
    }

    [Fact]
    public void Another_encoding_is_refused_by_name()
    {
        byte[] declared = "<?xml version='1.0' encoding='windows-1251'?><p>a</p>"u8.ToArray();
        byte[][] damaged =
        [
            [.. "<p>"u8, 0xFF],
            [0xFF, 0xFE, 0x41],
            [0xFF, 0xFE, 0x00, 0xD8, 0x41, 0x00],
            [0xFF, 0xFE, 0, 0],
        ];

        Assert.Contains("windows-1251", Assert.Throws<EpubParseException>(() => EpubTextMap.Read(declared)).Message);
        Assert.All(damaged, bytes => Assert.Throws<EpubParseException>(() => EpubTextMap.Read(bytes)));
        Assert.Empty(EpubTextMap.Read([]).Passages);
    }

    [Theory]
    [InlineData("open elements", "<b>a")]
    [InlineData("end tags alone", "a</b>")]
    [InlineData("blocks in lines", "<b><p>a</p>")]
    [InlineData("languages", "<b lang=\"en\">a<p/>")]
    [InlineData("signs", "&a<a \"")]
    [InlineData("quoted signs", "<a b='<a b=\"")]
    [InlineData("quoted signs that end", "<a b=\" <a b=\" '")]
    [InlineData("white space", " &#32;\u00AD")]
    [InlineData("breaks", "a<br/><img/>")]
    public void A_long_document_takes_time_in_step_with_its_length(string kind, string piece)
    {
        _ = kind;
        const int Size = 2_000_000;
        byte[] document = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(piece, Size / piece.Length)));

        long before = GC.GetAllocatedBytesForCurrentThread();
        EpubTextMap map = EpubTextMap.Read(document);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 512L << 20);
        Assert.Equal(document, map.Apply([]));
    }

    private static EpubTextMap Read(string body)
    {
        string page =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE html [ <!-- ]> ' --> <!ENTITY own \"x > y\"> ]>\n"
            + $"<html xmlns=\"http://www.w3.org/1999/xhtml\" xml:lang=\"en\"><head><title>T</title></head><body>{body}</body></html>\n";
        return EpubTextMap.Read(Encoding.UTF8.GetBytes(page));
    }
}
