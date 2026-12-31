using System.Collections.Immutable;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>A parsed record with its children. Only a group start carries any.</summary>
public sealed record PsdNode(PsdLayerRecord Record, ImmutableArray<PsdNode> Children)
{
    /// <summary>Whether it is a group.</summary>
    public bool IsGroup => Record.IsGroupStart;
}

/// <summary>
/// Turns the flat record list into the nested tree the layer model needs (FR-FILE-06 tier 1).
/// </summary>
public static class PsdLayerTree
{
    /// <summary>
    /// Builds the tree. ⚠ PSD stores records **bottom-to-top**, and a group is written with its
    /// **end divider first and its folder record last** — so in file order a divider OPENS a group
    /// and the folder record CLOSES it, naming what was just collected. Treating a folder as the
    /// start of "everything after it" builds the tree upside down.
    ///
    /// The returned order is the file's own bottom-to-top order, not the top-to-bottom order
    /// Photoshop's Layers panel shows. Whoever maps this onto the engine's layer model owns that
    /// flip; doing it here would hide the file's actual ordering from them.
    ///
    /// Divider records are consumed as structure and never appear in the result: they are not
    /// layers, and emitting them (they carry the literal name "&lt;/Layer group&gt;") is the classic
    /// PSD import bug.
    /// </summary>
    public static ImmutableArray<PsdNode> Build(ImmutableArray<PsdLayerRecord> records)
    {
        var root = new List<PsdNode>();
        var open = new Stack<List<PsdNode>>();
        var current = root;

        foreach (var record in records)
        {
            if (record.Section == PsdSectionKind.Divider)
            {
                open.Push(current);
                current = [];
                continue;
            }

            if (record.IsGroupStart)
            {
                var children = current;
                // A folder with no matching divider is malformed rather than fatal: fall back to the
                // root so the remaining layers still land somewhere rather than being dropped.
                current = open.Count > 0 ? open.Pop() : root;
                current.Add(new PsdNode(record, [.. children]));
                continue;
            }

            current.Add(new PsdNode(record, []));
        }

        // An unclosed divider leaves records stranded on the stack; surface them at the root rather
        // than losing them silently.
        while (open.Count > 0)
        {
            var stranded = current;
            current = open.Pop();
            current.AddRange(stranded);
        }

        return [.. current];
    }
}
