using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout;

// The sides of a character on which a line that is spread out gives room.
[Flags]
internal enum CharacterRooms : byte
{
    None = 0,
    Before = 1,
    Behind = 2,
}

/// <summary>
/// A part of a ruby element: the characters of its base, which stand on the line, and the annotation beside them (CSS Ruby 1 §2).
/// The wider of the two gives the width, and the other is spread over it.
/// </summary>
internal sealed class RubyPair(LayoutBox annotation, ComputedStyle style, int firstItem, int endItem, int start, int end)
{
    // Chrome keeps a pair on one line unless its base or its annotation has more characters than this.
    private const int MostOfWholeBase = 4;
    private const int MostOfWholeAnnotation = 8;

    internal LayoutBox Annotation { get; } = annotation;

    internal ComputedStyle Style { get; } = style;

    // The items between which the base has its characters.
    internal int FirstItem { get; } = firstItem;

    internal int EndItem { get; } = endItem;

    internal int Start { get; } = start;

    internal int End { get; } = end;

    // Behind the last character of the base that a line shows at its end.
    internal int ShownEnd { get; private set; } = end;

    internal bool IsUnder { get; } = style.Keyword(BoxStyles.RubyPosition).EndsWith("under", StringComparison.Ordinal);

    // The width of the annotation on one line, its own edges included.
    internal float AnnotationWidth { get; private set; }

    // How far the annotation may reach over the text in front of the base and behind it.
    internal float RoomBefore { get; private set; }

    internal float RoomBehind { get; private set; }

    internal bool IsWhole { get; private set; }

    /// <summary>How the two share a width.</summary>
    /// <param name="Base">The width of the base alone.</param>
    /// <param name="Before">The room the annotation has in front of the first character of the base, and behind the last one.</param>
    /// <param name="Behind">The room behind the last character of the base.</param>
    /// <param name="OverBefore">How much of that lies over the text in front.</param>
    /// <param name="OverBehind">How much of it lies over the text behind.</param>
    internal readonly record struct Fit(float Base, float Before, float Behind, float OverBefore, float OverBehind)
    {
        internal required RubyPair Pair { get; init; }

        // Whether the base is spread under a wider annotation.
        internal bool IsSpread { get; init; }

        internal bool HasItem(int item) => item >= Pair.FirstItem && item < Pair.EndItem;
    }

    // Measures the pair in finished content; the advances are those of the texts alone.
    internal void Measure(InlineContent content, int[] pairOf, LayoutContext context)
    {
        while (
            ShownEnd > Start + 1
            && content.Flags[ShownEnd - 1] is var flags
            && (
                flags == CharFlags.ForcedBreak
                || flags != CharFlags.IdeographicSpace
                    && InlineLayout.Hangs(flags, content.Items[content.ItemOf[ShownEnd - 1]].Style)
            )
        )
            ShownEnd--;
        context.Step(End - ShownEnd);
        int length = 0;
        if (HasLines)
        {
            InlineContent own = InlineLayout.ContentOf(Annotation, context);
            length = own.Text.Length;
            AnnotationWidth = InlineLayout.RoundedUp(
                InlineLayout.WidthOf(own, 0, own.Events.Length - 1, context) + EdgesOf(Annotation.Style)
            );
        }
        else
            AnnotationWidth = BlockLayout.Intrinsic(Annotation, context).Max;
        IsWhole = End - Start <= MostOfWholeBase && length <= MostOfWholeAnnotation || !HasLines;
        // Chrome halves a whole number of device pixels to a whole number.
        FontInfo font = context.FontOf(Annotation.Style);
        float most = MathF.Floor(MathF.Floor(font.Size * font.DevicePixelRatio + 0.5f) / 2) / font.DevicePixelRatio;
        float size = context.FontOf(Style).Size;
        (RoomBefore, RoomBehind) = (Over(Start - 1, -1), Over(End, 1));

        // Half of what the text beside the base takes at most, and nothing over larger letters, as Chrome has it: the edges of
        // boxes between them do not count.
        float Over(int c, int step)
        {
            if (c < 0 || c >= content.Text.Length || pairOf[c] >= 0)
                return 0;
            int item = content.ItemOf[c];
            InlineItem text = content.Items[item];
            if (text.Kind != InlineItemKind.Text || context.FontOf(text.Style).Size > size)
                return 0;
            float taken = 0;
            for (; c >= text.Start && c < text.End && taken < 2 * most; c += step)
                taken += content.RawAdvance[c];
            return Math.Min(most, taken / 2);
        }
    }

