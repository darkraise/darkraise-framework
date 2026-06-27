namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DockPaneTests
{
    public DockPaneTests() => ThemeManager.Initialize();

    private sealed class Fixed(int w, int h) : Control
    {
        public override Size MeasureOverride(Size available) => new(w, h);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "DockPaneFixed";
    }

    [Fact]
    public void Right_ContentSized_MeasuresContentWidth_FillsHeight()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(120, size.Width); // docked axis = content width
        Assert.Equal(300, size.Height); // cross axis fills
    }

    [Fact]
    public void Bottom_ContentSized_MeasuresContentHeight_FillsWidth()
    {
        var pane = new DockPane { Edge = DockEdge.Bottom, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(400, size.Width);
        Assert.Equal(40, size.Height);
    }

    [Fact]
    public void FixedExtent_OverridesContentSize()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 260,
            Content = new Fixed(120, 40),
        };
        Assert.Equal(260, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void Extent_ClampedToMinMax()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 1000,
            MaxExtent = 300,
        };
        Assert.Equal(300, pane.MeasureOverride(new Size(400, 300)).Width);

        var pane2 = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 50,
            MinExtent = 120,
        };
        Assert.Equal(120, pane2.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void IsOpen_False_DrivesExtentToZero_OverTicks()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false);
        Assert.Equal(1.0, pane.OpenProgressForTests, 2); // starts fully open
        pane.TickForTests();
        Assert.InRange(pane.OpenProgressForTests, 0.0, 0.99); // eased partway
        for (int i = 0; i < 60; i++)
            pane.TickForTests();
        Assert.Equal(0.0, pane.OpenProgressForTests, 2); // settled closed
        Assert.Equal(0, pane.MeasureOverride(new Size(400, 300)).Width); // extent collapsed
    }

    [Fact]
    public void FullyClosed_ExtentIsZero()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // fully closed (fraction 0)
        Assert.Equal(0, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void MidFlight_Animation_ExtentScalesWithProgress()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false); // _openFraction starts at 1.0, heading to 0

        for (int i = 0; i < 5; i++)
            pane.TickForTests(16f); // 5 × 16 ms = 80 ms into a 200 ms transition

        double progress = pane.OpenProgressForTests;
        Assert.InRange(progress, 0.05, 0.95); // strictly mid-range

        int w = pane.MeasureOverride(new Size(400, 300)).Width;
        Assert.InRange(w, 1, 199); // not zero, not full extent
    }

    [Fact]
    public void GripArrangedBeforeContent_WhenContentSetFirst()
    {
        var content = new Fixed(120, 300);
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.Content = content; // content registered BEFORE grip
        pane.ShowResizeGrip = true; // grip added second

        var layout = (DockLayout)pane.Layout!;
        layout.Arrange(pane.Children, new Rectangle(0, 0, 200, 300), pane.Padding);

        // Grip (Left, 8 px) must consume first; content Fill must begin at offset 8.
        Assert.Equal(DockPaneResizeGrip.Thickness, content.ArrangedBounds.X);
    }

    [Fact]
    public void SetExtentFromDrag_ClampsToBounds()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            MinExtent = 120,
            MaxExtent = 320,
        };
        pane.SetExtentFromDrag(400);
        Assert.Equal(320, pane.Extent);
        pane.SetExtentFromDrag(50);
        Assert.Equal(120, pane.Extent);
        pane.SetExtentFromDrag(260);
        Assert.Equal(260, pane.Extent);
    }

    [Fact]
    public void ShowResizeGrip_AddsGripChild_OnlyInFixedMode()
    {
        var fixedPane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            ShowResizeGrip = true,
        };
        Assert.Contains(fixedPane.Children, c => c is DockPaneResizeGrip);

        var contentPane = new DockPane { Edge = DockEdge.Right, ShowResizeGrip = true }; // Extent 0 => content-sized
        Assert.DoesNotContain(contentPane.Children, c => c is DockPaneResizeGrip);
    }

    [Fact]
    public void CrossExtent_NonZero_WhenDockedAxisCollapsed()
    {
        // A collapsed Right pane has Width 0 but Height > 0; the animation gate must use the cross axis.
        var right = new DockPane { Edge = DockEdge.Right };
        right.IsVisualNode = true;
        right.ArrangeOverride(new Rectangle(0, 0, 0, 120));
        Assert.True(right.CrossExtentForTests > 0);

        var bottom = new DockPane { Edge = DockEdge.Bottom };
        bottom.IsVisualNode = true;
        bottom.ArrangeOverride(new Rectangle(0, 0, 200, 0));
        Assert.True(bottom.CrossExtentForTests > 0);
    }

    [Fact]
    public void CollapsedExtent_ClosedRestsAtCollapsed_NotZero()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
        };
        // Open (default fraction 1) measures the full extent.
        Assert.Equal(200, pane.MeasureOverride(new Size(400, 300)).Width);

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // settle closed (fraction 0)
        Assert.Equal(40, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void CollapsedExtent_MidFlight_BetweenCollapsedAndOpen()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
        };
        pane.BeginToggleForTests(open: false);
        pane.TickForTests(); // ~one frame in
        int w = pane.MeasureOverride(new Size(400, 300)).Width;
        Assert.InRange(w, 41, 199);
    }

    [Fact]
    public void CollapsedTab_Click_Reopens()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
            Title = "Inspector",
        };
        pane.IsOpen = false; // snaps (no window): closed
        Assert.False(pane.IsOpen);

        var tab = new DockPaneCollapsedTab(pane);
        tab.OnMouseUp(MouseButton.Left, 5, 5);
        Assert.True(pane.IsOpen);
    }

    private sealed class Stub : Control
    {
        public override Size MeasureOverride(Size available) => new(120, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "DockPaneStub";
    }

    [Fact]
    public void Collapse_ShowsTab_HidesContent_ThenExpandReverses()
    {
        var content = new Stub();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
            Content = content,
        };

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // settle closed

        var tab = pane.Children.OfType<DockPaneCollapsedTab>().Single();
        Assert.True(tab.Visible);
        Assert.False(content.Visible);

        pane.IsOpen = true; // snaps open (no window)
        Assert.True(content.Visible);
        Assert.False(tab.Visible);
    }

    [Fact]
    public void Topology_ChangeWhileCollapsed_KeepsSingleVisibleFill()
    {
        var content = new Stub();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
            Content = content,
        };

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // settle collapsed — tab is showing

        // Reassign content while already collapsed
        var newContent = new Stub();
        pane.Content = newContent;

        var tab = pane.Children.OfType<DockPaneCollapsedTab>().Single();
        Assert.True(tab.Visible);
        Assert.False(newContent.Visible);
    }

    private sealed class StubConductor : OneActiveConductor<DarkraiseScreen> { }

    [Fact]
    public void AppShell_DocksRightAndBottomPanels_AsSiblingsOfContent()
    {
        var shell = new AppShell { ShowSidebar = false };
        var right = new DockPane { Edge = DockEdge.Right, Extent = 100 };
        var bottom = new DockPane { Edge = DockEdge.Bottom, Extent = 60 };
        shell.RightPanel = right;
        shell.BottomPanel = bottom;
        shell.Bind(new StubConductor(), []);

        Assert.Contains(right, shell.Children);
        Assert.Contains(bottom, shell.Children);
    }
}
