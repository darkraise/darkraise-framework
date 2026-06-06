using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class RetainedLayoutTests
{
    private sealed class TestControl(int desiredWidth, int desiredHeight) : Control
    {
        public Rectangle ArrangedBounds { get; private set; }

        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        protected override string GetWindowClassName() => "RetainedLayoutTestControl";
    }

    public RetainedLayoutTests() => ThemeManager.Initialize();

    [Fact]
    public void Panel_PerformLayout_ArrangesVisualChildren()
    {
        var panel = new Panel
        {
            Layout = new StackLayout(Orientation.Vertical, spacing: 8),
            Width = 300,
            Height = 200,
            IsVisualNode = true,
        };

        var first = new TestControl(100, 40);
        var second = new TestControl(100, 30);
        panel.Add(first);
        panel.Add(second);

        panel.PerformLayout();

        Assert.Equal(new Rectangle(0, 0, 300, 40), first.ArrangedBounds);
        Assert.Equal(new Rectangle(0, 48, 300, 30), second.ArrangedBounds);
    }

    [Fact]
    public void Card_PerformLayout_FillsSingleVisualChild_WhenHeightIsExplicit()
    {
        var card = new Card
        {
            Width = 320,
            Height = 180,
            IsVisualNode = true,
        };

        var child = new TestControl(50, 50);
        card.Add(child);

        card.PerformLayout();

        Assert.Equal(new Rectangle(16, 16, 288, 148), child.ArrangedBounds);
    }

    [Fact]
    public void Card_PerformLayout_HonorsExplicitChildSize_InsteadOfFilling()
    {
        var card = new Card
        {
            Width = 320,
            Height = 180,
            IsVisualNode = true,
        };

        var child = new TestControl(50, 50) { Width = 50, Height = 50 };
        card.Add(child);

        card.PerformLayout();

        // Explicitly-sized child keeps its size and pins to the content-box top-left
        // rather than being stretched to fill (16,16,288,148).
        Assert.Equal(new Rectangle(16, 16, 50, 50), child.ArrangedBounds);
    }
}
