using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Documents.Epub;
using Darkraise.Text;
using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;
using Darkraise.Text.Html.XPath;

namespace Darkraise.Tests;

// Acceptance tests of the text and document defects design (A1 to A40), written from the spec's Acceptance section.
// The serialisation paths are the ones the spec's section 4 lists; TextDocumentDefectsSupport returns the markup of a
// node through every one of them.

internal static class TextDocumentDefectsSupport
{
    public static (string Name, string Markup)[] OuterOfElement(HtmlElement element) =>
        [
            ("element.OuterHtml", element.OuterHtml),
            ("element.ToString", element.ToString()),
            ("collection.Html", new[] { element }.Html()),
            ("HtmlWriter.Write", HtmlWriter.Write(element)),
            ("HtmlWriter.WriteTo", WriteTo(element)),
            ("HtmlWriter.WriteAsync", HtmlWriter.WriteAsync(element).GetAwaiter().GetResult()),
            ("HtmlWriter.WriteToAsync", WriteToAsync(element)),
        ];

    public static (string Name, string Markup)[] InnerOfElement(HtmlElement element) =>
        [("element.InnerHtml", element.InnerHtml), ("element.Html()", element.Html())];

    public static (string Name, string Markup)[] OfTextNode(HtmlTextNode node) =>
        [
            ("text.OuterHtml", node.OuterHtml),
            ("text.InnerHtml", node.InnerHtml),
            ("HtmlWriter.Write(text)", HtmlWriter.Write(node)),
            ("HtmlWriter.WriteTo(text)", WriteTo(node)),
            ("HtmlWriter.WriteAsync(text)", HtmlWriter.WriteAsync(node).GetAwaiter().GetResult()),
            ("HtmlWriter.WriteToAsync(text)", WriteToAsync(node)),
        ];

    public static (string Name, string Markup)[] OfDocument(HtmlDocument doc)
    {
        var directory = Path.Combine(Path.GetTempPath(), "darkraise-tdd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var savePath = Path.Combine(directory, "save.html");
            doc.Save(savePath);
            var saved = File.ReadAllText(savePath, doc.Encoding);

            var saveAsyncPath = Path.Combine(directory, "saveasync.html");
            doc.SaveAsync(saveAsyncPath).GetAwaiter().GetResult();
            var savedAsync = File.ReadAllText(saveAsyncPath, doc.Encoding);

            using var saveStream = new MemoryStream();
            doc.Save(saveStream);

            using var saveAsyncStream = new MemoryStream();
            doc.SaveAsync(saveAsyncStream).GetAwaiter().GetResult();

            using var writerStream = new MemoryStream();
            HtmlWriter.WriteToStream(doc, writerStream);

            return
            [
                ("doc.OuterHtml", doc.OuterHtml),
                ("doc.InnerHtml", doc.InnerHtml),
                ("doc.ToHtml", doc.ToHtml()),
                ("doc.ToString", doc.ToString()),
                ("doc.Save(path)", saved),
                ("doc.SaveAsync(path)", savedAsync),
                ("doc.Save(stream)", Decode(saveStream, doc.Encoding)),
                ("doc.SaveAsync(stream)", Decode(saveAsyncStream, doc.Encoding)),
                ("HtmlWriter.Write(doc)", HtmlWriter.Write(doc)),
                ("HtmlWriter.WriteTo(doc)", WriteTo(doc)),
                ("HtmlWriter.WriteAsync(doc)", HtmlWriter.WriteAsync(doc).GetAwaiter().GetResult()),
                ("HtmlWriter.WriteToAsync(doc)", WriteToAsync(doc)),
                ("HtmlWriter.WriteToStream(doc)", Decode(writerStream, doc.Encoding)),
            ];
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Every path for a tree: the document's, the element's outer and inner markup and, when given, its text node's.
    // Wrapped is true for markup that is the content of the element and must be put back between its tags to parse.
    public static List<(string Name, string Markup, bool Wrapped)> AllPaths(
        HtmlDocument doc,
        HtmlElement element,
        HtmlTextNode? text
    )
    {
        var all = new List<(string, string, bool)>();
        all.AddRange(OfDocument(doc).Select(p => (p.Name, p.Markup, false)));
        all.AddRange(OuterOfElement(element).Select(p => (p.Name, p.Markup, false)));
        all.AddRange(InnerOfElement(element).Select(p => (p.Name, p.Markup, true)));
        if (text is not null)
            all.AddRange(OfTextNode(text).Select(p => (p.Name, p.Markup, true)));
        return all;
    }

    public static HtmlDocument Reparse(string markup, bool wrapped, string tag) =>
        HtmlParser.Parse(wrapped ? $"<{tag}>{markup}</{tag}>" : markup);

    public static HtmlDocument Blank() => HtmlParser.Parse("<html><head></head><body></body></html>");

    public static void Check(bool ok, string message)
    {
        if (!ok)
            Assert.Fail(message);
    }

    public static string Describe(HtmlNode node) =>
        node switch
        {
            HtmlAttribute a => $"@{a.Name}={a.Value}",
            HtmlElement e => $"<{e.LocalName}>",
            HtmlTextNode t => $"text({t.Text})",
            _ => node.NodeName,
        };

    public static string Describe(IEnumerable<HtmlNode> nodes) => "[" + string.Join(", ", nodes.Select(Describe)) + "]";

    public static void AssertNodes(string label, IEnumerable<HtmlNode> actual, params HtmlNode[] expected)
    {
        var got = actual.ToArray();
        var same = got.Length == expected.Length;
        for (var i = 0; same && i < got.Length; i++)
            same = ReferenceEquals(got[i], expected[i]);
        Check(same, $"{label}: expected {Describe(expected)} but got {Describe(got)}");
    }

    public static IReadOnlyList<HtmlNode> Select(string xpath, HtmlNode context) =>
        XPathEvaluator.Default.SelectNodes(xpath, context);

    public static HtmlElement First(HtmlDocument doc, string tag) => doc.GetElementsByTagName(tag)[0];

    private static string Decode(MemoryStream stream, Encoding encoding)
    {
        stream.Position = 0;
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static string WriteTo(HtmlNode node)
    {
        using var writer = new StringWriter();
        HtmlWriter.WriteTo(node, writer);
        return writer.ToString();
    }

    private static string WriteTo(HtmlDocument doc)
    {
        using var writer = new StringWriter();
        HtmlWriter.WriteTo(doc, writer);
        return writer.ToString();
    }

    private static string WriteToAsync(HtmlNode node)
    {
        using var writer = new StringWriter();
        HtmlWriter.WriteToAsync(node, writer).GetAwaiter().GetResult();
        return writer.ToString();
    }

    private static string WriteToAsync(HtmlDocument doc)
    {
        using var writer = new StringWriter();
        HtmlWriter.WriteToAsync(doc, writer).GetAwaiter().GetResult();
        return writer.ToString();
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// TextEncryptor (D14)
// ---------------------------------------------------------------------------------------------------------------------

#pragma warning disable CS0618 // DecryptUnauthenticated and MigrateUnauthenticated are obsolete by design.
public sealed class TextDocumentDefectsAcceptanceEncryptionTests
{
    private const string Key = "acceptance key";
    private const string OtherKey = "some other key";
    private const byte Version = 2;

    private static byte[] DeriveKey(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);

    // The old format: [salt 16][iv 16][ciphertext], AES-256-CBC with PKCS7 and the same key derivation.
    private static byte[] OldFormat(byte[] plaintext, string key, byte firstSaltByte)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        salt[0] = firstSaltByte;
        var iv = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Key = DeriveKey(key, salt);
        var cipher = aes.EncryptCbc(plaintext, iv, PaddingMode.PKCS7);
        var all = new byte[32 + cipher.Length];
        salt.CopyTo(all, 0);
        iv.CopyTo(all, 16);
        cipher.CopyTo(all, 32);
        return all;
    }

    private static string OldFormatText(string text, string key, byte firstSaltByte) =>
        Convert.ToBase64String(OldFormat(Encoding.UTF8.GetBytes(text), key, firstSaltByte));

    // Positions of the version byte, the salt, the nonce, the tag and the ciphertext of the authenticated format.
    private static readonly int[] ChangedPositions = [0, 1, 16, 17, 28, 29, 44, 45];

    private static string Changed(string value, int index, bool lastByte = false)
    {
        var bytes = Convert.FromBase64String(value);
        bytes[lastByte ? ^1 : index] ^= 0x01;
        return Convert.ToBase64String(bytes);
    }

    [Fact]
    public void a1_decrypt_returns_what_encrypt_was_given()
    {
        string[] texts = ["", "plain ASCII text", "café 中文 \U0001F600 and more"];
        foreach (var text in texts)
        {
            Assert.Equal(text, TextEncryptor.Decrypt(TextEncryptor.Encrypt(text, Key), Key));
        }
    }

    [Fact]
    public void a2_decrypt_refuses_an_old_format_value_that_starts_with_the_version_byte()
    {
        string[] texts = ["secret old value", "x", "café 中", "a longer old value that spans several cipher blocks"];
        foreach (var text in texts)
        {
            var value = OldFormatText(text, Key, Version);
            Assert.True(Convert.FromBase64String(value).Length >= 45);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(value, Key));
        }
    }

    [Fact]
    public void a3_decrypt_refuses_a_changed_byte_and_another_key()
    {
        var value = TextEncryptor.Encrypt("the text that was encrypted", Key);
        Assert.Equal("the text that was encrypted", TextEncryptor.Decrypt(value, Key));

        foreach (var index in ChangedPositions)
        {
            var changed = Changed(value, index);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(changed, Key));
        }

        var lastByteChanged = Changed(value, 0, lastByte: true);
        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(lastByteChanged, Key));

        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(value, OtherKey));
    }

