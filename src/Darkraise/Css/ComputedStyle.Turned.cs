using Darkraise.Css.Cascade;
using Darkraise.Css.Values;

namespace Darkraise.Css;

/// <summary>
/// Which side of the page the top of a frame is. Vertical text is laid out in a frame turned so that its lines run to the right
/// and follow each other downwards, by the code that lays out any page; the left of such a frame is the top of the page.
/// </summary>
internal enum FrameTop : byte
{
    /// <summary>The page itself: nothing is turned.</summary>
    Top,

    /// <summary>The frame of <c>vertical-rl</c>, and of what stands on a line of either vertical mode, whose letters all have their tops at the right.</summary>
    Right,

    /// <summary>The frame of the blocks of <c>vertical-lr</c>, whose first line is at the left: the frame of a mirrored page.</summary>
    Left,
}

public sealed partial class ComputedStyle
{
    // For each turned frame, the physical longhand whose value each longhand has there, by their ids.
    private static readonly int[] FromRight = SlotsOf("right", "bottom", "left", "top");
    private static readonly int[] FromLeft = SlotsOf("left", "bottom", "right", "top");
    private static readonly int[] MarginIds =
    [
        .. new[] { "top", "right", "bottom", "left" }.Select(side => CssProperties.Find($"margin-{side}")!.Id),
    ];
    private static readonly CssProperty AspectRatio = CssProperties.Find("aspect-ratio")!;

    private ComputedStyle? _physical;
    private ComputedStyle? _fromRight;
    private ComputedStyle? _fromLeft;

    private ComputedStyle(ComputedStyle physical, CssValue[] values, int ownMargins)
    {
        _physical = physical;
        _values = values;
        CustomProperties = physical.CustomProperties;
        _passed = physical._passed;
        FontSize = physical.FontSize;
        FontSizeKeyword = physical.FontSizeKeyword;
        FontSizeFactor = physical.FontSizeFactor;
        Color = physical.Color;
        UsesDarkScheme = physical.UsesDarkScheme;
        Lengths = physical.Lengths;
        BlockifiesChildren = physical.BlockifiesChildren;
        OriginallyInline = physical.OriginallyInline;
        KeepsControlFrame = physical.KeepsControlFrame;
        OwnMargins = ownMargins;
        KeptHorizontal = physical.KeptHorizontal;
        ModeAroundChildren = physical.ModeAroundChildren;
        FileButton = physical.FileButton;
        DeclaredPlacing = physical.DeclaredPlacing;
        Flow = physical.Flow;
    }

    // The style of the element itself, which everything but layout reads.
    internal ComputedStyle Physical => _physical ?? this;

    internal bool IsTurned => _physical is not null;

    // The style as layout reads it in a frame: width is the length along the lines, top the side the frame has above. Kept, so
    // that boxes of one style go on sharing one. Made: whether this call made it.
    internal ComputedStyle In(FrameTop frame, out bool made)
    {
        made = false;
        ComputedStyle physical = Physical;
        if (frame == FrameTop.Top)
            return physical;
        ref ComputedStyle? turned = ref frame == FrameTop.Right ? ref physical._fromRight : ref physical._fromLeft;
        made = turned is null;
        return turned ??= physical.Turned(frame == FrameTop.Right ? FromRight : FromLeft);
    }

    internal ComputedStyle In(FrameTop frame) => In(frame, out _);

    private ComputedStyle Turned(int[] slots)
    {
        var values = new CssValue[_values.Length];
        for (int id = 0; id < values.Length; id++)
            values[id] = _values[slots[id]];
        values[AspectRatio.Id] = Inverse(values[AspectRatio.Id]);
        int ownMargins = 0;
        for (int side = 0; side < MarginIds.Length; side++)
            if ((OwnMargins & 1 << Array.IndexOf(MarginIds, slots[MarginIds[side]])) != 0)
                ownMargins |= 1 << side;
        return new ComputedStyle(this, values, ownMargins);
    }

    private static CssValue Inverse(CssValue ratio) =>
        ratio switch
        {
            CssValueList { Separator: CssSeparator.Slash, Items: [var width, var height] } => new CssValueList(
                [height, width],
                CssSeparator.Slash
            ),
            CssValueList { Separator: CssSeparator.Space, Items: [var auto, var inner] } => new CssValueList(
                [auto, Inverse(inner)],
                CssSeparator.Space
            ),
            _ => ratio,
        };

    // The sides of the page that the frame's top, right, bottom and left are.
    private static int[] SlotsOf(string top, string right, string bottom, string left)
    {
        int[] slots = [.. Enumerable.Range(0, CssProperties.Longhands.Length)];
        foreach ((string side, string physical) in new[] { ("top", top), ("right", right), ("bottom", bottom), ("left", left) })
        foreach (
            string pattern in new[]
            {
                "{0}",
                "margin-{0}",
                "padding-{0}",
                "border-{0}-width",
                "border-{0}-style",
                "border-{0}-color",
            }
        )
            Take(
                pattern.Replace("{0}", side, StringComparison.Ordinal),
                pattern.Replace("{0}", physical, StringComparison.Ordinal)
            );
        foreach (string limit in new[] { "", "min-", "max-" })
        {
            Take(limit + "width", limit + "height");
            Take(limit + "height", limit + "width");
        }
        Take("overflow-x", "overflow-y");
        Take("overflow-y", "overflow-x");
        return slots;

        void Take(string name, string physical) => slots[CssProperties.Find(name)!.Id] = CssProperties.Find(physical)!.Id;
    }
}
