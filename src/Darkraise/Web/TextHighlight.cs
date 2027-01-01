using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>A part of a run, in units of its text, with the colour under it and that of its letters.</summary>
internal readonly record struct HighlightPart(int From, int To, DisplayColor Background, DisplayColor Color);

/// <summary>Draws a run with parts of it highlighted.</summary>
internal static class TextHighlight
{
    private const float Far = 100_000;

    // The parts are in order and do not overlap.
    internal static IReadOnlyList<DisplayItem> Draw(TextRunItem run, HtmlElement element, IReadOnlyList<HighlightPart> parts)
    {
        var places = RunPlaces.Of(run);
        // Along the run, from its beginning.
        var edges = new float[parts.Count * 2];
        int at = 0;
        float x = run.X;
        // Where each part begins and ends, in one pass over the run.
        foreach ((int start, float? width) in TextSelection.Widths(run.Text.AsMemory(), run.Advances, 0))
        {
            while (at < edges.Length && UnitOf(at) <= start)
                edges[at++] = x;
            x += width ?? 0;
        }
        while (at < edges.Length)
            edges[at++] = x;

        var drawn = new List<DisplayItem>();
        bool isRecoloured = false;
        for (int i = 0; i < parts.Count; i++)
        {
            (float from, float to) = places.Across(edges[2 * i], edges[2 * i + 1]);
            drawn.Add(
                new FillItem(
                    element,
                    new DisplayRect(from, run.LineTop, to - from, run.LineBottom - run.LineTop),
                    default,
                    parts[i].Background
                )
            );
            isRecoloured |= parts[i].Color != run.Color;
        }
        if (!isRecoloured)
        {
            drawn.Add(run);
            return drawn;
        }
        // An edge of the highlight can cut a glyph, and letters take their shapes from those beside them: the whole run is
        // drawn on both sides of an edge and cut off there.
        float left = edges[0] - Far;
        for (int i = 0; i < parts.Count; i++)
        {
            (float from, float to) = (edges[2 * i], edges[2 * i + 1]);
            if (parts[i].From > 0 && from > left)
                AddPart(run, left, from);
            bool isLast = parts[i].To >= run.Text.Length;
            AddPart(run.WithColor(parts[i].Color), parts[i].From > 0 ? from : left, isLast ? to + Far : to);
            left = to;
            if (i == parts.Count - 1 && !isLast)
                AddPart(run, to, to + Far);
        }
        return drawn;

        int UnitOf(int edge) => edge % 2 == 0 ? parts[edge / 2].From : parts[edge / 2].To;

        void AddPart(TextRunItem shown, float start, float end)
        {
            (start, end) = places.Across(start, end);
            var clip = new DisplayRect(start, run.LineTop - Far, end - start, 2 * Far);
            drawn.Add(new PushClipItem(element, clip, default));
            drawn.Add(shown);
            drawn.Add(PopItem.Instance);
        }
    }
}
