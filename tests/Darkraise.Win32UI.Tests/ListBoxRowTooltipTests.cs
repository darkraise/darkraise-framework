using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// <see cref="ListBox.RowTooltipFor"/>: a tip by row and by the pointer's x inside it. Without a border, row i is 20
/// high from y 2 + 22 i.
/// </summary>
[Collection("ThemeManager")]
public sealed class ListBoxRowTooltipTests : IDisposable
{
    private const int Width = 200;

    public ListBoxRowTooltipTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    public void Dispose() => Tooltip.ResetWarmChainForTest();

    private static int RowY(int row) => 12 + 22 * row;

    [Fact]
    public void ByDefault_NoTooltipIsMade()
    {
        var list = List(items: 3);

        list.OnMouseMove(40, RowY(0));
        Paint(list);

        Assert.Null(list.RowTooltipFor);
        Assert.Null(list.RowTooltipForTest);
    }

    [Fact]
    public void EachRow_OffersItsOwnText_AndARowWithoutOneOffersNone()
    {
        var list = List(items: 4);
        list.RowTooltipFor = (row, _) =>
            row switch
            {
                1 => null,
                2 => "",
                _ => $"Tip {row}",
            };

        list.OnMouseMove(40, RowY(0));
        AssertTip(list, "Tip 0");
        list.OnMouseMove(40, RowY(1));
        AssertNoTip(list);
        list.OnMouseMove(40, RowY(3));
        AssertTip(list, "Tip 3");
        list.OnMouseMove(40, RowY(2));
        AssertNoTip(list);
        list.OnMouseMove(40, RowY(4)); // below the last row
        AssertNoTip(list);
    }

    [Fact]
    public void InsideOneRow_TheTextFollowsX()
    {
        var list = List(items: 2);
        list.RowTooltipFor = (_, x) =>
            x < 50 ? "Left"
            : x < 100 ? "Middle"
            : null;

        list.OnMouseMove(120, RowY(0));
        AssertNoTip(list);
        list.OnMouseMove(99, RowY(0));
        AssertTip(list, "Middle");
        OpenTip(list);

        list.OnMouseMove(60, RowY(0));
        Assert.True(list.RowTooltipForTest!.IsOpen); // the same row and text: the tip stays

        Tooltip.ResetWarmChainForTest();
        list.OnMouseMove(49, RowY(0));
        AssertTip(list, "Left");
        list.OnMouseMove(100, RowY(0));
        AssertNoTip(list);
        Assert.False(list.RowTooltipForTest.IsOpen);
    }

    [Fact]
    public void AnOpenTip_ClosesOnAnotherRow_EvenWithTheSameText()
    {
        var list = List(items: 2);
        int closed = 0;
        list.RowTooltipFor = (_, _) => "Same";
        list.OnMouseMove(40, RowY(0));
        OpenTip(list);
        list.RowTooltipForTest!.Closed += () => closed++;

        list.OnMouseMove(40, RowY(1));

        Assert.Equal(1, closed);
        AssertTip(list, "Same");
    }

    [Fact]
    public void SettingTheCallback_ChecksTheRowUnderARestingPointer_AndNullDetaches()
    {
        var list = List(items: 2);
        list.OnMouseMove(40, RowY(1));

        list.RowTooltipFor = (row, _) => $"Tip {row}";
        AssertTip(list, "Tip 1");
        OpenTip(list);

        list.RowTooltipFor = null;
        AssertNoTip(list);
        Assert.False(list.RowTooltipForTest!.IsOpen);
    }

    [Fact]
    public void ANewTextUnderARestingPointer_IsShownAfterTheNextPaint()
    {
        string text = "Before";
        var list = List(items: 2);
        list.RowTooltipFor = (_, _) => text;
        list.OnMouseMove(40, RowY(0));
        OpenTip(list);

        text = "After";
        Tooltip.ResetWarmChainForTest();
        Paint(list);

        AssertTip(list, "After");
    }

    [Fact]
    public void APress_DismissesTheTip_UntilTheRowOrTheTextChanges()
    {
        var list = List(items: 2);
        list.RowTooltipFor = (row, x) => x < 100 ? $"Tip {row}" : "Right";
        list.OnMouseMove(40, RowY(0));
        OpenTip(list);

        Click(list, 40, RowY(0));
        Tooltip.ResetWarmChainForTest();
        Assert.False(list.RowTooltipForTest!.IsOpen);

        list.OnMouseMove(45, RowY(0));
        Paint(list);
        list.RowTooltipForTest.AdvanceHoverClockForTest(1000);
        Assert.False(list.RowTooltipForTest.IsOpen);

        list.OnMouseMove(120, RowY(0));
        OpenTip(list);
        Click(list, 120, RowY(0));
        Tooltip.ResetWarmChainForTest();
        list.OnMouseMove(120, RowY(1));
        OpenTip(list);
    }

