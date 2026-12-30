using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Navigation;

/// <summary>Reads the trees that a file keeps its named things in (ISO 32000-2, 7.9.6).</summary>
internal static class NameTree
{
    private const int EntryBytes = 64;

    /// <summary>Every name with its value as it is written, which may be a reference, in the file's order.</summary>
    /// <remarks>A node that was met before is left out, so that a damaged tree ends.</remarks>
    internal static List<(byte[] Name, PdfObject Value)> Read(
        PdfDictionary? root,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        var entries = new List<(byte[] Name, PdfObject Value)>();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfDictionary>();
        if (root is not null)
            open.Push(root);
        while (open.TryPop(out PdfDictionary? node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(node))
                continue;
            work.Charge(EntryBytes);
            PdfArray names = node.GetArray("Names") ?? PdfArray.Empty,
                kids = node.GetArray("Kids") ?? PdfArray.Empty;
            for (int i = 0; i + 1 < names.Count; i += 2)
            {
                work.Charge(EntryBytes);
                if (names[i] is not PdfString name)
                    continue;
                // The bytes, and the text its reader makes of them.
                work.Charge(3L * name.Bytes.Length);
                entries.Add((name.Bytes.ToArray(), names.Items[i + 1]));
            }

            work.Charge(kids.Count);
            for (int i = kids.Count - 1; i >= 0; i--)
            {
                if (kids.GetDictionary(i) is { } kid)
                    open.Push(kid);
            }
        }

        return entries;
    }
}
