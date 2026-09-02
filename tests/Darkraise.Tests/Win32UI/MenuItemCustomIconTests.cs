namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuItemCustomIconTests
{
    public MenuItemCustomIconTests() => ThemeManager.Initialize();

    private static MenuItemsView View(params MenuItem[] items)
    {
        var v = new MenuItemsView(items) { IsVisualNode = true };
        new Popover().Add(v);
        var size = v.MeasureOverride(new Size(400, 600));
        v.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return v;
    }

    private static RecordingDrawingContext Render(MenuItemsView v)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(v, ctx, v.Width, v.Height);
        return ctx;
    }

    private static void FillSlot(IDrawingContext ctx, float x, float y, float size, Color foreground) =>
        ctx.FillRectangle(x, y, size, size, foreground);

    [Fact]
    public void CustomIcon_PaintsThroughTheDelegate_NotTheLucideStroke()
    {
        var ctx = Render(View(new MenuItem { Text = "Open", CustomIcon = FillSlot }));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 16f && r.H == 16f);
    }

    [Fact]
    public void CustomIcon_ReceivesTheIconColumnSlotAndRowForeground()
    {
        float seenX = -1f,
            seenSize = 0f;
        Color seen = default;
        var item = new MenuItem
        {
            Text = "Open",
            CustomIcon = (ctx, x, y, size, foreground) =>
            {
                seenX = x;
                seenSize = size;
                seen = foreground;
            },
        };

        Render(View(item));

        // The Lucide icon is centred in the 28px icon column that starts 4px in: 4 + (28 - 16) / 2.
        Assert.Equal(10f, seenX);
        Assert.Equal(16f, seenSize);
        Assert.Equal(MenuRendering.ResolveForeground(item, ThemeManager.Current), seen);
    }

    [Fact]
    public void CustomIcon_WinsOverIcon()
    {
        var ctx = Render(
            View(
                new MenuItem
                {
                    Text = "Open",
                    Icon = IconKind.Plus,
                    CustomIcon = FillSlot,
                }
            )
        );

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 16f && r.H == 16f);
    }

    [Fact]
    public void ALucideIcon_StillStrokesWhenNoCustomIconIsSet()
    {
        var ctx = Render(View(new MenuItem { Text = "Open", Icon = IconKind.Plus }));

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void ContentWidth_IsTheSameWithEitherKindOfIcon()
    {
        var lucide = MenuRendering.ContentWidth([new MenuItem { Text = "Open", Icon = IconKind.Plus }], null);
        var custom = MenuRendering.ContentWidth([new MenuItem { Text = "Open", CustomIcon = FillSlot }], null);

        Assert.Equal(lucide, custom);
    }
}
