namespace Darkraise.Documents.Epub;

/// <summary>How a document is to be shown.</summary>
public sealed record EpubRendition
{
    /// <summary>Whether it is one page of a fixed size.</summary>
    public bool IsFixedLayout { get; init; }

    /// <summary>How the device is to be held: <c>auto</c>, <c>landscape</c> or <c>portrait</c>.</summary>
    public string Orientation { get; init; } = "auto";

    /// <summary>When two pages are shown side by side: <c>auto</c>, <c>none</c>, <c>landscape</c> or <c>both</c>.</summary>
    public string Spread { get; init; } = "auto";

    /// <summary>How text flows: <c>auto</c>, <c>paginated</c>, <c>scrolled-doc</c> or <c>scrolled-continuous</c>.</summary>
    public string Flow { get; init; } = "auto";

    /// <summary>Which side of two it is on: <c>left</c>, <c>right</c> or <c>center</c>; null when that follows from its place.</summary>
    public string? PageSpread { get; init; }
}
