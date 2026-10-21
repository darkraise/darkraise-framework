namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Padding is part of <see cref="ListBox"/>'s content box. The paint pass lays the rows out inside the box the
/// renderer hands it, so <see cref="ListBox.RowContentRect"/>, the hover and press row and the measure must read
/// the same box (spec 5.2).
/// </summary>
[Collection("ThemeManager")]
public class ListBoxPaddingTests
{
    public ListBoxPaddingTests() => ThemeManager.Initialize();

    // ItemHeight 20 -> ItemStride 22.
    private static ListBox MakeList(Padding padding, int items, int height)
    {
        var list = new ListBox
        {
            Width = 200,
            Height = height,
            ItemHeight = 20,
            Padding = padding,
        };
        for (int i = 0; i < items; i++)
            list.Items.Add($"Item {i}");
        list.SelectedIndex = 1;
        return list;
    }

    /// <summary>The selection fill the real render pass paints behind row 1.</summary>
    private static RecordingDrawingContext.RecordedRect PaintedSelection(ListBox list)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, list.Width, list.Height);
        var accent = ThemeManager.Current.Primary.Base;
        return Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.R == accent.R && r.Color.G == accent.G && r.Color.B == accent.B
        );
    }

    private static Rectangle AsRectangle(RecordingDrawingContext.RecordedRect r) => new((int)r.X, (int)r.Y, (int)r.W, (int)r.H);

    [Theory]
    [InlineData(30, 24, 10, 6, 3, 200)]
    // Eight rows (ContentHeight 178) fit the 180px bordered box but not the 160px padded one, so only the
    // padded box reserves the scrollbar strip.
    [InlineData(0, 10, 0, 10, 8, 182)]
    public void RowContentRect_IsTheRowThePaintPassFills(int left, int top, int right, int bottom, int items, int height)
    {
        var list = MakeList(new Padding(left, top, right, bottom), items, height);

        var fill = PaintedSelection(list);

        Assert.Equal(AsRectangle(fill), list.RowContentRect(1));
    }

    [Theory]
    [InlineData(30, 24, 10, 6)]
    [InlineData(8, 40, 8, 0)]
    public void AHoverAndAPressOnThePaintedRow_HitThatRow(int left, int top, int right, int bottom)
    {
        var list = MakeList(new Padding(left, top, right, bottom), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int x = (int)(fill.X + fill.W / 2f);
        int y = (int)(fill.Y + fill.H / 2f);

        list.OnMouseMove(x, y);
        Assert.Equal(1, list.HoveredIndexForTest);

        list.OnMouseDown(MouseButton.Right, x, y);
        Assert.Equal(1, list.LastContextIndexForTest);
    }

    [Fact]
    public void AHoverInTheTopPadding_HitsNoRow()
    {
        var list = MakeList(new Padding(30, 24, 10, 6), items: 3, height: 200);
        _ = PaintedSelection(list);

        list.OnMouseMove(60, 10);

        Assert.Equal(-1, list.HoveredIndexForTest);
    }

    [Fact]
    public void AHoverOrAClickInTheSidePadding_HitsNoRow()
    {
        // Padding left 30, right 10 inside a 1px border: the rows span x 31..188.
        var list = MakeList(new Padding(30, 24, 10, 6), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int rowOneY = (int)(fill.Y + fill.H / 2f);
        int rowZeroY = rowOneY - 22; // ItemStride

        list.OnMouseMove(10, rowOneY);
        Assert.Equal(-1, list.HoveredIndexForTest);
        Assert.Equal(CursorType.Arrow, list.Cursor);

        list.OnMouseMove(195, rowOneY);
        Assert.Equal(-1, list.HoveredIndexForTest);

        list.OnMouseMove(10, rowZeroY);
        list.ClickRow(ctrl: false, shift: false);
        Assert.Equal(1, list.SelectedIndex);

        // Positive control: the painted row itself still hovers.
        list.OnMouseMove((int)(fill.X + fill.W / 2f), rowOneY);
        Assert.Equal(1, list.HoveredIndexForTest);
    }

    [Fact]
    public void ARightClickInTheSidePadding_TargetsNoRow()
    {
        // Padding left 30, right 10 inside a 1px border: the rows span x 31..188.
        var list = MakeList(new Padding(30, 24, 10, 6), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int rowOneY = (int)(fill.Y + fill.H / 2f);
        int? itemHook = null;
        bool emptyHook = false;
        list.ItemContextMenu = i =>
        {
            itemHook = i;
            return null;
        };
        list.EmptyAreaContextMenu = () =>
        {
            emptyHook = true;
            return null;
        };

        list.OnMouseDown(MouseButton.Right, 10, rowOneY);

        Assert.Null(itemHook);
        Assert.True(emptyHook);
        Assert.Equal(-1, list.LastContextIndexForTest);

        // Positive control: the painted row itself still takes the right-click.
        list.OnMouseDown(MouseButton.Right, (int)(fill.X + fill.W / 2f), rowOneY);
        Assert.Equal(1, itemHook);
    }

    [Fact]
    public void TheMeasureAddsThePaddingToTheRowsAndTheDefaultWidth()
    {
        var available = new Size(400, 1000);
        var plain = new ListBox { ItemHeight = 20 };
        var padded = new ListBox { ItemHeight = 20, Padding = new Padding(10, 6, 14, 8) };
        plain.Items.AddRange(["A", "B", "C"]);
        padded.Items.AddRange(["A", "B", "C"]);

        var p = plain.MeasureOverride(available);
        var q = padded.MeasureOverride(available);

        Assert.Equal((24, 14), (q.Width - p.Width, q.Height - p.Height));
    }

    [Fact]
    public void ShowBorderTurnedOffAfterAPaint_MovesTheRowsOntoTheNewBox()
    {
        var list = MakeList(Padding.Zero, items: 3, height: 200);
        _ = PaintedSelection(list);

        list.ShowBorder = false;
        var fill = PaintedSelection(list);

        Assert.Equal(2f, fill.X); // the 2px fill inset alone: no border left
        Assert.Equal(AsRectangle(fill), list.RowContentRect(1));
    }
}