    [Fact]
    public void APressOnAnActionRegion_DismissesTheTipToo()
    {
        // An action region swallows the list's Click, which is what dismisses any other tooltip.
        var actions = new List<string>();
        var list = List(items: 2);
        list.ItemTemplate = (_, item) => item.AddAction("open", item.Bounds.X, item.Bounds.Y, 40, item.Bounds.Height);
        list.ItemAction += (_, id) => actions.Add(id);
        list.RowTooltipFor = (_, _) => "Tip";
        Paint(list);
        list.OnMouseMove(20, RowY(0));
        OpenTip(list);

        Click(list, 20, RowY(0));

        Assert.Equal(["open"], actions);
        Assert.False(list.RowTooltipForTest!.IsOpen);
    }

    [Fact]
    public void AJumpScroll_UnderARestingPointer_TakesTheRowNowThere()
    {
        var list = List(items: 50);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(0));
        AssertTip(list, "Tip 0");

        list.SnapScrollForTest(220);
        Paint(list);

        AssertTip(list, "Tip 10");
    }

    [Fact]
    public void AnEasedScroll_OpensNoTipForTheRowsItPasses_AndTakesTheRowItSettlesOn()
    {
        var list = List(items: 50);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(0));
        OpenTip(list);

        long now = 1000;
        SmoothScroller.ClockForTests = () => now;
        try
        {
            Assert.True(((IScrollable)list).HandleScroll(-NativeConstants.WHEEL_DELTA * 3, horizontal: false));
            Frame(16);
            Assert.True(list.IsScrollAnimatingForTest && list.ScrollOffsetForTest >= 22, "the first frame passes no row");
            AssertNoTip(list);
            Assert.False(list.RowTooltipForTest!.IsOpen);

            Frame(5000);
            Assert.False(list.IsScrollAnimatingForTest);
            AssertTip(list, $"Tip {(RowY(0) - 2 + list.ScrollOffsetForTest) / 22}");
        }
        finally
        {
            SmoothScroller.ClockForTests = null;
        }

        void Frame(int ms)
        {
            now += ms;
            ((IFrameTickable)list).OnFrameTick(ms);
            Paint(list);
        }
    }

    [Fact]
    public void RemovingRows_UnderARestingPointer_NeverAsksForAMissingRow_AndDropsTheTip()
    {
        var list = List(items: 3);
        list.RowTooltipFor = (row, _) => $"Tip for {list.Items[row]}"; // throws for a row that is gone
        list.OnMouseMove(40, RowY(2));
        AssertTip(list, "Tip for Item 2");

        list.Items.RemoveAt(0);
        list.RefreshItems();
        AssertNoTip(list);

        list.OnMouseMove(40, RowY(0));
        AssertTip(list, "Tip for Item 1");
        list.Items.RemoveAt(0);
        Paint(list); // changed without RefreshItems
        AssertTip(list, "Tip for Item 2");
        list.Items.Clear();
        Paint(list);
        AssertNoTip(list);
    }

    [Fact]
    public void TheScrollbar_OffersNoTip()
    {
        var list = List(items: 50);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        int onTrack = list.ScrollbarTrackForTest.X + 2;

        list.OnMouseMove(40, RowY(0));
        AssertTip(list, "Tip 0");
        list.OnMouseMove(onTrack, RowY(0));
        AssertNoTip(list);
        Paint(list);
        AssertNoTip(list);

        // Rows that now fit take the strip back.
        list.Items.RemoveRange(2, 48);
        list.RefreshItems();
        Paint(list);
        AssertTip(list, "Tip 0");
    }

    [Fact]
    public void LeavingTheList_DetachesTheTip_AndAPaintDoesNotBringItBack()
    {
        var list = List(items: 2);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(0));

        list.OnMouseLeave();
        AssertNoTip(list);
        Paint(list);
        AssertNoTip(list);
    }

    [Fact]
    public void DisablingTheList_DetachesTheTip_AndEnablingItWaitsForAMove()
    {
        var list = List(items: 2);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(0));

        list.Enabled = false;
        AssertNoTip(list);
        list.OnMouseMove(40, RowY(0)); // the router forwards moves to a disabled control
        AssertNoTip(list);

        list.Enabled = true;
        Paint(list);
        AssertNoTip(list);
        list.OnMouseMove(40, RowY(0));
        AssertTip(list, "Tip 0");
    }

    [Fact]
    public void ABusyList_OrARowThatIsNotHoverable_OffersNoTip()
    {
        var list = List(items: 2);
        list.IsItemHoverable = row => row != 1;
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(1));
        AssertNoTip(list);

        list.OnMouseMove(40, RowY(0));
        list.IsBusy = true;
        Paint(list);
        AssertNoTip(list);
        list.IsBusy = false;
        Paint(list);
        AssertTip(list, "Tip 0");
    }

    [Fact]
    public void Disposing_ReleasesTheTooltip()
    {
        var list = List(items: 2);
        list.RowTooltipFor = (row, _) => $"Tip {row}";
        list.OnMouseMove(40, RowY(0));
        var tip = list.RowTooltipForTest!;

        list.Dispose();

        Assert.Null(tip.Target);
        Assert.Null(list.RowTooltipForTest);
    }

    [Fact]
    public void WithoutAShownWindow_TheTooltipNeverAttaches()
    {
        var list = List(items: 2);
        list.RowTooltipWithoutWindowForTest = false;
        list.RowTooltipFor = (row, _) => $"Tip {row}";

        list.OnMouseMove(40, RowY(0));
        Paint(list);

        Assert.Null(list.RowTooltipForTest);
    }

    [Fact]
    public void X_IsInTheCoordinatesOfThePaintedBounds_WithABorderAPaddingAndAnOffsetList()
    {
        var bounds = new Dictionary<int, Rectangle>();
        var asked = new List<(int Row, float X)>();
        var list = List(items: 3);
        list.ShowBorder = true;
        list.Padding = new Padding(30, 24, 10, 6);
        list.ItemTemplate = (ctx, item) =>
        {
            bounds[item.Index] = item.Bounds;
            ctx.FillRectangle(item.Bounds.X, item.Bounds.Y, item.Bounds.Width, item.Bounds.Height, Marker);
        };
        list.RowTooltipFor = (row, x) =>
        {
            asked.Add((row, x));
            return x >= bounds[row].X && x < bounds[row].Right ? "In bounds" : null;
        };
        var window = new Window { Width = 600, Height = 400 };
        window.Add(list);
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(70, 50, Width, 200));
        var ctx = Paint(list);
        // What the template painted is where the renderer puts it: the list's own origin is (0, 0) in both.
        var painted = ctx.Rects.Where(r => r.Op == "FillRectangle" && r.Color == Marker).ToArray();
        Assert.Equal(bounds[1].X, painted[1].X);
        Assert.True(bounds[1].X > 30);

        var router = new InputRouter(window);
        int y = 50 + bounds[1].Y + 2;
        router.HandleMouseMove(70 + (int)painted[1].X, y);
        Assert.Equal((1, (float)bounds[1].X), asked[^1]);
        AssertTip(list, "In bounds");

        router.HandleMouseMove(70 + bounds[1].X - 1, y);
        Assert.Equal((1, bounds[1].X - 1f), asked[^1]);
        AssertNoTip(list);

        int calls = asked.Count;
        router.HandleMouseMove(70 + 10, y); // in the padding: no row
        Assert.Equal(calls, asked.Count);
    }

    [Fact]
    public void OverAHostedRowControl_TheListStillHearsThePointer()
    {
        var list = List(items: 2);
        list.ItemControl = row => new Button { Text = $"Button {row}" };
        list.RowTooltipFor = (row, x) => x < 100 ? $"Tip {row}" : null;
        var window = new Window { Width = 600, Height = 400 };
        window.Add(list);
        list.IsVisualNode = true;
        Paint(list);
        Assert.Equal(2, list.RealizedItemControlCountForTest);
        var router = new InputRouter(window);

        router.HandleMouseMove(40, RowY(1));
        AssertTip(list, "Tip 1");
        router.HandleMouseMove(120, RowY(1));
        AssertNoTip(list);
    }

    private static readonly Color Marker = new(1, 2, 3);

    private static void AssertTip(ListBox list, string text)
    {
        Assert.Same(list, list.RowTooltipForTest?.Target);
        Assert.Equal(text, list.RowTooltipForTest!.Text);
    }

    private static void AssertNoTip(ListBox list) => Assert.Null(list.RowTooltipForTest?.Target);

    private static void OpenTip(ListBox list)
    {
        list.RowTooltipForTest!.AdvanceHoverClockForTest(1000);
        Assert.True(list.RowTooltipForTest.IsOpen);
        Assert.Equal(IntPtr.Zero, list.RowTooltipForTest.Handle);
    }

    private static void Click(ListBox list, int x, int y)
    {
        list.OnMouseDown(MouseButton.Left, x, y);
        list.OnMouseUp(MouseButton.Left, x, y);
        list.ClickRow(ctrl: false, shift: false);
    }

    private static ListBox List(int items)
    {
        var list = new ListBox
        {
            Width = Width,
            Height = 200,
            ItemHeight = 20,
            ShowBorder = false,
            RowTooltipWithoutWindowForTest = true,
        };
        for (int i = 0; i < items; i++)
            list.Items.Add($"Item {i}");
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(0, 0, Width, 200));
        Paint(list);
        return list;
    }

    private static RecordingDrawingContext Paint(ListBox list)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(list, ctx, list.Width, list.Height);
        return ctx;
    }
}
