namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DropdownScrollbarTests
{
    public DropdownScrollbarTests() => ThemeManager.Initialize();

    // Default theme: ControlHeight = 32 → dropdown ItemHeight = 32.
    // 12 items: content = 12*32 = 384, viewport = min(12, 8)*32 = 256, MaxScroll = 128.
    // The lists have no box style (border 0, padding 0) → contentArea = (0, 0, ListW, ListH).
    private const int ListW = 200;
    private const int ListH = 256;
    private const int ItemH = 32;

    private static ComboBox.ComboBoxList CreateComboList(int itemCount)
    {
        var cb = new ComboBox();
        for (int i = 0; i < itemCount; i++)
            cb.Items.Add($"Item {i}");
        cb.SelectedIndex = 0;
        var list = new ComboBox.ComboBoxList(cb) { IsVisualNode = true };
        list.ArrangeOverride(new Rectangle(0, 0, ListW, ListH));
        return list;
    }

    private static (MultiSelect Owner, MultiSelect.MultiSelectList List) CreateMultiList(int itemCount)
    {
        var ms = new MultiSelect();
        for (int i = 0; i < itemCount; i++)
            ms.Items.Add($"Item {i}");
        var list = new MultiSelect.MultiSelectList(ms) { IsVisualNode = true };
        list.ArrangeOverride(new Rectangle(0, 0, ListW, ListH));
        return (ms, list);
    }

    private static RecordingDrawingContext Render(Control list)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, ListW, ListH);
        return ctx;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private static void AssertSharedThumbStyle(RecordingDrawingContext ctx, int trackRight = ListW)
    {
        // Idle thumb: 4px wide, centred in the 14px lane: X = trackRight - 14 + 5 (= 191 for the lists).
        // Color: Lerp(ForegroundMuted, Primary.Base, 0.30) at alpha 150.
        var thumb = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(trackRight - ScrollbarPainter.StripWidth + 5, thumb.X); // centred in the lane

        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(150, thumb.Color.A);
    }

    // ── ComboBox dropdown ──

    [Fact]
    public void ComboList_Thumb_UsesSharedAccentStyle()
    {
        var list = CreateComboList(12);
        AssertSharedThumbStyle(Render(list));
    }

    [Fact]
    public void ComboList_SelectedFill_InsetByStripWidth_WhenScrollable()
    {
        // Selected-row fill spans w - StripWidth = 200 - 14 = 186 when MaxScroll > 0.
        var list = CreateComboList(12);
        var ctx = Render(list);

        var accent = ThemeManager.Current.Primary.Base;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, accent));
        Assert.Equal(0, fill.X);
        Assert.Equal(ListW - ScrollbarPainter.StripWidth, fill.W);
    }

    // ── MultiSelect dropdown ──

    [Fact]
    public void MultiList_MoveHighlight_ScrollsHighlightIntoView()
    {
        // Highlight starts at 0; MoveHighlight(11) must scroll so row 11 is painted:
        // offset = 12*32 - 256 = 128 → highlight fill at Y = 11*32 - 128 = 224.
        // The highlight is the only FillRectangle (checkboxes are FillRoundedRect).
        var (_, list) = CreateMultiList(12);
        list.MoveHighlight(11);
        var ctx = Render(list);

        // Surface3 is the dropdown hover/highlight fill (Surface2 would be invisible on SurfaceOverlay).
        var surface3 = ThemeManager.Current.Surface3;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, surface3));
        Assert.Equal(ListH - ItemH, fill.Y);
        Assert.Equal(ItemH, fill.H);
    }

    [Fact]
    public void MultiList_HandleScroll_ShiftsRows()
    {
        // Wheel -120 scrolls 3 rows: offset = 0 + 120/120 * 32 * 3 = 96 → first visible
        // row = 3, so item 0's checked indicator (accent rounded rect, 18px = SpacingLg + 2)
        // leaves the viewport, and the thumb moves down. Steppers reserve 14px at
        // each end: thumbLen = (256-28)*256/384 = 152, travel = 228-152 = 76,
        // pos = 96/128 * 76 = 57 (int).
        using var clock = new SmoothScrollerClock();
        var (ms, list) = CreateMultiList(12);
        ms.Select(0);
        float checkSize = ThemeManager.Current.SpacingLg + 2;
        var accent = ThemeManager.Current.Primary.Base;

        var before = Render(list);
        Assert.Contains(before.Rects, r => r.Op == "FillRoundedRect" && r.W == checkSize && SameRgb(r.Color, accent));

        Assert.True(((IScrollable)list).HandleScroll(-120, false));
        // Smooth scroll: the wheel sets a target and the offset eases to 96 over frames,
        // so drive the frame tick to settlement before asserting the shifted rows + thumb.
        for (int i = 0; i < 200 && list.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }

        var after = Render(list);
        Assert.DoesNotContain(after.Rects, r => r.Op == "FillRoundedRect" && r.W == checkSize && SameRgb(r.Color, accent));
        var thumb = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(71, thumb.Y); // stepper inset 14 + pos 57
    }

    [Fact]
    public void MultiList_FirstPaint_ScrollsToFirstCheckedItem()
    {
        // First paint runs EnsureVisible(min checked index) = EnsureVisible(10):
        // bottom = 11*32 = 352 > viewport 256 → offset = 352 - 256 = 96 (≤ MaxScroll 128).
        // Item 10's row paints at Y = 10*32 - 96 = 224, so its checked indicator
        // (the only accent FillRoundedRect, 18px = SpacingLg + 2) is inside the
        // viewport at Y = 224 + (32 - 18) / 2 = 231; without the scroll it would
        // be at 327, past ListH = 256, and never painted (rows 8+ are culled).
        var (ms, list) = CreateMultiList(12);
        ms.Select(10);
        float checkSize = ThemeManager.Current.SpacingLg + 2;
        var accent = ThemeManager.Current.Primary.Base;

        var ctx = Render(list);

        var check = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == checkSize && SameRgb(r.Color, accent));
        Assert.Equal(10 * ItemH - 96 + (ItemH - checkSize) / 2f, check.Y);
        Assert.True(check.Y + checkSize <= ListH);
    }

    [Fact]
    public void MultiList_Thumb_UsesSharedAccentStyle()
    {
        var (_, list) = CreateMultiList(12);
        AssertSharedThumbStyle(Render(list));
    }

    // ── DropdownMenu / VirtualizedDropdownMenu (MenuItemsView) ──

    // Default ControlHeight = 32. MaxVisibleItems = 10 → cap = VerticalPad*2 + 10*32 = 328.
    private const int MenuCap = MenuItemsView.VerticalPad * 2 + 10 * 32;

    private static MenuItemsView CreateMenu(int itemCount)
    {
        var items = new List<MenuItem>();
        for (int i = 0; i < itemCount; i++)
            items.Add(new MenuItem { Text = $"Item {i}" });
        var view = new MenuItemsView(items) { IsVisualNode = true };
        var size = view.MeasureOverride(new Size(400, 600));
        view.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return view;
    }

    private static RecordingDrawingContext RenderMenu(MenuItemsView v)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(v, ctx, v.Width, v.Height);
        return ctx;
    }

    [Fact]
    public void Menu_LongList_CapsMeasuredHeight()
    {
        var items = new List<MenuItem>();
        for (int i = 0; i < 30; i++)
            items.Add(new MenuItem { Text = $"Item {i}" });
        var view = new MenuItemsView(items);

        var size = view.MeasureOverride(new Size(400, 600));
        Assert.Equal(MenuCap, size.Height); // capped, not 30 rows tall
    }

    [Fact]
    public void Menu_ShortList_NotCapped_NoThumb()
    {
        var view = CreateMenu(3);
        Assert.Equal(MenuItemsView.VerticalPad * 2 + 3 * 32, view.Height);
        Assert.DoesNotContain(RenderMenu(view).Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
    }

    [Fact]
    public void Menu_LongList_PaintsThumb()
    {
        var view = CreateMenu(30);
        AssertSharedThumbStyle(RenderMenu(view), trackRight: view.Width);
    }

    [Fact]
    public void Menu_HandleScroll_ScrollsDown()
    {
        using var clock = new SmoothScrollerClock();
        var view = CreateMenu(30);
        Assert.Equal(0, view.ScrollOffsetForTest);

        Assert.True(((IScrollable)view).HandleScroll(-120, false)); // wheel down = 3 rows
        for (int i = 0; i < 200 && view.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)view).OnFrameTick(16);
        }

        Assert.Equal(3 * 32, view.ScrollOffsetForTest); // three rows
    }

    [Fact]
    public void Menu_Click_AfterScroll_HitsScrolledRow()
    {
        using var clock = new SmoothScrollerClock();
        int? clicked = null;
        var items = new List<MenuItem>();
        for (int i = 0; i < 30; i++)
        {
            int captured = i;
            items.Add(new MenuItem { Text = $"Item {i}", Command = new Darkraise.Mvvm.RelayCommand(() => clicked = captured) });
        }
        var view = new MenuItemsView(items) { IsVisualNode = true };
        var size = view.MeasureOverride(new Size(400, 600));
        view.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        // Scroll down exactly three rows (offset = 96), then settle the smooth animation.
        ((IScrollable)view).HandleScroll(-120, false);
        for (int i = 0; i < 200 && view.IsScrollAnimatingForTest; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)view).OnFrameTick(16);
        }
        Assert.Equal(96, view.ScrollOffsetForTest);

        // Click the TOP visible row. y = VerticalPad + 16 maps (with offset 96) to item 3,
        // not item 0 — proving hit-testing honors the scroll offset.
        int y = MenuItemsView.VerticalPad + 16;
        view.OnMouseDown(MouseButton.Left, 10, y);
        view.OnMouseUp(MouseButton.Left, 10, y);

        Assert.Equal(3, clicked);
    }

    [Fact]
    public void Virtualized_InheritsScrollableMenuView()
    {
        var vm = new VirtualizedDropdownMenu();
        for (int i = 0; i < 50; i++)
            vm.AddItem($"Item {i}", () => { });
        var view = Assert.IsType<MenuItemsView>(vm.Content);
        var size = view.MeasureOverride(new Size(400, 600));
        Assert.Equal(MenuCap, size.Height); // capped → scrollable
    }

    // ── CodeDisplay editor ──

    [Fact]
    public void CodeDisplay_VerticalThumb_UsesSharedAccentStyle()
    {
        // 200 lines at ≥17px line height overflow a 200px-tall viewer → vertical bar.
        // Default border (1px) → contentArea = (1, 1, 298, 198), so track.Right = 299.
        var cd = new CodeDisplay
        {
            Code = string.Join('\n', Enumerable.Range(0, 200).Select(i => "line " + i)),
            Width = 300,
            Height = 200,
            IsVisualNode = true,
        };
        cd.ArrangeOverride(new Rectangle(0, 0, 300, 200));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, 300, 200);
        AssertSharedThumbStyle(ctx, trackRight: 299);
    }

    [Fact]
    public void CodeDisplay_HoveringTopStepper_PaintsTrackPanelAndStepperHighlight()
    {
        using var clock = new ScrollbarFadeClock();
        var cd = new CodeDisplay
        {
            Code = string.Join('\n', Enumerable.Range(0, 200).Select(i => "line " + i)),
            Width = 300,
            Height = 200,
            IsVisualNode = true,
        };
        cd.ArrangeOverride(new Rectangle(0, 0, 300, 200));

        // Idle render to learn the track geometry: at scrollY 0 the thumb sits
        // exactly one stepper square (14px) below the track top, centred at
        // X = trackX + 5 — so trackX = thumb.X - 5 and trackTop = thumb.Y - 14.
        var idle = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, idle, 300, 200);
        var thumb = idle.Rects.First(r => r.Op == "FillRoundedRect" && r.W == 4);
        int trackX = (int)thumb.X - 5;
        int trackTop = (int)thumb.Y - ScrollbarPainter.StripWidth;

        // Hover the middle of the TOP stepper square, settle the fade, re-render.
        cd.OnMouseMove(trackX + 7, trackTop + 7);
        clock.Advance(1000);

        var hovered = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, hovered, 300, 200);

        // Surface3, not Surface2 (§M #8): the hover track fill collides low-contrast against
        // SurfaceOverlay-family hosts. The hovered stepper paints SubtleHoverFill on top of that
        // Surface3 panel (§M #2 follow-up), not a second flat Surface3 fill.
        var surface3 = ThemeManager.Current.Surface3;
        var subtleHoverFill = ThemeManager.Current.SubtleHoverFill;
        Assert.Contains(
            hovered.Rects,
            r => r.Op == "FillRectangle" && (int)r.X == trackX && r.W == ScrollbarPainter.StripWidth && SameRgb(r.Color, surface3)
        ); // track panel spans the lane
        Assert.Contains(
            hovered.Rects,
            r =>
                r.Op == "FillRectangle"
                && (int)r.X == trackX
                && (int)r.Y == trackTop
                && r.H == ScrollbarPainter.StripWidth
                && SameRgb(r.Color, subtleHoverFill)
        ); // hovered TOP stepper background — the buttons render in the editor too
    }
}
