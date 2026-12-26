using System.Text;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Navigation;

/// <summary>Finds the places in a document that its bookmarks lead to (ISO 32000-2, 12.3.2).</summary>
internal sealed class DestinationReader
{
    private readonly Dictionary<PdfDictionary, int> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, PdfObject> _named = [];

    internal DestinationReader(PdfFile file, IReadOnlyList<PdfPage> pages, CancellationToken cancellationToken)
    {
        foreach (PdfPage page in pages)
            _pages.TryAdd(page.Dictionary, page.Index);
        // Files of PDF 1.1 have a dictionary, and later ones a tree.
        foreach ((string name, PdfObject value) in file.Root.GetDictionary("Dests")?.Entries ?? PdfDictionary.Empty.Entries)
            _named.TryAdd(name, value.Resolved);
        PdfDictionary? tree = file.Root.GetDictionary("Names")?.GetDictionary("Dests");
        foreach ((byte[] name, PdfObject value) in NameTree.Read(tree, file.Structure, cancellationToken))
            _named.TryAdd(Encoding.Latin1.GetString(name), value);
    }

    /// <summary>Where a bookmark or a link leads; null when that is no page of the document.</summary>
    internal PdfDestination? Read(PdfDictionary item) =>
        Find(item["Dest"]) ?? (item.GetDictionary("A") is { } action && action.GetName("S") == "GoTo" ? Find(action["D"]) : null);

    /// <summary>The address a bookmark or a link leads to; null when it leads to none.</summary>
    internal static string? ReadUri(PdfDictionary item) =>
        item.GetDictionary("A") is { } action && action.GetName("S") == "URI" && action["URI"] is PdfString address
            ? TextString.Read(address.Bytes)
            : null;

    private PdfDestination? Find(PdfObject written)
    {
        string? name = written switch
        {
            PdfString text => Encoding.Latin1.GetString(text.Bytes),
            PdfName word => word.Value,
            _ => null,
        };
        if (name is not null)
            written = _named.GetValueOrDefault(name, PdfNull.Instance);
        if (written is PdfDictionary dictionary)
            written = dictionary["D"];
        if (written is not PdfArray { Count: > 0 } place)
            return null;
        int page = place[0] switch
        {
            PdfDictionary target => _pages.GetValueOrDefault(target, -1),
            // Meant for places in other files, but written for the file's own too.
            PdfNumber number => number.ToInt32() is >= 0 and int index && index < _pages.Count ? index : -1,
            _ => -1,
        };
        if (page < 0)
            return null;
        return (place[1] as PdfName)?.Value switch
        {
            "XYZ" => new PdfDestination(
                page,
                GetNumber(place, 2),
                GetNumber(place, 3),
                GetNumber(place, 4) is not 0 and var zoom ? zoom : null
            ),
            "FitH" or "FitBH" => new PdfDestination(page, null, GetNumber(place, 2), null),
            "FitV" or "FitBV" => new PdfDestination(page, GetNumber(place, 2), null, null),
            "FitR" => new PdfDestination(page, GetNumber(place, 2), GetNumber(place, 5), null),
            _ => new PdfDestination(page, null, null, null),
        };
    }

    private static double? GetNumber(PdfArray place, int index) => (place[index] as PdfNumber)?.Value;
}
