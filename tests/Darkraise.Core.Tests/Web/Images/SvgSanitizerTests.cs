using System.Text;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// D12: before an SVG reaches a rasterizer, the DOCTYPE, processing instructions, @import and every reference that is
// neither a #fragment nor a data: URI are removed and reported; data: SVG is sanitized the same way, four levels deep.
[Trait("Category", "Webview")]
public sealed class SvgSanitizerTests
{
    private const string Open =
        "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='10' height='10'>";

    [Fact]
    public void A_doctype_with_entities_and_processing_instructions_are_removed()
    {
        SvgSanitized result = Sanitize(
            "<?xml version='1.0'?><?xml-stylesheet href='http://evil.example/a.css'?>"
                + "<!DOCTYPE svg [<!ENTITY e SYSTEM 'file:///etc/passwd'>]>"
                + Open
                + "<rect width='5' height='5'/></svg>"
        );

        string text = Text(result);
        Assert.DoesNotContain("DOCTYPE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ENTITY", text, StringComparison.Ordinal);
        Assert.DoesNotContain("xml-stylesheet", text, StringComparison.Ordinal);
        Assert.Contains("<rect width=\"5\" height=\"5\"", text, StringComparison.Ordinal);
        Assert.Equal(
            ["the processing instruction xml-stylesheet", "the document type declaration"],
            result.Removed.Select(r => r.What)
        );
    }

