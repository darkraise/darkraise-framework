using Darkraise.Text.FontCollections;

namespace Darkraise.Documents.Rendering;

/// <summary>How the pages of a book look. Lengths are CSS pixels, of which an inch has 96.</summary>
public sealed record BookPageOptions
{
    internal const double MaxSide = 19_200;

    /// <summary>How wide a page is; that of A5 paper unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The width is not from 50 to 19,200, which is the most a page of a PDF file may have.</exception>
    public double Width
    {
        get;
        init => field = Checked(value, 50, MaxSide, nameof(Width));
    } = 148 * 96 / 25.4;

    /// <summary>How high a page is; that of A5 paper unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The height is not from 50 to 19,200, which is the most a page of a PDF file may have.</exception>
    public double Height
    {
        get;
        init => field = Checked(value, 50, MaxSide, nameof(Height));
    } = 210 * 96 / 25.4;

    /// <summary>
    /// How much of a page stays empty at each side; less where a page would have no room left. Pages of a fixed layout have no
    /// margins.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The margin is not from 0 to 10,000.</exception>
    public double Margin
    {
        get;
        init => field = Checked(value, 0, 10_000, nameof(Margin));
    } = 48;

    /// <summary>
    /// Whether the size and the margins that the book's <c>@page</c> rules ask for go before these. Few books mean paper by them.
    /// A side is at most 5,000 long then.
    /// </summary>
    public bool UsesPageRules { get; init; }

    /// <summary>How large the text is that the book does not give a size.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The size is not from 1 to 500.</exception>
    public double FontSize
    {
        get;
        init => field = Checked(value, 1, 500, nameof(FontSize));
    } = 16;

    /// <summary>The font of the text that the book does not give one.</summary>
    /// <exception cref="ArgumentException">The name is empty.</exception>
    public string FontFamily
    {
        get;
        init
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(FontFamily));
            field = value;
        }
    } = "serif";

    /// <summary>A style sheet that goes over those of the book, such as <c>p { text-align: justify; hyphens: auto }</c>.</summary>
    public string? Css { get; init; }

    /// <summary>The fonts the text is set in where the book has none of its own; null for the system's.</summary>
    public FontCollection? Fonts { get; init; }

    /// <summary>How long each step of the layout of one section may take before it is given up: styles, boxes, pages.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is not more than zero.</exception>
    public TimeSpan SectionTimeout
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(SectionTimeout));
            field = value;
        }
    } = TimeSpan.FromMinutes(1);

    private static double Checked(double value, double least, double most, string name) =>
        value >= least && value <= most
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"The value is from {least} to {most}.");
}
