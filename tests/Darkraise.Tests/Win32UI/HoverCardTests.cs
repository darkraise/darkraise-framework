namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HoverCardTests
{
    public HoverCardTests() => ThemeManager.Initialize();

    // A bare text Label dropped into a vertical Stack is stretched to the full row
    // width (StackAlign.Stretch). A HoverCard anchored to it then anchors to a
    // full-width box whose centre is the window centre — so a Bottom/Top card opens
    // centred on the window instead of under the text. This reproduces the report.
    [Fact]
    public void TriggerLabelInVerticalStack_StretchesFullWidth()
    {
        var label = new Label { Text = "@octocat" };
        var stack = new Stack { IsVisualNode = true };
        stack.Add(label);
        stack.ArrangeOverride(new Rectangle(0, 0, 600, 200));

        var card = new HoverCard
        {
            Target = label,
            Content = new Label { Text = "profile" },
        };
        var rect = card.GetTriggerScreenRectForTest();

        Assert.Equal(600, rect.Width); // full-width box -> centre is the window centre
    }

    // The fix: wrap the trigger in a content-sized Inline (horizontal) so the label
    // hugs its text. The HoverCard then anchors to the narrow text box — under the
    // text, not centred.
    [Fact]
    public void TriggerLabelInInlineRow_IsContentSized()
    {
        var label = new Label { Text = "@octocat" };
        var row = new Inline { IsVisualNode = true };
        row.Add(label);
        row.ArrangeOverride(new Rectangle(0, 0, 600, 200));

        var card = new HoverCard
        {
            Target = label,
            Content = new Label { Text = "profile" },
        };
        var rect = card.GetTriggerScreenRectForTest();

        Assert.True(rect.Width > 0 && rect.Width < 600, $"expected a content-sized trigger, got width {rect.Width}");
    }

    // ── Transition ──

    [Fact]
    public void HoverCard_OptsIntoDirectionalSlide_TooltipDoesNot()
    {
        Assert.True(new HoverCard().EnterSlideDistanceForTest > 0f);
        Assert.Equal(0f, new Tooltip().EnterSlideDistanceForTest);
    }

    [Fact]
    public void EnterMotion_NoSlide_IsCenteredZoom()
    {
        var (px, py, sx, sy) = Popover.EnterMotionParams(PopoverPlacement.Bottom, 0f, 200, 100);
        Assert.Equal(100f, px); // pivot centred
        Assert.Equal(50f, py);
        Assert.Equal(0f, sx); // no directional slide
        Assert.Equal(0f, sy);
    }

    [Theory]
    [InlineData(PopoverPlacement.Bottom, 0f, -10f)] // below the trigger -> slides down into place
    [InlineData(PopoverPlacement.BottomStart, 0f, -10f)]
    [InlineData(PopoverPlacement.Top, 0f, 10f)] // above -> slides up
    [InlineData(PopoverPlacement.Right, -10f, 0f)] // to the right -> slides right
    [InlineData(PopoverPlacement.Left, 10f, 0f)] // to the left -> slides left
    public void EnterMotion_Directional_SlidesFromTriggerSide(PopoverPlacement placement, float expectX, float expectY)
    {
        var (px, py, sx, sy) = Popover.EnterMotionParams(placement, 10f, 200, 100);
        Assert.Equal(100f, px); // pivot stays centred (zoom-in-95), direction comes from the slide
        Assert.Equal(50f, py);
        Assert.Equal(expectX, sx);
        Assert.Equal(expectY, sy);
    }
}
