namespace Darkraise.Pdf;

/// <summary>What of a page a window is to show.</summary>
public enum PdfPageFit
{
    /// <summary>The whole page.</summary>
    Page,

    /// <summary>What <see cref="PdfDestination.Zoom"/> leaves room for.</summary>
    None,

    /// <summary>The page's width.</summary>
    Width,

    /// <summary>The page's height.</summary>
    Height,

    /// <summary>A rectangle of the page.</summary>
    Rectangle,

    /// <summary>The box around all the page shows.</summary>
    Contents,

    /// <summary>The width of the box around all the page shows.</summary>
    ContentsWidth,

    /// <summary>The height of the box around all the page shows.</summary>
    ContentsHeight,
}

/// <summary>A place in a document that a bookmark leads to.</summary>
/// <remarks>Lengths are the page's points; one that is null leaves what a window shows as it is.</remarks>
public readonly record struct PdfDestination
{
    /// <summary>The page's place in <see cref="PdfDocument.Pages"/>.</summary>
    public int PageIndex { get; internal init; }

    /// <summary>What of the page to show.</summary>
    public PdfPageFit Fit { get; internal init; }

    /// <summary>What to show at the left.</summary>
    public double? Left { get; internal init; }

    /// <summary>What to show at the top.</summary>
    public double? Top { get; internal init; }

    /// <summary>The right side of a <see cref="PdfPageFit.Rectangle"/>.</summary>
    public double? Right { get; internal init; }

    /// <summary>The lower side of a <see cref="PdfPageFit.Rectangle"/>.</summary>
    public double? Bottom { get; internal init; }

    /// <summary>How large to show the page, 1 for its own size.</summary>
    public double? Zoom { get; internal init; }
}
