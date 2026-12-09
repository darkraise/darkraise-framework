using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>
/// The value after a slider, or a number on its own (v0.32, D73): formatted by its <see cref="ValueFormat"/>,
/// typed into directly, committed on Enter or blur, reverted by Escape. Text that still reads as the current
/// value commits nothing, so a rounded display never writes its rounding back.
/// </summary>
public sealed class ValueField : NumberInput
{
    public const int DefaultWidth = 64;

    /// <param name="fill">Leaves <see cref="Control.Width"/> unset, so a dialog's field column sizes the field.</param>
    public ValueField(ValueFormat format, bool fill = false)
    {
        ValueFormat = format;
        ShowStepper = false;
        if (!fill)
            Width = DefaultWidth;
        SubmitConsumesEnter = true;
        CancelConsumesEscape = true;
        Parse = text => text.Trim() == _format.Format(Value) ? Value : _format.Parse(text);
        Submitted += ReturnFocus;
        Cancelled += ReturnFocus;
    }

    private void ReturnFocus() => CanvasFocus.ReturnFrom(this);

    private ValueFormat _format = ValueFormat.Plain;

    /// <summary>
    /// Settable for a field whose unit changes under it (New Document's size, pixels or inches): the text
    /// is reformatted in place and the value does not move.
    /// </summary>
    public ValueFormat ValueFormat
    {
        get => _format;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _format = value;
            Format = value.Format;
        }
    }
}
