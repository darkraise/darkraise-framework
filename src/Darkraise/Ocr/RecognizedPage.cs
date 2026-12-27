using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr;

/// <summary>The text of a picture.</summary>
/// <param name="Blocks">Its paragraphs, columns and tables, in the order in which they are read.</param>
/// <param name="Rotation">
/// By how many degrees the text is turned to the right in the picture: 0 when it is upright and its lines are level.
/// </param>
public sealed record RecognizedPage(IReadOnlyList<RecognizedBlock> Blocks, double Rotation)
{
    /// <summary>All text: a line for each line of the picture, and an empty one between blocks.</summary>
    public string Text => string.Join("\n\n", Blocks.Select(block => block.Text));
}

/// <summary>Some lines that belong together.</summary>
/// <param name="Lines">The lines, from top to bottom; the cells of a table row by row.</param>
/// <param name="Bounds">The smallest upright rectangle around them, in pixels of the picture.</param>
public sealed record RecognizedBlock(IReadOnlyList<RecognizedLine> Lines, RectD Bounds)
{
    /// <summary>The text of the lines. Cells of a table that stand beside each other have a tab between them.</summary>
    public string Text
    {
        get
        {
            var text = new StringBuilder();
            foreach (RecognizedLine line in Lines)
            {
                if (text.Length > 0)
                    text.Append(line.IsCell ? '\t' : '\n');
                text.Append(line.Text);
            }

            return text.ToString();
        }
    }
}

/// <summary>A line of text, or a cell of a table.</summary>
/// <param name="Words">The words in the order in which they are read, which for Hebrew and Arabic is from the right.</param>
/// <param name="Bounds">The smallest upright rectangle around it, in pixels of the picture.</param>
/// <param name="IsCell">Whether it stands in a table, beside the line before it.</param>
public sealed record RecognizedLine(IReadOnlyList<RecognizedWord> Words, RectD Bounds, bool IsCell)
{
    /// <summary>The text of the words, with spaces where the line has them.</summary>
    public string Text => string.Concat(Words.Select((word, i) => i > 0 && word.IsAfterSpace ? " " + word.Text : word.Text));
}

/// <summary>A word. Text of a script without spaces is cut into words where the model knows them, else into characters.</summary>
/// <param name="Text">What is written.</param>
/// <param name="Bounds">The smallest upright rectangle around it, in pixels of the picture.</param>
/// <param name="Confidence">How sure its least sure character is, from 0 to 1.</param>
/// <param name="IsAfterSpace">Whether there is a space between it and the word before.</param>
public sealed record RecognizedWord(string Text, RectD Bounds, double Confidence, bool IsAfterSpace);
