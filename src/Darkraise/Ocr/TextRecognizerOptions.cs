namespace Darkraise.Ocr;

/// <summary>What is known about the text of a picture.</summary>
public enum TextLayout
{
    /// <summary>Anything: columns, headings, tables.</summary>
    Page,

    /// <summary>Lines one below another, without columns.</summary>
    Column,

    /// <summary>One line, which takes the whole picture.</summary>
    Line,
}

/// <summary>How <see cref="TextRecognizer"/> reads a picture.</summary>
public sealed class TextRecognizerOptions
{
    /// <summary>What is known about the text. The default is <see cref="TextLayout.Page"/>.</summary>
    public TextLayout Layout { get; init; }

    /// <summary>
    /// Whether text is found that lies on its side or upside down. It takes no longer where the text is upright. The default
    /// is true. A picture of one line is always read as it is.
    /// </summary>
    public bool FindRotation { get; init; } = true;

    /// <summary>
    /// The lines that are less sure on average are left out, from 0 to 1; 0 keeps all. The default is 0.4, as what is read
    /// into photographs is mostly below it, and text above.
    /// </summary>
    public double MinimumConfidence { get; init; } = 0.4;

    /// <summary>The most pixels that a picture may have. The default is 2^26.</summary>
    public long MaxPixels { get; init; } = 1L << 26;

    /// <summary>How many lines are read at the same time; 0, the default, takes all processors.</summary>
    public int MaxDegreeOfParallelism { get; init; }
}
