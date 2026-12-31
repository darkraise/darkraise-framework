namespace Darkraise.Documents.Office.Word;

/// <summary>The place in a text that a note or a comment belongs to.</summary>
/// <param name="note">The note.</param>
public sealed class WordNoteMark(WordNote note) : WordInline
{
    /// <summary>The note.</summary>
    public WordNote Note { get; } = note;
}
