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

    // ── OnOverlay fold (host-surface seam, Wave 1): the flag defers to HostSurface when unset ──

    [Fact]
    public void InsidePopover_EscalatesWithoutOptIn()
    {
        // "Divider has no ambient signal for its host surface" — the seam ends that premise: a
        // popover-hosted divider escalates with no manual annotation.
        var divider = new Divider();
        var popover = new Popover();
        popover.Add(divider);

        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 100, 1));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.ForegroundSubtle);
    }

    [Fact]
    public void ExplicitOptOut_WinsOverAnOverlayHost()
    {
        var divider = new Divider { OnOverlay = false };
        var popover = new Popover();
        popover.Add(divider);

        var ctx = new RecordingDrawingContext();
        divider.OnPaintContent(ctx, new Rectangle(0, 0, 100, 1));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border);
    }

    [Fact]
    public void ThemeSettings_ResolvesOnOverlay_FromItsHost()
    {
        // The ThemeSwitcher popover case that used to need the manual OnOverlay = true (now
        // deleted): unset, ThemeSettings reads its resolved host.
        var hosted = new ThemeSettings();
        var popover = new Popover();
        popover.Add(hosted);
        Assert.True(hosted.OnOverlay);

        Assert.False(new ThemeSettings().OnOverlay); // standalone on the page stays un-escalated
    }
}
