using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// One control on one row (v0.32, D72): the label in a left column its group sizes, the control filling the
/// middle, an optional value field on the right. The mockups' <c>.drow</c>.
/// </summary>
internal sealed class ControlRow : DockPanel
{
    public ControlRow(string label, Control control, NumberInput? value = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        Name = "row:" + label;
        LabelControl = new Label
        {
            Text = label,
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
            // Docked Left, the label takes the row's full height; centred, it reads on the control's line.
            VAlign = 1,
        };
        Control = control;
        Value = value;
        LastChildFill = true;
        Add(LabelControl);
        SetDock(LabelControl, DockPosition.Left);
        if (value is not null)
        {
            Add(value);
            SetDock(value, DockPosition.Right);
        }
        Add(control);
    }

    public Label LabelControl { get; }

    public Control Control { get; }

    public NumberInput? Value { get; }

    /// <summary>A label column may take at most this share of its row; past it the label trims with an ellipsis.</summary>
    internal const double MaxLabelShare = 0.4;

    private int _labelWidth;

    /// <summary>The column the row's group asked for; arranging caps what the label actually gets.</summary>
    public int LabelWidth
    {
        get => _labelWidth;
        set
        {
            _labelWidth = value;
            LabelControl.Width = value;
        }
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        if (_labelWidth > 0)
            LabelControl.Width = Math.Min(_labelWidth, (int)(bounds.Width * MaxLabelShare));
        base.ArrangeOverride(bounds);
    }

    public static ControlRow ForSlider(string label, Slider slider, ValueFormat format)
    {
        ArgumentNullException.ThrowIfNull(slider);
        var field = new ValueField(format)
        {
            Min = slider.Min,
            Max = slider.Max,
            Value = slider.Value,
        };
        // Both setters no-op on an unchanged value, so the echo between them stops on its second hop.
        slider.ValueChanged += v => field.Value = v;
        field.ValueChanged += v => slider.Value = v;
        return new ControlRow(label, slider, field);
    }

    /// <summary>
    /// A slider whose value reads as plain text and turns into a field on click (spec §6.5). The value is a
    /// <see cref="ScrubField"/> with no bounds, which paints no fill; the slider clamps, and the clamped
    /// value is written back through the same two-way echo <see cref="ForSlider"/> uses, or by the field's own
    /// handler when the slider was already at the bound and so fires no echo.
    /// </summary>
    public static ControlRow ForSliderWithPlainValue(string label, Slider slider, ValueFormat format)
    {
        ArgumentNullException.ThrowIfNull(slider);
        ArgumentNullException.ThrowIfNull(format);
        var value = new ScrubField
        {
            Size = ScrubFieldSize.Sm,
            IsPlain = true,
            Width = ValueField.DefaultWidth,
            Step1 = slider.Step,
            Format = format.Format,
            // Text that still reads as the current value commits nothing, as ValueField's does, so a rounded
            // display never writes its rounding back.
            Parse = text => text.Trim() == format.Format(slider.Value) ? slider.Value : format.Parse(text),
            Value = slider.Value,
        };
        // Both setters no-op on an unchanged value, so the echo between them stops on its second hop.
        slider.ValueChanged += v => value.Value = v;
        value.ValueChanged += v =>
        {
            slider.Value = v;
            // The field has no bounds; at a bound the slider's clamp changes nothing and fires no echo, so re-assert it.
            if (value.Value != slider.Value)
                value.Value = slider.Value;
        };
        return new ControlRow(label, slider, value);
    }
}
