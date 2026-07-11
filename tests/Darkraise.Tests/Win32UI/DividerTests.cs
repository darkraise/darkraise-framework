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

    [Fact]
    public void OnOverlay_StrokesForegroundSubtle_NotBorder()
    {
        var divider = new Divider { OnOverlay = true };
        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 100, 1));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.ForegroundSubtle);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void OnOverlay_AppliesToBothOrientations()
    {
        var vertical = new Divider { Orientation = Orientation.Vertical, OnOverlay = true };
        var ctx = new RecordingDrawingContext();
        vertical.OnPaintContent(ctx, new Rectangle(0, 0, 1, 100));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.ForegroundSubtle);
    }
}
