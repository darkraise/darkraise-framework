namespace Darkraise.Documents.Markdown;

/// <summary>How a Markdown document is read.</summary>
public sealed class MarkdownOptions
{
    /// <summary>The settings a call without any uses.</summary>
    public static MarkdownOptions Default { get; } = new();

    /// <summary>
    /// Whether what GitHub adds to CommonMark is read: tables, struck text, tasks in lists, and web and mail addresses
    /// without brackets as links. On by default.
    /// </summary>
    public bool UseGitHubExtensions { get; init; } = true;

    /// <summary>Whether straight quotes, <c>--</c>, <c>---</c> and <c>...</c> become the characters of printed text.</summary>
    public bool UseSmartPunctuation { get; init; }
}
