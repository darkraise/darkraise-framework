using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

public sealed class ValueFieldTests
{
    [Theory]
    [InlineData(48, "", 0, false, "48")]
    [InlineData(48, "px", 0, false, "48 px")]
    [InlineData(100, "%", 0, false, "100%")]
    [InlineData(0.35, "", 2, true, "+0.35")]
    [InlineData(-12, "", 0, true, "−12")]
    [InlineData(0, "", 0, true, "0")]
    [InlineData(-0.0001, "", 2, true, "0.00")]
    [InlineData(14.722222222222221, "in", 2, false, "14.72 in")]
    public void FormatsUnitsDecimalsAndSign(double value, string unit, int decimals, bool showSign, string expected) =>
        Assert.Equal(expected, new ValueFormat(unit, decimals, showSign).Format(value));

    [Theory]
    [InlineData("48 px", "px", 48.0)]
    [InlineData("48px", "px", 48.0)]
    [InlineData("  48 ", "px", 48.0)]
    [InlineData("100%", "%", 100.0)]
    [InlineData("+0.35", "", 0.35)]
    [InlineData("−12", "", -12.0)]
    [InlineData("-12", "", -12.0)]
    [InlineData("−0", "", 0.0)]
    public void ParsesWhatItFormatsAndWhatPeopleType(string text, string unit, double expected) =>
        Assert.Equal(expected, new ValueFormat(unit, 2, Signed: true).Parse(text));

    [Fact]
    public void AScaledFormatShowsAndReadsAFractionAsAPercentage()
    {
        Assert.Equal("50%", ValueFormat.PercentOfOne.Format(0.5));
        Assert.Equal(0.5, ValueFormat.PercentOfOne.Parse("50%"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e400")]
    public void RejectsGarbage(string text) => Assert.Null(new ValueFormat("px").Parse(text));

    [Fact]
    public void ARoundedDisplayNeverWritesBack()
    {
        var field = new ValueField(new ValueFormat("in", 2)) { Value = 14.722222222222221 };
        int changes = 0;
        field.ValueChanged += _ => changes++;
        field.BlurForHostTest(); // a blur with nothing typed
        Assert.Equal(0, changes);
        Assert.Equal(14.722222222222221, field.Value);
    }

    [Fact]
    public void ATypedValueCommitsAndClamps()
    {
        var field = new ValueField(ValueFormat.Percent)
        {
            Min = 0,
            Max = 100,
            Value = 50,
        };
        double? seen = null;
        field.ValueChanged += v => seen = v;
        field.SetTextForHostTest("140%");
        field.BlurForHostTest();
        Assert.Equal(100, field.Value);
        Assert.Equal(100, seen);
        Assert.Equal("100%", field.Text);
    }

    [Fact]
    public void GarbageKeepsTheValueAndFlagsAnError()
    {
        var field = new ValueField(ValueFormat.Pixels)
        {
            Min = 1,
            Max = 5000,
            Value = 48,
        };
        field.SetTextForHostTest("big");
        field.BlurForHostTest();
        Assert.Equal(48, field.Value);
        Assert.True(field.HasError);
    }

    [Fact]
    public void EnterAndEscapeHandFocusBackToTheCanvas()
    {
        int returned = 0;
        var host = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        host.Add(field);
        using var scope = CanvasFocus.Register(host, () => returned++);

        field.SubmitForHostTest();
        field.CancelForHostTest();

        Assert.Equal(2, returned);
    }

    [Fact]
    public void ChangingTheFormatReformatsInPlaceAndCommitsNothing()
    {
        var field = new ValueField(ValueFormat.Plain) { Value = 8.5 };
        int changes = 0;
        field.ValueChanged += _ => changes++;

        field.ValueFormat = new ValueFormat("", 2);

        Assert.Equal("8.50", field.Text);
        field.BlurForHostTest();
        Assert.Equal(0, changes);
        Assert.Equal(8.5, field.Value);
    }

    [Fact]
    public void AFieldInADialogKeepsFocusInTheDialog()
    {
        int returned = 0;
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        var body = new Panel();
        body.Add(field);
        var dialog = new ModalDialog { Content = body };
        // Registered on the dialog itself, so only the modal check can keep the focus where it is.
        using var scope = CanvasFocus.Register(dialog, () => returned++);

        field.SubmitForHostTest();
        field.CancelForHostTest();

        Assert.Equal(0, returned);
    }

    [Fact]
    public void AFieldIsDefaultWidthUnlessItFills()
    {
        var fixedWidth = new ValueField(ValueFormat.Plain);
        Assert.True(fixedWidth.HasExplicitWidth);
        Assert.Equal(ValueField.DefaultWidth, fixedWidth.Width);

        Assert.False(new ValueField(ValueFormat.Plain, fill: true).HasExplicitWidth);
    }
}
