using System.Buffers;
using Darkraise.Css;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

/// <summary>
/// Which characters of a vertical block container stand upright, one below the other, and which lie on the line, turned to the
/// right with it (CSS Writing Modes 4 §5.1, UAX #50).
/// </summary>
internal static class InlineOrientations
{
    // What shows nothing where it stands goes with what is before it, so that no run ends at it.
    private static readonly SearchValues<char> Unseen = SearchValues.Create("\n\u00AD\u200B\u2060\uFEFF");

    /// <summary>By character; null where all of them are turned, as Latin letters are without a <c>text-orientation</c>.</summary>
    internal static bool[]? Resolve(string text, List<InlineItem> items, List<CharFlags> flags, LayoutContext context)
    {
        bool[]? upright = null;
        context.Step(text.Length);
        foreach (InlineItem item in items)
        {
            if (item.Kind != InlineItemKind.Text)
                continue;
            string orientation = item.Style.Keyword(FlowProperties.TextOrientation);
            if (orientation == "sideways")
                continue;
            bool all = orientation == "upright";
            for (int c = item.Start; c < item.End; c++)
                if (all || (GoesOn(c) ? c > 0 && upright is not null && upright[c - 1] : IsUpright(text, c)))
                    (upright ??= new bool[text.Length])[c] = true;
        }
        return upright;

        bool GoesOn(int c) => flags[c] == CharFlags.Joined || Unseen.Contains(text[c]);
    }

    /// <summary>
    /// Whether what layout itself adds to the text of a style, a hyphen or an ellipsis, stands upright in a container: both are
    /// turned unless everything is upright.
    /// </summary>
    internal static bool IsUpright(LayoutBox container, ComputedStyle style) =>
        container.Flow.IsVertical && style.Keyword(FlowProperties.TextOrientation) == "upright";

    /// <summary>Whether the middle of the letters stands on the baseline of a container's lines, and not the foot of them.</summary>
    internal static bool HasCentralBaseline(LayoutBox container) => container.Flow.IsVertical && IsCentral(container.Style);

    internal static bool IsCentral(ComputedStyle style) => style.Keyword(FlowProperties.TextOrientation) != "sideways";

    // As in Chrome, quotation marks are upright, which the tables of Unicode 16 turn, and so is a character that would stand in
    // a glyph for vertical text where its font has none.
    private static bool IsUpright(string text, int index) =>
        Utf16.Read(text, index, out _) is int codePoint
        && (
            codePoint is '\u2018' or '\u2019' or '\u201C' or '\u201D'
            || UnicodeProperties.GetVerticalOrientation(codePoint) != VerticalOrientation.Rotated
        );
}
