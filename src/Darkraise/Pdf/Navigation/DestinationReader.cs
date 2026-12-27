using System.Text;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Navigation;

/// <summary>Finds the places in a document that its bookmarks lead to (ISO 32000-2, 12.3.2).</summary>
internal sealed class DestinationReader
{
    private readonly Dictionary<PdfDictionary, int> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, PdfObject> _named = [];
    private readonly PdfWork _work;
    private readonly int _pageCount;

    internal DestinationReader(PdfFile file, IReadOnlyList<PdfPage> pages, CancellationToken cancellationToken)
    {
        _work = file.Structure;
        // A page that the document has twice has one dictionary.
        _pageCount = pages.Count;
        foreach (PdfPage page in pages)
            _pages.TryAdd(page.Dictionary, page.Index);
        // Files of PDF 1.1 have a dictionary, and later ones a tree.
        foreach ((string name, PdfObject value) in file.Root.GetDictionary("Dests")?.Entries ?? PdfDictionary.Empty.Entries)
            _named.TryAdd(name, value.Resolved);
        PdfDictionary? tree = file.Root.GetDictionary("Names")?.GetDictionary("Dests");
        foreach ((byte[] name, PdfObject value) in NameTree.Read(tree, file.Structure, cancellationToken))
            _named.TryAdd(Encoding.Latin1.GetString(name), value.Resolved);
    }

    /// <summary>Where a bookmark or a link leads; null when that is no page of the document.</summary>
    internal PdfDestination? Read(PdfDictionary item) =>
        Find(item["Dest"]) ?? (item.GetDictionary("A") is { } action && action.GetName("S") == "GoTo" ? Find(action["D"]) : null);

    /// <summary>The address a bookmark or a link leads to; null when it leads to none.</summary>
    internal string? ReadUri(PdfDictionary item) =>
        item.GetDictionary("A") is { } action && action.GetName("S") == "URI" && action["URI"] is PdfString address
            ? TextString.Read(address.Bytes, _work)
            : null;

    /// <summary>The place that is written, or that a name stands for; null when there is none.</summary>
    internal PdfArray? FindPlace(PdfObject written)
    {
        string? name = written switch
        {
            PdfString text => Encoding.Latin1.GetString(text.Bytes),
            PdfName word => word.Value,
            _ => null,
        };
        _work.Charge(2L * (name?.Length ?? 0));
        if (name is not null)
            written = _named.GetValueOrDefault(name, PdfNull.Instance);
        if (written is PdfDictionary dictionary)
            written = dictionary["D"];
        return written is PdfArray { Count: > 0 } place ? place : null;
    }

    private PdfDestination? Find(PdfObject written)
    {
        if (FindPlace(written) is not { } place)
            return null;
        int page = place[0] switch
        {
            PdfDictionary target => _pages.GetValueOrDefault(target, -1),
            // Meant for places in other files, but written for the file's own too.
            PdfNumber number => number.ToInt32() is >= 0 and int index && index < _pageCount ? index : -1,
            _ => -1,
        };
        if (page < 0)
            return null;
        PdfDestination whole = new() { PageIndex = page };
        return (place[1] as PdfName)?.Value switch
        {
            "XYZ" => whole with
            {
                Fit = PdfPageFit.None,
                Left = GetNumber(place, 2),
                Top = GetNumber(place, 3),
                Zoom = GetNumber(place, 4) is not 0 and var zoom ? zoom : null,
            },
            "FitH" => whole with { Fit = PdfPageFit.Width, Top = GetNumber(place, 2) },
            "FitV" => whole with { Fit = PdfPageFit.Height, Left = GetNumber(place, 2) },
            "FitR" => whole with
            {
                Fit = PdfPageFit.Rectangle,
                Left = GetNumber(place, 2),
                Bottom = GetNumber(place, 3),
                Right = GetNumber(place, 4),
                Top = GetNumber(place, 5),
            },
            "FitB" => whole with { Fit = PdfPageFit.Contents },
            "FitBH" => whole with { Fit = PdfPageFit.ContentsWidth, Top = GetNumber(place, 2) },
            "FitBV" => whole with { Fit = PdfPageFit.ContentsHeight, Left = GetNumber(place, 2) },
            _ => whole,
        };
    }

    private static double? GetNumber(PdfArray place, int index) => (place[index] as PdfNumber)?.Value;
}
