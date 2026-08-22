namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DividerTests
{
    public DividerTests() => ThemeManager.Initialize();

    // ── §M #9: divider stroke on overlay-family hosts (popovers, menus) ──

    [Fact]
    public void Rest_StrokesBorder()
    {
        var divider = new Divider();
        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 100, 1));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border);
    }

    // ── One divider colour on every surface (the SurfaceOverlay escalation to ForegroundSubtle was
    // removed: it read as a heavy rule next to the Border hairline every other surface uses) ──

    [Fact]
    public void InsidePopover_StrokesBorder_SameAsOnAPage()
    {
        var divider = new Divider();
        var popover = new Popover();
        popover.Add(divider);

        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 100, 1));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.ForegroundSubtle);
    }

    [Fact]
    public void VerticalInsidePopover_StrokesBorderToo()
    {
        var divider = new Divider { Orientation = Orientation.Vertical };
        var popover = new Popover();
        popover.Add(divider);

        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 1, 100));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border);
    }
}
