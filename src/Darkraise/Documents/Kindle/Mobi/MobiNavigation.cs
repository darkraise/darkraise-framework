using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>The table of contents that a book has as an index.</summary>
internal static class MobiNavigation
{
    private const int MaxDepth = 32;
    private const int Label = 3;
    private const int Parent = 21;

    /// <summary>Reads it; empty where there is none.</summary>
    /// <param name="index">The index; null when there is none.</param>
    /// <param name="findPlace">Gives the document and the name an entry leads to.</param>
    internal static List<BookNavigationItem> Read(
        MobiIndex? index,
        Func<MobiIndexEntry, (string Path, string? Fragment)?> findPlace
    )
    {
        if (index is null)
            return [];
        int count = index.Entries.Count;
        int[] parents = new int[count],
            depths = new int[count];
        for (int i = 0; i < count; i++)
        {
            // A parent stands before its children, so that no entry can be in itself.
            int parent = index.Entries[i].Value(Parent) is { } told && told < i ? told : -1;
            if (parent >= 0 && depths[parent] == MaxDepth)
                parent = parents[parent];
            parents[i] = parent;
            depths[i] = parent < 0 ? 0 : depths[parent] + 1;
        }

        var children = new List<BookNavigationItem>?[count];
        var roots = new List<BookNavigationItem>();
        for (int i = count - 1; i >= 0; i--)
        {
            MobiIndexEntry entry = index.Entries[i];
            string title = LooseXml.Clean(index.Text(entry.Value(Label)) ?? "").Trim();
            (string Path, string? Fragment)? place = findPlace(entry);
            List<BookNavigationItem> own = children[i] ?? [];
            own.Reverse();
            var item = new BookNavigationItem(title, place?.Path, place?.Fragment, own);
            (parents[i] < 0 ? roots : children[parents[i]] ??= []).Add(item);
        }

        roots.Reverse();
        return roots;
    }

    /// <summary>The index of the table of contents; null where there is none, or a damaged one.</summary>
    internal static MobiIndex? Open(PalmDatabase database, int start, MobiHeader header)
    {
        try
        {
            return header.Navigation == MobiHeader.None
                ? null
                : new MobiIndex(database, start, header.Navigation, header.Encoding);
        }
        catch (MalformedFileException)
        {
            // The book can be read without it.
            return null;
        }
    }
}
