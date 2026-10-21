namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A control that paints inside its content box and sizes from its content reports that content plus its own padding
/// and border, so the box it is arranged into holds what it paints.
/// </summary>
[Collection("ThemeManager")]
public class PaddingMeasureTests
{
    public PaddingMeasureTests() => ThemeManager.Initialize();

    private static readonly Size Offer = new(600, 400);

    private static Control Make(string kind) =>
        kind switch
        {
            "Label" => new Label { Text = "Padded label" },
            "CheckBox" => new CheckBox { Text = "Padded check" },
            "RadioButton" => new RadioButton { Text = "Padded radio" },
            "Icon" => new Icon { Kind = IconKind.SquareDashed, IconSize = 20 },
            "InputOTP" => new InputOTP { Length = 4 },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    [Theory]
    [InlineData("Label")]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    [InlineData("Icon")]
    [InlineData("InputOTP")]
    public void Padding_GrowsTheMeasureByItself(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var padded = Make(kind);
        padded.Padding = new Padding(3, 5, 7, 11);

        Assert.Equal(new Size(plain.Width + 10, plain.Height + 16), padded.Measure(Offer));
    }

    [Theory]
    [InlineData("Label")]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    [InlineData("Icon")]
    public void ABorderOverride_GrowsTheMeasureByItsCeiledEdges(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var bordered = Make(kind);
        bordered.Padding = new Padding(2);
        bordered.BorderThickness = new BorderThickness(1f, 1.5f, 2f, 0.5f);

        Assert.Equal(new Size(plain.Width + 4 + 3, plain.Height + 4 + 3), bordered.Measure(Offer));
    }

    [Theory]
    [InlineData("Label")]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    [InlineData("Icon")]
    public void AnExplicitSize_StillWins(string kind)
    {
        var control = Make(kind);
        control.Width = 90;
        control.Height = 40;
        control.Padding = new Padding(10);

        Assert.Equal(new Size(90, 40), control.Measure(Offer));
    }

    [Theory]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    public void AMargin_IsLeftToTheLayout(string kind)
    {
        var plain = Make(kind).Measure(Offer);
        var margined = Make(kind);
        margined.Margin = new Margin(9);

        Assert.Equal(plain, margined.Measure(Offer));
    }

    [Fact]
    public void AWrappedLabel_WrapsInsideItsPadding()
    {
        const string text = "A wrapped label breaks its lines inside its padding, where it paints, and not at its outer edge.";
        var oneLine = new Label { Text = "A" }
            .Measure(Offer)
            .Height;
        var plain = new Label { Text = text, Wrap = true }.Measure(new Size(160, 400));
        var padded = new Label
        {
            Text = text,
            Wrap = true,
            Padding = new Padding(20, 0),
        }.Measure(new Size(200, 400));

        Assert.True(plain.Height > oneLine, $"the text must wrap at 160 px to test anything ({plain.Height} px tall)");
        Assert.Equal(new Size(plain.Width + 40, plain.Height), padded);
    }

    [Fact]
    public void AnEmptyLabel_StillReservesItsPadding()
    {
        var plain = new Label().Measure(Offer);
        var padded = new Label { Padding = new Padding(4, 6) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width + 8, plain.Height + 12), padded);
    }

    [Fact]
    public void AHorizontalDivider_GrowsOnlyItsHairlineAxis()
    {
        var plain = new Divider().Measure(Offer);
        var padded = new Divider { Padding = new Padding(0, 6) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width, plain.Height + 12), padded);
    }

    [Fact]
    public void AVerticalDivider_GrowsOnlyItsHairlineAxis()
    {
        var plain = new Divider { Orientation = Orientation.Vertical }.Measure(Offer);
        var padded = new Divider { Orientation = Orientation.Vertical, Padding = new Padding(6, 0) }.Measure(Offer);

        Assert.Equal(new Size(plain.Width + 12, plain.Height), padded);
    }

    [Fact]
    public void ADividerWithAnExplicitSize_KeepsIt()
    {
        var divider = new Divider
        {
            Width = 90,
            Height = 9,
            Padding = new Padding(4),
        };

        Assert.Equal(new Size(90, 9), divider.Measure(Offer));
    }
}
