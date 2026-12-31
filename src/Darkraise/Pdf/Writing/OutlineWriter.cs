using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes bookmarks, after those a file already has.</summary>
internal static class OutlineWriter
{
    /// <summary>Writes the bookmarks.</summary>
    /// <returns>The object the document's catalog names.</returns>
    internal static PdfReference Write(PdfWriter writer, IList<PdfBookmark> bookmarks, PdfDictionary catalog)
    {
        PdfFileWriter file = writer.File;
        PdfDictionary before = catalog.GetDictionary("Outlines") ?? PdfDictionary.Empty;
        PdfReference? known = Values.AsReference(catalog.GetWritten("Outlines")),
            last = Values.AsReference(before.GetWritten("Last"));
        // A damaged file may name its pages for its bookmarks, and those stay what they are.
        if ((known is not null && !writer.IsOwn(known.Number)) || (last is not null && !writer.IsOwn(last.Number)))
            (before, known, last) = (PdfDictionary.Empty, null, null);
        PdfReference root = known ?? file.Reserve();
        (PdfReference first, PdfReference end, int count) = WriteItems(writer, bookmarks, root, last);
        if (last?.Resolved is PdfDictionary item)
            file.Write(last.Number, item.With(("Next", first)));
        file.Write(
            root.Number,
            before.With(
                ("Type", Values.Name("Outlines")),
                ("First", Values.AsReference(before.GetWritten("First")) ?? first),
                ("Last", end),
                ("Count", Values.Integer((long)Math.Max(before.GetInt32("Count"), 0) + count))
            )
        );
        return root;
    }

    // Returns how many of them are shown at first too.
    private static (PdfReference First, PdfReference Last, int Count) WriteItems(
        PdfWriter writer,
        IList<PdfBookmark> bookmarks,
        PdfReference parent,
        PdfReference? before
    )
    {
        PdfFileWriter file = writer.File;
        PdfReference[] own = [.. bookmarks.Select(_ => file.Reserve())];
        int shown = own.Length;
        for (int i = 0; i < own.Length; i++)
        {
            PdfBookmark bookmark = bookmarks[i];
            PdfDictionary item = Values.Dictionary(
                ("Title", Values.Text(bookmark.Title)),
                ("Parent", parent),
                ("Prev", i > 0 ? own[i - 1] : before),
                ("Next", i + 1 < own.Length ? own[i + 1] : null),
                ("Dest", writer.GetDestination(bookmark.PageIndex, bookmark.Top))
            );
            if (bookmark.Items.Count > 0)
            {
                (PdfReference first, PdfReference last, int count) = WriteItems(writer, bookmark.Items, own[i], null);
                item = item.With(("First", first), ("Last", last), ("Count", Values.Integer(bookmark.IsOpen ? count : -count)));
                if (bookmark.IsOpen)
                    shown += count;
            }

            file.Write(own[i].Number, item);
        }

        return (own[0], own[^1], shown);
    }
}
