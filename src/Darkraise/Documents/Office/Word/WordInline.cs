namespace Darkraise.Documents.Office.Word;

/// <summary>A piece of a paragraph: a text, a break, a picture or the mark of a note.</summary>
public abstract class WordInline
{
    private protected WordInline() { }

    /// <summary>
    /// Where a click on it leads: an address, or <c>#</c> with the name of a bookmark in the document. The address is the
    /// document's, unchecked.
    /// </summary>
    public string? Link { get; set; }
}
