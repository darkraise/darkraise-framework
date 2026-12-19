using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The seventeen input controls that outline themselves with <see cref="ThemeTokens.ControlBorder"/> and
/// <see cref="ThemeTokens.ControlBorderHover"/>, as each really paints, and the borders that stay structural.
/// </summary>
[Collection("ThemeManager")]
public sealed class ControlBorderPaintTests : IDisposable
{
    public ControlBorderPaintTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static readonly Dictionary<string, Func<Control>> Inputs = new()
    {
        [nameof(AdornedInput)] = () => new AdornedInput(),
        [nameof(CascadeSelect)] = () => new CascadeSelect(),
        [nameof(CheckBox)] = () => new CheckBox(),
        [nameof(ComboBox)] = () => new ComboBox(),
        [nameof(DateInput)] = () => new DateInput(),
        [nameof(DatePicker)] = () => new DatePicker(),
        [nameof(DateRangePicker)] = () => new DateRangePicker(),
        [nameof(HotkeyInput)] = () => new HotkeyInput(),
        [nameof(InputGroup)] = () => new InputGroup(),
        [nameof(MultiSelect)] = () => new MultiSelect(),
        [nameof(NumberInput)] = () => new NumberInput(),
        [nameof(PasswordInput)] = () => new PasswordInput(),
        [nameof(RadioButton)] = () => new RadioButton(),
        [nameof(ScrubField)] = () => new ScrubField(),
        [nameof(TagsInput)] = () => new TagsInput(),
        [nameof(TextBox)] = () => new TextBox(),
        [nameof(TimePicker)] = () => new TimePicker(),
    };

    public static TheoryData<string> Names => new(Inputs.Keys);

    private static Control Hosted(Control control)
    {
        control.IsVisualNode = true;
        if (control is ContainerControl container)
            ContainerControl.PropagateVisualMode(container);
        control.ArrangeOverride(new Rectangle(0, 0, 240, 40));
        return control;
    }

    private static void Hover(Control control)
    {
        // These three light up with the field inside them, which covers the box.
        var target = control switch
        {
            DateInput d => d.FieldForTest,
            DatePicker d => d.FieldForTest,
            TimePicker t => t.FieldForTest,
            _ => control,
        };
        target.IsHovered = true;
    }

    private static RecordingDrawingContext Render(Control control)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(control, ctx, control.Width, control.Height);
        return ctx;
    }

    /// <summary>The colour of the control's own outline, which is the first thing it paints: the full box in the border
    /// colour under an inset fill, or a stroke where it has no fill.</summary>
    private static Color Outline(Control control)
    {
        var first = Render(control).Rects[0];
        return first.Op == "FillRoundedRectWithBorder" ? first.BorderColor : first.Color;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Rest_PaintsControlBorder(string name)
    {
        Assert.Equal(ThemeManager.Current.Border, Outline(Hosted(Inputs[name]())));

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        Assert.Equal(ThemeManager.Current.ControlBorder, Outline(Hosted(Inputs[name]())));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Hover_PaintsControlBorderHover(string name)
    {
        var standard = Hosted(Inputs[name]());
        Hover(standard);
        Assert.Equal(ThemeManager.Current.BorderHover, Outline(standard));

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var high = Hosted(Inputs[name]());
        Hover(high);

        Assert.Equal(ThemeManager.Current.ControlBorderHover, Outline(high));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ALiveAxisChange_ReachesAPaintedControl(string name)
    {
        var control = Hosted(Inputs[name]());
        Assert.Equal(ThemeManager.Current.Border, Outline(control));

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        ContainerControl.RefreshThemeTree(control); // what the window does on TokensChanged

        Assert.Equal(ThemeManager.Current.ControlBorder, Outline(control));
    }

    // ── Variants of the same outline ──

    [Fact]
    public void ReadOnlyCheckBox_KeepsTheRestOutlineUnderThePointer()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var box = new CheckBox { IsReadOnly = true };
        Hosted(box);
        box.IsHovered = true;

        Assert.Equal(ThemeManager.Current.ControlBorder, Outline(box));
    }

    [Fact]
    public void ReadOnlyRadioGroup_KeepsTheRestOutlineUnderThePointer()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var radio = new RadioButton { GroupReadOnly = true };
        Hosted(radio);
        radio.IsHovered = true;

        Assert.Equal(ThemeManager.Current.ControlBorder, Outline(radio));
    }

    [Fact]
    public void PlainScrubField_ShowsTheHoverOutline()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var field = new ScrubField { IsPlain = true };
        Hosted(field);
        Hover(field);

        Assert.Equal(ThemeManager.Current.ControlBorderHover, Outline(field));
    }

    [Fact]
    public void Textarea_TakesItsTextBoxOutline()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        Assert.Equal(ThemeManager.Current.ControlBorder, Outline(Hosted(new Textarea())));
    }

    [Fact]
    public void ErrorAndFocus_KeepTheirOwnBorder()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var box = new TextBox { HasError = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, Outline(Hosted(box)));

        var combo = new ComboBox();
        Hosted(combo);
        combo.IsFocused = true;
        Assert.Equal(ThemeManager.Current.BorderFocus, Outline(combo));
    }

    // ── What stays structural ──

    [Fact]
    public void NumberInput_KeepsBorderOnTheStepperSeparators()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var tokens = ThemeManager.Current;

        var lines = Render(Hosted(new NumberInput())).Rects.Where(r => r.Op == "FillRectangle" && (r.W == 1f || r.H == 1f));

        Assert.Equal(2, lines.Count(r => r.Color == tokens.Border));
        Assert.DoesNotContain(lines, r => r.Color == tokens.ControlBorder);
    }

    [Fact]
    public void MultiSelectOptionCheckMarks_KeepBorderHover()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var select = new MultiSelect();
        select.Items.AddRange(["One", "Two"]);
        var ctx = new RecordingDrawingContext();

        select.CreateDropdownListForTest().OnPaintContent(ctx, new Rectangle(0, 0, 200, 80));

        var boxes = ctx.Rects.Where(r => r.Op == "FillRoundedRectWithBorder").ToList();
        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, r => Assert.Equal(ThemeManager.Current.BorderHover, r.BorderColor));
    }

    [Fact]
    public void ToggleSwitchButtonAndPanel_PaintNeitherToken()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var tokens = ThemeManager.Current;
        Control[] others =
        [
            new ToggleSwitch(),
            new Button { Text = "Open", Variant = ButtonVariant.Secondary },
            new Panel { ShowBorder = true },
        ];

        foreach (var control in others)
        {
            var rects = Render(Hosted(control)).Rects;
            Assert.DoesNotContain(rects, r => r.Color == tokens.ControlBorder || r.BorderColor == tokens.ControlBorder);
            Assert.Contains(rects, r => r.Color == tokens.Border || r.BorderColor == tokens.Border);
        }
    }
}
