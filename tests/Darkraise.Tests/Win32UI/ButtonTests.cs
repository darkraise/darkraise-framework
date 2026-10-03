namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Button placement measure pins: the stacked (icon-above-label) shape, and the guarantee that it
/// leaves the horizontal Leading/Trailing path alone.
/// </summary>
[Collection("ThemeManager")]
public class ButtonTests
{
    public ButtonTests() => ThemeManager.Initialize();

    [Fact]
    public void IconAbove_MeasuresTallerAndNarrowerThanLeading()
    {
        var leading = new Button
        {
            Text = "Operation",
            Icon = IconKind.Boxes,
            Size = ButtonSize.Sm,
        };
        var above = new Button
        {
            Text = "Operation",
            Icon = IconKind.Boxes,
            Size = ButtonSize.Sm,
            IconPosition = Button.IconPlacement.Above,
        };

        var flat = leading.Measure(new Size(int.MaxValue, int.MaxValue));
        var stacked = above.Measure(new Size(int.MaxValue, int.MaxValue));

        // Stacking trades width for height: the icon leaves the text's row.
        Assert.True(stacked.Height > flat.Height, $"stacked {stacked.Height} vs flat {flat.Height}");
        Assert.True(stacked.Width < flat.Width, $"stacked {stacked.Width} vs flat {flat.Width}");
    }

    [Fact]
    public void IconAbove_LeavesLeadingAndTrailingUntouched()
    {
        var leading = new Button
        {
            Text = "Ship",
            Icon = IconKind.Boxes,
            Size = ButtonSize.Sm,
        };
        var trailing = new Button
        {
            Text = "Ship",
            Icon = IconKind.Boxes,
            Size = ButtonSize.Sm,
            IconPosition = Button.IconPlacement.Trailing,
        };

        // Both put the icon on the text's row, so they measure identically. A regression here means
        // the Above branch leaked into the horizontal path.
        Assert.Equal(
            leading.Measure(new Size(int.MaxValue, int.MaxValue)),
            trailing.Measure(new Size(int.MaxValue, int.MaxValue))
        );
    }

    [Fact]
    public void PerformClick_RaisesClickOnAnEnabledButton()
    {
        int clicks = 0;
        var button = new Button { Text = "Resize" };
        button.Click += () => clicks++;

        button.PerformClick();

        Assert.Equal(1, clicks);
    }

    [Fact]
    public void PerformClick_DoesNothingOnADisabledButton()
    {
        int clicks = 0;
        var button = new Button { Text = "Resize", Enabled = false };
        button.Click += () => clicks++;

        button.PerformClick();

        Assert.Equal(0, clicks);
    }

    [Fact]
    public void PerformClick_DoesNothingOnABusyButton()
    {
        int clicks = 0;
        var button = new Button { Text = "Resize", IsBusy = true };
        button.Click += () => clicks++;

        button.PerformClick();

        Assert.Equal(0, clicks);
    }
}