    [Fact]
    public void a4_decrypt_refuses_an_old_format_value_without_the_version_byte_and_a_short_value()
    {
        byte[] firstBytes = [0, 1, 3, 0x7F, 0xFF];
        foreach (var first in firstBytes)
        {
            var value = OldFormatText("an old value", Key, first);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(value, Key));
        }

        int[] lengths = [0, 1, 16, 32, 44];
        foreach (var length in lengths)
        {
            var bytes = RandomNumberGenerator.GetBytes(length);
            if (length > 0)
                bytes[0] = Version;
            var value = Convert.ToBase64String(bytes);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(value, Key));
        }
    }

    [Fact]
    public void a5_unauthenticated_methods_read_and_migrate_old_format_values()
    {
        string[] texts = ["legacy value", "", "café 中文"];
        byte[] firstBytes = [0x07, 0, Version, Version];
        foreach (var text in texts)
        {
            foreach (var first in firstBytes)
            {
                var value = OldFormatText(text, Key, first);
                Assert.Equal(text, TextEncryptor.DecryptUnauthenticated(value, Key));

                var migrated = TextEncryptor.MigrateUnauthenticated(value, Key);
                Assert.Equal(text, TextEncryptor.Decrypt(migrated, Key));
            }
        }
    }

    [Fact]
    public void a28_migrate_returns_an_authenticated_value_unchanged_and_refuses_a_changed_one()
    {
        var value = TextEncryptor.Encrypt("hello", Key);
        Assert.Equal(50, Convert.FromBase64String(value).Length);
        Assert.Equal(value, TextEncryptor.MigrateUnauthenticated(value, Key));

        foreach (var index in ChangedPositions)
        {
            var changed = Changed(value, index);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.MigrateUnauthenticated(changed, Key));
        }

        var lastByteChanged = Changed(value, 0, lastByte: true);
        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.MigrateUnauthenticated(lastByteChanged, Key));
    }

    [Fact]
    public void a29_unauthenticated_methods_refuse_old_format_bytes_that_are_not_utf8()
    {
        byte[][] plaintexts =
        [
            [0xFF, 0xFE, 0xFD],
            [0x61, 0xC3],
            [0x80],
        ];
        byte[] firstBytes = [0x07, Version];
        foreach (var plaintext in plaintexts)
        {
            foreach (var first in firstBytes)
            {
                var value = Convert.ToBase64String(OldFormat(plaintext, Key, first));
                Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.DecryptUnauthenticated(value, Key));
                Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.MigrateUnauthenticated(value, Key));
            }
        }
    }

    [Fact]
    public void a35_decrypt_unauthenticated_refuses_an_authenticated_value()
    {
        foreach (var length in new[] { 0, 3, 19 })
        {
            var value = TextEncryptor.Encrypt(new string('x', length), Key);
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.DecryptUnauthenticated(value, Key));
        }
    }
}
#pragma warning restore CS0618

// ---------------------------------------------------------------------------------------------------------------------
// HTML text model, raw text and serialisation (D15, rows 7, 8 and 11)
// ---------------------------------------------------------------------------------------------------------------------

public sealed class TextDocumentDefectsAcceptanceHtmlTests
{
    private static readonly string[] SpecialTexts = ["a & b", "1 < 2 > 0", "&amp;", "&lt;b&gt;", "\"q\" 'a'"];
    private static readonly string[] Tags = ["p", "pre", "title", "textarea"];

    private static (HtmlDocument Doc, HtmlElement Element, HtmlTextNode Text) Build(string tag, string text)
    {
        var doc = TextDocumentDefectsSupport.Blank();
        var element = doc.CreateElement(tag);
        var node = doc.CreateTextNode(text);
        element.AppendChild(node);
        (tag == "title" ? doc.Head! : doc.Body!).AppendChild(element);
        return (doc, element, node);
    }

    [Fact]
    public void a6_escaped_markup_stays_text_through_every_serialisation_path()
    {
        var doc = HtmlParser.Parse("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>");
        var p = TextDocumentDefectsSupport.First(doc, "p");
        var text = Assert.IsType<HtmlTextNode>(p.FirstChild);
        Assert.Equal("<script>alert(1)</script>", text.Text);

        foreach (var (name, markup, wrapped) in TextDocumentDefectsSupport.AllPaths(doc, p, text))
        {
            TextDocumentDefectsSupport.Check(markup.Contains("&lt;script&gt;", StringComparison.Ordinal), $"{name}: {markup}");
            var again = TextDocumentDefectsSupport.Reparse(markup, wrapped, "p");
            TextDocumentDefectsSupport.Check(
                again.GetElementsByTagName("script").Count == 0,
                $"{name}: reparsing {markup} gives a script element"
            );
        }
    }

