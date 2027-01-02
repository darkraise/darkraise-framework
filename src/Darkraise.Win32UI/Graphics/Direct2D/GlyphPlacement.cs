namespace Darkraise.Win32UI.Graphics.Direct2D;

internal readonly record struct GlyphPlacement(
    int RunIndex,
    int GlyphStart,
    int GlyphCount,
    int TextStart,
    float BaselineX,
    float NaturalLeft,
    float DestinationX,
    float Advance,
    float ScaleX
)
{
    // The caller draws the glyphs at their own width, so an advance of nothing does not mean that there is nothing to draw.
    internal bool KeepsShape { get; init; }

    internal bool IsHidden => Advance == 0 && !KeepsShape;

    private readonly record struct Fragment(
        int Run,
        int Start,
        int Count,
        int FirstCluster,
        int LastCluster,
        float Baseline,
        float Left,
        float Right
    );

    // isRightToLeft: the first cluster stands at the right, and the runs have their glyphs in the order they are seen.
    internal static GlyphPlacement[] Build(
        IReadOnlyList<GlyphRunData> runs,
        ReadOnlySpan<TextCluster> clusters,
        int textLength,
        bool isRightToLeft = false
    )
    {
        var owners = new int[textLength];
        var parent = new int[clusters.Length];
        var positions = new float[clusters.Length + 1];
        for (int i = 0; i < clusters.Length; i++)
        {
            parent[i] = i;
            owners.AsSpan(clusters[i].Utf16Start, clusters[i].Utf16Length).Fill(i);
            if (!isRightToLeft)
                positions[i + 1] = positions[i] + clusters[i].Advance;
        }
        // The right edge of each cluster, from the left end of the last one.
        for (int i = clusters.Length - 1; isRightToLeft && i >= 0; i--)
            positions[i] = positions[i + 1] + clusters[i].Advance;
        int Root(int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }
            return index;
        }
        var fragments = new List<Fragment>();
        for (int r = 0; r < runs.Count; r++)
        {
            var run = runs[r];
            int firstFragment = fragments.Count;
            var starts = run.ClusterMap.Distinct().Order().ToArray();
            var ends = new int[run.Indices.Length];
            for (int s = 0; s < starts.Length; s++)
            {
                if (starts[s] >= run.Indices.Length)
                    throw new InvalidOperationException("Glyph cluster index is out of range.");
                ends[starts[s]] = s + 1 < starts.Length ? starts[s + 1] : run.Indices.Length;
            }
            var offsets = new float[run.Advances.Length + 1];
            for (int g = 0; g < run.Advances.Length; g++)
            {
                if (!float.IsFinite(run.Advances[g]) || run.Advances[g] < 0)
                    throw new InvalidOperationException("Invalid native glyph advance.");
                offsets[g + 1] = offsets[g] + run.Advances[g];
            }
            for (int t = 0; t < run.ClusterMap.Length; )
            {
                int start = t,
                    glyph = run.ClusterMap[t++];
                while (t < run.ClusterMap.Length && run.ClusterMap[t] == glyph)
                    t++;
                int first = owners[run.TextStart + start],
                    last = owners[run.TextStart + t - 1];
                for (int c = first + 1; c <= last; c++)
                    parent[Root(c)] = Root(first);
                bool rtl = (run.BidiLevel & 1) != 0;
                float baseline = run.X + (rtl ? -offsets[glyph] : offsets[glyph]);
                float width = offsets[ends[glyph]] - offsets[glyph];
                float left = rtl ? baseline - width : baseline;
                fragments.Add(new(r, glyph, ends[glyph] - glyph, first, last, baseline, left, left + width));
            }
            // Side by side in the order they are seen, so that one call can draw them.
            if (isRightToLeft)
                fragments.Reverse(firstFragment, fragments.Count - firstFragment);
        }
        var lefts = new float[clusters.Length];
        var rights = new float[clusters.Length];
        var lasts = new int[clusters.Length];
        Array.Fill(lefts, float.PositiveInfinity);
        Array.Fill(rights, float.NegativeInfinity);
        for (int c = 0; c < clusters.Length; c++)
            lasts[Root(c)] = c;
        foreach (var fragment in fragments)
        {
            int root = Root(fragment.FirstCluster);
            lefts[root] = Math.Min(lefts[root], fragment.Left);
            rights[root] = Math.Max(rights[root], fragment.Right);
        }
        var result = new GlyphPlacement[fragments.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var fragment = fragments[i];
            int root = Root(fragment.FirstCluster);
            float destination = isRightToLeft ? positions[lasts[root] + 1] : positions[root];
            float advance = (isRightToLeft ? positions[root] : positions[lasts[root] + 1]) - destination;
            float natural = rights[root] - lefts[root];
            result[i] = new(
                fragment.Run,
                fragment.Start,
                fragment.Count,
                clusters[root].Utf16Start,
                fragment.Baseline,
                lefts[root],
                destination,
                advance,
                natural > 0 && !clusters[root].KeepsShape ? advance / natural : 1
            )
            {
                KeepsShape = clusters[root].KeepsShape,
            };
        }
        return result;
    }
}
