namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BasicControlsTests
{
    public BasicControlsTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    // ── Label ──

    [Fact]
    public void Label_DefaultProperties()
    {
        var label = new Label { Text = "Hello" };
        Assert.Equal("Hello", label.Text);
        Assert.Equal(ThemeColor.Default, label.TextColor);
        Assert.Equal(FontSize.Md, label.FontSizeKind);
    }

    [Fact]
    public void Label_Muted()
    {
        var label = new Label { Text = "Hint", TextColor = ThemeColor.Muted };
        Assert.Equal(ThemeColor.Muted, label.TextColor);
    }

    [Fact]
    public void Label_BoldText_MeasuresWiderThanRegular()
    {
        // Regression: a bold label must be measured with bold metrics so its box
        // covers the wider bold glyphs. Previously the measure path received a
        // style flag (0/1) where it expected a font weight (>=600), so bold text
        // was measured as regular and the wider bold rendering clipped on the
        // trailing edge ("Build status" -> "Build statu").
        var regular = new Label { Text = "Build status", FontWeight = 400 };
        var bold = new Label { Text = "Build status", FontWeight = 700 };

        int regularWidth = regular.MeasureOverride(new Size(int.MaxValue, int.MaxValue)).Width;
        int boldWidth = bold.MeasureOverride(new Size(int.MaxValue, int.MaxValue)).Width;

        Assert.True(boldWidth > regularWidth, $"bold width ({boldWidth}) must exceed regular width ({regularWidth})");
    }

    [Theory]
    [InlineData(FontSize.Caption, 11f)]
    [InlineData(FontSize.Small, 12f)]
    [InlineData(FontSize.Body, 13f)]
    [InlineData(FontSize.Emphasis, 14f)]
    [InlineData(FontSize.Title, 16f)]
    [InlineData(FontSize.Heading, 20f)]
    [InlineData(FontSize.Display, 28f)]
    public void Label_ResolvesTypeRampStepToMatchingToken(FontSize step, float expectedSize)
    {
        var label = new Label { FontSizeKind = step };
        var size = label.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.Equal((int)(expectedSize + 4), size.Height);
    }

    // ── Divider ──

    [Fact]
    public void Divider_DefaultIsHorizontal()
    {
        var div = new Divider();
        Assert.Equal(Orientation.Horizontal, div.Orientation);
    }

    [Fact]
    public void Divider_MeasureHorizontal_Returns1pxHeight()
    {
        var div = new Divider { Orientation = Orientation.Horizontal };
        var size = div.MeasureOverride(new Size(400, 400));
        Assert.Equal(1, size.Height);
    }

    // ── SpacerControl ──

    [Fact]
    public void Spacer_FixedSize()
    {
        var spacer = new SpacerControl(20);
        var size = spacer.MeasureOverride(new Size(400, 400));
        Assert.Equal(20, size.Width);
        Assert.Equal(20, size.Height);
    }

    [Fact]
    public void Spacer_ZeroSize_ReturnsEmpty()
    {
        var spacer = new SpacerControl(0);
        var size = spacer.MeasureOverride(new Size(400, 400));
        Assert.Equal(0, size.Width);
        Assert.Equal(0, size.Height);
    }

    // ── Button ──

    [Fact]
    public void Button_DefaultVariant_IsSecondary()
    {
        var btn = new Button { Text = "Click" };
        Assert.Equal(ButtonVariant.Secondary, btn.Variant);
    }

    [Fact]
    public void Button_AllVariants_Exist()
    {
        foreach (var variant in Enum.GetValues<ButtonVariant>())
        {
            var btn = new Button { Variant = variant, Text = variant.ToString() };
            Assert.Equal(variant, btn.Variant);
        }
    }

    [Fact]
    public void Button_MeasureOverride_ReturnsControlHeight()
    {
        var btn = new Button { Text = "OK" };
        var size = btn.MeasureOverride(new Size(400, 400));
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
    }

    [Fact]
    public void Button_IconOnly_MeasuresSquare()
    {
        var btn = new Button { Icon = IconKind.Plus };
        var size = btn.MeasureOverride(new Size(400, 400));
        Assert.Equal(ThemeManager.Current.ControlHeight, size.Height);
        Assert.Equal(size.Height, size.Width);
    }

    [Fact]
    public void Button_IconOnly_SquareFollowsExplicitHeight()
    {
        var btn = new Button { Icon = IconKind.Plus, Height = 48 };
        Assert.Equal(new Size(48, 48), btn.MeasureOverride(new Size(400, 400)));
    }

    [Fact]
    public void Button_IconWithText_KeepsTextPadding()
    {
        var withText = new Button { Icon = IconKind.Plus, Text = "Add" };
        var size = withText.MeasureOverride(new Size(400, 400));
        Assert.True(size.Width > size.Height); // icon + gap + text + padding, not square
    }

    // ── Button cross-axis stretch ──

    [Fact]
    public void Button_FullWidth_DefaultsToFalse()
    {
        Assert.False(new Button { Text = "OK" }.FullWidth);
    }

    [Fact]
    public void Button_InStretchColumn_ShrinkWrapsByDefault()
    {
        // Probed on a pristine instance: MeasureOverride short-circuits on a non-zero Width, and
        // Arrange writes one, so measuring the arranged button back would just echo the column.
        int desired = new Button { Text = "Continue" }
            .MeasureOverride(new Size(400, 500))
            .Width;
        Assert.True(desired < 400, $"precondition: the label must measure narrower than the column, was {desired}");

        var btn = new Button { Text = "Continue" };
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };

        layout.Arrange([btn], new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(desired, btn.Bounds.Width);
        Assert.Equal(0, btn.Bounds.X); // start-aligned, like an explicit-width child
    }

    [Fact]
    public void Button_InStretchColumn_FullWidthTrue_FillsColumn()
    {
        var btn = new Button { Text = "Continue", FullWidth = true };
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };

        layout.Arrange([btn], new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(400, btn.Bounds.Width);
    }

    [Fact]
    public void Button_InStretchColumn_ExplicitWidth_WinsOverFullWidth()
    {
        var btn = new Button
        {
            Text = "Continue",
            FullWidth = true,
            Width = 220,
        };
        var layout = new StackLayout(Orientation.Vertical) { Align = StackAlign.Stretch };

        layout.Arrange([btn], new Rectangle(0, 0, 400, 500), Padding.Zero);

        Assert.Equal(220, btn.Bounds.Width);
    }

    [Fact]
    public void Button_InStretchRow_KeepsMeasuredHeightByDefault()
    {
        var btn = new Button { Text = "Continue" };
        var layout = new StackLayout(Orientation.Horizontal) { Align = StackAlign.Stretch };

        layout.Arrange([btn], new Rectangle(0, 0, 500, 200), Padding.Zero);

        Assert.Equal(ThemeManager.Current.ControlHeight, btn.Bounds.Height);
        Assert.Equal(0, btn.Bounds.Y);
    }

    // ── TextBox ──

    [Fact]
    public void TextBox_DefaultProperties()
    {
        var tb = new TextBox();
        Assert.Equal("", tb.Text);
        Assert.Equal("", tb.Placeholder);
        Assert.False(tb.IsPassword);
        Assert.False(tb.IsReadOnly);
    }

    [Fact]
    public void TextBox_SetText()
    {
        var tb = new TextBox { Text = "hello", Placeholder = "Enter..." };
        Assert.Equal("hello", tb.Text);
        Assert.Equal("Enter...", tb.Placeholder);
    }

    // ── CheckBox ──

    [Fact]
    public void CheckBox_DefaultUnchecked()
    {
        var cb = new CheckBox { Text = "Accept" };
        Assert.False(cb.IsChecked);
        Assert.False(cb.IsIndeterminate);
        Assert.Equal("Accept", cb.Text);
    }

    [Fact]
    public void CheckBox_ToggleState()
    {
        var cb = new CheckBox();
        cb.IsChecked = true;
        Assert.True(cb.IsChecked);
    }

    // ── RadioButton ──

    [Fact]
    public void RadioButton_DefaultUnselected()
    {
        var rb = new RadioButton { Text = "Option A", GroupName = "g1" };
        Assert.False(rb.IsSelected);
        Assert.Equal("g1", rb.GroupName);
    }

    // ── ProgressBar ──

    [Fact]
    public void ProgressBar_DefaultRange()
    {
        var pb = new ProgressBar();
        Assert.Equal(0, pb.Value);
        Assert.Equal(0, pb.Min);
        Assert.Equal(100, pb.Max);
        Assert.False(pb.IsIndeterminate);
    }

    [Fact]
    public void ProgressBar_ClampValue()
    {
        var pb = new ProgressBar
        {
            Min = 0,
            Max = 100,
            Value = 150,
        };
        Assert.Equal(100, pb.Value);
    }

    // ── Slider ──

    [Fact]
    public void Slider_DefaultRange()
    {
        var slider = new Slider();
        Assert.Equal(0, slider.Value);
        Assert.Equal(0, slider.Min);
        Assert.Equal(100, slider.Max);
        Assert.Equal(1, slider.Step);
    }

    // ── ScrollViewer ──

    [Fact]
    public void ScrollViewer_DefaultVerticalEnabled()
    {
        var sv = new ScrollViewer();
        Assert.True(sv.VerticalScrollEnabled);
        Assert.False(sv.HorizontalScrollEnabled);
    }

    // ── Icon ──

    [Fact]
    public void Icon_DefaultProperties()
    {
        var icon = new Icon { Kind = IconKind.Heart, IconSize = 24 };
        Assert.Equal(IconKind.Heart, icon.Kind);
        Assert.Equal(24f, icon.IconSize);
    }

    [Fact]
    public void Icon_MeasureOverride_MatchesIconSize()
    {
        var icon = new Icon { Kind = IconKind.Star, IconSize = 32 };
        var size = icon.MeasureOverride(new Size(400, 400));
        Assert.Equal(32, size.Width);
        Assert.Equal(32, size.Height);
    }

    [Theory]
    [InlineData(IconKind.Check)]
    [InlineData(IconKind.X)]
    [InlineData(IconKind.Plus)]
    [InlineData(IconKind.Search)]
    [InlineData(IconKind.Heart)]
    [InlineData(IconKind.Star)]
    [InlineData(IconKind.Settings)]
    [InlineData(IconKind.Home)]
    [InlineData(IconKind.LoaderCircle)]
    public void Icon_AllKinds_CanBeSet(IconKind kind)
    {
        var icon = new Icon { Kind = kind };
        Assert.Equal(kind, icon.Kind);
    }
}