    [Fact]
    public void a7_text_survives_every_serialisation_path_and_a_reparse()
    {
        foreach (var tag in Tags)
        {
            foreach (var text in SpecialTexts)
            {
                var (doc, element, node) = Build(tag, text);
                foreach (var (name, markup, wrapped) in TextDocumentDefectsSupport.AllPaths(doc, element, node))
                {
                    var again = TextDocumentDefectsSupport.Reparse(markup, wrapped, tag);
                    var found = again.GetElementsByTagName(tag);
                    TextDocumentDefectsSupport.Check(
                        found.Count == 1,
                        $"{tag} {text} {name}: {found.Count} elements in {markup}"
                    );
                    var parsed = found[0];
                    var holdsOneNode = parsed.ChildCount == 1 && parsed.FirstChild is HtmlTextNode t && t.Text == text;
                    TextDocumentDefectsSupport.Check(
                        holdsOneNode,
                        $"{tag} {text} {name}: {markup} reparsed to {TextDocumentDefectsSupport.Describe(parsed.ChildNodes)}"
                    );
                }
            }
        }
    }

    [Fact]
    public void a8_attribute_values_survive_every_serialisation_path_and_both_quote_characters()
    {
        string[] expectedToString =
        [
            "title=\"a &amp; b\"",
            "title=\"1 &lt; 2 &gt; 0\"",
            "title=\"&amp;amp;\"",
            "title=\"&amp;lt;b&amp;gt;\"",
            "title=\"&quot;q&quot; 'a'\"",
        ];

        for (var i = 0; i < SpecialTexts.Length; i++)
        {
            var text = SpecialTexts[i];
            var doc = TextDocumentDefectsSupport.Blank();
            var div = doc.CreateElement("div");
            div.SetAttribute("title", text);
            doc.Body!.AppendChild(div);

            var attribute = div.GetAttributeNode("title")!;
            Assert.Equal(expectedToString[i], attribute.ToString());

            var paths = TextDocumentDefectsSupport
                .OfDocument(doc)
                .Concat(TextDocumentDefectsSupport.OuterOfElement(div))
                .ToList();
            foreach (var quote in new[] { '"', '\'' })
            {
                var options = new HtmlWriterOptions { AttributeQuoteChar = quote };
                paths.Add(($"HtmlWriter.Write(div, {quote})", HtmlWriter.Write(div, options)));
                paths.Add(($"HtmlWriter.Write(doc, {quote})", HtmlWriter.Write(doc, options)));
            }

            foreach (var (name, markup) in paths)
            {
                var again = HtmlParser.Parse(markup);
                var value = TextDocumentDefectsSupport.First(again, "div").GetAttributeValue("title");
                TextDocumentDefectsSupport.Check(value == text, $"{text} {name}: {markup} reparsed to {value}");
            }
        }
    }

    [Fact]
    public void a9_inner_text_is_decoded_once_and_title_text_is_decoded()
    {
        var p = TextDocumentDefectsSupport.First(HtmlParser.Parse("<p>&amp;lt;</p>"), "p");
        Assert.Equal("&lt;", p.InnerText);

        var doc = HtmlParser.Parse("<title>A &amp; B</title>");
        var title = TextDocumentDefectsSupport.First(doc, "title");
        var text = Assert.IsType<HtmlTextNode>(title.FirstChild);
        Assert.Equal("A & B", text.Text);
        Assert.Equal("A & B", text.InnerText);
        Assert.Equal("A & B", text.ToString());
        Assert.Equal("<title>A &amp; B</title>", title.OuterHtml);
        foreach (var (name, markup) in TextDocumentDefectsSupport.OuterOfElement(title))
        {
            TextDocumentDefectsSupport.Check(markup == "<title>A &amp; B</title>", $"{name}: {markup}");
        }
        foreach (var (name, markup) in TextDocumentDefectsSupport.OfDocument(doc))
        {
            TextDocumentDefectsSupport.Check(
                markup.Contains("<title>A &amp; B</title>", StringComparison.Ordinal),
                $"{name}: {markup}"
            );
        }
    }

    [Fact]
    public void a10_raw_text_is_read_and_written_unchanged()
    {
        const string Raw = "if (a < b && c) x(\"<p>&amp;\");";
        foreach (var tag in new[] { "script", "style", "xmp" })
        {
            var doc = HtmlParser.Parse($"<body><{tag}>{Raw}</{tag}></body>");
            var element = TextDocumentDefectsSupport.First(doc, tag);
            var text = Assert.IsType<HtmlTextNode>(element.FirstChild);
            Assert.Equal(1, element.ChildCount);
            Assert.Equal(Raw, text.Text);

            foreach (var (name, markup, wrapped) in TextDocumentDefectsSupport.AllPaths(doc, element, text))
            {
                var expected = wrapped ? Raw : null;
                if (expected is not null)
                    TextDocumentDefectsSupport.Check(markup == expected, $"{tag} {name}: {markup}");
                else
                    TextDocumentDefectsSupport.Check(
                        markup.Contains($"<{tag}>{Raw}</{tag}>", StringComparison.Ordinal),
                        $"{tag} {name}: {markup}"
                    );
            }
        }
    }

    [Fact]
    public void a11_a_script_ends_at_its_end_tag()
    {
        string[] sources =
        [
            "<body><script>var x = 1;</script><p>after</p></body>",
            "<body><script>var x = 1;</SCRIPT ><p>after</p></body>",
        ];
        foreach (var source in sources)
        {
            var doc = HtmlParser.Parse(source);
            var children = doc.Body!.Children.ToArray();
            TextDocumentDefectsSupport.Check(children.Length == 2, $"{source}: body holds {children.Length} elements");
            Assert.Equal("script", children[0].LocalName);
            Assert.Equal("p", children[1].LocalName);
            Assert.Equal(1, children[0].ChildCount);
            Assert.Equal("var x = 1;", Assert.IsType<HtmlTextNode>(children[0].FirstChild).Text);
            Assert.Equal("after", children[1].InnerText);
            Assert.Equal(1, children[1].ChildCount);
            Assert.Equal("after", Assert.IsType<HtmlTextNode>(children[1].FirstChild).Text);
        }
    }

    [Fact]
    public void a12_a_less_than_sign_that_does_not_end_the_element_stays_as_written()
    {
        (string Source, string Tag, string Expected)[] cases =
        [
            ("<style>a <i>b</i></style>", "style", "a <i>b</i>"),
            ("<script>x = '<b>';</script>", "script", "x = '<b>';"),
            ("<textarea><b>x</b></textarea>", "textarea", "<b>x</b>"),
            ("<xmp><xmp></xmp>", "xmp", "<xmp>"),
        ];
        foreach (var (source, tag, expected) in cases)
        {
            var doc = HtmlParser.Parse(source);
            var element = TextDocumentDefectsSupport.First(doc, tag);
            TextDocumentDefectsSupport.Check(
                element.ChildCount == 1,
                $"{source}: {tag} holds {TextDocumentDefectsSupport.Describe(element.ChildNodes)}"
            );
            var text = Assert.IsType<HtmlTextNode>(element.FirstChild);
            TextDocumentDefectsSupport.Check(text.Text == expected, $"{source}: expected {expected} but got {text.Text}");
        }
    }

