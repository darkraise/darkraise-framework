using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>
/// The units of a run to highlight, what is drawn under them and the colour of their text, with the shadows it has instead
/// of its own and the lines it has besides.
/// </summary>
internal readonly record struct HighlightPart(int From, int To, DisplayColor Background, DisplayColor Color)
{
    internal IReadOnlyList<TextShadow>? Shadows { get; init; }

    internal IReadOnlyList<ComputedStyle>? Lines { get; init; }
}

/// <summary>Draws a run with parts of it highlighted.</summary>
internal static class TextHighlight
{
    private const float Far = 100_000;
    internal const int LongRun = 512;
    private const int Beside = 32;

    // The parts are in order and do not overlap. The font is for their lines, and the side the one these have beside vertical text.
    internal static IReadOnlyList<DisplayItem> Draw(
        TextRunItem run,
        HtmlElement element,
        IReadOnlyList<HighlightPart> parts,
        FontInfo? font = null,
        LineSide? side = null
    )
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

        float[]? starts = null;
        var drawn = new List<DisplayItem>();
        bool isRecoloured = false;
        for (int i = 0; i < parts.Count; i++)
        {
            (float from, float to) = places.Across(edges[2 * i], edges[2 * i + 1]);
            if (!parts[i].Background.IsTransparent)
                drawn.Add(
                    new FillItem(
                        element,
                        new DisplayRect(from, run.LineTop, to - from, run.LineBottom - run.LineTop),
                        default,
                        parts[i].Background
                    )
                );
            isRecoloured |= parts[i].Color != run.Color || parts[i].Shadows is not null;
        }
        AddLines(under: true);
        if (isRecoloured)
            AddRecoloured();
        else
            drawn.Add(run);
        AddLines(under: false);
        return drawn;

        int UnitOf(int edge) => edge % 2 == 0 ? parts[edge / 2].From : parts[edge / 2].To;

        // An edge of the highlight can cut a glyph, and letters take their shapes from those beside them: the whole run is
        // drawn on both sides of an edge and cut off there, or what stands near in a long one.
        void AddRecoloured()
        {
            float left = edges[0] - Far;
            for (int i = 0; i < parts.Count; i++)
            {
                (float from, float to) = (edges[2 * i], edges[2 * i + 1]);
                if (parts[i].From > 0 && from > left)
                    AddPart(Around(i == 0 ? 0 : parts[i - 1].To, parts[i].From), left, from);
                bool isLast = parts[i].To >= run.Text.Length;
                AddPart(
                    Around(parts[i].From, parts[i].To).With(parts[i].Color, parts[i].Shadows),
                    parts[i].From > 0 ? from : left,
                    isLast ? to + Far : to
                );
                left = to;
                if (i == parts.Count - 1 && !isLast)
                    AddPart(Around(parts[i].To, run.Text.Length), to, to + Far);
            }
        }

        TextRunItem Around(int from, int to)
        {
            if (run.Text.Length <= LongRun)
                return run;
            starts ??= Starts();
            int first = TextSelection.CharacterStart(run.Text, Math.Max(0, from - Beside));
            int last = TextSelection.CharacterStart(run.Text, Math.Min(run.Text.Length, to + Beside));
            return run.Part(first, last, places.Across(starts[first], starts[last]).Left);
        }

        // Where each unit of the run stands, along it from its beginning, and where the last one ends.
        float[] Starts()
        {
            var all = new float[run.Text.Length + 1];
            all[0] = run.X;
            for (int i = 0; i < run.Text.Length; i++)
                all[i + 1] = all[i] + run.Advances[i];
            return all;
        }

        // The letters that a line under a part leaves out, as the run around the part has them.
        TextRunItem? InkAt(HighlightPart part, ComputedStyle line)
        {
            if (run.Context is { IsUpright: true })
                return null;
            TextRunItem near = Around(part.From, part.To);
            return DisplayListBuilder.InkOf(near, near.Advances as float[] ?? [.. near.Advances], line);
        }

        void AddPart(TextRunItem shown, float start, float end)
        {
            (start, end) = places.Across(start, end);
            var clip = new DisplayRect(start, run.LineTop - Far, end - start, 2 * Far);
            drawn.Add(new PushClipItem(element, clip, default));
            drawn.Add(shown);
            drawn.Add(PopItem.Instance);
        }

        void AddLines(bool under)
        {
            if (font is null)
                return;
            for (int i = 0; i < parts.Count; i++)
            {
                (float from, float to) = places.Across(edges[2 * i], edges[2 * i + 1]);
                foreach (ComputedStyle line in parts[i].Lines ?? [])
                    drawn.AddRange(
                        DisplayListBuilder.Decorations(
                            element,
                            [line],
                            parts[i].Shadows ?? run.Shadows,
                            font.Value,
                            from,
                            run.Baseline,
                            to - from,
                            under ? InkAt(parts[i], line) : null,
                            side,
                            over: under
                        )
                    );
            }
        }
    }
}
