namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ContainerMeasureTests
{
    public ContainerMeasureTests() => ThemeManager.Initialize();

    private sealed class ProbeChild : Control
    {
        public override Size MeasureOverride(Size available) => new(120, 40);
    }

    [Fact]
    public void ArrangedSize_DoesNotBecomeDesiredSize()
    {
        var container = new ContainerControl { IsVisualNode = true };
        container.Add(new ProbeChild());

        container.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var desired = container.Measure(new Size(800, 600));

        Assert.False(container.HasExplicitWidth);
        Assert.Equal(120, desired.Width);
        Assert.Equal(40, desired.Height);
    }

    [Fact]
    public void ExplicitSize_IsStillHonoured()
    {
        var container = new ContainerControl
        {
            IsVisualNode = true,
            Width = 300,
            Height = 200,
        };
        container.Add(new ProbeChild());

        Assert.Equal(new Size(300, 200), container.Measure(new Size(800, 600)));
    }
}
