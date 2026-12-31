using System.Text;

namespace Darkraise.Documents.Office.Word;

/// <summary>A paragraph: a text, a heading or an item of a list.</summary>
public sealed class WordParagraph : WordBlock
{
    /// <summary>Makes an empty paragraph.</summary>
    public WordParagraph() { }

    /// <summary>Makes a paragraph with a text in one look. The ends of its lines are breaks.</summary>
    /// <param name="text">The text.</param>
    public WordParagraph(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                Inlines.Add(new WordBreak());
            if (lines[i].Length > 0)
                Inlines.Add(new WordText(lines[i]));
        }
    }

    /// <summary>What it is made of.</summary>
    public IList<WordInline> Inlines { get; } = [];

    /// <summary>The name of its style, for example "heading 1" or "Quote"; null for the usual one.</summary>
    public string? Style { get; set; }

    /// <summary>The level of a heading, from 1; 0 for a text.</summary>
    public int HeadingLevel { get; set; }

    /// <summary>Where its lines stand.</summary>
    public WordAlignment Alignment { get; set; }

    /// <summary>Its place in a list; null for a paragraph that is no item.</summary>
    public WordListItem? ListItem { get; set; }

    /// <summary>Whether it is read from right to left.</summary>
    public bool IsRightToLeft { get; set; }

    /// <summary>Whether it begins a page.</summary>
    public bool StartsPage { get; set; }

    /// <summary>The names that links within the document reach it by.</summary>
    public IList<string> Bookmarks { get; } = [];

    /// <summary>
    /// The text that is shown, without the label of a list. A break is <c>\n</c>, but one of a page or a column at the start or
    /// the end of the paragraph is nothing.
    /// </summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder();
            for (int i = 0; i < Inlines.Count; i++)
            {
                if (Inlines[i] is WordText { IsHidden: false } run)
                    text.Append(run.Text);
                else if (Inlines[i] is WordBreak end && (end.Kind is WordBreakKind.Line || (i > 0 && i < Inlines.Count - 1)))
                    text.Append('\n');
            }

            return text.ToString();
        }
    }
}
