// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/svgtree/text.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Text;

namespace Darkraise.Graphics.Svg.Document;

/// <summary>Takes out the white space that <c>xml:space</c> says a text does not show.</summary>
internal static class SvgTextTrimmer
{
    /// <summary>Turns tabs and line ends into spaces, and each run of spaces into one unless they are preserved.</summary>
    internal static string Clean(string text, bool isPreserved)
    {
        var clean = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            char shown = c is '\r' or '\n' or '\t' ? ' ' : c;
            if (isPreserved || shown != ' ' || clean.Length == 0 || clean[^1] != ' ')
                clean.Append(shown);
        }

        return clean.ToString();
    }

    /// <summary>Takes out the spaces at the ends of a text, and those that two neighbouring pieces both have.</summary>
    internal static void Trim(SvgNode text, bool isPreserved)
    {
        var pieces = new List<(SvgNode Node, int Depth)>();
        Collect(text, 0, pieces);
        if (pieces.Count == 1)
        {
            SvgNode only = pieces[0].Node;
            if (isPreserved)
                return;
            if (StartsWithSpace(only))
                only.Text = only.Text[1..];
            if (EndsWithSpace(only))
                only.Text = only.Text[..^1];
            return;
        }

        SvgNode? lastSeen = null;
        for (int i = 0; i < pieces.Count - 1; i++)
        {
            (SvgNode first, int firstDepth) = pieces[i];
            (SvgNode second, int secondDepth) = pieces[i + 1];
            if (first.Text.Length == 0 && lastSeen is not null)
                first = lastSeen;
            bool isFirstPreserved = IsPreserved(first, isPreserved),
                isSecondPreserved = IsPreserved(second, isPreserved),
                firstStarts = StartsWithSpace(first),
                firstEnds = EndsWithSpace(first),
                secondStarts = StartsWithSpace(second),
                secondEnds = EndsWithSpace(second);
            if (firstDepth < secondDepth)
            {
                // As in "text <tspan> text": the inner piece loses its space.
                if (secondStarts && !isSecondPreserved)
                    second.Text = second.Text[1..];
            }
            else if (firstEnds && secondStarts && !isSecondPreserved)
            {
                if (isFirstPreserved)
                    second.Text = second.Text[1..];
                else
                    first.Text = first.Text[..^1];
            }

            bool isLast = i == pieces.Count - 2;
            if (i == 0 && firstStarts && !isFirstPreserved && first.Text.Length > 0)
                first.Text = first.Text[1..];
            else if (isLast && secondEnds && second.Text.Length > 0 && !isSecondPreserved)
                second.Text = second.Text[..^1];
            if (isLast && firstEnds && second.Text.Length == 0 && EndsWithSpace(first))
                first.Text = first.Text[..^1];
            if (!string.IsNullOrWhiteSpace(first.Text))
                lastSeen = first;
        }
    }

    private static bool IsPreserved(SvgNode piece, bool otherwise) =>
        piece.Parent?.Get("space") is { } space ? space == "preserve" : otherwise;

    private static bool StartsWithSpace(SvgNode node) => node.Text.StartsWith(' ');

    private static bool EndsWithSpace(SvgNode node) => node.Text.EndsWith(' ');

    private static void Collect(SvgNode parent, int depth, List<(SvgNode, int)> pieces)
    {
        foreach (SvgNode child in parent.Children)
        {
            if (child.IsText)
                pieces.Add((child, depth));
            else
                Collect(child, depth + 1, pieces);
        }
    }
}
