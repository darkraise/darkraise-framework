using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec D11 and A11: flipping Visible inside the host's layout re-enters it exactly once and ends where a flip before it would.
[Collection("ThemeManager")]
public sealed class VisibleDuringLayoutTests
{
    public VisibleDuringLayoutTests() => ThemeManager.Initialize();

    sealed class CountingPanel : Panel
    {
        public Control? FlipDuringLayout;
        public int Depth;
        public int MaxDepth;

        public override void PerformLayout()
        {
            Depth++;
            MaxDepth = Math.Max(MaxDepth, Depth);
            try
            {
                if (FlipDuringLayout is { } child)
                {
                    FlipDuringLayout = null;
                    child.Visible = false;
                }
                Layout!.Arrange(Children, new Rectangle(0, 0, 300, 300), Padding);
            }
            finally
            {
                Depth--;
            }
        }
    }

    static (CountingPanel Host, Label A, Label B) Host()
    {
        var host = new CountingPanel { Layout = new StackLayout(Orientation.Vertical) };
        var a = new Label { Text = "first" };
        var b = new Label { Text = "second" };
        host.Add(a);
        host.Add(b);
        return (host, a, b);
    }

    [Fact]
    public void FlippingVisibleInsideTheLayout_NestsOnce_AndEndsAsFlippingItBefore()
    {
        var (before, beforeA, beforeB) = Host();
        beforeA.Visible = false;
        before.PerformLayout();

        var (inside, insideA, insideB) = Host();
        inside.MaxDepth = 0;
        inside.FlipDuringLayout = insideA;
        inside.PerformLayout();

        Assert.Equal(2, inside.MaxDepth);
        Assert.False(insideA.Visible);
        Assert.True(insideB.Bounds.Width > 0);
        Assert.Equal(beforeB.Bounds, insideB.Bounds);
    }
}
