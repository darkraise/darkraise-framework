namespace Darkraise.Documents.Office.Word;

/// <summary>The size of the pages, in points. A4 with margins of an inch by default.</summary>
public sealed record WordPage
{
    /// <summary>The width.</summary>
    public double Width { get; init; } = 595.3;

    /// <summary>The height.</summary>
    public double Height { get; init; } = 841.9;

    /// <summary>What stays free at the left.</summary>
    public double Left { get; init; } = 72;

    /// <summary>What stays free at the top.</summary>
    public double Top { get; init; } = 72;

    /// <summary>What stays free at the right.</summary>
    public double Right { get; init; } = 72;

    /// <summary>What stays free at the bottom.</summary>
    public double Bottom { get; init; } = 72;
}
