using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Tests;

public class StackLayoutTests
{
    /// <summary>
    /// Minimal control subclass for layout testing. No HWND needed —
    /// only MeasureOverride and ArrangeOverride are exercised.
    /// </summary>
    private sealed class TestControl : Control
    {
        private readonly int _desiredWidth;
        private readonly int _desiredHeight;

        public TestControl(int desiredWidth, int desiredHeight)
        {
            _desiredWidth = desiredWidth;
            _desiredHeight = desiredHeight;
        }

        public override Size MeasureOverride(Size available) => new(_desiredWidth, _desiredHeight);

        /// <summary>
        /// Records the arranged bounds without calling Win32 MoveWindow.
        /// </summary>
        public override void ArrangeOverride(Rectangle bounds)
        {
            ArrangedBounds = bounds;
        }

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "TestControl";
    }

    [Fact]
    public void Vertical_ArrangesChildrenTopToBottom()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var a = new TestControl(100, 30);
        var b = new TestControl(100, 40);
        var c = new TestControl(100, 20);
        Control[] children = [a, b, c];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(30, b.ArrangedBounds.Y);
        Assert.Equal(70, c.ArrangedBounds.Y);
    }

    [Fact]
    public void Horizontal_ArrangesChildrenLeftToRight()
    {
        var layout = new StackLayout(Orientation.Horizontal);
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 30);
        Control[] children = [a, b];

        layout.Arrange(children, new Rectangle(0, 0, 500, 100), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X);
        Assert.Equal(60, b.ArrangedBounds.X);
    }

    [Fact]
    public void Spacing_AddsGapBetweenChildren()
    {
        var layout = new StackLayout(Orientation.Vertical, spacing: 10);
        var a = new TestControl(100, 30);
        var b = new TestControl(100, 40);
        var c = new TestControl(100, 20);
        Control[] children = [a, b, c];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(40, b.ArrangedBounds.Y); // 30 + 10
        Assert.Equal(90, c.ArrangedBounds.Y); // 40 + 40 + 10
    }

    [Fact]
    public void Margin_OffsetsChild()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var a = new TestControl(100, 30);
        var b = new TestControl(100, 40) { Margin = new Margin(5, 10, 5, 10) };
        var c = new TestControl(100, 20);
        Control[] children = [a, b, c];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(40, b.ArrangedBounds.Y); // 30 (a.Height) + 10 (b.Margin.Top)
        Assert.Equal(90, c.ArrangedBounds.Y); // 40 + 40 (b.Height) + 10 (b.Margin.Bottom)
        Assert.Equal(5, b.ArrangedBounds.X); // b.Margin.Left
        Assert.Equal(190, b.ArrangedBounds.Width); // 200 - 5 - 5 margins
    }

    [Fact]
    public void InvisibleChildren_AreSkipped()
    {
        var layout = new StackLayout(Orientation.Vertical, spacing: 5);
        var a = new TestControl(100, 30);
        var b = new TestControl(100, 40) { Visible = false };
        var c = new TestControl(100, 20);
        Control[] children = [a, b, c];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.Y);
        Assert.Equal(new Rectangle(), b.ArrangedBounds); // never arranged
        Assert.Equal(35, c.ArrangedBounds.Y); // 30 + 5 spacing (invisible b skipped)
    }

    [Fact]
    public void Vertical_ChildrenStretchToContainerWidth()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(200, a.ArrangedBounds.Width);
    }

    [Fact]
    public void Horizontal_ChildrenStretchToContainerHeight()
    {
        var layout = new StackLayout(Orientation.Horizontal);
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 500, 100), Padding.Zero);

        Assert.Equal(100, a.ArrangedBounds.Height);
    }

    [Fact]
    public void Vertical_Stretch_DoesNotOverrideExplicitChildWidth()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var a = new TestControl(120, 30) { Width = 120 };
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 400, 500), Padding.Zero);

        // Explicit width is honored, not stretched to the 400-wide container.
        Assert.Equal(120, a.ArrangedBounds.Width);
        // ...and the child is pinned to the cross-axis start.
        Assert.Equal(0, a.ArrangedBounds.X);
    }

    [Fact]
    public void Horizontal_Stretch_DoesNotOverrideExplicitChildHeight()
    {
        var layout = new StackLayout(Orientation.Horizontal) { Align = StackAlign.Stretch };
        var a = new TestControl(60, 40) { Height = 40 };
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 500, 300), Padding.Zero);

        Assert.Equal(40, a.ArrangedBounds.Height);
        Assert.Equal(0, a.ArrangedBounds.Y);
    }

    [Fact]
    public void Vertical_NonStretchChild_KeepsStretchingWhenWidthIsImplicit()
    {
        // A child that never set its Width explicitly still stretches under Stretch.
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(400, a.ArrangedBounds.Width);
    }

    /// <summary>
    /// Opts out of cross-axis stretch (<see cref="Control.StretchesCrossAxis"/> false) — the seam
    /// behind Button.FullWidth. Otherwise identical to <see cref="TestControl"/>.
    /// </summary>
    private sealed class NonStretchingControl(int desiredWidth, int desiredHeight) : Control
    {
        protected internal override bool StretchesCrossAxis => false;

        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "NonStretchingControl";
    }

    [Fact]
    public void Vertical_Stretch_NonStretchingChild_KeepsDesiredCrossSize()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var a = new NonStretchingControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 400, 500), Padding.Zero);

        // StretchesCrossAxis == false: keep the desired 60, don't stretch to the 400-wide container.
        Assert.Equal(60, a.ArrangedBounds.Width);
        // ...and start-align in the cross-axis slot, like an explicit-width child.
        Assert.Equal(0, a.ArrangedBounds.X);
    }

    [Fact]
    public void Horizontal_Stretch_NonStretchingChild_KeepsDesiredCrossSize()
    {
        var layout = new StackLayout(Orientation.Horizontal) { Align = StackAlign.Stretch };
        var a = new NonStretchingControl(60, 40);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 500, 300), Padding.Zero);

        Assert.Equal(40, a.ArrangedBounds.Height);
        Assert.Equal(0, a.ArrangedBounds.Y);
    }

    [Fact]
    public void Vertical_Stretch_StretchingChild_StillFillsCrossAxis()
    {
        // The default (StretchesCrossAxis == true) must be untouched by the seam — still stretches.
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(400, a.ArrangedBounds.Width);
    }

    [Fact]
    public void Padding_OffsetsBoundsFromEdge()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var a = new TestControl(100, 30);
        Control[] children = [a];
        var padding = new Padding(10, 20, 10, 20);

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), padding);

        Assert.Equal(10, a.ArrangedBounds.X); // padding.Left
        Assert.Equal(20, a.ArrangedBounds.Y); // padding.Top
        Assert.Equal(180, a.ArrangedBounds.Width); // 200 - 10 - 10
    }

    [Fact]
    public void Measure_Vertical_ReturnsCorrectSize()
    {
        var layout = new StackLayout(Orientation.Vertical, spacing: 5);
        var a = new TestControl(80, 30);
        var b = new TestControl(100, 40);
        Control[] children = [a, b];
        var padding = new Padding(10, 20, 10, 20);

        var size = layout.Measure(children, new Size(200, 500), padding);

        Assert.Equal(120, size.Width); // max(80, 100) + 10 + 10
        Assert.Equal(115, size.Height); // 30 + 40 + 5 + 20 + 20
    }

    [Fact]
    public void Measure_Horizontal_ReturnsCorrectSize()
    {
        var layout = new StackLayout(Orientation.Horizontal, spacing: 8);
        var a = new TestControl(60, 30);
        var b = new TestControl(80, 50);
        Control[] children = [a, b];

        var size = layout.Measure(children, new Size(500, 200), Padding.Zero);

        Assert.Equal(148, size.Width); // 60 + 80 + 8
        Assert.Equal(50, size.Height); // max(30, 50)
    }

    [Fact]
    public void Measure_InvisibleChildren_AreSkipped()
    {
        var layout = new StackLayout(Orientation.Vertical, spacing: 10);
        var a = new TestControl(100, 30);
        var b = new TestControl(100, 40) { Visible = false };
        var c = new TestControl(100, 20);
        Control[] children = [a, b, c];

        var size = layout.Measure(children, new Size(200, 500), Padding.Zero);

        Assert.Equal(60, size.Height); // 30 + 20 + 10 spacing (only 2 visible)
    }

    [Fact]
    public void Measure_WithMargins_IncludedInSize()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var a = new TestControl(100, 30) { Margin = new Margin(5, 10, 5, 10) };
        Control[] children = [a];

        var size = layout.Measure(children, new Size(200, 500), Padding.Zero);

        Assert.Equal(110, size.Width); // 100 + 5 + 5
        Assert.Equal(50, size.Height); // 30 + 10 + 10
    }

    [Fact]
    public void EmptyChildren_ReturnsEmptyOrPaddingOnlySize()
    {
        var layout = new StackLayout(Orientation.Vertical);
        Control[] children = [];
        var padding = new Padding(10, 20, 10, 20);

        var size = layout.Measure(children, new Size(200, 500), padding);

        Assert.Equal(20, size.Width); // padding only
        Assert.Equal(40, size.Height); // padding only
    }

    // ── Unbounded measure guard (CL-7) ──

    // Regression for the CL-7 bug class: before the FlowLayout guard, a Panel using FlowLayout measured
    // at StackLayout's unbounded main-axis constraint reported ~int.MaxValue width, wrapping StackLayout's
    // totalMain accumulator negative and flinging every later sibling off past the left edge.
    [Fact]
    public void Horizontal_FormerlyOffendingFlowChild_DoesNotFlingTrailingSiblingsOffscreen()
    {
        var layout = new StackLayout(Orientation.Horizontal);
        var flowChild = new Panel { Layout = new FlowLayout(hSpacing: 4, vSpacing: 4) };
        flowChild.Add(new TestControl(60, 30));
        flowChild.Add(new TestControl(80, 30));
        var sibling1 = new TestControl(50, 20);
        var sibling2 = new TestControl(60, 20);
        Control[] children = [flowChild, sibling1, sibling2];

        layout.Arrange(children, new Rectangle(0, 0, 800, 100), Padding.Zero);

        Assert.InRange(sibling1.ArrangedBounds.X, 0, 800);
        Assert.InRange(sibling2.ArrangedBounds.X, 0, 800);
        Assert.True(sibling2.ArrangedBounds.X > sibling1.ArrangedBounds.X);
    }

    // The consumer-side tripwire StackLayout carries at :52 (a Debug.Assert, so it only fires in Debug
    // builds) is exercised by StackLayoutTraceListenerTests, isolated in its own serial collection
    // because it swaps the process-global Trace.Listeners.

    // ── Safe alignment (CL-8) ──

    // §13.6: an oversized centered/end-aligned child must fall back to Start so only the
    // trailing edge is lost — the cross-axis offset must never go negative.
    [Fact]
    public void Center_OversizedChild_ArrangesAtStartOffset()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center };
        var a = new TestControl(300, 30); // wider than the 200-wide container
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X); // leading edge visible, not negative
    }

    [Fact]
    public void End_OversizedChild_ArrangesAtStartOffset()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.End };
        var a = new TestControl(300, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(0, a.ArrangedBounds.X);
    }

    [Fact]
    public void Center_BoundedChild_IsByteIdenticalToPreCl8Behavior()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Center };
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(70, a.ArrangedBounds.X); // (200 - 60) / 2
    }

    [Fact]
    public void End_BoundedChild_IsByteIdenticalToPreCl8Behavior()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.End };
        var a = new TestControl(60, 30);
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(140, a.ArrangedBounds.X); // 200 - 60
    }

    // ── Stretch capped by a child's Max (req 6 slice — cap only, no re-flow of siblings) ──

    [Fact]
    public void Stretch_ChildWithMaxWidth_CapsToMaxAndStartAligns()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var a = new TestControl(60, 30) { MaxWidth = 150 };
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(150, a.ArrangedBounds.Width); // capped, not stretched to the full 400
        Assert.Equal(0, a.ArrangedBounds.X); // start-aligned in its slot
    }

    [Fact]
    public void Stretch_MaxAboveCrossExtent_IsInert()
    {
        var layout = new StackLayout(Orientation.Horizontal) { Align = StackAlign.Stretch };
        var a = new TestControl(60, 30) { MaxHeight = 200 }; // above the 100-tall crossExtent
        Control[] children = [a];

        layout.Arrange(children, new Rectangle(0, 0, 500, 100), Padding.Zero);

        Assert.Equal(100, a.ArrangedBounds.Height);
    }

    // ── Per-child cross budget (§M #41) ──

    private sealed class RecordingTestControl(int desiredWidth, int desiredHeight) : Control
    {
        public Size LastAvailable { get; private set; }

        public override Size MeasureOverride(Size available)
        {
            LastAvailable = available;
            return new Size(desiredWidth, desiredHeight);
        }

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "RecordingTestControl";
    }

    [Fact]
    public void Measure_Vertical_MarginedChild_CrossBudgetExcludesOwnMarginNotJustPadding()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var recorder = new RecordingTestControl(50, 30) { Margin = new Margin(10, 0, 20, 0) };
        Control[] children = [recorder];
        var padding = new Padding(5, 0, 5, 0);

        layout.Measure(children, new Size(200, 500), padding);

        // available.Width(200) - padding.Horizontal(10) - the child's own Margin.Horizontal(30) = 160.
        Assert.Equal(160, recorder.LastAvailable.Width);
    }

    [Fact]
    public void Measure_Horizontal_MarginedChild_CrossBudgetExcludesOwnMarginNotJustPadding()
    {
        var layout = new StackLayout(Orientation.Horizontal);
        var recorder = new RecordingTestControl(50, 30) { Margin = new Margin(0, 10, 0, 20) };
        Control[] children = [recorder];
        var padding = new Padding(0, 5, 0, 5);

        layout.Measure(children, new Size(500, 200), padding);

        // available.Height(200) - padding.Vertical(10) - the child's own Margin.Vertical(30) = 160.
        Assert.Equal(160, recorder.LastAvailable.Height);
    }

    [Fact]
    public void Measure_Vertical_MarginWiderThanAvailable_CrossBudgetFloorsAtZero()
    {
        var layout = new StackLayout(Orientation.Vertical);
        var recorder = new RecordingTestControl(50, 30) { Margin = new Margin(30, 0, 30, 0) };
        Control[] children = [recorder];

        layout.Measure(children, new Size(40, 500), Padding.Zero);

        Assert.Equal(0, recorder.LastAvailable.Width);
    }

    [Fact]
    public void MeasureArrangeAgreement_Vertical_StretchChildWithMargin_CrossBudgetsMatch()
    {
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };
        var recorder = new RecordingTestControl(50, 30) { Margin = new Margin(10, 0, 20, 0) };
        Control[] children = [recorder];

        layout.Measure(children, new Size(200, 500), Padding.Zero);
        var measuredCrossBudget = recorder.LastAvailable.Width;

        layout.Arrange(children, new Rectangle(0, 0, 200, 500), Padding.Zero);

        Assert.Equal(measuredCrossBudget, recorder.ArrangedBounds.Width);
    }

    [Fact]
    public void MeasureArrangeAgreement_Horizontal_StretchChildWithMargin_CrossBudgetsMatch()
    {
        var layout = new StackLayout(Orientation.Horizontal) { Align = StackAlign.Stretch };
        var recorder = new RecordingTestControl(50, 30) { Margin = new Margin(0, 15, 0, 5) };
        Control[] children = [recorder];

        layout.Measure(children, new Size(500, 100), Padding.Zero);
        var measuredCrossBudget = recorder.LastAvailable.Height;

        layout.Arrange(children, new Rectangle(0, 0, 500, 100), Padding.Zero);

        Assert.Equal(measuredCrossBudget, recorder.ArrangedBounds.Height);
    }
}