    [Fact]
    public void a13_writing_and_parsing_again_changes_nothing()
    {
        var sources = new List<string>
        {
            "<p>Hello <b>world</b></p>",
            "<script>if (a < b && c) x(\"<p>&amp;\");</script><p>after</p>",
            "<style>a > b { margin: 0 }</style><p>x</p>",
            "<xmp><b>&amp; 1 < 2</xmp>",
            "<a href=\"x?a=1&amp;b=2\" title='say \"hi\"'>x</a><a title=\"it's\" alt='q'>y</a>",
            "<!-- a comment --><p>x</p>",
            "<!DOCTYPE html><html><head></head><body>t</body></html>",
        };
        foreach (var tag in Tags)
        {
            foreach (var text in SpecialTexts)
            {
                sources.Add(
                    tag == "title" ? $"<html><head><title>{text}</title></head><body></body></html>" : $"<{tag}>{text}</{tag}>"
                );
                var (doc, _, _) = Build(tag, text);
                sources.Add(doc.ToHtml());
            }
        }

        foreach (var source in sources)
        {
            var once = HtmlParser.Parse(source).ToHtml();
            var twice = HtmlParser.Parse(once).ToHtml();
            TextDocumentDefectsSupport.Check(once == twice, $"{source}: first {once}, second {twice}");
        }
    }

    // Each row is a source and what the code wrote for it before the first fix: the document's paths, the html
    // element's outer paths, the body's inner paths and the body's outer paths.
    private static readonly (string Source, string Doc, string Html, string BodyInner, string BodyOuter)[] RecordedBeforeTheFix =
    [
        (
            "<!DOCTYPE html><html><head><title>Plain title</title></head><body><p>Hello world</p></body></html>",
            "<!DOCTYPE html><html><head><title>Plain title</title></head><body><p>Hello world</p></body></html>",
            "<html><head><title>Plain title</title></head><body><p>Hello world</p></body></html>",
            "<p>Hello world</p>",
            "<body><p>Hello world</p></body>"
        ),
        (
            "<div id=\"a\" class=\"b c\"><p>One</p><p>Two <b>bold</b> <i>it</i></p></div>",
            "<html><head></head><body><div id=\"a\" class=\"b c\"><p>One</p><p>Two <b>bold</b> <i>it</i></p></div></body></html>",
            "<html><head></head><body><div id=\"a\" class=\"b c\"><p>One</p><p>Two <b>bold</b> <i>it</i></p></div></body></html>",
            "<div id=\"a\" class=\"b c\"><p>One</p><p>Two <b>bold</b> <i>it</i></p></div>",
            "<body><div id=\"a\" class=\"b c\"><p>One</p><p>Two <b>bold</b> <i>it</i></p></div></body>"
        ),
        (
            "<ul><li>one</li><li>two</li></ul><br><img src=\"x.png\" alt=\"y\"><hr>",
            "<html><head></head><body><ul><li>one</li><li>two</li></ul><br><img src=\"x.png\" alt=\"y\"><hr></body></html>",
            "<html><head></head><body><ul><li>one</li><li>two</li></ul><br><img src=\"x.png\" alt=\"y\"><hr></body></html>",
            "<ul><li>one</li><li>two</li></ul><br><img src=\"x.png\" alt=\"y\"><hr>",
            "<body><ul><li>one</li><li>two</li></ul><br><img src=\"x.png\" alt=\"y\"><hr></body>"
        ),
        (
            "<a href='single' title=\"double\">link</a><input type=text value=v disabled>",
            "<html><head></head><body><a href=\"single\" title=\"double\">link</a><input type=\"text\" value=\"v\" disabled></body></html>",
            "<html><head></head><body><a href=\"single\" title=\"double\">link</a><input type=\"text\" value=\"v\" disabled></body></html>",
            "<a href=\"single\" title=\"double\">link</a><input type=\"text\" value=\"v\" disabled>",
            "<body><a href=\"single\" title=\"double\">link</a><input type=\"text\" value=\"v\" disabled></body>"
        ),
        (
            "<textarea>some text here</textarea><pre>pre text</pre>",
            "<html><head></head><body><textarea>some text here</textarea><pre>pre text</pre></body></html>",
            "<html><head></head><body><textarea>some text here</textarea><pre>pre text</pre></body></html>",
            "<textarea>some text here</textarea><pre>pre text</pre>",
            "<body><textarea>some text here</textarea><pre>pre text</pre></body>"
        ),
        (
            "<style>p { color: red; } a > b { margin: 0 }</style><p>x</p>",
            "<html><head><style>p { color: red; } a > b { margin: 0 }</style></head><body><p>x</p></body></html>",
            "<html><head><style>p { color: red; } a > b { margin: 0 }</style></head><body><p>x</p></body></html>",
            "<p>x</p>",
            "<body><p>x</p></body>"
        ),
        (
            "<xmp>raw text 1 + 1</xmp><!-- a comment --><p>after</p>",
            "<html><head></head><body><xmp>raw text 1 + 1</xmp><!-- a comment --><p>after</p></body></html>",
            "<html><head></head><body><xmp>raw text 1 + 1</xmp><!-- a comment --><p>after</p></body></html>",
            "<xmp>raw text 1 + 1</xmp><!-- a comment --><p>after</p>",
            "<body><xmp>raw text 1 + 1</xmp><!-- a comment --><p>after</p></body>"
        ),
        (
            "<table><tr><td>1</td><td>2</td></tr></table>",
            "<html><head></head><body><table><tr><td>1</td><td>2</td></tr></table></body></html>",
            "<html><head></head><body><table><tr><td>1</td><td>2</td></tr></table></body></html>",
            "<table><tr><td>1</td><td>2</td></tr></table>",
            "<body><table><tr><td>1</td><td>2</td></tr></table></body>"
        ),
        (
            "<p title=\"a'b\">caf\u00e9 \u4e2d a\u00a0b</p>",
            "<html><head></head><body><p title=\"a'b\">caf\u00e9 \u4e2d a\u00a0b</p></body></html>",
            "<html><head></head><body><p title=\"a'b\">caf\u00e9 \u4e2d a\u00a0b</p></body></html>",
            "<p title=\"a'b\">caf\u00e9 \u4e2d a\u00a0b</p>",
            "<body><p title=\"a'b\">caf\u00e9 \u4e2d a\u00a0b</p></body>"
        ),
        (
            "<p title='say \"hi\"'>quote</p>",
            "<html><head></head><body><p title=\"say &quot;hi&quot;\">quote</p></body></html>",
            "<html><head></head><body><p title=\"say &quot;hi&quot;\">quote</p></body></html>",
            "<p title=\"say &quot;hi&quot;\">quote</p>",
            "<body><p title=\"say &quot;hi&quot;\">quote</p></body>"
        ),
    ];

