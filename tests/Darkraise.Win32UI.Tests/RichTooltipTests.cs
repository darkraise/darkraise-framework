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
    public void ALongDescriptionWrapsAt264Wide_AndGrowsThePopup()
    {
        var oneLine = RichTooltip.Attach(new Button(), "Brush", "B", "Paints.");
        var wrapped = RichTooltip.Attach(
            new Button(),
            "Brush",
            "B",
            "Paints with the foreground color. Hold Alt to sample a color from the canvas, and Shift to draw a straight line from the last point."
        );

        var (_, oneLineHeight) = oneLine.MeasurePopupContentForTest();
        var (wrappedWidth, wrappedHeight) = wrapped.MeasurePopupContentForTest();

        Assert.Equal(RichTooltip.Width, wrappedWidth);
        Assert.True(
            wrappedHeight > oneLineHeight,
            $"{wrappedHeight} <= {oneLineHeight}: the description must wrap onto more lines"
        );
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

    [Fact]
    public void ALongTitleWrapsWithinTheContentWidth()
    {
        var tip = RichTooltip.Attach(new Button(), "Healing Brush that blends sampled texture into the target area", "J");
        var shortTip = RichTooltip.Attach(new Button(), "Healing Brush", "J");

        var header = Assert.IsType<DockPanel>(Root(tip).Children[0]);
        var title = Assert.Single(header.Children.OfType<Label>());
        Assert.True(title.Wrap);
        var size = tip.MeasurePopupContentForTest();
        Assert.Equal(RichTooltip.Width, size.Width);
        Assert.True(size.Height > shortTip.MeasurePopupContentForTest().Height, "a wrapped title takes a second line");
    }

    [Theory]
    [InlineData(Density.Compact)]
    [InlineData(Density.Spacious)]
    public void InsetsAndContentWidthFollowADensityChangeMadeAfterAttach(Density density)
    {
        var tip = RichTooltip.Attach(new Button(), "Move", "V");
        tip.HwndFreeOpenForTest = true;
        int before = ThemeManager.Current.SpacingSm;
        try
        {
            ThemeManager.SetDensity(density);
            int spacing = ThemeManager.Current.SpacingSm;
            Assert.NotEqual(before, spacing); // precondition: the density step changes the token

            tip.IsOpen = true;

            Assert.Equal(IntPtr.Zero, tip.Handle);
            Assert.Equal(new Padding(spacing), tip.ContentInsets);
            Assert.Equal(RichTooltip.Width - 2 * spacing, Root(tip).Width);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void AThemeChangeWithoutAnOpen_ReappliesTheInsetsAndContentWidth()
    {
        var tip = RichTooltip.Attach(new Button(), "Move", "V");
        int before = ThemeManager.Current.SpacingSm;
        try
        {
            ThemeManager.SetDensity(Density.Compact);
            int spacing = ThemeManager.Current.SpacingSm;
            Assert.NotEqual(before, spacing); // precondition: the density step changes the token

            tip.OnThemeChanged();

            Assert.Equal(new Padding(spacing), tip.ContentInsets);
            Assert.Equal(RichTooltip.Width - 2 * spacing, Root(tip).Width);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
}
