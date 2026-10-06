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
    public ControlRow(string label, Control control, ValueField? value = null)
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

    public ValueField? Value { get; }

    public int LabelWidth
    {
        get => LabelControl.Width;
        set => LabelControl.Width = value;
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
}
