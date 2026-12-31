using Darkraise.Css.Values;

namespace Darkraise.Css;

/// <summary>
/// Which way the lines and the blocks of an element run (CSS Writing Modes 4 §2): its used <c>direction</c>, in one byte. The
/// default value is the flow of a page from left to right.
/// </summary>
internal readonly record struct StyleFlow
{
    // Bit 0: right to left. Bits 1 and 2 are for the writing mode, 0 being horizontal.
    private const byte RightToLeftBit = 1;

    private readonly byte _bits;

    internal StyleFlow(bool isRightToLeft) => _bits = isRightToLeft ? RightToLeftBit : (byte)0;

    /// <summary>Lines from right to left, one below the other.</summary>
    internal static StyleFlow RightToLeft => new(isRightToLeft: true);

    /// <summary>Whether the flow is that of a page from left to right, which today's code lays out without asking for it.</summary>
    internal bool IsDefault => _bits == 0;

    /// <summary>Whether lines begin at the right.</summary>
    internal bool IsRightToLeft => (_bits & RightToLeftBit) != 0;

    /// <summary>How many flows there are, and the place of this one in a table of them: that of the default flow is 0.</summary>
    internal const int Count = 2;

    internal int Index => _bits;
}

/// <summary>The properties that decide the flow of an element or the order of its text: no animation changes them.</summary>
internal static class FlowProperties
{
    internal static readonly CssProperty Direction = CssProperties.Find("direction")!;
    internal static readonly CssProperty UnicodeBidi = CssProperties.Find("unicode-bidi")!;

    internal static bool Contains(CssProperty property) => property == Direction || property == UnicodeBidi;

    /// <summary>Whether the property decides which sides the logical properties of the same element are.</summary>
    internal static bool SetsFlow(CssProperty property) => property == Direction;
}