    [Fact]
    public void a14_markup_with_nothing_to_escape_is_written_as_before()
    {
        foreach (var (source, docMarkup, htmlMarkup, bodyInner, bodyOuter) in RecordedBeforeTheFix)
        {
            var doc = HtmlParser.Parse(source);
            foreach (var (name, markup) in TextDocumentDefectsSupport.OfDocument(doc))
                TextDocumentDefectsSupport.Check(markup == docMarkup, $"{source} {name}: expected {docMarkup} but got {markup}");
            foreach (var (name, markup) in TextDocumentDefectsSupport.OuterOfElement(doc.DocumentElement!))
                TextDocumentDefectsSupport.Check(
                    markup == htmlMarkup,
                    $"{source} html {name}: expected {htmlMarkup} but got {markup}"
                );
            foreach (var (name, markup) in TextDocumentDefectsSupport.InnerOfElement(doc.Body!))
                TextDocumentDefectsSupport.Check(
                    markup == bodyInner,
                    $"{source} body {name}: expected {bodyInner} but got {markup}"
                );
            foreach (var (name, markup) in TextDocumentDefectsSupport.OuterOfElement(doc.Body!))
                TextDocumentDefectsSupport.Check(
                    markup == bodyOuter,
                    $"{source} body {name}: expected {bodyOuter} but got {markup}"
                );
        }
    }

    [Fact]
    public void a30_references_without_a_semicolon_follow_html()
    {
        var anchor = TextDocumentDefectsSupport.First(HtmlParser.Parse("<a href=\"?q=x&lang=en&copy=1&amp;z=2\">l</a>"), "a");
        Assert.Equal("?q=x&lang=en&copy=1&z=2", anchor.GetAttributeValue("href"));
        Assert.Contains("href=\"?q=x&amp;lang=en&amp;copy=1&amp;z=2\"", anchor.OuterHtml, StringComparison.Ordinal);

        Assert.Equal("&lang=en", HtmlParser.Parse("<p>&lang=en</p>").Body!.InnerText);
        Assert.Equal("&copyright", HtmlParser.Parse("<p>&copyright</p>").Body!.InnerText);
        Assert.Equal("© 2026", HtmlParser.Parse("<p>&copy 2026</p>").Body!.InnerText);
        var lang = HtmlParser.Parse("<p>&lang;</p>").Body!.InnerText;
        TextDocumentDefectsSupport.Check(lang.Length == 1 && lang != "&lang;", $"&lang; decoded to {lang}");

        var amp = TextDocumentDefectsSupport.First(HtmlParser.Parse("<a href=\"&amp=1\">l</a>"), "a");
        Assert.Equal("&amp=1", amp.GetAttributeValue("href"));
    }

    [Fact]
    public void a33_characters_the_encoding_cannot_hold_are_written_as_numeric_references()
    {
        var doc = HtmlParser.Parse("<html><head></head><body><p title=\"x\">t</p><script>s</script></body></html>");
        doc.Encoding = Encoding.Latin1;
        var p = TextDocumentDefectsSupport.First(doc, "p");
        p.SetAttribute("title", "中");
        p.Text("中");
        TextDocumentDefectsSupport.First(doc, "script").Text("中");

        var byteWriters = TextDocumentDefectsSupport
            .OfDocument(doc)
            .Where(path =>
                path.Name.StartsWith("doc.Save", StringComparison.Ordinal)
                || path.Name.Contains("WriteToStream", StringComparison.Ordinal)
            )
            .ToArray();
        Assert.Equal(5, byteWriters.Length);

        foreach (var (name, markup) in byteWriters)
        {
            var start = markup.IndexOf("<p ", StringComparison.Ordinal);
            var end = markup.IndexOf("</p>", StringComparison.Ordinal);
            TextDocumentDefectsSupport.Check(start >= 0 && end > start, $"{name}: {markup}");
            var paragraph = markup[start..end];
            TextDocumentDefectsSupport.Check(CountOf(paragraph, "&#") == 2, $"{name}: {paragraph}");
            TextDocumentDefectsSupport.Check(!paragraph.Contains('?', StringComparison.Ordinal), $"{name}: {paragraph}");

            var again = HtmlParser.Parse(markup);
            var parsed = TextDocumentDefectsSupport.First(again, "p");
            TextDocumentDefectsSupport.Check(parsed.GetAttributeValue("title") == "中", $"{name}: {markup}");
            TextDocumentDefectsSupport.Check(parsed.InnerText == "中", $"{name}: {markup}");

            TextDocumentDefectsSupport.Check(
                markup.Contains("<script>?</script>", StringComparison.Ordinal),
                $"{name}: {markup}"
            );
        }
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (
            var at = text.IndexOf(value, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal)
        )
            count++;
        return count;
    }

    private static HtmlElement Chain(int depth)
    {
        var outermost = new HtmlElement("div");
        var current = outermost;
        for (var i = 1; i < depth; i++)
        {
            var next = new HtmlElement("div");
            current.AppendChild(next);
            current = next;
        }
        return outermost;
    }

