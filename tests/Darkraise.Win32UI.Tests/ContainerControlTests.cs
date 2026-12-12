namespace Darkraise.Win32UI.Tests;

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

        /// <summary>
        /// When set, every relayout pins each child to exactly this rectangle instead of delegating
        /// to <see cref="Control.Layout"/> — standing in for an ancestor (a fixed-height dock slot, a
        /// splitter region) that clamps a child regardless of what that child measures.
        /// </summary>
        public Rectangle? FixedChildSlot { get; set; }

        public int LayoutCount { get; private set; }

        public override void PerformLayout()
        {
            LayoutCount++;
            if (FixedChildSlot is { } slot)
            {
                foreach (var child in Children)
                    child.ArrangeOverride(slot);
            }
            else if (Layout is not null)
            {
                Layout.Arrange(Children, ClientBounds, Padding);
            }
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

        Assert.Equal(90, pane.Height);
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

        Assert.Equal(90, wrapper.Height);
    }

    /// <summary>
    /// The negative case the original comment's cost promise depends on: a child that still fits
    /// inside bounds the container already has must not trigger a walk-up. Pins exactly the
    /// regression a future edit loosening the growth check (e.g. <c>&gt;</c> to <c>!=</c>) would
    /// cause silently — a cross-axis Stretch child's own measured width is ordinarily smaller than
    /// the container's current (stretched) width, so an any-difference check would misfire on this
    /// exact shape even though nothing has overflowed.
    /// </summary>
    [Fact]
    public void AddingAChildThatStillFitsDoesNotWalkUp()
    {
        var host = new FakeHost { ClientBounds = new Rectangle(0, 0, 200, 300), Layout = new StackLayout(Orientation.Vertical) };
        var pane = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(pane);

        // Grow pane to 50px via a tall child, then remove it. Removal only checks for shrinkage
        // (deliberately not attempted - see RequestHostLayoutIfNeeded's remarks), so pane keeps its
        // 50px of headroom with nothing in it.
        var tallChild = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 50,
        };
        pane.Add(tallChild);
        Assert.Equal(50, pane.Height);
        pane.Remove(tallChild);
        Assert.Equal(50, pane.Height);

        var before = host.LayoutCount;

        // A short child comfortably within that 50px of headroom: pane's content still fits.
        var shortChild = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 10,
        };
        pane.Add(shortChild);

        Assert.Equal(50, pane.Height);
        Assert.Equal(before, host.LayoutCount);
    }

    /// <summary>
    /// v0.7c review finding: the probe compares natural size against the bounds this container was
    /// last GIVEN, not against what it asked for - so a container an ancestor permanently clamps
    /// below its content's natural size (a content-hugging panel in a fixed-height dock slot, say)
    /// would otherwise re-fail the exact same walk-up on every single Add, since nothing about that
    /// comparison ever stops being true. <see cref="FakeHost.FixedChildSlot"/> reproduces the clamp
    /// directly: every relayout pins the child to that rectangle no matter what it measures.
    /// </summary>
    [Fact]
    public void PersistentlyOverflowingContentWalksUpOnlyOnce()
    {
        var host = new FakeHost { FixedChildSlot = new Rectangle(0, 0, 200, 50) };
        var pane = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(pane);
        Assert.Equal(50, pane.Height); // the host clamps pane to its fixed slot regardless of content
        var before = host.LayoutCount;

        for (int i = 0; i < 5; i++)
            pane.Add(
                new Panel
                {
                    IsVisualNode = true,
                    Width = 100,
                    Height = 30,
                }
            );

        // 5 * 30px = 150px, well past the clamped 50px slot after the second Add - every Add from
        // there on re-discovers the exact same overflow the walk-up already tried and failed to fix.
        Assert.Equal(50, pane.Height);
        Assert.Equal(before + 1, host.LayoutCount);
    }

    private sealed class CountingPanel : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout()
        {
            LayoutCount++;
            base.PerformLayout();
        }
    }

    private static Panel Block(int height) =>
        new()
        {
            IsVisualNode = true,
            Width = 100,
            Height = height,
        };

    private static (FakeHost Host, CountingPanel Panel) HostedPanel(int children)
    {
        var host = new FakeHost
        {
            ClientBounds = new Rectangle(0, 0, 200, 100_000),
            Layout = new StackLayout(Orientation.Vertical),
        };
        var panel = new CountingPanel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        host.Add(panel);
        for (var i = 0; i < children; i++)
            panel.Add(Block(10));
        return (host, panel);
    }

    [Fact]
    public void ReplaceChildren_lays_out_once()
    {
        var (host, panel) = HostedPanel(300);
        var (twinHost, twin) = HostedPanel(300);
        Assert.Equal(3000, panel.Height);
        var next = Enumerable.Range(0, 300).Select(_ => Block(20)).ToArray();
        var (hostBefore, panelBefore) = (host.LayoutCount, panel.LayoutCount);
        var (twinHostBefore, twinBefore) = (twinHost.LayoutCount, twin.LayoutCount);

        panel.ReplaceChildren(next);
        twin.Add(Block(20));

        Assert.Equal(next, panel.Children);
        Assert.Equal(6000, panel.Height);
        Assert.Equal(1, host.LayoutCount - hostBefore);
        Assert.Equal(1, twinHost.LayoutCount - twinHostBefore);
        Assert.Equal(twin.LayoutCount - twinBefore, panel.LayoutCount - panelBefore);
        Assert.Equal(2, panel.LayoutCount - panelBefore);
    }

    private sealed class RecordingLayout : ILayoutManager
    {
        public List<Control> Removed { get; } = [];

        public Size Measure(IReadOnlyList<Control> children, Size available, Padding padding) => Size.Empty;

        public void Arrange(IReadOnlyList<Control> children, Rectangle bounds, Padding padding) { }

        public void OnChildRemoved(Control child) => Removed.Add(child);
    }

    [Fact]
    public void ReplaceChildren_keeps_shared_children()
    {
        var layout = new RecordingLayout();
        var parent = new Panel { IsVisualNode = true, Layout = layout };
        var (a, b, c) = (new Panel(), new Panel(), new Panel());
        parent.Add(a);
        parent.Add(b);
        parent.Add(c);
        var nested = new Panel();
        var d = new Panel();
        d.Add(nested);
        Assert.False(d.IsVisualNode);

        // A query over the live children: it must be read before the first of them goes.
        parent.ReplaceChildren(parent.Children.Where(child => child == c).Append(d).Append(a));

        Assert.Equal([c, d, a], parent.Children);
        Assert.False(a.IsDisposed);
        Assert.False(c.IsDisposed);
        Assert.Same(parent, a.Parent);
        Assert.Same(parent, c.Parent);
        Assert.True(b.IsDisposed);
        Assert.Null(b.Parent);
        Assert.Equal([b], layout.Removed);
        Assert.Same(parent, d.Parent);
        Assert.True(d.IsVisualNode);
        Assert.True(nested.IsVisualNode);
        Assert.Same(parent.OwnerWindow, d.OwnerWindow);

        parent.ReplaceChildren([]);
        Assert.Empty(parent.Children);
        Assert.All(new[] { a, c, d, nested }, child => Assert.True(child.IsDisposed));
    }

    [Fact]
    public void ReplaceChildren_refuses_nulls_and_duplicates()
    {
        var parent = new Panel { IsVisualNode = true };
        var (a, b) = (new Panel(), new Panel());
        parent.Add(a);
        parent.Add(b);

        Assert.Throws<ArgumentException>(() => parent.ReplaceChildren([a, null!]));
        Assert.Throws<ArgumentException>(() => parent.ReplaceChildren([a, a]));
        Assert.Throws<ArgumentNullException>(() => parent.ReplaceChildren(null!));

        Assert.Equal([a, b], parent.Children);
        Assert.False(b.IsDisposed);
    }
}
