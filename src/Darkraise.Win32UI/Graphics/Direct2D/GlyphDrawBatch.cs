namespace Darkraise.Win32UI.Graphics.Direct2D;

using Darkraise.Text.Fonts;

internal readonly record struct GlyphDrawBatch(int PlacementIndex, int GlyphCount, float[]? Advances)
{
    internal void WriteOutline(ShapedText text, IGlyphOutlineSink sink) => GlyphOutlines.Write(text, this, sink);

    // strokes, when given, tells by text index which characters the caller strokes: a batch never mixes the two.
    internal static GlyphDrawBatch[] Build(
        IReadOnlyList<GlyphRunData> runs,
        ReadOnlySpan<GlyphPlacement> placements,
        Func<int, bool>? strokes = null
    )
    {
        var batches = new List<GlyphDrawBatch>(placements.Length);
        for (int first = 0; first < placements.Length; )
        {
            var start = placements[first];
            var run = runs[start.RunIndex];
            int end = first + 1;
            if (!run.HasColorGlyphs && (run.BidiLevel & 1) == 0 && start.Advance > 0 && start.ScaleX > 0)
            {
                bool stroked = strokes?.Invoke(start.TextStart) ?? false;
                while (
                    end < placements.Length
                    && CanJoin(run, placements[end - 1], placements[end])
                    && (strokes is null || strokes(placements[end].TextStart) == stroked)
                )
                    end++;
            }
            if (end == first + 1)
                batches.Add(new(first, start.GlyphCount, null));
            else
            {
                var last = placements[end - 1];
                int count = last.GlyphStart + last.GlyphCount - start.GlyphStart;
                var advances = run.Advances.AsSpan(start.GlyphStart, count).ToArray();
                for (int index = first + 1; index < end; index++)
                {
                    var previous = placements[index - 1];
                    advances[previous.GlyphStart + previous.GlyphCount - 1 - start.GlyphStart] = BoundaryAdvance(
                        run,
                        previous,
                        placements[index]
                    );
                }
                batches.Add(new(first, count, advances));
            }
            first = end;
        }
        return batches.ToArray();
    }

    private static bool CanJoin(GlyphRunData run, GlyphPlacement previous, GlyphPlacement next)
    {
        if (
            previous.RunIndex != next.RunIndex
            || previous.GlyphStart + previous.GlyphCount != next.GlyphStart
            || previous.ScaleX != next.ScaleX
            || next.Advance <= 0
            || next.DestinationX < previous.DestinationX + previous.Advance
        )
            return false;
        float advance = BoundaryAdvance(run, previous, next);
        return float.IsFinite(advance) && advance >= 0;
    }

    private static float BoundaryAdvance(GlyphRunData run, GlyphPlacement previous, GlyphPlacement next)
    {
        double distance =
            ((double)next.DestinationX - previous.DestinationX) / previous.ScaleX
            + ((double)next.BaselineX - next.NaturalLeft)
            - ((double)previous.BaselineX - previous.NaturalLeft);
        for (int glyph = previous.GlyphStart; glyph < previous.GlyphStart + previous.GlyphCount - 1; glyph++)
            distance -= run.Advances[glyph];
        return (float)distance;
    }
}
