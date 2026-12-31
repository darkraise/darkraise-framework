namespace Darkraise.Pdf.Writing;

/// <summary>A bookmark of a file that is being written.</summary>
/// <param name="title">What is shown of it.</param>
/// <param name="pageIndex">The page it opens, from 0, which may be added later.</param>
/// <param name="top">What of the page is shown at the top, in points from its upper edge; null for the page's start.</param>
public sealed class PdfBookmark(string title, int pageIndex, double? top = null)
{
    /// <summary>What is shown of it.</summary>
    public string Title { get; } = title ?? throw new ArgumentNullException(nameof(title));

    /// <summary>The page it opens, from 0.</summary>
    public int PageIndex { get; } =
        pageIndex >= 0 ? pageIndex : throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "Pages count from 0.");

    /// <summary>What of the page is shown at the top, in points from its upper edge.</summary>
    public double? Top { get; } = top;

    /// <summary>Whether the bookmarks under it are shown at first: true unless set.</summary>
    public bool IsOpen { get; init; } = true;

    /// <summary>The bookmarks under it.</summary>
    public IList<PdfBookmark> Items { get; init; } = [];
}
