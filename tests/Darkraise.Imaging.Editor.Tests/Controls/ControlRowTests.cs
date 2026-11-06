using Darkraise.Imaging.Editor.Controls;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Controls;

public sealed class ControlRowTests
{
    [Fact]
    public void ARowsValueFollowsItsSlider()
    {
        var slider = new Slider
        {
            Min = -100,
            Max = 100,
            Value = 0,
        };
        var row = ControlRow.ForSlider("Exposure", slider, new ValueFormat("", 2, Signed: true));
        slider.Value = 35;
        Assert.Equal("+35.00", row.Value!.Text);
        Assert.Equal(-100, row.Value.Min);
        Assert.Equal(100, row.Value.Max);
    }

    [Fact]
    public void ATypedValueMovesTheSliderWhenNoHandlerIsGiven()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 10,
        };
        var row = ControlRow.ForSlider("Hardness", slider, ValueFormat.Percent);
        row.Value!.SetTextForHostTest("60%");
        row.Value.BlurForHostTest();
        Assert.Equal(60, slider.Value);
    }

    [Fact]
    public void APlainValueBlurredUnedited_LeavesAnUnroundedSliderValueAlone()
    {
        var slider = new Slider
        {
            Min = 0.5,
            Max = 3,
            Step = 0.1,
            Value = 1.44,
        };
        var row = ControlRow.ForSliderWithPlainValue("Radius", slider, new ValueFormat("", 1));
        Assert.Equal("1.4", row.Value!.Text);

        row.Value.BlurForHostTest();

        Assert.Equal(1.44, slider.Value);
    }

    [Fact]
    public void APlainValueStepsByTheSlidersStep_AtTheValueFieldsWidth()
    {
        var slider = new Slider
        {
            Min = 0.5,
            Max = 3,
            Step = 0.1,
            Value = 1,
        };
        var row = ControlRow.ForSliderWithPlainValue("Radius", slider, new ValueFormat("", 1));

        Assert.Equal(0.1, row.Value!.Step1);
        Assert.Equal(ValueField.DefaultWidth, row.Value.Width);
    }

    [Fact]
    public void AGroupAlignsEveryLabelToTheWidest()
    {
        var group = new ControlRowGroup();
        var a = group.Add(new ControlRow("Tint", new Slider()));
        var b = group.Add(new ControlRow("Temperature", new Slider()));
        group.AlignLabels();
        Assert.Equal(a.LabelWidth, b.LabelWidth);
        Assert.True(a.LabelWidth > 0);
        Assert.Equal(group.LabelWidth, a.LabelWidth);
    }

    [Fact]
    public void AGroupCapsAVeryLongLabel()
    {
        var group = new ControlRowGroup(maxLabelWidth: 90);
        var row = group.Add(new ControlRow("A label far longer than any column should ever allow", new Slider()));
        group.AlignLabels();
        Assert.Equal(90, row.LabelWidth);
    }

    [Fact]
    public void TheLabelSitsOnTheControlsCentreLine() =>
        // The label is docked to the row's full height; top-aligned text would sit above the slider.
        Assert.Equal(1, new ControlRow("Exposure", new Slider()).LabelControl.VAlign);

    [Fact]
    public void RowsAreFoundByName() => Assert.Equal("row:Exposure", new ControlRow("Exposure", new Slider()).Name);

    [Fact]
    public void ALongLabel_TakesAtMostFortyPercentOfItsRow()
    {
        var row = new ControlRow("A label far longer than any panel row could hold beside its slider", new Panel())
        {
            LabelWidth = 300,
        };

        row.ArrangeOverride(new Rectangle(0, 0, 250, 24));

        Assert.Equal(100, row.LabelControl.Width);
        Assert.Equal(300, row.LabelWidth);
    }

    [Fact]
    public void AShortLabel_KeepsItsGroupsColumn()
    {
        var row = new ControlRow("Size", new Panel()) { LabelWidth = 60 };

        row.ArrangeOverride(new Rectangle(0, 0, 250, 24));

        Assert.Equal(60, row.LabelControl.Width);
    }

    [Fact]
    public void AlignRows_NoLongerStopsAt140()
    {
        var row = new ControlRow("A label far longer than any panel row could hold beside its slider", new Panel());

        Assert.True(ControlRowGroup.AlignRows([row]) > 140);
    }
}
