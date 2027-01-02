using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Controls.Web;

// One shaped piece of a run and where its left edge is from the run's.
internal readonly record struct TextPiece(ShapedText Text, float Offset)
{
    // From the start of the run's baseline.
    internal void WriteOutline(IGlyphOutlineSink sink)
    {
        var moved = new MovedOutline(sink, Offset);
        foreach (var batch in Text.DrawBatches)
            batch.WriteOutline(Text, moved);
    }

    // The widest piece the shaper takes is about twice this; no more of a line can show.
    private const float MaxWidth = 8_000_000;

    // Shapes a run in pieces of at most ShapedText.MaximumTextLength units, split between clusters: one cluster per
    // Unicode scalar (the shaper merges them into its own), characters it refuses drawn as spaces (controls and line
    // separators) or U+FFFD (a lone surrogate), and a negative advance (negative letter spacing) carried into the next.
    // In a run with a context the refused characters are those it was measured with, and a run from right to left has its first
    // piece at its right end.
    internal static TextPiece[] Shape(
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        Func<string, TextCluster[], TextRunContext?, ShapedText> shape
    )
    {
        char[] chars = (context is null ? text : DirectedText.Plain(text)).ToCharArray();
        var clusters = new List<TextCluster>(chars.Length);
        float carry = 0;
        for (int i = 0; i < chars.Length; )
        {
            int length = 1;
            char c = chars[i];
            if (char.IsHighSurrogate(c) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                length = 2;
            else if (char.IsSurrogate(c))
                chars[i] = '\uFFFD';
            else if (char.IsControl(c) || c is '\u2028' or '\u2029')
                chars[i] = ' ';
            float advance = advances[i] + (length == 2 ? advances[i + 1] : 0) + carry;
            if (!float.IsFinite(advance))
                advance = 0;
            carry = Math.Min(advance, 0);
            clusters.Add(new TextCluster(i, length, Math.Clamp(advance, 0, MaxWidth)) { KeepsShape = true });
            i += length;
        }
        float end = carry;
        if (context is { IsRightToLeft: true })
            foreach (TextCluster cluster in clusters)
                end += cluster.Advance;
        var chunks = new List<TextPiece>();
        int first = 0;
        float offset = 0;
        while (first < clusters.Count)
        {
            int start = clusters[first].Utf16Start;
            int last = first;
            float width = 0;
            while (
                last < clusters.Count
                && clusters[last].Utf16Start + clusters[last].Utf16Length - start <= ShapedText.MaximumTextLength
                && (last == first || width + clusters[last].Advance <= MaxWidth)
            )
            {
                width += clusters[last].Advance;
                last++;
            }
            var piece = new TextCluster[last - first];
            for (int k = first; k < last; k++)
                piece[k - first] = clusters[k] with { Utf16Start = clusters[k].Utf16Start - start };
            int units = clusters[last - 1].Utf16Start + clusters[last - 1].Utf16Length - start;
            float left = context is { IsRightToLeft: true } ? end - (offset + width) : offset;
            chunks.Add(new TextPiece(shape(new string(chars, start, units), piece, Around(chars, start, units, context)), left));
            offset += width;
            first = last;
        }
        return [.. chunks];
    }

    // As far as a shaper looks for a letter to join, past the marks between.
    private const int MostAround = 5;

    // The context of a piece: at a border within the run, the run itself goes on.
    private static TextRunContext? Around(char[] run, int start, int length, TextRunContext? context)
    {
        int end = start + length;
        if (context is null || (start == 0 && end == run.Length))
            return context;
        return context with
        {
            Before = start == 0 ? context.Before : new string(run, Math.Max(0, start - MostAround), Math.Min(start, MostAround)),
            After = end == run.Length ? context.After : new string(run, end, Math.Min(run.Length - end, MostAround)),
        };
    }
}
