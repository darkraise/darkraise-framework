namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ResizablePixelBoundsTests
{
    public ResizablePixelBoundsTests() => ThemeManager.Initialize();

    // HandleSize 0 keeps the usable extent equal to the arranged width, so the expected pixel
    // widths below read as the extent they are stated against.
    private static Resizable Split(int extent, int minPixelsA, int minPixelsB)
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f, minPixels: minPixelsA);
        r.AddPanel(new Panel(), size: 50f, minPixels: minPixelsB);
        Arrange(r, extent, 120);
        return r;
    }

    private static void Arrange(Resizable r, int w, int h)
    {
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    private static (int A, int B) Widths(Resizable r) => (r.PanelRectForTest(0).Width, r.PanelRectForTest(1).Width);

    [Fact]
    public void RoomForBothFloors_RaisesTheStarvedPanelAndShrinksTheOther()
    {
        Assert.Equal((560, 340), Widths(Split(900, 560, 180)));
    }

    [Fact]
    public void SetMinPixels_RaisesAndLowersAPanesFloor_KeepingTheDeclaredSplit()
    {
        var r = Split(600, 0, 0);

        r.SetMinPixels(1, 380);
        Arrange(r, 600, 120);
        var raised = Widths(r);
        r.SetMinPixels(1, 0);
        Arrange(r, 600, 120);

        Assert.Equal((220, 380), raised);
        Assert.Equal((300, 300), Widths(r));
        Assert.Throws<ArgumentOutOfRangeException>(() => r.SetMinPixels(2, 10));
    }

    [Fact]
    public void TighterExtent_StillSatisfiesBothFloors()
    {
        Assert.Equal((560, 140), Widths(Split(700, 560, 180)));
    }

    [Fact]
    public void FloorsExceedTheExtent_SplitInProportionToThem()
    {
        var (a, b) = Widths(Split(400, 560, 180));
        Assert.InRange(a, 302, 304);
        Assert.InRange(b, 96, 98);
        Assert.Equal(400, a + b);
    }

    [Fact]
    public void AmpleExtent_LeavesTheDeclaredPercentagesAlone()
    {
        Assert.Equal((1000, 1000), Widths(Split(2000, 560, 180)));
    }

    [Fact]
    public void MaxPixels_CapsADragThatWouldOvergrowThePanel()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f, maxPixels: 300);
        r.AddPanel(new Panel(), size: 50f);
        Arrange(r, 900, 120);

        r.ResizeFromHandleForTest(0, 600f);

        Assert.Equal((300, 600), Widths(r));
    }

    [Fact]
    public void MinPixels_StopsADragFromCrushingThePanel()
    {
        var r = Split(900, 560, 180);

        r.ResizeFromHandleForTest(0, 200f);

        Assert.Equal((560, 340), Widths(r));
    }

    [Fact]
    public void ShrinkThenGrow_ReturnsToTheDeclaredSplit()
    {
        var r = Split(900, 560, 180);
        Arrange(r, 700, 120);
        Arrange(r, 900, 120);

        Assert.Equal((560, 340), Widths(r));
    }

    [Fact]
    public void ShrinkThenGrow_ReturnsAutoPanelsToTheirEvenShare()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), minPixels: 560); // no size: an auto panel
        r.AddPanel(new Panel(), minPixels: 180);
        Arrange(r, 900, 120);
        Arrange(r, 700, 120);
        Arrange(r, 900, 120);

        Assert.Equal((560, 340), Widths(r));
    }

    [Fact]
    public void PercentageMinimum_SurvivesANeighboursPixelFloor()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 34f, minPixels: 560);
        r.AddPanel(new Panel(), size: 33f, minSize: 30f);
        r.AddPanel(new Panel(), size: 33f);
        Arrange(r, 900, 120);

        int a = r.PanelRectForTest(0).Width;
        int b = r.PanelRectForTest(1).Width;
        int c = r.PanelRectForTest(2).Width;

        Assert.Equal(560, a); // the pixel floor is met
        Assert.True(b >= 270, $"declared minSize 30% of 900 is 270px, got {b}"); // and so is the percentage minimum
        Assert.Equal(900, a + b + c);
    }

    // ── Panels that declare no pixel bounds must lay out exactly as they did before ──

    private static Resizable Unbounded()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 30f);
        r.AddPanel(new Panel(), size: 70f);
        return r;
    }

    [Fact]
    public void WithoutPixelBounds_ArrangesAtTheSamePixels()
    {
        var r = Unbounded();
        Arrange(r, 900, 120);

        var a = r.PanelRectForTest(0);
        var handle = r.HandleForTest(0);
        var b = r.PanelRectForTest(1);

        Assert.Equal(new Rectangle(0, 0, 268, 120), a);
        Assert.Equal(268, handle.X);
        Assert.Equal(8, handle.Width);
        Assert.Equal(new Rectangle(276, 0, 624, 120), b);
    }

    [Fact]
    public void WithoutPixelBounds_LayoutDoesNotDisturbTheStoredPercentages()
    {
        var r = Unbounded();
        Arrange(r, 900, 120);
        Arrange(r, 431, 120);
        Arrange(r, 1600, 120);

        Assert.Equal(30f, r.SizeForTest(0));
        Assert.Equal(70f, r.SizeForTest(1));
    }

    [Fact]
    public void WithoutPixelBounds_DragStillClampsAtThePercentageCeiling()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f, maxSize: 60f);
        r.AddPanel(new Panel(), size: 50f);
        Arrange(r, 1000, 120);

        r.ResizeFromHandleForTest(0, 800f);

        Assert.Equal((600, 400), Widths(r));
    }

    [Fact]
    public void MaxPixels_HoldsAtLayout_AndGivesTheSurplusToTheOtherPanel()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f, maxPixels: 300);
        r.AddPanel(new Panel(), size: 50f);

        Arrange(r, 2000, 120);
        Assert.Equal((300, 1700), Widths(r));

        // Below the cap the declared split applies, and widening again restores the cap.
        Arrange(r, 400, 120);
        Assert.Equal((200, 200), Widths(r));
        Arrange(r, 2000, 120);
        Assert.Equal((300, 1700), Widths(r));
    }

    [Fact]
    public void MaxPixels_GivesTheSurplusToAPanelWithoutAShareToo()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f, maxPixels: 300);
        r.AddPanel(new Panel(), size: 50f);
        r.LeftFraction = 1f;

        Arrange(r, 1000, 120);

        Assert.Equal((300, 700), Widths(r));
    }

    [Theory]
    // The second panel reaches its own ceiling with the surplus of the first.
    [InlineData(new[] { 50f, 25, 25 }, new[] { 0, 0, 0 }, new[] { 300, 450, 0 }, 1600, new[] { 300, 450, 850 })]
    // The first panel has its ceiling's size by its share already.
    [InlineData(new[] { 20f, 60, 20 }, new[] { 0, 0, 0 }, new[] { 200, 100, 0 }, 1000, new[] { 200, 100, 700 })]
    // The second panel comes short of its own floor when it makes room for the first one's.
    [InlineData(new[] { 10f, 45, 45 }, new[] { 300, 400, 0 }, new[] { 0, 0, 0 }, 1000, new[] { 300, 400, 300 })]
    public void EveryBoundHoldsAtLayout_WhenOnePanelsRoomTakesAnotherToItsBound(
        float[] shares,
        int[] floors,
        int[] ceilings,
        int extent,
        int[] expected
    )
    {
        var r = new Resizable { HandleSize = 0 };
        for (int i = 0; i < shares.Length; i++)
            r.AddPanel(new Panel(), shares[i], minPixels: floors[i], maxPixels: ceilings[i]);

        Arrange(r, extent, 120);

        Assert.Equal(expected, Enumerable.Range(0, shares.Length).Select(i => r.PanelRectForTest(i).Width));
    }

    [Fact]
    public void MaxPixels_OutranksThePercentageMinimum_OnADragAsAtLayout()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 20f, minSize: 15f, maxPixels: 300);
        r.AddPanel(new Panel());
        Arrange(r, 2560, 120); // 15% are 384 px
        Assert.Equal((300, 2260), Widths(r));

        r.ResizeFromHandleForTest(0, 299f);

        Assert.Equal((300, 2260), Widths(r));
        Assert.Equal(0.2f, r.LeftRequestedFraction, 0.001f); // nothing moved, so nothing is stored
    }

    [Fact]
    public void MinPixels_OutranksThePercentageMaximum_ForAPreferredWidthToo()
    {
        var r = new Resizable { HandleSize = 0, LeftPreferredWidth = 200 };
        r.AddPanel(new Panel(), maxSize: 40f, minPixels: 300);
        r.AddPanel(new Panel());

        Arrange(r, 600, 120); // 40% are 240 px

        Assert.Equal((300, 300), Widths(r));
    }

    // ── Collapsed panes ──

    [Fact]
    public void CollapsedPanesFloor_ClaimsNoSpace()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 50f);
        r.AddPanel(new Panel(), size: 25f);
        r.AddPanel(new Panel(), size: 25f, minPixels: 560);
        Arrange(r, 700, 120);

        r.SetPanelCollapsed(2, true);
        Arrange(r, 700, 120);

        Assert.InRange(r.PanelRectForTest(0).Width, 466, 467); // 2:1 of the whole extent
        Assert.InRange(r.PanelRectForTest(1).Width, 233, 234);
        Assert.Equal(0, r.PanelRectForTest(2).Width);
    }

    [Fact]
    public void CollapsedEditorFloor_DoesNotSqueezeTheSidebar()
    {
        var r = Split(700, 180, 560);

        r.SetPanelCollapsed(1, true);
        Arrange(r, 700, 120);

        Assert.Equal((700, 0), Widths(r));
    }

    [Fact]
    public void LonePaneAfterCollapse_FillsDespiteItsCeilings()
    {
        var r = new Resizable { HandleSize = 0 };
        r.AddPanel(new Panel(), size: 30f, maxSize: 40f, maxPixels: 300);
        r.AddPanel(new Panel(), minPixels: 560);
        Arrange(r, 1200, 120);

        r.SetPanelCollapsed(1, true);
        Arrange(r, 1200, 120);
        Assert.Equal((1200, 0), Widths(r));

        r.SetPanelCollapsed(1, false);
        Arrange(r, 1200, 120);
        Assert.Equal((300, 900), Widths(r)); // the ceiling is back with the sibling
    }

    [Fact]
    public void RestoredPane_GetsItsFloorBack()
    {
        var r = Split(900, 180, 560);
        r.SetPanelCollapsed(1, true);
        Arrange(r, 900, 120);

        r.SetPanelCollapsed(1, false);
        Arrange(r, 900, 120);

        Assert.Equal((340, 560), Widths(r));
    }
}