    // Whether the annotation is text on lines of its own, and no block with boxes in it.
    internal bool HasLines =>
        Annotation is { HoldsFloats: false } && (Annotation.ChildrenInline || Annotation.Children.Count == 0);

    private static float EdgesOf(ComputedStyle style) =>
        style.BorderWidths().Horizontal
        + style.PaddingEdges(null).Horizontal
        + (style.Margin(1, null) ?? 0)
        + (style.Margin(3, null) ?? 0);

    // The edges of the boxes that start and end among some of the characters.
    private float EdgesWithin(InlineContent content, int from, int to)
    {
        float edges = 0;
        int first = content.ItemOf[from];
        while (first > FirstItem && content.Items[first - 1].Start == from)
            first--;
        for (int i = first; i < EndItem && content.Items[i].Start <= to; i++)
        {
            InlineItem item = content.Items[i];
            if (
                item.Kind == InlineItemKind.Open && item.Start >= from && item.Start < to
                || item.Kind == InlineItemKind.Close && item.Start > from && item.Start <= to
            )
                edges += InlineLayout.EdgeOf(item);
        }
        return edges;
    }

    // The edges of the boxes that start in front of the first character.
    internal float EdgesBefore(InlineContent content)
    {
        float edges = 0;
        for (int i = FirstItem; i < EndItem && content.Items[i].Start == Start; i++)
            if (content.Items[i].Kind == InlineItemKind.Open)
                edges += InlineLayout.EdgeOf(content.Items[i]);
        return edges;
    }

    /// <summary>
    /// Spreads a part of the base under an annotation that is wider: adds to the advances of its characters, and to what is left free
    /// in front of them.
    /// </summary>
    internal Fit Spread(
        InlineContent content,
        int from,
        int to,
        float annotation,
        (bool Before, bool Behind) hasText,
        float[] advance,
        float[] lead,
        CharacterRooms[] rooms
    )
    {
        float width = EdgesWithin(content, from, to);
        for (int c = from; c < to; c++)
            width += advance[c] + lead[c];
        float excess = annotation - width;
        if (annotation <= InlineLayout.RoundedUp(width))
            return new Fit(width, 0, 0, 0, 0) { Pair = this };
        int places = Ideographs.FindRooms(content, from, to - 1, rooms);
        (float before, float between, float behind) = Share(Style, excess, places);
        for (int c = from; c < to; c++)
        {
            if (rooms[c].HasFlag(CharacterRooms.Before))
                lead[c] += between;
            if (rooms[c].HasFlag(CharacterRooms.Behind))
                advance[c] += between;
        }
        int last = to - 1;
        while (last > from && content.Flags[last] == CharFlags.Joined)
            last--;
        float overBefore = hasText.Before ? Math.Min(before, RoomBefore) : 0;
        float overBehind = hasText.Behind ? Math.Min(behind, RoomBehind) : 0;
        lead[from] += before - overBefore;
        advance[last] += behind - overBehind;
        return new Fit(width, before, behind, overBefore, overBehind) { Pair = this, IsSpread = true };
    }

    /// <summary>What ruby-align gives of a free width in front of a text, at each place in it and behind it.</summary>
    /// <param name="style">The style with the alignment.</param>
    /// <param name="free">The width to share.</param>
    /// <param name="places">The places in the text that take room.</param>
    /// <param name="most">The most that either end takes where there are places.</param>
    internal static (float Before, float Between, float Behind) Share(
        ComputedStyle style,
        float free,
        int places,
        float most = float.PositiveInfinity
    )
    {
        string align = style.Keyword(BoxStyles.RubyAlign);
        if (align == "start")
            return (0, 0, free);
        if (places == 0 || align == "center")
            return (free / 2, 0, free / 2);
        if (align == "space-between")
            return (0, free / places, 0);
        float end = Math.Min(most, free / (places + 1) / 2);
        return (end, (free - 2 * end) / places, end);
    }
}
