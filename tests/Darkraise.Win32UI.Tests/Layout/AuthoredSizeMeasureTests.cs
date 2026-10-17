namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AuthoredSizeMeasureTests
{
    public AuthoredSizeMeasureTests() => ThemeManager.Initialize();

    [Fact]
    public void A_horizontal_segmented_control_measures_its_authored_width_after_a_wider_arrange()
    {
        var segmented = new SegmentedControl { Width = 100 };
        segmented.AddItem("One");
        segmented.AddItem("Two");

        segmented.ArrangeOverride(new Rectangle(0, 0, 140, 28));

        Assert.Equal(100, segmented.Measure(new Size(300, 300)).Width);
    }

    [Fact]
    public void A_container_with_both_sizes_explicit_measures_its_authored_size_after_another_arrange()
    {
        var container = new ContainerControl { Width = 100, Height = 40 };

        container.ArrangeOverride(new Rectangle(0, 0, 140, 60));

        Assert.Equal(new Size(100, 40), container.Measure(new Size(300, 300)));
    }
}
