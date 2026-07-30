using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// In Horizontal orientation the label must sit centred against the INPUT it labels, not against
/// Field's own content box — a stretched Field is taller than an input with its own explicit
/// Height, and centring against the box detaches the label from the control it names.
/// </summary>
[Collection("ThemeManager")]
public class FieldHorizontalLabelAlignTests
{
    public FieldHorizontalLabelAlignTests() => ThemeManager.Initialize();

    private static Field HorizontalField(int inputHeight, int fieldHeight)
    {
        var field = new Field
        {
            Orientation = Orientation.Horizontal,
            Label = "Display name",
            Input = new TextBox { Width = 200, Height = inputHeight },
            Width = 400,
            Height = fieldHeight,
        };
        field.ArrangeOverride(new Rectangle(0, 0, 400, fieldHeight));
        return field;
    }

    [Fact]
    public void Horizontal_DefaultLabelAlign_IsCenter()
    {
        var field = new Field { Orientation = Orientation.Horizontal, Label = "Name" };

        Assert.Equal(LabelAlign.Center, field.LabelAlign);
    }

    [Fact]
    public void Vertical_DefaultLabelAlign_IsUnchangedStart()
    {
        var field = new Field { Label = "Name" }; // Vertical is the default orientation

        Assert.Equal(LabelAlign.Start, field.LabelAlign);
    }

    [Fact]
    public void Horizontal_Center_MeasuresAgainstTheInputNotTheStretchedField()
    {
        var field = HorizontalField(inputHeight: 36, fieldHeight: 120);

        field.PaintForTest(new RecordingDrawingContext());

        Assert.Equal(1, field.LabelVAlignForTest);
        Assert.Equal(36f, field.LabelBandHeightForTest);
    }

    [Fact]
    public void Horizontal_Start_StillTopAlignsAgainstTheContentBox()
    {
        var field = HorizontalField(inputHeight: 36, fieldHeight: 120);
        field.LabelAlign = LabelAlign.Start;

        field.PaintForTest(new RecordingDrawingContext());

        Assert.Equal(0, field.LabelVAlignForTest);
    }

    [Fact]
    public void Horizontal_NoInput_FallsBackToTheContentBoxHeight()
    {
        var field = new Field
        {
            Orientation = Orientation.Horizontal,
            Label = "Name",
            Width = 400,
            Height = 120,
        };
        field.ArrangeOverride(new Rectangle(0, 0, 400, 120));

        field.PaintForTest(new RecordingDrawingContext());

        Assert.Equal(120f, field.LabelBandHeightForTest);
    }

    // ── LabelAlign vs. Orientation ordering (object-initialiser property order does not follow
    // declaration order — a consumer can write either member first) — an explicit LabelAlign choice
    // must survive regardless of which side of the Orientation assignment it lands on. ──

    [Fact]
    public void ExplicitLabelAlign_SetBeforeOrientation_WinsOverThePromotedDefault()
    {
        var field = new Field
        {
            LabelAlign = LabelAlign.Start,
            Orientation = Orientation.Horizontal,
            Label = "Name",
        };

        Assert.Equal(LabelAlign.Start, field.LabelAlign);
    }

    [Fact]
    public void ExplicitLabelAlign_SetAfterOrientation_OverridesThePromotedDefault()
    {
        var field = new Field
        {
            Orientation = Orientation.Horizontal,
            LabelAlign = LabelAlign.Start,
            Label = "Name",
        };

        Assert.Equal(LabelAlign.Start, field.LabelAlign);
    }
}
