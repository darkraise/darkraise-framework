namespace Darkraise.Documents.Office.Word;

/// <summary>The end of a line, a column or a page within a paragraph.</summary>
/// <param name="kind">What ends.</param>
public sealed class WordBreak(WordBreakKind kind = WordBreakKind.Line) : WordInline
{
    /// <summary>What ends.</summary>
    public WordBreakKind Kind { get; set; } = kind;
}

/// <summary>What a break ends.</summary>
public enum WordBreakKind
{
    /// <summary>The line.</summary>
    Line,

    /// <summary>The column.</summary>
    Column,

    /// <summary>The page.</summary>
    Page,
}
