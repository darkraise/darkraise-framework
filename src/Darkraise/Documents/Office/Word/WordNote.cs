namespace Darkraise.Documents.Office.Word;

/// <summary>A footnote, an endnote or a comment.</summary>
/// <param name="kind">Which of them it is.</param>
public sealed class WordNote(WordNoteKind kind)
{
    /// <summary>Makes a note with one paragraph.</summary>
    /// <param name="kind">What it is.</param>
    /// <param name="text">The text.</param>
    public WordNote(WordNoteKind kind, string text)
        : this(kind) => Blocks.Add(new WordParagraph(text));

    /// <summary>Which of them it is.</summary>
    public WordNoteKind Kind { get; } = kind;

    /// <summary>What it says.</summary>
    public IList<WordBlock> Blocks { get; } = [];

    /// <summary>Who wrote a comment.</summary>
    public string? Author { get; set; }

    /// <summary>When a comment was written.</summary>
    public DateTimeOffset? Date { get; set; }
}

/// <summary>What a note is.</summary>
public enum WordNoteKind
{
    /// <summary>It stands at the foot of the page.</summary>
    Footnote,

    /// <summary>It stands at the end of the document.</summary>
    Endnote,

    /// <summary>It stands beside the page.</summary>
    Comment,
}
