// tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class RichTooltipTests
{
    public RichTooltipTests() => ThemeManager.Initialize();

    private sealed class Illustration : Control
    {
        public override Size MeasureOverride(Size available) => new(64, 40);
    }

    private static StackPanel Root(Tooltip tip) => Assert.IsType<StackPanel>(tip.Content);

    [Fact]
    public void AttachReturnsAPlainTooltipOnTheTarget_WithItsOwnDelayAndCursorAnchor()
    {
        var target = new Button { Text = "Brush" };

        var tip = RichTooltip.Attach(target, "Brush", "B", "Paints with the foreground color.");

        Assert.Same(target, tip.Target);
        Assert.Null(tip.Text);
        Assert.NotNull(tip.Content);
        Assert.Equal(500, tip.OpenDelay.TotalMilliseconds);
        Assert.True(tip.AnchorToCursor);
    }

    [Fact]
    public void ThePopupIs264Wide_WhateverItHolds()
    {
        var full = RichTooltip.Attach(
            new Button(),
            "Healing Brush",
            "J",
            "Blends sampled texture into the target.",
            new Illustration()
        );
        var bare = RichTooltip.Attach(new Button(), "Move");

        Assert.Equal(RichTooltip.Width, full.MeasurePopupContentForTest().Width);
        Assert.Equal(RichTooltip.Width, bare.MeasurePopupContentForTest().Width);
        Assert.Equal(264, RichTooltip.Width);
    }

    [Fact]
    public void TheLayoutIsTitleWithShortcutChip_ThenDescription_ThenIllustration()
    {
        var picture = new Illustration();

        var tip = RichTooltip.Attach(new Button(), "Healing Brush", "J", "Blends sampled texture into the target.", picture);

        var root = Root(tip);
        Assert.Equal(3, root.Children.Count);
        var header = Assert.IsType<DockPanel>(root.Children[0]);
        var chip = Assert.Single(header.Children.OfType<Kbd>());
        Assert.Equal("J", chip.Text);
        Assert.Equal(DockPosition.Right, header.GetDock(chip));
        var title = Assert.Single(header.Children.OfType<Label>());
        Assert.Equal("Healing Brush", title.Text);
        Assert.Equal(ThemeManager.Current.FontWeightBold, title.FontWeight);
        var description = Assert.IsType<Label>(root.Children[1]);
        Assert.Equal("Blends sampled texture into the target.", description.Text);
        Assert.Equal(ThemeColor.Muted, description.TextColor);
        Assert.True(description.Wrap);
        Assert.Same(picture, root.Children[2]);
    }

    [Fact]
    public void PartsThatAreNotGivenAreNotBuilt()
    {
        var tip = RichTooltip.Attach(new Button(), "Move");

        var root = Root(tip);
        var header = Assert.IsType<DockPanel>(Assert.Single(root.Children));
        Assert.Empty(header.Children.OfType<Kbd>());
        Assert.Single(header.Children.OfType<Label>());
    }

    [Fact]
    public void TheContentFillsTheWidthInsideTheInsets()
    {
        var tip = RichTooltip.Attach(new Button(), "Move", "V");

        var insets = tip.ContentInsets!.Value;
        Assert.Equal(new Padding(ThemeManager.Current.SpacingSm), insets);
        Assert.Equal(RichTooltip.Width - insets.Horizontal, Root(tip).Width);
        Assert.Equal(RichTooltip.Width, tip.MaxWidth);
    }
}
