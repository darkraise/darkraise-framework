using Darkraise.Layout.Text;

namespace Darkraise.Win32UI.Graphics.Direct2D;

// A run of text in the string that DirectWrite is given for it. A text layout takes no bidi level, but its bidi analysis obeys
// the override codes in the text (dwrite.h: IDWriteTextAnalysisSink::SetBidiLevel), and it joins letters over the run's ends
// when what is beside the run is there. A reading direction would not do: digits and letters would still be resolved by their
// own direction, and the line would end at the far edge of a box without bounds.
internal readonly record struct DirectedText
{
    // Has no width and, as a format character, lets letters join through it.
    private const char Nothing = '\u200B';
    private const string Joiner = "\u200D";
    private const char LeftToRightOverride = '\u202D';
    private const char RightToLeftOverride = '\u202E';

    private readonly char _override;
    private readonly string _before;
    private readonly string _run;
    private readonly string _after;

    private DirectedText(char direction, string before, string run, string after)
    {
        (_override, _before, _run, _after) = (direction, before, run, after);
        Text = string.Concat([direction], before, run, after);
    }

    internal string Text { get; }

    // Where the run stands in the text.
    internal int Start => 1 + _before.Length;

    internal int Length => _run.Length;

    private int End => Start + Length;

    internal static DirectedText Of(ReadOnlySpan<char> run, TextRunContext context) =>
        new(
            context.IsRightToLeft ? RightToLeftOverride : LeftToRightOverride,
            Plain(context.Before),
            Plain(run),
            Plain(context.After)
        );

    // The same characters, unit for unit, without those that would end the line or the override.
    internal static string Plain(ReadOnlySpan<char> text)
    {
        char[] plain = text.ToArray();
        for (int i = 0; i < plain.Length; i++)
        {
            char c = plain[i];
            if (char.IsHighSurrogate(c) && i + 1 < plain.Length && char.IsLowSurrogate(plain[i + 1]))
                i++;
            else if (char.IsSurrogate(c))
                plain[i] = '\uFFFD';
            else if (
                char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')
            )
                plain[i] = Nothing;
        }
        return new string(plain);
    }

    // The text to set instead when glyphs of the run stand for what is beside it too, as the one of a lam and an alef does: with a
    // joiner there, the run's letter keeps the form that joins and has a glyph of its own. Null when there is none of it, which is
    // so at the latest when both sides have a joiner.
    internal DirectedText? Separated(ReadOnlySpan<bool> startsCluster)
    {
        bool before = _before.Length > 0 && _before != Joiner && !startsCluster[Start];
        bool after = _after.Length > 0 && _after != Joiner && !startsCluster[End];
        return before || after ? new DirectedText(_override, before ? Joiner : _before, _run, after ? Joiner : _after) : null;
    }

    // The caret offsets of the run from the clusters of the whole text, which are in the order of the text whatever the
    // direction: every unit of a cluster gets the cluster's start.
    internal void WriteCarets(ReadOnlySpan<DWRITE_CLUSTER_METRICS> clusters, Span<float> caretOffsets)
    {
        caretOffsets[..(Length + 1)].Clear();
        float x = 0;
        int position = 0;
        foreach (DWRITE_CLUSTER_METRICS cluster in clusters)
        {
            int end = position + cluster.Length;
            if (end > Start && position < End)
            {
                caretOffsets[Math.Max(0, position - Start)..Math.Min(Length, end - Start)].Fill(x);
                x += cluster.Width;
            }
            position = end;
        }
        if (position < End)
            caretOffsets[Math.Max(0, position - Start)..Length].Fill(x);
        caretOffsets[Length] = x;
    }

    internal static bool[] ClusterStarts(ReadOnlySpan<DWRITE_CLUSTER_METRICS> clusters, int length)
    {
        bool[] starts = new bool[length];
        int position = 0;
        foreach (DWRITE_CLUSTER_METRICS cluster in clusters)
        {
            if (position >= length)
                break;
            starts[position] = true;
            position += cluster.Length;
        }
        return starts;
    }

    internal static bool[] ClusterStarts(IEnumerable<GlyphRunData> runs, int length)
    {
        bool[] starts = new bool[length];
        foreach (GlyphRunData run in runs)
            for (int i = 0; i < run.ClusterMap.Length; i++)
                starts[run.TextStart + i] |= i == 0 || run.ClusterMap[i] != run.ClusterMap[i - 1];
        return starts;
    }
}
