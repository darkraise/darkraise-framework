namespace Darkraise.Documents.Markdown;

/// <summary>How the HTML of a Markdown document is written.</summary>
public sealed class MarkdownHtmlOptions
{
    /// <summary>The settings a call without any uses.</summary>
    public static MarkdownHtmlOptions Default { get; } = new();

    /// <summary>What becomes of the HTML a document holds, and of links that a browser may run.</summary>
    public MarkdownRawHtml RawHtml { get; init; } = MarkdownRawHtml.Sanitize;

    /// <summary>Whether each end of a line of the source breaks the line, as in chats.</summary>
    public bool BreakLines { get; init; }
}
