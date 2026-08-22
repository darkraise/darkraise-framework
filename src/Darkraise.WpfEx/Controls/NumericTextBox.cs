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

        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        // Shift+digit types a symbol, not a digit, so the top-row range only counts unshifted.
        var isDigit = (!shift && e.Key is >= Key.D0 and <= Key.D9) || e.Key is >= Key.NumPad0 and <= Key.NumPad9;

        var isNavigation =
            e.Key is Key.Back or Key.Delete or Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End;

        var isSeparator = AllowDecimals && e.Key is Key.OemPeriod or Key.OemComma or Key.Decimal && !shift;

        e.Handled = !(isDigit || isNavigation || isSeparator);
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(typeof(string)))
        {
            var text = (string)e.DataObject.GetData(typeof(string))!;
            if (!IsAcceptable(text))
                e.CancelCommand();
        }
        else
        {
            e.CancelCommand();
        }
    }

    /// <summary>
    /// Gets or sets whether a decimal separator is accepted. False keeps the original
    /// digits-only behaviour.
    /// </summary>
    public bool AllowDecimals { get; set; }

    private bool IsAcceptable(string text)
    {
        if (!AllowDecimals)
            return text.All(char.IsDigit);

        var separator = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        return decimal.TryParse(
                text,
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.CurrentCulture,
                out _
            ) || text.All(c => char.IsDigit(c) || separator.Contains(c));
    }
}
