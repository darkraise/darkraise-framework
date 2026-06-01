namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Numeric input with increment / decrement buttons — mirrors the web
/// template's <c>&lt;NumberInput&gt;</c>. Wraps a <see cref="TextBox"/>
/// and two compact step buttons on the right edge.
/// </summary>
public class NumberInput : Panel
{
    public NumberInput()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 0) { Align = StackAlign.Stretch };

        _input = new TextBox { Width = 80 };
        Add(_input);

        _decBtn = new Button
        {
            Text = "-",
            Variant = ButtonVariant.Outline,
            Width = 24,
        };
        _incBtn = new Button
        {
            Text = "+",
            Variant = ButtonVariant.Outline,
            Width = 24,
        };
        _decBtn.Click += () => Step(-1);
        _incBtn.Click += () => Step(1);
        Add(_decBtn);
        Add(_incBtn);
    }

    private readonly TextBox _input;
    private readonly Button _decBtn;
    private readonly Button _incBtn;

    public double Value
    {
        get => double.TryParse(_input.Text, out var v) ? v : 0;
        set { _input.Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    }
    public double Step1 { get; set; } = 1.0;
    public double? Min { get; set; }
    public double? Max { get; set; }

    private void Step(int direction)
    {
        var newValue = Value + Step1 * direction;
        if (Min.HasValue && newValue < Min.Value)
            newValue = Min.Value;
        if (Max.HasValue && newValue > Max.Value)
            newValue = Max.Value;
        Value = newValue;
    }
}
