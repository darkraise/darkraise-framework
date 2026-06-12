namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ListBoxScrollbarTests
{
    public ListBoxScrollbarTests() => ThemeManager.Initialize();

    private const int BoxW = 200;
    private const int BoxH = 160;
    private const int ItemH = 24; // ItemStride = ItemH + 2 = 26

    // ShowBorder=true → BorderWidth 1 → contentArea = (1, 1, 198, 158)
    private const int ContentX = 1;
    private const int ContentY = 1;
    private const int ContentW = BoxW - 2;
    private const int ContentH = BoxH - 2;
    private const int FillInset = 2;

    private static ListBox CreateListBox(int itemCount)
    {
        var lb = new ListBox
        {
            Width = BoxW,
            Height = BoxH,
            ItemHeight = ItemH,
        };
        for (int i = 0; i < itemCount; i++)
            lb.Items.Add($"Item {i}");
        lb.SelectedIndex = 0;
        lb.IsVisualNode = true;
        lb.ArrangeOverride(new Rectangle(0, 0, BoxW, BoxH));
        return lb;
    }

    private static RecordingDrawingContext Render(ListBox lb)
    {
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(lb, ctx, BoxW, BoxH);
        return ctx;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void Items_InsetByStripWidth_WhenOverflowing()
    {
        // 12 items: ContentHeight = 12*26 - 2 + 4 = 314 > 158 → overflowing.
        // Selected fill: X = contentX + fillInset = 3,
        // W = contentW - fillInset*2 - StripWidth = 198 - 4 - 14 = 180.
        var lb = CreateListBox(12);
        var ctx = Render(lb);

        var accent = ThemeManager.Current.Primary.Base;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, accent));
        Assert.Equal(ContentX + FillInset, fill.X);
        Assert.Equal(ContentW - FillInset * 2 - ScrollbarPainter.StripWidth, fill.W);
    }

    [Fact]
    public void Thumb_UsesSharedAccentStyle()
    {
        // Track = (contentX + contentW - 14, contentY, 14, 158) = (185, 1, 14, 158).
        // Idle thumb: 4px wide, centred in the lane: X = 185 + 5 = 190, Y = 15 (scroll 0).
        // Color: Lerp(ForegroundMuted, Primary.Base, 0.30) at alpha 150.
        var lb = CreateListBox(12);
        var ctx = Render(lb);

        var thumb = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(ContentX + ContentW - ScrollbarPainter.StripWidth + 5, thumb.X); // centred in the lane
        Assert.Equal(ContentY + ScrollbarPainter.StripWidth, thumb.Y); // below the top stepper

        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(150, thumb.Color.A);
    }

    [Fact]
    public void Items_FullWidth_WhenNotOverflowing()
    {
        // 3 items: ContentHeight = 3*26 - 2 + 4 = 80 ≤ 158 → fits, no gutter reserved.
        // Selected fill spans contentW - fillInset*2 = 194; no thumb painted
        // (old 4/8px and current 6px idle / 12px hover widths all absent).
        var lb = CreateListBox(3);
        var ctx = Render(lb);

        var accent = ThemeManager.Current.Primary.Base;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, accent));
        Assert.Equal(ContentW - FillInset * 2, fill.W);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && (r.W == 4 || r.W == 6 || r.W == 8 || r.W == 12));
    }

    [Fact]
    public void DragOnThumb_Scrolls()
    {
        // Steppers reserve 14px at each track end, so the thumb's travel track is
        // 158-28 = 130 long: thumb length = 130*158/314 = 65 → thumb spans Y [15, 80).
        // Press at (195, 20) grabs the thumb (195 inside strip X [185, 199); y=14
        // would land on the top stepper).
        using var clock = new ScrollbarFadeClock();
        var lb = CreateListBox(12);
        var before = Render(lb);
        var thumbBefore = Assert.Single(before.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(ContentY + ScrollbarPainter.StripWidth, thumbBefore.Y); // below the top stepper

        lb.OnMouseDown(MouseButton.Left, 195, 20);
        lb.OnMouseMove(195, 60);
        lb.OnMouseUp(MouseButton.Left, 195, 60);
        clock.Advance(1_000); // settle the post-drag fade back to the idle thumb

        var after = Render(lb);
        var thumbAfter = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.True(thumbAfter.Y > thumbBefore.Y, $"thumb should move down, was at Y={thumbAfter.Y}");

        var accent = ThemeManager.Current.Primary.Base;
        Assert.DoesNotContain(after.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, accent));
    }
}
