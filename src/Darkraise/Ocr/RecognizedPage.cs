using System.Text;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Ocr;

/// <summary>The text of a picture.</summary>
public sealed record RecognizedPage
{
    /// <summary>Its paragraphs, columns and tables, in the order in which they are read.</summary>
    public required IReadOnlyList<RecognizedBlock> Blocks { get; init; }

    /// <summary>
    /// By how many degrees the text is turned to the right in the picture, above -180 and up to 180: 0 when it is upright and its
    /// lines are level.
    /// </summary>
    public double Rotation { get; init; }

    /// <summary>All text: a line for each line of the picture, and an empty one between blocks.</summary>
    public string Text => string.Join("\n\n", Blocks.Select(block => block.Text));
}

/// <summary>Some lines that belong together.</summary>
public sealed record RecognizedBlock
{
    /// <summary>The lines, from top to bottom; the cells of a table row by row.</summary>
    public required IReadOnlyList<RecognizedLine> Lines { get; init; }

    /// <summary>The smallest upright rectangle around them, in pixels of the picture.</summary>
    public required RectD Bounds { get; init; }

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
public sealed record RecognizedLine
{
    /// <summary>The words in the order in which they are read, which for Hebrew and Arabic is from the right.</summary>
    public required IReadOnlyList<RecognizedWord> Words { get; init; }

    /// <summary>The smallest upright rectangle around it, in pixels of the picture.</summary>
    public required RectD Bounds { get; init; }

    /// <summary>Whether it stands in a table, beside the line before it.</summary>
    public bool IsCell { get; init; }

    /// <summary>The text of the words, with spaces where the line has them.</summary>
    public string Text => string.Concat(Words.Select((word, i) => i > 0 && word.IsAfterSpace ? " " + word.Text : word.Text));
}

/// <summary>A word. Text of a script without spaces is cut into words where the model knows them, else into characters.</summary>
public sealed record RecognizedWord
{
    /// <summary>What is written.</summary>
    public required string Text { get; init; }

    /// <summary>The smallest upright rectangle around it, in pixels of the picture.</summary>
    public required RectD Bounds { get; init; }

    /// <summary>How sure its least sure character is, from 0 to 1.</summary>
    public double Confidence { get; init; }

    /// <summary>Whether there is a space between it and the word before.</summary>
    public bool IsAfterSpace { get; init; }
}