    [Fact]
    public void A_document_that_uses_an_entity_is_refused()
    {
        SvgSanitized result = Sanitize("<!DOCTYPE svg [<!ENTITY e 'x'>]>" + Open + "<title>&e;</title></svg>");

        Assert.Null(result.Document);
        Assert.StartsWith("The SVG is not well-formed XML", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void External_references_are_removed_and_fragments_and_data_uris_kept()
    {
        SvgSanitized result = Sanitize(
            Open
                + "<image href='http://evil.example/a.png' width='5' height='5'/>"
                + "<image xlink:href='photo.png' width='5' height='5'/>"
                + "<use href='#shape'/>"
                + "<use href='other.svg#shape'/>"
                + "<image href='data:image/png;base64,iVBORw0KGgo=' width='5' height='5'/>"
                + "<rect id='shape' fill='url(#g)' filter='url(file:///x.svg#f)' style='mask: url(//evil.example/m.svg#m); fill: red' width='5' height='5'/>"
                + "</svg>"
        );

        string text = Text(result);
        Assert.DoesNotContain("evil", text, StringComparison.Ordinal);
        Assert.DoesNotContain("photo.png", text, StringComparison.Ordinal);
        Assert.DoesNotContain("other.svg", text, StringComparison.Ordinal);
        Assert.DoesNotContain("file:", text, StringComparison.Ordinal);
        Assert.Contains("href=\"#shape\"", text, StringComparison.Ordinal);
        Assert.Contains("data:image/png;base64,iVBORw0KGgo=", text, StringComparison.Ordinal);
        Assert.Contains("fill=\"url(#g)\"", text, StringComparison.Ordinal);
        Assert.Contains("filter=\"none\"", text, StringComparison.Ordinal);
        Assert.Contains("style=\"mask: none; fill: red\"", text, StringComparison.Ordinal);
        Assert.Equal(
            [
                (true, "the reference http://evil.example/a.png"),
                (false, "the reference photo.png"),
                (false, "the reference other.svg#shape"),
                (false, "the reference file:///x.svg#f"),
                (true, "the reference //evil.example/m.svg#m"),
            ],
            result.Removed.Select(r => (r.Network, r.What))
        );
    }

    [Fact]
    public void Imports_in_style_elements_are_removed()
    {
        SvgSanitized result = Sanitize(
            Open + "<style>@import url(\"http://evil.example/a.css\"); @import 'b.css'; rect { fill: url(c.svg#p) }</style></svg>"
        );

        string text = Text(result);
        Assert.DoesNotContain("@import", text, StringComparison.Ordinal);
        Assert.Contains("rect { fill: none }", text, StringComparison.Ordinal);
        Assert.Equal(
            [
                (true, "the @import of http://evil.example/a.css"),
                (false, "the @import of b.css"),
                (false, "the reference c.svg#p"),
            ],
            result.Removed.Select(r => (r.Network, r.What))
        );
    }

    [Fact]
    public void Data_uris_holding_svg_are_sanitized_four_levels_deep()
    {
        string inner = Open + "<image href='http://evil.example/a.png' width='1' height='1'/></svg>";
        for (int level = 0; level < 3; level++)
            inner = Open + $"<image href='{DataUri(inner)}' width='1' height='1'/></svg>";

        SvgSanitized result = Sanitize(inner);
        Assert.DoesNotContain("evil", Decoded(Text(result)), StringComparison.Ordinal);
        Assert.Equal([(true, "the reference http://evil.example/a.png")], result.Removed.Select(r => (r.Network, r.What)));

        string deeper = Open + $"<image href='{DataUri(inner)}' width='1' height='1'/></svg>";
        SvgSanitized tooDeep = Sanitize(deeper);
        Assert.Equal([(false, "an SVG data: URI nested more than 4 deep")], tooDeep.Removed.Select(r => (r.Network, r.What)));
    }

    [Fact]
    public void Elements_past_the_depth_of_a_page_are_removed()
    {
        string Nested(int depth) =>
            Open
            + string.Concat(Enumerable.Range(2, depth - 1).Select(level => $"<g id='e{level}'>"))
            + "x"
            + string.Concat(Enumerable.Repeat("</g>", depth - 1))
            + "<rect id='after'/></svg>";

        SvgSanitized kept = Sanitize(Nested(256));
        Assert.Empty(kept.Removed);
        SvgSanitized cut = Sanitize(Nested(20_000));
        Assert.Equal([(false, "the content nested more than 256 elements deep")], cut.Removed.Select(r => (r.Network, r.What)));
        Assert.Contains("e256", Text(cut), StringComparison.Ordinal);
        Assert.DoesNotContain("e257", Text(cut), StringComparison.Ordinal);
        Assert.Contains("after", Text(cut), StringComparison.Ordinal);
    }

    // CSS escapes, comments and URL-taking functions that a pattern does not spell: the tokenizer reads them.
    [Theory]
    [InlineData("<style>@\\69mport \"http://evil.example/a.css\"; rect { fill: red }</style>")]
    [InlineData("<style>@import/**/'http://evil.example/a.css'; rect { fill: red }</style>")]
    [InlineData("<style>rect { fill: u\\72l(http://evil.example/p.svg#p) }</style>")]
    [InlineData("<rect style='mask: u\\72l(\"http://evil.example/m.svg#m\")' width='5' height='5'/>")]
    [InlineData("<rect style='background: image-set(\"http://evil.example/i.png\" 1x)' width='5' height='5'/>")]
    [InlineData("<rect filter='url(http://evil.example/f.svg#f' width='5' height='5'/>")]
    [InlineData("<style>@im<![CDATA[port 'http://evil.example/a.css';]]> rect { fill: red }</style>")]
    [InlineData("<style>rect { fill: u<![CDATA[rl(http://evil.example/p.svg#p) }]]></style>")]
    [InlineData("<style>@im<x/>port 'http://evil.example/a.css'; rect { fill: red }</style>")]
    public void Spellings_the_patterns_miss_are_removed(string markup)
    {
        SvgSanitized result = Sanitize(Open + markup + "</svg>");

        Assert.DoesNotContain("evil", Text(result), StringComparison.Ordinal);
        Assert.NotEmpty(result.Removed);
    }

    [Theory]
    [InlineData("url( url(b.svg) )")]
    [InlineData("url('a url(b.svg)")]
    [InlineData("URL( 'b.svg' ) red")]
    public void References_are_found_inside_text_that_only_starts_like_one(string fill)
    {
        SvgSanitized result = Sanitize(Open + $"<rect fill=\"{fill}\" width='5' height='5'/></svg>");

        Assert.DoesNotContain("b.svg", Text(result), StringComparison.Ordinal);
        Assert.Contains("b.svg", result.Removed[0].What, StringComparison.Ordinal);
    }

    // Linear in the text: these took minutes when a pattern searched them again from every start.
    [Theory]
    [InlineData("url(", " ", " x y")]
    [InlineData("", "url(", "")]
    [InlineData("", "url('", "")]
    [InlineData("@import ", "@import url(", "")]
    [InlineData("@import url(", " ", " x y")]
    public void Long_text_that_almost_holds_a_reference_is_read_once(string start, string repeated, string end)
    {
        string text = start + string.Concat(Enumerable.Repeat(repeated, 1_000_000 / repeated.Length)) + end;

        SvgSanitized result = Sanitize(Open + $"<style>{text}</style></svg>");

        Assert.NotNull(result.Document);
    }

    [Theory]
    [InlineData("data:text/xml,<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("data:image%2Fsvg+xml,<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("data:,<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("data:image/png;base64,PHN2Zz4=")]
    public void Data_uris_that_are_not_a_checked_raster_or_svg_are_removed(string uri)
    {
        SvgSanitized result = Sanitize(
            Open + $"<image href=\"{uri.Replace("<", "&lt;").Replace("'", "&apos;")}\" width='5' height='5'/></svg>"
        );

        Assert.DoesNotContain("data:", Text(result), StringComparison.Ordinal);
        Assert.Single(result.Removed);
    }

    [Fact]
    public void Text_that_is_not_svg_is_refused()
    {
        Assert.Equal("The document's root is not an SVG svg element.", Sanitize("<html/>").Error);
        Assert.StartsWith("The SVG is not well-formed XML", Sanitize("<svg").Error, StringComparison.Ordinal);
    }

    private static SvgSanitized Sanitize(string svg) => SvgSanitizer.Sanitize(Encoding.UTF8.GetBytes(svg));

    private static string Text(SvgSanitized result) => Encoding.UTF8.GetString(Assert.IsType<byte[]>(result.Document));

    private static string DataUri(string svg) =>
        "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));

    // Every base64 data: URI in the text, decoded in place, recursively.
    private static string Decoded(string text)
    {
        const string Prefix = "data:image/svg+xml;base64,";
        int at = text.IndexOf(Prefix, StringComparison.Ordinal);
        if (at < 0)
            return text;
        int end = text.IndexOf('"', at);
        string inner = Encoding.UTF8.GetString(Convert.FromBase64String(text[(at + Prefix.Length)..end]));
        return text[..at] + Decoded(inner) + Decoded(text[end..]);
    }
}
