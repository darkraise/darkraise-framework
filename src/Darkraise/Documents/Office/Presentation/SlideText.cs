namespace Darkraise.Documents.Office.Presentation;

/// <summary>What a text is for a slide.</summary>
public enum SlideTextKind
{
    /// <summary>A text of its own.</summary>
    Box,

    /// <summary>The title.</summary>
    Title,

    /// <summary>What stands below the title of a first slide.</summary>
    Subtitle,

    /// <summary>The slide's content, whose look comes from the design.</summary>
    Body,

    /// <summary>A date, a number or a line that is the same on many slides.</summary>
    Footer,
}

/// <summary>A shape with a text.</summary>
public sealed class SlideText : SlideShape
{
    /// <summary>Makes an empty text.</summary>
    public SlideText() { }

    /// <summary>Makes a text.</summary>
    /// <param name="text">The text, with <c>\n</c> between its paragraphs.</param>
    /// <param name="kind">What it is for the slide.</param>
    /// <param name="box">Where it is.</param>
    public SlideText(string text, SlideTextKind kind, SlideBox box)
    {
        ArgumentNullException.ThrowIfNull(text);
        Kind = kind;
        Box = box;
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            Paragraphs.Add(
                new SlideParagraph(line) { Bullet = kind is SlideTextKind.Body ? SlideBullet.Mark : SlideBullet.None }
            );
    }

    /// <summary>What it is for the slide.</summary>
    public SlideTextKind Kind { get; set; }

    /// <summary>The paragraphs.</summary>
    public IList<SlideParagraph> Paragraphs { get; } = [];

    /// <summary>The paragraphs with <c>\n</c> between them.</summary>
    public string Text => string.Join('\n', Paragraphs.Select(paragraph => paragraph.Text));
}

/// <summary>What stands before a paragraph.</summary>
public enum SlideBullet
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>A mark or a picture.</summary>
    Mark,

    /// <summary>A number.</summary>
    Number,
}

/// <summary>A paragraph on a slide.</summary>
public sealed class SlideParagraph
{
    private int _level;

    /// <summary>Makes an empty paragraph.</summary>
    public SlideParagraph() { }

    /// <summary>Makes a paragraph.</summary>
    /// <param name="text">The text.</param>
    public SlideParagraph(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 0)
            Runs.Add(new SlideRun(text));
    }

    /// <summary>How far it is below the first level, from 0 to 8.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no such level.</exception>
    public int Level
    {
        get => _level;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 8);
            _level = value;
        }
    }

    /// <summary>What stands before it.</summary>
    public SlideBullet Bullet { get; set; }

    /// <summary>The pieces of text, each with one look. A new line in a paragraph is <c>\n</c>.</summary>
    public IList<SlideRun> Runs { get; } = [];

    /// <summary>The text of the pieces.</summary>
    public string Text => string.Concat(Runs.Select(run => run.Text));
}

/// <summary>A piece of text with one look.</summary>
/// <param name="Text">The text.</param>
public sealed record SlideRun(string Text)
{
    /// <summary>Whether it is bold; null when that comes from the design.</summary>
    public bool? IsBold { get; init; }

    /// <summary>Whether it is slanted; null when that comes from the design.</summary>
    public bool? IsItalic { get; init; }

    /// <summary>Whether it has a line below it.</summary>
    public bool IsUnderlined { get; init; }

    /// <summary>Whether it is struck out.</summary>
    public bool IsStruck { get; init; }

    /// <summary>The size of the letters in points; null when that comes from the design.</summary>
    public double? Size { get; init; }

    /// <summary>Where it leads: an address, or <c>#slide-3</c> for the third slide.</summary>
    public string? Link { get; init; }
}
