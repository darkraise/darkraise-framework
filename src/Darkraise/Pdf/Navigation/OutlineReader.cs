using System.Collections.ObjectModel;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Navigation;

/// <summary>Reads a document's bookmarks (ISO 32000-2, 12.3.3).</summary>
internal sealed class OutlineReader
{
    // Deeper ones are left out.
    private const int MaxDepth = 64;
    private const int ItemBytes = 128;

    private readonly HashSet<PdfDictionary> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly DestinationReader _destinations;
    private readonly PdfWork _work;
    private readonly CancellationToken _cancellationToken;

    private OutlineReader(DestinationReader destinations, PdfWork work, CancellationToken cancellationToken)
    {
        _destinations = destinations;
        _work = work;
        _cancellationToken = cancellationToken;
    }

    internal static IReadOnlyList<PdfOutlineItem> Read(
        PdfFile file,
        IReadOnlyList<PdfPage> pages,
        CancellationToken cancellationToken
    )
    {
        if (file.Root.GetDictionary("Outlines") is not { } root)
            return [];
        var destinations = new DestinationReader(file, pages, cancellationToken);
        return new OutlineReader(destinations, file.Structure, cancellationToken).ReadItems(root, 0);
    }

    // A title is one line, whatever it was made from.
    private static string Clean(string title) =>
        title.Any(char.IsControl)
            ? string.Concat(title.Select(character => char.IsControl(character) ? ' ' : character)).Trim()
            : title;

    // One that was met before ends its row, so that a damaged outline ends.
    private ReadOnlyCollection<PdfOutlineItem> ReadItems(PdfDictionary parent, int depth)
    {
        if (depth == MaxDepth)
            return ReadOnlyCollection<PdfOutlineItem>.Empty;
        var items = new List<PdfOutlineItem>();
        for (
            PdfDictionary? item = parent.GetDictionary("First");
            item is not null && _seen.Add(item);
            item = item.GetDictionary("Next")
        )
        {
            _cancellationToken.ThrowIfCancellationRequested();
            string title = item["Title"] is PdfString text ? Clean(TextString.Read(text.Bytes)) : "";
            _work.Charge(ItemBytes + (2L * title.Length));
            items.Add(
                new PdfOutlineItem(
                    title,
                    _destinations.Read(item),
                    DestinationReader.ReadUri(item),
                    item.GetInt32("Count") > 0,
                    ReadItems(item, depth + 1)
                )
            );
        }

        return items.AsReadOnly();
    }
}
