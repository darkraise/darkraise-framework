namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class ContainerControlTests
{
    [Fact]
    public void BringToFront_MovesTheChildToTheEnd()
    {
        var parent = new Panel();
        var a = new Panel();
        var b = new Panel();
        parent.Add(a);
        parent.Add(b);

        parent.BringToFront(a);

        Assert.Same(a, parent.Children[^1]);
        Assert.Same(b, parent.Children[0]);
    }

    [Fact]
    public void BringToFront_IsANoOpForAControlThatIsNotAChild()
    {
        var parent = new Panel();
        var a = new Panel();
        parent.Add(a);

        parent.BringToFront(new Panel());

        Assert.Same(a, Assert.Single(parent.Children));
    }

    /// <summary>
    /// Stands in for a real render host without needing a live HWND. A plain <see cref="Panel"/>'s own
    /// <see cref="Panel.PerformLayout"/> is a no-op unless it is either a visual node or has a created
    /// <see cref="Control.Handle"/> — neither of which a unit test can give it — so this overrides
    /// straight past that gate and arranges children against a fixed, test-supplied client rectangle
    /// every time it is asked, exactly what a real HWND's WM_SIZE-driven layout would do and exactly
    /// what <see cref="Control.RequestHostLayout"/> is looking for when it walks up past visual-node
    /// ancestors (<c>IsVisualNode</c> stays false here on purpose, so that walk stops at this host).
    /// </summary>
    private sealed class FakeHost : Panel
    {
        public Rectangle ClientBounds { get; set; }
        public int LayoutCount { get; private set; }

        public override void PerformLayout()
        {
            LayoutCount++;
            if (Layout is not null)
                Layout.Arrange(Children, ClientBounds, Padding);
        }
    }

    /// <summary>
    /// v0.7b's finding, reproduced at the level it actually lives: <see cref="ContainerControl.Add"/>
    /// only asked the render host to relayout while this container's OWN size was still zero. A
    /// container that already has a real (small, content-driven) size from an earlier Add kept that
    /// size forever afterward even after a taller child made it wrong — the Properties panel staying
    /// pinned to its placeholder height while real fields grew past it, so a click on the overflow
    /// hit-tested into whichever control happened to sit underneath instead.
    /// </summary>
    [Fact]
    public void AddingATallerChildResizesAnAlreadyMeasuredContainer()
    {
        var host = new FakeHost { ClientBounds = new Rectangle(0, 0, 200, 300), Layout = new StackLayout(Orientation.Vertical) };
        var pane = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(pane);

        // "measured at a placeholder size": with only a short child, pane hugs a small height.
        var placeholder = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 10,
        };
        pane.Add(placeholder);
        Assert.Equal(10, pane.Height);

        var tallChild = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 80,
        };
        pane.Add(tallChild);

        Assert.True(pane.Height >= 90, $"expected pane to grow to fit its taller content, but stayed at {pane.Height}");
    }

    /// <summary>
    /// The real defect nests one level deeper than the container that actually received the
    /// <see cref="ContainerControl.Add"/> call: a Collapsible-style wrapper never gets an Add of its
    /// own when its already-attached content host swaps in taller children, so it can only pick up
    /// the change by being asked to re-measure — which happens only if the walk-up this task adds
    /// actually reaches a real host, and every visual-node ancestor along the way re-delegates its own
    /// Measure instead of trusting a cached size, exactly as every <see cref="Panel"/>-derived control
    /// already does via HasExplicitWidth/HasExplicitHeight.
    /// </summary>
    [Fact]
    public void GrowingContentPropagatesThroughAWrappingContainer()
    {
        var host = new FakeHost { ClientBounds = new Rectangle(0, 0, 200, 300), Layout = new StackLayout(Orientation.Vertical) };
        var wrapper = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(wrapper);

        var formHost = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        wrapper.Add(formHost);

        var placeholder = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 10,
        };
        formHost.Add(placeholder);
        Assert.Equal(10, wrapper.Height);

        var tallChild = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 80,
        };
        formHost.Add(tallChild);

        Assert.True(
            wrapper.Height >= 90,
            $"expected the wrapping container to grow along with its inner content, but stayed at {wrapper.Height}"
        );
    }
}
