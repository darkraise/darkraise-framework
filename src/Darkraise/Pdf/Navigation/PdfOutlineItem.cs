namespace Darkraise.Pdf;

/// <summary>A bookmark of a document, mostly one of its chapters or sections.</summary>
public sealed class PdfOutlineItem
{
    internal PdfOutlineItem(
        string title,
        PdfDestination? destination,
        string? uri,
        bool isOpen,
        IReadOnlyList<PdfOutlineItem> items
    )
    {
        Title = title;
        Destination = destination;
        Uri = uri;
        IsOpen = isOpen;
        Items = items;
    }

    /// <summary>What it says.</summary>
    public string Title { get; }

    /// <summary>The place in the document it leads to; null when it leads elsewhere, or nowhere.</summary>
    public PdfDestination? Destination { get; }

    /// <summary>The address it leads to, as the file has it; null when it leads to none.</summary>
    /// <remarks>It comes from the file, which may name any address or program: check it before it is opened.</remarks>
    public string? Uri { get; }

    /// <summary>Whether the bookmarks below it are shown at first.</summary>
    public bool IsOpen { get; }

    /// <summary>The bookmarks below it.</summary>
    public IReadOnlyList<PdfOutlineItem> Items { get; }
}
