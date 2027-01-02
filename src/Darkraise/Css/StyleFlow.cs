using Darkraise.Css.Values;

namespace Darkraise.Css;

/// <summary>How the lines of an element lie (CSS Writing Modes 4 §3.2): across the page, or down it with the next line on the left or the right.</summary>
internal enum WritingMode : byte
{
    Horizontal,
    VerticalRl,
    VerticalLr,
}

/// <summary>
/// Which way the lines and the blocks of an element run (CSS Writing Modes 4 §2): its used <c>direction</c> and its
/// <c>writing-mode</c>, in one byte. The default value is the flow of a page from left to right.
/// </summary>
internal readonly record struct StyleFlow
{
    // Bit 0: right to left, in a vertical flow from the bottom up. Bits 1 and 2: the WritingMode.
    private const byte RightToLeftBit = 1;
    private const int ModeShift = 1;

    private readonly byte _bits;

    internal StyleFlow(bool isRightToLeft, WritingMode mode = WritingMode.Horizontal) =>
        _bits = (byte)((isRightToLeft ? RightToLeftBit : 0) | (int)mode << ModeShift);

    /// <summary>Lines from right to left, one below the other.</summary>
    internal static StyleFlow RightToLeft => new(isRightToLeft: true);

    /// <summary>Whether the flow is that of a page from left to right, which today's code lays out without asking for it.</summary>
    internal bool IsDefault => _bits == 0;

    /// <summary>Whether lines begin at the right; in a vertical flow at the bottom.</summary>
    internal bool IsRightToLeft => (_bits & RightToLeftBit) != 0;

    internal WritingMode Mode => (WritingMode)(_bits >> ModeShift);

    internal bool IsVertical => _bits >> ModeShift != 0;

    /// <summary>Whether, of the left and the right side of the page, the right one is where lines or blocks begin.</summary>
    internal bool StartsAtRight => IsVertical ? Mode == WritingMode.VerticalRl : IsRightToLeft;

    /// <summary>Whether, of the top and the bottom of the page, the bottom is where lines or blocks begin.</summary>
    internal bool StartsAtBottom => IsVertical && IsRightToLeft;

    /// <summary>The flow with its lines lying another way.</summary>
    internal StyleFlow With(WritingMode mode) => new(IsRightToLeft, mode);

    /// <summary>How many flows there are, and the place of this one in a table of them: that of the default flow is 0.</summary>
    internal const int Count = 6;

    internal int Index => _bits;

    /// <summary>Every flow, each at its <see cref="Index"/>.</summary>
    internal static readonly StyleFlow[] All =
    [
        default,
        RightToLeft,
        new(false, WritingMode.VerticalRl),
        new(true, WritingMode.VerticalRl),
        new(false, WritingMode.VerticalLr),
        new(true, WritingMode.VerticalLr),
    ];
}

/// <summary>The properties that decide the flow of an element or the order of its text: no animation changes them.</summary>
internal static class FlowProperties
{
    internal static readonly CssProperty Direction = CssProperties.Find("direction")!;
    internal static readonly CssProperty UnicodeBidi = CssProperties.Find("unicode-bidi")!;
    internal static readonly CssProperty WritingMode = CssProperties.Find("writing-mode")!;
    internal static readonly CssProperty TextOrientation = CssProperties.Find("text-orientation")!;

    internal static readonly CssProperty Display = CssProperties.Find("display")!;

    internal static bool Contains(CssProperty property) =>
        property == Direction || property == UnicodeBidi || property == WritingMode;

    /// <summary>Whether the property decides which sides the logical properties of the same element are.</summary>
    internal static bool SetsFlow(CssProperty property) => property == Direction || property == WritingMode;

    /// <summary>The mode a computed or cascaded value of <c>writing-mode</c> is.</summary>
    internal static WritingMode ModeOf(CssValue? value) =>
        value switch
        {
            CssKeyword { Name: "vertical-rl" } => Css.WritingMode.VerticalRl,
            CssKeyword { Name: "vertical-lr" } => Css.WritingMode.VerticalLr,
            _ => Css.WritingMode.Horizontal,
        };

    internal static CssKeyword KeywordOf(WritingMode mode) =>
        CssKeyword.Of(
            mode switch
            {
                Css.WritingMode.VerticalRl => "vertical-rl",
                Css.WritingMode.VerticalLr => "vertical-lr",
                _ => "horizontal-tb",
            }
        );

    /// <summary>
    /// Whether an element of the display lays what it holds out horizontally whatever its <c>writing-mode</c> says, which is
    /// then computed to <c>horizontal-tb</c>: flex and grid containers and tables. A cell and a caption have a mode of their own.
    /// </summary>
    internal static bool KeepsHorizontal(CssValue? display) =>
        display
            is CssKeyword
            {
                Name: "flex"
                    or "inline-flex"
                    or "grid"
                    or "inline-grid"
                    or "table"
                    or "inline-table"
                    or "table-row"
                    or "table-row-group"
                    or "table-header-group"
                    or "table-footer-group"
                    or "table-column"
                    or "table-column-group"
            };
}
