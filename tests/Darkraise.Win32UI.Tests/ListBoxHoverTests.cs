namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Every assertion here records the full sequence <see cref="ListBox.HoveredIndexChanged"/> raises
/// (via a <c>List&lt;int&gt;</c> the event appends to) rather than only inspecting the final state.
/// A bare "the reported row is -1" check cannot tell a real leave/miss event apart from a handler
/// that never fired at all — both leave the observed value at -1 — so every test below drives at
/// least one hover onto a real row first and asserts on the whole recorded sequence.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxHoverTests
{
    public ListBoxHoverTests() => ThemeManager.Initialize();

    // ItemHeight 20 -> ItemStride 22; item i spans y in [3 + i*22, 3 + (i+1)*22), same arithmetic
    // ListBoxActivateTests documents for OnMouseMove.
    private static ListBox MakeList(int items = 3, int height = 200)
    {
        var list = new ListBox
        {
            Width = 120,
            Height = height,
            ItemHeight = 20,
        };
        for (int i = 0; i < items; i++)
            list.Items.Add($"Item {i}");
        return list;
    }

    // 12 rows at ItemHeight 24 (ItemStride 26) inside a 160-tall box overflow (ContentHeight 314 >
    // ViewHeight 158), so the scrollbar exists and scrolling has somewhere real to go. Painting once
    // through the same OnPaintContent path real layout uses populates the private _scrollbarTrack
    // the way a live control would have it before any pointer input arrives.
    private static ListBox MakeOverflowingList()
    {
        var list = new ListBox
        {
            Width = 200,
            Height = 160,
            ItemHeight = 24,
        };
        for (int i = 0; i < 12; i++)
            list.Items.Add($"Item {i}");
        list.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, list.Width - 2, list.Height - 2));
        return list;
    }

    [Fact]
    public void MovingOverARow_RaisesHoveredIndexChangedWithThatRow()
    {
        var list = MakeList();
        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        list.OnMouseMove(10, 30); // row 1 spans [25, 47)

        Assert.Equal([1], raised);
        Assert.Equal(1, list.HoveredIndexForTest);
    }

    [Fact]
    public void MovingWithinTheSameRow_RaisesItOnce()
    {
        var list = MakeList();
        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        list.OnMouseMove(10, 26); // row 1, near the top of its span
        list.OnMouseMove(90, 40); // row 1 still, different x and a different y in the same span

        // A slow drag across one row must not post one preview per WM_MOUSEMOVE — only the first
        // move is a CHANGE, so exactly one entry is recorded, not two.
        Assert.Equal([1], raised);
    }

    [Fact]
    public void MovingBelowTheLastRow_RaisesMinusOne()
    {
        var list = MakeList(items: 3, height: 200); // content ends at 2 + 3*22 = 68

        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        list.OnMouseMove(10, 30); // row 1
        list.OnMouseMove(10, 190); // far below the last row

        Assert.Equal([1, -1], raised);
        Assert.Equal(-1, list.HoveredIndexForTest);
    }

    [Fact]
    public void LeavingTheControl_RaisesMinusOne()
    {
        var list = MakeList();
        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        list.OnMouseMove(10, 30); // row 1
        list.OnMouseLeave();

        Assert.Equal([1, -1], raised);
        Assert.Equal(-1, list.HoveredIndexForTest);
    }

    [Fact]
    public void MovingOverTheScrollbar_RaisesMinusOne()
    {
        var list = MakeOverflowingList();
        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        list.OnMouseMove(10, 10); // row 0, well clear of the scrollbar strip
        int stripX = 1 + (list.Width - 2) - ScrollbarPainter.StripWidth + 2; // a couple pixels inside the strip
        list.OnMouseMove(stripX, 10); // same row's y, but over the scrollbar now

        // Mirrors the existing !_scrollbar.IsHovered guard: the event must never disagree with what
        // OnMouseMove itself refuses to paint as hovered.
        Assert.Equal([0, -1], raised);
        Assert.Equal(-1, list.HoveredIndexForTest);
    }

    [Fact]
    public void AfterScrolling_TheReportedRowMatchesThePaintedRow()
    {
        var list = MakeOverflowingList(); // MaxScroll = ContentHeight 314 - ViewHeight 158 = 156
        list.SnapScrollForTest(100);

        var raised = new List<int>();
        list.HoveredIndexChanged += raised.Add;

        // (y - 3 + offset) / ItemStride = (10 - 3 + 100) / 26 = 4. An app-side subclass computing
        // this from outside without the scroll offset would land on row (10 - 3) / 26 = 0 instead —
        // the exact divergence this event exists to make impossible.
        list.OnMouseMove(10, 10);

        Assert.Equal(100, list.ScrollOffsetForTest); // guards the arithmetic above against a silent reclamp
        Assert.Equal([4], raised);
        Assert.Equal(list.HoveredIndexForTest, raised[^1]);
    }
}
