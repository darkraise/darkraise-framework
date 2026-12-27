using Darkraise.Documents.Markdown.Parsing;
using Darkraise.Documents.Markdown.Rendering;
using Darkraise.Text.Html.Sanitizing;

namespace Darkraise.Documents.Markdown;

/// <summary>A Markdown document, in CommonMark with what GitHub adds to it.</summary>
public sealed class MarkdownDocument
{
    private static readonly HtmlSanitizer s_plainLinks = new(new HtmlSanitizerOptions { IdPrefix = "" });

    private MarkdownDocument(MarkdownNode root) => Root = root;

    /// <summary>The document as a tree, whose first level has its blocks.</summary>
    public MarkdownNode Root { get; }

    /// <summary>Reads a document. Any text is one.</summary>
    /// <param name="text">The document.</param>
    /// <param name="options">How it is read; null for <see cref="MarkdownOptions.Default"/>.</param>
    /// <returns>The document.</returns>
    public static MarkdownDocument Parse(string text, MarkdownOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new MarkdownDocument(BlockParser.Parse(text, options ?? MarkdownOptions.Default));
    }

    /// <summary>Writes the document as the HTML that belongs into the body of a page.</summary>
    /// <param name="options">How it is written; null for <see cref="MarkdownHtmlOptions.Default"/>.</param>
    /// <returns>The HTML.</returns>
    public string ToHtml(MarkdownHtmlOptions? options = null)
    {
        options ??= MarkdownHtmlOptions.Default;
        // What the marks of Markdown make is harmless; only HTML needs a look at the whole.
        return options.RawHtml switch
        {
            MarkdownRawHtml.Keep => Render((address, _) => address, keepsHtml: true),
            MarkdownRawHtml.Omit => Render(s_plainLinks.CleanAddress, keepsHtml: false),
            _ when HasHtml() => HtmlSanitizer.Default.Sanitize(Render((address, _) => address, keepsHtml: true)),
            _ => Render(HtmlSanitizer.Default.CleanAddress, keepsHtml: false),
        };

        string Render(Func<string, bool, string?> cleanAddress, bool keepsHtml) =>
            new HtmlRenderer(keepsHtml, options.BreakLines, cleanAddress).Render(Root);
    }

    private bool HasHtml()
    {
        for (MarkdownNode? node = Root; node is not null; node = node.NextWithin(Root))
        {
            if (node.Kind is MarkdownNodeKind.Html or MarkdownNodeKind.HtmlBlock)
                return true;
        }

        return false;
    }
}
