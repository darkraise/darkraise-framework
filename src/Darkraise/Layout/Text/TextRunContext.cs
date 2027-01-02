using Darkraise.Text.Unicode;

namespace Darkraise.Layout.Text;

/// <summary>
/// What a run of text needs to be set as in its paragraph, besides its own letters: its direction, and the characters around it
/// that its letters join, as those of Arabic do. A run without one is set from left to right on its own.
/// </summary>
/// <remarks>
/// <see cref="ITextMeasurer.MeasureRun(FontHandle, ReadOnlySpan{char}, TextRunContext, Span{float}, out FontLineMetrics)"/> takes it
/// to measure a run, and a <see cref="Painting.TextRunItem"/> brings the same one to be drawn with.
/// </remarks>
public sealed record TextRunContext
{
    // As far as the shaper looks.
    private const int MostCharacters = 5;

    /// <summary>
    /// Whether the run is set from right to left: all of it, its digits and the letters of other scripts too, with brackets
    /// mirrored. Its first character is then the rightmost one.
    /// </summary>
    public bool IsRightToLeft { get; init; }

    // Whether the letters stand upright one below the other. Only a measurer whose ShapesVertically is true is asked for such a run.
    // Such a run goes down in the order of its text, and its letters join nothing.
    internal bool IsUpright { get; init; }

    // The context of every upright run, to be measured and to be painted in.
    internal static TextRunContext Upright { get; } = new() { IsUpright = true };

    /// <summary>
    /// The characters before the run, in the order of the text: at most five, and none where nothing joins. For a run that begins
    /// with a bracket, a digit or a sign it can be a letter of the script that these have in the paragraph.
    /// </summary>
    public string Before { get; init; } = "";

    /// <summary>The characters after the run, in the order of the text: at most five, and none where nothing joins.</summary>
    public string After { get; init; } = "";

    // The context of a part of a paragraph's text; null for a run from left to right that joins nothing and has no letter that
    // would turn round without one, as those that bdo sets from left to right do. What is around the run
    // is of use only where a letter at its border joins the one beyond, whatever marks are between: for any other text it can
    // change no glyph.
    internal static TextRunContext? Of(ReadOnlySpan<char> text, int start, int length, bool isRightToLeft)
    {
        int end = start + length;
        ReadOnlySpan<char> run = text[start..end];
        ReadOnlySpan<char> before = text[..start];
        before = before[^Units(before, fromEnd: true)..];
        ReadOnlySpan<char> after = text[end..];
        after = after[..Units(after, fromEnd: false)];
        bool joinsBefore = Meet(Joins(before, fromEnd: true), Joins(run, fromEnd: false));
        bool joinsAfter = Meet(Joins(after, fromEnd: false), Joins(run, fromEnd: true));
        return isRightToLeft || joinsBefore || joinsAfter || InlineLevels.HasRightToLeft(run)
            ? new TextRunContext
            {
                IsRightToLeft = isRightToLeft,
                Before = joinsBefore ? before.ToString() : "",
                After = joinsAfter ? after.ToString() : "",
            }
            : null;
    }

    // The context of a part of a run that has this one: what is beside the part in the run belongs to it too. The parts of an
    // upright run join nothing, and a run without a context has none for its parts either.
    internal static TextRunContext? OfPart(TextRunContext? run, ReadOnlySpan<char> text, int start, int length)
    {
        int end = start + length;
        if (run is null or { IsUpright: true } || start == 0 && end == text.Length)
            return run;
        // As many units as the characters can have, so that what is before the run is reached only where it is near enough.
        const int mostUnits = 2 * MostCharacters;
        string before = string.Concat(run.Before, text[Math.Max(0, start - mostUnits)..start]);
        string after = string.Concat(text[end..Math.Min(text.Length, end + mostUnits)], run.After);
        return run with { Before = before[^Units(before, fromEnd: true)..], After = after[..Units(after, fromEnd: false)] };
    }

    // How many units the characters nearest to an end take.
    private static int Units(ReadOnlySpan<char> text, bool fromEnd)
    {
        int units = 0;
        for (int i = 0; i < MostCharacters && units < text.Length; i++)
            units += Read(text, units, fromEnd).Width;
        return units;
    }

    // A side of nothing but marks takes part, since they may stand on a letter that joins; two such sides do not.
    private static bool Meet(bool? one, bool? other) => (one ?? other ?? false) && (other ?? true);

    // Whether the letter nearest to an end, past the marks that joining goes through, is one that joins; null where there are
    // only marks.
    private static bool? Joins(ReadOnlySpan<char> text, bool fromEnd)
    {
        for (int i = 0, at = 0; i < MostCharacters && at < text.Length; i++)
        {
            (int codePoint, int width) = Read(text, at, fromEnd);
            if (!UnicodeProperties.IsTransparentToJoining(codePoint))
                return UnicodeProperties.MayJoin(codePoint);
            at += width;
        }
        return text.IsEmpty ? false : null;
    }

    // The character so many units from an end of the text.
    private static (int CodePoint, int Width) Read(ReadOnlySpan<char> text, int at, bool fromEnd)
    {
        int first = fromEnd ? text.Length - 1 - at : at;
        int width = 1;
        if (fromEnd && first > 0 && char.IsSurrogatePair(text[first - 1], text[first]))
            (first, width) = (first - 1, 2);
        else if (!fromEnd && first + 1 < text.Length && char.IsSurrogatePair(text[first], text[first + 1]))
            width = 2;
        return (width == 2 ? char.ConvertToUtf32(text[first], text[first + 1]) : text[first], width);
    }
}
