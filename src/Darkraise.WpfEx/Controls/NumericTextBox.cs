using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Darkraise.WpfEx.Controls;

/// <summary>
/// TextBox that only accepts numeric input.
/// </summary>
public class NumericTextBox : TextBox
{
    static NumericTextBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NumericTextBox), new FrameworkPropertyMetadata(typeof(NumericTextBox)));
    }

    /// <summary>
    /// Creates a new NumericTextBox and registers paste validation.
    /// </summary>
    public NumericTextBox()
    {
        DataObject.AddPastingHandler(this, OnPaste);
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Allow Ctrl+A, Ctrl+C, Ctrl+V, Ctrl+X
        if (e.KeyboardDevice.Modifiers == ModifierKeys.Control && e.Key is Key.A or Key.C or Key.V or Key.X)
        {
            e.Handled = false;
            return;
        }

        // Allow digits (top row and numpad), Backspace, Delete, Tab,
        // arrow keys, Home, End
        var isAllowed =
            e.Key
            is (>= Key.D0 and <= Key.D9)
                or (>= Key.NumPad0 and <= Key.NumPad9)
                or Key.Back
                or Key.Delete
                or Key.Tab
                or Key.Left
                or Key.Right
                or Key.Up
                or Key.Down
                or Key.Home
                or Key.End;

        e.Handled = !isAllowed;
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(typeof(string)))
        {
            var text = (string)e.DataObject.GetData(typeof(string))!;
            if (!text.All(char.IsDigit))
                e.CancelCommand();
        }
        else
        {
            e.CancelCommand();
        }
    }
}