    [Fact]
    public void a34_a_tree_nested_deeper_than_the_limit_is_refused()
    {
        var unit = "<div></div>".Length;

        var outer = Chain(1025);
        Assert.Equal(1025 * unit, outer.OuterHtml.Length);
        Assert.Equal(1025 * unit, outer.ToString().Length);
        var document = new HtmlDocument();
        document.AppendChild(Chain(1025));
        Assert.Equal(1025 * unit, document.ToHtml().Length);
        Assert.Equal(1025 * unit, document.OuterHtml.Length);

        var tooDeep = Chain(1026);
        Assert.Throws<InvalidOperationException>(() => tooDeep.OuterHtml);
        Assert.Throws<InvalidOperationException>(() => tooDeep.ToString());
        var tooDeepDocument = new HtmlDocument();
        tooDeepDocument.AppendChild(Chain(1026));
        Assert.Throws<InvalidOperationException>(() => tooDeepDocument.ToHtml());
        Assert.Throws<InvalidOperationException>(() => tooDeepDocument.OuterHtml);

        Assert.Equal(1025 * unit, Chain(1026).InnerHtml.Length);
        Assert.Throws<InvalidOperationException>(() => Chain(1027).InnerHtml);
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// XPath (D16)
// ---------------------------------------------------------------------------------------------------------------------

public sealed class TextDocumentDefectsAcceptanceXPathTests
{
    private const string Page = "<div><a href='1'><b></b></a><c></c><a href='2'></a></div>";

    private sealed class Tree
    {
        public Tree(string source = Page)
        {
            Doc = HtmlParser.Parse(source);
            Html = Doc.DocumentElement!;
            Head = Doc.Head!;
            Body = Doc.Body!;
            Div = At("div", 0);
            A1 = At("a", 0);
            B = At("b", 0);
            C = At("c", 0);
            A2 = At("a", 1);
            Href1 = Attribute(A1, "href");
            Href2 = Attribute(A2, "href");
        }

        public HtmlDocument Doc { get; }
        public HtmlElement Html { get; }
        public HtmlElement Head { get; }
        public HtmlElement Body { get; }
        public HtmlElement Div { get; }
        public HtmlElement A1 { get; }
        public HtmlElement A2 { get; }
        public HtmlElement B { get; }
        public HtmlElement C { get; }
        public HtmlAttribute Href1 { get; }
        public HtmlAttribute Href2 { get; }

        private HtmlElement At(string tag, int index)
        {
            var found = Doc.GetElementsByTagName(tag);
            return index < found.Count ? found[index] : null!;
        }

        private static HtmlAttribute Attribute(HtmlElement? element, string name) => element?.GetAttributeNode(name)!;
    }

    private static void Nodes(string xpath, HtmlNode context, params HtmlNode[] expected) =>
        TextDocumentDefectsSupport.AssertNodes(xpath, TextDocumentDefectsSupport.Select(xpath, context), expected);

    [Fact]
    public void a15_attribute_steps_return_the_elements_own_attribute_objects()
    {
        var tree = new Tree("<div><a href='1'><b></b></a><c></c><a name='n'></a><a href='2' title='t'></a></div>");
        var anchors = tree.Doc.GetElementsByTagName("a");
        var withHref = anchors.Where(a => a.HasAttribute("href")).ToArray();
        Assert.Equal(2, withHref.Length);

        var hrefs = TextDocumentDefectsSupport.Select("//a/@href", tree.Doc);
        Assert.Equal(2, hrefs.Count);
        for (var i = 0; i < hrefs.Count; i++)
        {
            var attribute = Assert.IsType<HtmlAttribute>(hrefs[i]);
            Assert.Same(withHref[i].GetAttributeNode("href"), attribute);
            Assert.Equal(HtmlNodeType.Attribute, attribute.NodeType);
            Assert.Equal(withHref[i].GetAttribute("href"), attribute.NodeValue);
            Assert.Equal(withHref[i].GetAttribute("href"), attribute.InnerText);
        }

        var many = new Tree("<div id='d'><a href='1' title='t' class='c'></a><span lang='en'></span></div>");
        var expected = many.Doc.Descendants().OfType<HtmlElement>().SelectMany(e => e.Attributes).Cast<HtmlNode>().ToArray();
        Assert.True(expected.Length >= 5);
        Nodes("//@*", many.Doc, expected);

        var anchorsWithHref = tree.Doc.GetElementsByTagName("a").Where(a => a.HasAttribute("href")).Cast<HtmlNode>().ToArray();
        Nodes("//a/@href/..", tree.Doc, anchorsWithHref);
    }

    [Fact]
    public void a16_node_sets_are_in_document_order_without_duplicates()
    {
        var t = new Tree();
        Nodes("//c/ancestor-or-self::*", t.Doc, t.Html, t.Body, t.Div, t.C);
        Nodes("//c | //a", t.Doc, t.A1, t.C, t.A2);
        Nodes("//a | //a/@href | //b", t.Doc, t.A1, t.Href1, t.B, t.A2, t.Href2);
        Nodes("//b/ancestor::* | //c/ancestor::*", t.Doc, t.Html, t.Body, t.Div, t.A1);
    }

    [Fact]
    public void a17_a_predicate_on_a_reverse_axis_counts_from_the_nearest_node()
    {
        var t = new Tree();
        Nodes("//c/preceding::*[1]", t.Doc, t.B);
        Nodes("//c/ancestor::*[1]", t.Doc, t.Div);
        Nodes("//c/preceding-sibling::*[1]", t.Doc, t.A1);
        Nodes("(//c/ancestor::*)[1]", t.Doc, t.Html);
    }

    [Fact]
    public void a18_existing_attribute_queries_give_the_same_results()
    {
        var t = new Tree();
        Nodes("//a[@href='1']", t.Doc, t.A1);
        Nodes("//a[contains(@href, '2')]", t.Doc, t.A2);
        Nodes("//a[@href]", t.Doc, t.A1, t.A2);
        Nodes("//a[not(@title)]", t.Doc, t.A1, t.A2);
        Assert.Equal("1", XPathEvaluator.Default.EvaluateString("@href", t.A1));
        Assert.Equal("1", XPathEvaluator.Default.EvaluateString("string(//a/@href)", t.Doc));
        Assert.Equal(2d, XPathEvaluator.Default.EvaluateNumber("count(//@href)", t.Doc));
    }

    [Fact]
    public void a19_a_comparison_with_a_missing_attribute_is_false_and_an_attribute_path_is_a_node_set()
    {
        var t = new Tree();
        Nodes("//a[@title='']", t.Doc);
        Nodes("//a[@title!='x']", t.Doc);

        var u = new Tree("<div><a>1</a><a title=''>2</a><a title='x'>3</a></div>");
        var anchors = u.Doc.GetElementsByTagName("a");
        Nodes("//a[@title='']", u.Doc, anchors[1]);
        Nodes("//a[@title!='x']", u.Doc, anchors[1]);

        var result = XPathEvaluator.Default.Evaluate("@href", t.A1);
        var list = Assert.IsAssignableFrom<IEnumerable<HtmlNode>>(result);
        Assert.Same(t.Href1, Assert.Single(list));

        Nodes("//div[a/@href != '1']", t.Doc, t.Div);
        Nodes("//a[@href != '1']", t.Doc, t.A2);
    }

    [Fact]
    public void a20_an_attribute_is_never_a_child()
    {
        var t = new Tree("<div><a href='1' title='t'><b id='i'></b></a><c></c></div>");
        var attribute = t.A1.GetAttributeNode("href")!;
        var other = t.C;

        Assert.Throws<HtmlDomException>(() => attribute.AppendChild(new HtmlTextNode("x")));
        Assert.Throws<HtmlDomException>(() => other.AppendChild(attribute));
        Assert.Throws<HtmlDomException>(() => other.AppendChild(new HtmlAttribute("loose", "v")));
        Assert.Throws<HtmlDomException>(() => t.Div.InsertBefore(attribute, t.C));
        Assert.Throws<HtmlDomException>(() => t.Div.InsertBefore(new HtmlAttribute("loose", "v"), null));
        Assert.Throws<HtmlDomException>(() => t.Div.ReplaceChild(attribute, t.C));
        Assert.Throws<HtmlDomException>(() => t.Div.ReplaceChild(new HtmlAttribute("loose", "v"), t.C));

        var viaXPath = TextDocumentDefectsSupport
            .Select("//div/child::node()", t.Doc)
            .Concat(TextDocumentDefectsSupport.Select("/descendant::node()", t.Doc))
            .ToArray();
        Assert.True(viaXPath.Length > 5);
        TextDocumentDefectsSupport.Check(
            viaXPath.All(n => n is not HtmlAttribute),
            "child::node() or descendant::node() returned an attribute"
        );

        var walked = t
            .Doc.ChildNodes.Concat(t.Doc.Descendants())
            .Concat(t.Div.ChildNodes)
            .Concat(t.A1.ChildNodes)
            .Concat(t.Div.Descendants())
            .ToArray();
        Assert.True(walked.Length > 5);
        TextDocumentDefectsSupport.Check(
            walked.All(n => n is not HtmlAttribute),
            "ChildNodes or Descendants() returned an attribute"
        );
        Assert.Equal(2, t.A1.AttributeCount);
    }

    [Fact]
    public void a31_an_attribute_without_a_value_exists()
    {
        var doc = HtmlParser.Parse("<input disabled>");
        var input = TextDocumentDefectsSupport.First(doc, "input");
        TextDocumentDefectsSupport.AssertNodes(
            "//input[@disabled]",
            TextDocumentDefectsSupport.Select("//input[@disabled]", doc),
            input
        );
        TextDocumentDefectsSupport.AssertNodes(
            "//input[not(@disabled)]",
            TextDocumentDefectsSupport.Select("//input[not(@disabled)]", doc)
        );
    }

    [Fact]
    public void a32_an_attribute_is_evaluated_and_removed_like_a_node()
    {
        var doc = HtmlParser.Parse("<div id='x'><a href='1' onclick='f()' onload='g()' title='t'>l</a></div>");
        var a = TextDocumentDefectsSupport.First(doc, "a");
        var attribute = a.GetAttributeNode("href")!;

        TextDocumentDefectsSupport.AssertNodes(
            "/html/body",
            TextDocumentDefectsSupport.Select("/html/body", attribute),
            doc.Body!
        );
        TextDocumentDefectsSupport.AssertNodes("/html/body", TextDocumentDefectsSupport.Select("/html/body", a), doc.Body!);
        var div = TextDocumentDefectsSupport.First(doc, "div");
        TextDocumentDefectsSupport.AssertNodes("id('x')", TextDocumentDefectsSupport.Select("id('x')", attribute), div);
        TextDocumentDefectsSupport.AssertNodes("id('x')", TextDocumentDefectsSupport.Select("id('x')", a), div);
        Assert.Same(doc, attribute.OwnerDocument);

        var handlers = TextDocumentDefectsSupport.Select("//@*[starts-with(name(), 'on')]", doc).ToList();
        Assert.Equal(2, handlers.Count);
        foreach (var handler in handlers)
            handler.Remove();

        Assert.False(a.HasAttribute("onclick"));
        Assert.False(a.HasAttribute("onload"));
        Assert.True(a.HasAttribute("href"));
        Assert.True(a.HasAttribute("title"));
        Assert.Equal(2, a.AttributeCount);
    }

    [Fact]
    public void a36_a_positional_predicate_after_a_double_slash_counts_per_parent()
    {
        var doc = HtmlParser.Parse(
            "<ul><li><a>1</a></li><li><a>1</a><a>2</a></li><li></li></ul><ol><li>x</li><li><a>y</a></li></ol>"
        );
        var ul = TextDocumentDefectsSupport.First(doc, "ul").Children.Cast<HtmlNode>().ToArray();
        var ol = TextDocumentDefectsSupport.First(doc, "ol").Children.Cast<HtmlNode>().ToArray();
        Assert.Equal(3, ul.Length);
        Assert.Equal(2, ol.Length);

        (string Predicate, HtmlNode[] Expected)[] cases =
        [
            ("1", [ul[0], ol[0]]),
            ("last()", [ul[2], ol[1]]),
            ("position() = 2", [ul[1], ol[1]]),
            ("count(a)", [ul[0], ul[1]]),
        ];
        foreach (var (predicate, expected) in cases)
        {
            Nodes($"//li[{predicate}]", doc, expected);
            Nodes($"/descendant-or-self::node()/child::li[{predicate}]", doc, expected);
        }
    }

    [Fact]
    public void a38_the_name_of_an_attribute_is_its_name()
    {
        var t = new Tree();
        Assert.Equal("href", XPathEvaluator.Default.EvaluateString("name(//a/@href)", t.Doc));
        Nodes("//@*[starts-with(name(), 'hr')]", t.Doc, t.Href1, t.Href2);
    }

    [Fact]
    public void a39_axes_from_an_attribute()
    {
        var t = new Tree();
        Nodes("ancestor::*", t.Href1, t.Html, t.Body, t.Div, t.A1);
        Nodes("following::*[1]", t.Href1, t.B);
        Nodes("self::node()", t.Href1, t.Href1);
        Nodes("self::*", t.Href1);

        var preceding = TextDocumentDefectsSupport.Select("preceding::*", t.Href1);
        TextDocumentDefectsSupport.Check(
            !preceding.Any(n =>
                ReferenceEquals(n, t.A1) || ReferenceEquals(n, t.Div) || ReferenceEquals(n, t.Body) || ReferenceEquals(n, t.Html)
            ),
            $"preceding::* holds {TextDocumentDefectsSupport.Describe(preceding)}"
        );
    }
}

// ---------------------------------------------------------------------------------------------------------------------
// EPUB (D17, D18, D19)
// ---------------------------------------------------------------------------------------------------------------------

public sealed class TextDocumentDefectsAcceptanceEpubTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "darkraise-tdd-epub-" + Guid.NewGuid().ToString("N"));

