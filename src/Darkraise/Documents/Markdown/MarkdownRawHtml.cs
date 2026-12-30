namespace Darkraise.Documents.Markdown;

/// <summary>What becomes of the HTML that a Markdown document holds.</summary>
public enum MarkdownRawHtml
{
    /// <summary>
    /// What <see cref="Darkraise.Text.Html.Sanitizing.HtmlSanitizer"/> takes for harmless by default is kept. A link with a
    /// scheme it does not know leads nowhere, and links within the page have its prefix, as the names they lead to. As on GitHub,
    /// tags whose content is no HTML (<c>script</c>, <c>style</c>, <c>title</c>, <c>textarea</c>, <c>iframe</c>, <c>xmp</c>,
    /// <c>noembed</c>, <c>noframes</c>, <c>plaintext</c>) are text.
    /// </summary>
    Sanitize,

    /// <summary>None is kept. A link with a scheme the sanitizer does not know leads nowhere.</summary>
    Omit,

    /// <summary>All is kept, with every link: only for documents whose author is trusted.</summary>
    Keep,
}
