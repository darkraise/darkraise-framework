namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// What the Bottom family means on the secondary axis. Callers pick a placement expecting a
/// particular alignment, and nothing else asserts which one each member produces.
/// </summary>
[Collection("ThemeManager")]
public class PopoverPlacementAlignmentTests
{
    public PopoverPlacementAlignmentTests() => ThemeManager.Initialize();

    private const int PopoverWidth = 200;
    private const int PopoverHeight = 100;

    // Small, and near the top-left of any work area, so no flip or clamp can move it.
    private static RECT Trigger() =>
        new()
        {
            Left = 400,
            Top = 200,
            Right = 560,
            Bottom = 232,
        };

    private static PopoverPosition Place(PopoverPlacement placement) =>
        PopoverPositioner.Calculate(Trigger(), PopoverWidth, PopoverHeight, placement, offset: 8, showArrow: false);

    [Fact]
    public void Bottom_CentresThePopoverOnTheTrigger()
    {
        var trigger = Trigger();
        var pos = Place(PopoverPlacement.Bottom);

        Assert.Equal(PopoverPlacement.Bottom, pos.ResolvedPlacement);
        Assert.Equal(trigger.Left + trigger.Width / 2, pos.X + PopoverWidth / 2);
    }

    [Fact]
    public void BottomEnd_RightAlignsThePopoverWithTheTrigger()
    {
        var trigger = Trigger();
        var pos = Place(PopoverPlacement.BottomEnd);

        Assert.Equal(trigger.Right, pos.X + PopoverWidth);
    }

    [Fact]
    public void BottomStart_LeftAlignsThePopoverWithTheTrigger()
    {
        var pos = Place(PopoverPlacement.BottomStart);

        Assert.Equal(Trigger().Left, pos.X);
    }

    /// <summary>
    /// The three differ only on the secondary axis — a caller swapping one for another must not
    /// move the popover vertically.
    /// </summary>
    [Fact]
    public void TheBottomFamilyShareOneVerticalEdge()
    {
        int centred = Place(PopoverPlacement.Bottom).Y;

        Assert.Equal(centred, Place(PopoverPlacement.BottomStart).Y);
        Assert.Equal(centred, Place(PopoverPlacement.BottomEnd).Y);
    }
}
