namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BuilderTests
{
    public BuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void View_Label_CreatesLabel()
    {
        Control ctrl = View.Label("Hello").FontSize(FontSize.Lg).Bold().Muted();
        Assert.IsType<Label>(ctrl);
        var label = (Label)ctrl;
        Assert.Equal("Hello", label.Text);
        Assert.Equal(FontSize.Lg, label.FontSizeKind);
        Assert.Equal(ThemeManager.Current.FontWeightBold, label.FontWeight);
        Assert.Equal(ThemeColor.Muted, label.TextColor);
    }

    [Fact]
    public void View_Button_WithVariant()
    {
        Control ctrl = View.Button("Submit").Variant(ButtonVariant.Primary).Width(200).Height(40);
        Assert.IsType<Button>(ctrl);
        var btn = (Button)ctrl;
        Assert.Equal("Submit", btn.Text);
        Assert.Equal(ButtonVariant.Primary, btn.Variant);
        Assert.Equal(200, btn.Width);
    }

    [Fact]
    public void View_TextBox_WithPlaceholder()
    {
        Control ctrl = View.TextBox().Placeholder("Enter name").MaxLength(50);
        Assert.IsType<TextBox>(ctrl);
        var tb = (TextBox)ctrl;
        Assert.Equal("Enter name", tb.Placeholder);
        Assert.Equal(50, tb.MaxLength);
    }

    [Fact]
    public void View_Stack_WithChildren()
    {
        Control ctrl = View.Stack(
            Orientation.Vertical,
            12,
            View.Label("Title"),
            View.TextBox().Placeholder("Name"),
            View.Button("OK").Variant(ButtonVariant.Primary)
        );
        Assert.IsType<Panel>(ctrl);
        var panel = (Panel)ctrl;
        Assert.NotNull(panel.Layout);
        Assert.IsType<StackLayout>(panel.Layout);
        Assert.Equal(3, panel.Children.Count);
    }

    [Fact]
    public void View_CheckBox_Builder()
    {
        Control ctrl = View.CheckBox("Accept terms");
        var cb = Assert.IsType<CheckBox>(ctrl);
        Assert.Equal("Accept terms", cb.Text);
    }

    [Fact]
    public void View_Slider_WithRange()
    {
        Control ctrl = View.Slider().Range(0, 100).Step(5).Value(50);
        var slider = Assert.IsType<Slider>(ctrl);
        Assert.Equal(50, slider.Value);
        Assert.Equal(5, slider.Step);
    }

    [Fact]
    public void View_Slider_ShowValueTooltip_WithValueFormat()
    {
        Control ctrl = View.Slider().Value(50).ShowValueTooltip().ValueFormat(v => $"{v:0}%");
        var slider = Assert.IsType<Slider>(ctrl);
        Assert.True(slider.ShowValueTooltip);
        Assert.NotNull(slider.ValueFormat);
        Assert.Equal("50%", slider.ValueFormat(50));
    }

    [Fact]
    public void View_ProgressBar_Indeterminate()
    {
        Control ctrl = View.ProgressBar().Indeterminate();
        var pb = Assert.IsType<ProgressBar>(ctrl);
        Assert.True(pb.IsIndeterminate);
    }

    [Fact]
    public void View_Icon_Builder()
    {
        Control ctrl = View.Icon(IconKind.Heart).Size(32).Color(ThemeColor.Primary);
        var icon = Assert.IsType<Icon>(ctrl);
        Assert.Equal(IconKind.Heart, icon.Kind);
        Assert.Equal(32f, icon.IconSize);
    }

    [Fact]
    public void View_Image_Builder()
    {
        Control ctrl = View.Image()
            .SizeMode(ImageSizeMode.Fill)
            .Interpolation(BitmapInterpolation.NearestNeighbor)
            .MaxDecodeDimension(512);
        var image = Assert.IsType<Image>(ctrl);
        Assert.Equal(ImageSizeMode.Fill, image.SizeMode);
        Assert.Equal(BitmapInterpolation.NearestNeighbor, image.Interpolation);
        Assert.Equal(512, image.MaxDecodeDimension);
    }

    [Fact]
    public void View_Image_SourceBytes_DecodesAndAssigns()
    {
        var png = PngEncoder.EncodeRgb(new byte[4 * 4 * 3], 4, 4);
        using var source = ImageSource.FromBytes(png);

        Control ctrl = View.Image().Source(source);

        var image = Assert.IsType<Image>(ctrl);
        Assert.Same(source, image.Source);
    }

    [Fact]
    public void View_Spacer_FixedSize()
    {
        var ctrl = View.Spacer(20);
        Assert.IsType<SpacerControl>(ctrl);
    }

    [Fact]
    public void View_Divider_Default()
    {
        var ctrl = View.Divider();
        Assert.IsType<Divider>(ctrl);
    }

    [Fact]
    public void View_Panel_WithChildren()
    {
        Control ctrl = View.Panel(View.Label("Inside panel"))
            .Background(new Darkraise.Win32UI.Graphics.Color(30, 30, 30))
            .CornerRadius(8);
        var panel = Assert.IsType<Panel>(ctrl);
        Assert.Equal(8, panel.CornerRadius!.Value);
    }

    [Fact]
    public void ImplicitConversion_WorksInParams()
    {
        Control stack = View.Stack(Orientation.Vertical, View.Label("A"), View.Label("B"), View.Label("C"));
        var panel = Assert.IsType<Panel>(stack);
        Assert.Equal(3, panel.Children.Count);
    }

    [Fact]
    public void ComplexComposition_Works()
    {
        Control form = View.Stack(
            Orientation.Vertical,
            12,
            View.Label("Login").FontSize(FontSize.Xl).Bold(),
            View.Stack(
                Orientation.Vertical,
                8,
                View.Label("Email").FontSize(FontSize.Sm),
                View.TextBox().Placeholder("user@example.com"),
                View.Label("Password").FontSize(FontSize.Sm),
                View.TextBox().Password()
            ),
            View.CheckBox("Remember me"),
            View.Button("Sign In").Variant(ButtonVariant.Primary),
            View.Divider(),
            View.Label("Or sign in with").Muted()
        );
        var root = Assert.IsType<Panel>(form);
        Assert.Equal(6, root.Children.Count);
    }
}