    public TextDocumentDefectsAcceptanceEpubTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private const string Container = """
        <?xml version="1.0" encoding="utf-8"?>
        <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
          <rootfiles>
            <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml" />
          </rootfiles>
        </container>
        """;

    private const string Opf = """
        <?xml version="1.0" encoding="utf-8"?>
        <package version="3.0" unique-identifier="book-id" xmlns="http://www.idpf.org/2007/opf">
          <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="book-id">urn:uuid:qa-book</dc:identifier>
            <dc:title>QA Book</dc:title>
            <dc:creator>QA Author</dc:creator>
            <dc:language>en</dc:language>
          </metadata>
          <manifest>
            <item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" />
          </manifest>
          <spine>
            <itemref idref="chapter" />
          </spine>
        </package>
        """;

    private static void Add(ZipArchive archive, string path, byte[] content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static byte[] Package(Action<ZipArchive>? extra = null)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "META-INF/container.xml", Encoding.UTF8.GetBytes(Container));
            Add(archive, "OEBPS/content.opf", Encoding.UTF8.GetBytes(Opf));
            Add(
                archive,
                "OEBPS/chapter.xhtml",
                Encoding.UTF8.GetBytes("<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>Chapter</body></html>")
            );
            extra?.Invoke(archive);
        }
        return output.ToArray();
    }

    // Three entries of its own and 9,998 empty ones: 10,001 in all.
    private static byte[] ManyEntries() =>
        Package(archive =>
        {
            for (var i = 0; i < 9_998; i++)
                archive.CreateEntry($"OEBPS/empty{i}");
        });

    // One entry of 1 MiB of zeros, far over the compression ratio of 200.
    private static byte[] Zeros() => Package(archive => Add(archive, "OEBPS/zeros.bin", new byte[1024 * 1024]));

    // An ordinary package with an entry that compresses well but stays under the ratio of 200.
    private static byte[] Ordinary() =>
        Package(archive =>
            Add(
                archive,
                "OEBPS/notes.txt",
                Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("The quick brown fox jumps. ", 120)))
            )
        );

    private string WriteFile(byte[] bytes, string name = "book.epub")
    {
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + "-" + name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private (string Name, Func<EpubPackageOptions?, EpubBook> Read)[] Overloads(byte[] bytes)
    {
        var path = WriteFile(bytes);
        return
        [
            ("path", options => EpubReader.Read(path, options: options)),
            ("array", options => EpubReader.Read(bytes, options: options)),
            ("stream", options => EpubReader.Read(new MemoryStream(bytes), leaveOpen: false, options: options)),
        ];
    }

    [Fact]
    public void a21_the_default_limits_refuse_a_package_over_them()
    {
        foreach (var (label, bytes) in new[] { ("10,001 entries", ManyEntries()), ("a 1 MiB entry of zeros", Zeros()) })
        {
            foreach (var (name, read) in Overloads(bytes))
            {
                var thrown = Record.Exception(() => read(null));
                TextDocumentDefectsSupport.Check(
                    thrown is EpubParseException,
                    $"{label} through {name}: {thrown?.GetType().Name ?? "no exception"}"
                );
            }
        }

        var ordinary = Ordinary();
        foreach (var (name, read) in Overloads(ordinary))
            Assert.Equal("QA Book", read(null).Title);

        (string Limit, EpubPackageOptions Options)[] limits =
        [
            ("MaxEntries", new EpubPackageOptions(MaxEntries: 2)),
            ("MaxEntryBytes", new EpubPackageOptions(MaxEntryBytes: 10)),
            ("MaxExpandedBytes", new EpubPackageOptions(MaxExpandedBytes: 50)),
            ("MaxCompressionRatio", new EpubPackageOptions(MaxCompressionRatio: 1.01)),
        ];
        foreach (var (limit, options) in limits)
        {
            foreach (var (name, read) in Overloads(ordinary))
            {
                var thrown = Record.Exception(() => read(options));
                TextDocumentDefectsSupport.Check(
                    thrown is EpubParseException,
                    $"{limit} through {name}: {thrown?.GetType().Name ?? "no exception"}"
                );
            }
        }
    }

    [Fact]
    public void a22_raised_limits_read_what_the_defaults_refuse()
    {
        foreach (var (name, read) in Overloads(ManyEntries()))
            Assert.Equal("QA Book", read(new EpubPackageOptions(MaxEntries: 20_000)).Title);

        foreach (var (name, read) in Overloads(Zeros()))
            Assert.Equal("QA Book", read(new EpubPackageOptions(MaxCompressionRatio: 100_000)).Title);

        foreach (var (name, read) in Overloads(Ordinary()))
        {
            var book = read(null);
            Assert.Equal("QA Book", book.Title);
            Assert.Equal("QA Author", Assert.Single(book.Authors));
            Assert.Single(book.Resources.Html);
        }
    }

    private static EpubWriter Writer()
    {
        var writer = new EpubWriter();
        writer.SetTitle("Written Book");
        writer.AddAuthor("Writer");
        var chapter = string.Concat(Enumerable.Repeat("<p>A line of chapter text that compresses well.</p>\n", 400));
        writer.AddChapter("One", $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>{chapter}</body></html>", "chapter1");
        return writer;
    }

    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }

    [Fact]
    public void a23_the_mimetype_entry_is_first_and_stored()
    {
        var path = Path.Combine(_directory, "written.epub");
        Writer().Write(path);

        var seekable = new MemoryStream();
        Writer().Write(seekable);

        var forwardTarget = new MemoryStream();
        using (var forward = new ForwardOnlyStream(forwardTarget))
            Writer().Write(forward);

        var book = EpubReader.Read(Writer().Write());
        var staticPath = Path.Combine(_directory, "static.epub");
        EpubWriter.Write(book, staticPath);
        var staticStream = new MemoryStream();
        EpubWriter.Write(book, staticStream);

        (string Name, byte[] Bytes, bool Seekable)[] outputs =
        [
            ("Write()", Writer().Write(), true),
            ("Write(path)", File.ReadAllBytes(path), true),
            ("Write(seekable stream)", seekable.ToArray(), true),
            ("Write(forward-only stream)", forwardTarget.ToArray(), false),
            ("static Write(book, path)", File.ReadAllBytes(staticPath), true),
            ("static Write(book, stream)", staticStream.ToArray(), true),
        ];

        var mimetype = "mimetypeapplication/epub+zip"u8.ToArray();
        foreach (var (name, bytes, isSeekable) in outputs)
        {
            TextDocumentDefectsSupport.Check(
                bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x03, 0x04 }),
                $"{name}: signature"
            );
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6));
            var method = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
            var extra = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28));
            TextDocumentDefectsSupport.Check(method == 0, $"{name}: compression method {method}");
            TextDocumentDefectsSupport.Check(extra == 0, $"{name}: extra-field length {extra}");
            TextDocumentDefectsSupport.Check(
                bytes.AsSpan(30, mimetype.Length).SequenceEqual(mimetype),
                $"{name}: bytes at offset 30"
            );
            if (isSeekable)
                TextDocumentDefectsSupport.Check(flags == 0, $"{name}: flags {flags}");
            else
                TextDocumentDefectsSupport.Check((flags & ~0x0008) == 0, $"{name}: flags {flags}");

            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            TextDocumentDefectsSupport.Check(
                archive.Entries[0].FullName == "mimetype",
                $"{name}: first entry {archive.Entries[0].FullName}"
            );
            var chapter = archive.Entries.First(e => e.Name == "chapter1.html");
            TextDocumentDefectsSupport.Check(chapter.CompressedLength < chapter.Length, $"{name}: chapter is not compressed");
        }
    }

    [Fact]
    public void a24_the_same_file_is_open_more_than_once()
    {
        var path = WriteFile(Package());

        using (var first = new EpubArchive(path))
        using (var second = new EpubArchive(path))
        {
            Assert.NotNull(first.FindEntry("OEBPS/content.opf"));
            Assert.NotNull(second.FindEntry("OEBPS/content.opf"));
        }

        using (var archive = new EpubArchive(path))
        using (var package = EpubPackage.Open(path))
        {
            var book = EpubReader.Read(path);
            Assert.Equal("QA Book", book.Title);
            Assert.Equal("QA Book", package.Title);
            Assert.NotNull(archive.FindEntry("OEBPS/content.opf"));
        }

        using (var package = EpubPackage.Open(path))
        using (var archive = new EpubArchive(path))
        {
            Assert.Equal("QA Book", EpubReader.Read(path).Title);
            Assert.Equal("QA Book", package.Title);
            Assert.NotNull(archive.FindEntry("OEBPS/content.opf"));
        }
    }

    [Fact]
    public void a25_a_file_that_is_not_an_archive_is_closed_again()
    {
        var path = WriteFile("this is not a zip archive"u8.ToArray(), "plain.epub");

        var thrown = Record.Exception(() => new EpubArchive(path));
        Assert.NotNull(thrown);

        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void a37_invalid_options_leave_the_file_closed()
    {
        var path = WriteFile(Package());

        Assert.Throws<ArgumentOutOfRangeException>(() => EpubReader.Read(path, options: new EpubPackageOptions(MaxEntries: 0)));
        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
    }

    [Fact]
    public void a40_a_stream_that_is_not_an_archive_is_disposed_unless_it_is_left_open()
    {
        var closing = new MemoryStream("not a zip archive, only text"u8.ToArray());
        Assert.NotNull(Record.Exception(() => new EpubArchive(closing, leaveOpen: false)));
        Assert.False(closing.CanRead);

        var open = new MemoryStream("not a zip archive, only text"u8.ToArray());
        Assert.NotNull(Record.Exception(() => new EpubArchive(open, leaveOpen: true)));
        Assert.True(open.CanRead);
        open.Dispose();
    }
}
