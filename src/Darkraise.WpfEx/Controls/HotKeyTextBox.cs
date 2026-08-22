using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Darkraise.WpfEx.Controls;

/// <summary>
/// TextBox control for capturing keyboard shortcuts.
/// </summary>
public class HotKeyTextBox : TextBox
{
    /// <summary>
    /// Dependency property for the HotKey value.
    /// </summary>
    public static readonly DependencyProperty HotKeyProperty = DependencyProperty.Register(
        nameof(HotKey),
        typeof(HotKey),
        typeof(HotKeyTextBox),
        new FrameworkPropertyMetadata(
            default(HotKey),
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (sender, _) =>
            {
                var control = (HotKeyTextBox)sender;
                control.Text = control.HotKey.ToString();
            }
        )
    );

    /// <summary>
    /// Gets or sets the captured HotKey.
    /// </summary>
    public HotKey HotKey
    {
        get => (HotKey)GetValue(HotKeyProperty);
        set => SetValue(HotKeyProperty, value);
    }

    static HotKeyTextBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(HotKeyTextBox), new FrameworkPropertyMetadata(typeof(HotKeyTextBox)));
    }

    /// <summary>
    /// Creates a new HotKeyTextBox instance.
    /// </summary>
    public HotKeyTextBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;

        if (ContextMenu is not null)
        {
            ContextMenu.Visibility = Visibility.Collapsed;
        }

        Text = HotKey.ToString();
    }

    private static bool HasKeyChar(Key key)
    {
        return key
            is (>= Key.A and <= Key.Z)
                or (>= Key.D0 and <= Key.D9)
                or (>= Key.NumPad0 and <= Key.NumPad9)
                or Key.OemQuestion
                or Key.OemQuotes
                or Key.OemPlus
                or Key.OemOpenBrackets
                or Key.OemCloseBrackets
                or Key.OemMinus
                or Key.DeadCharProcessed
                or Key.Oem1
                or Key.Oem5
                or Key.Oem7
                or Key.OemPeriod
                or Key.OemComma
                or Key.Add
                or Key.Divide
                or Key.Multiply
                or Key.Subtract
                or Key.Oem102
                or Key.Decimal;
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        var modifiers = Keyboard.Modifiers;
        var key = args.Key;

        // Tab with no modifier belongs to focus navigation. Marking it handled trapped keyboard
        // users inside the field with no way out.
        if (key == Key.Tab && modifiers == ModifierKeys.None)
        {
            base.OnPreviewKeyDown(args);
            return;
        }

        args.Handled = true;

        if (key == Key.None)
        {
            return;
        }

        if (key == Key.System)
        {
            key = args.SystemKey;
        }

        if (key is Key.Delete or Key.Back or Key.Escape && modifiers == ModifierKeys.None)
        {
            HotKey = HotKey.None;
            return;
        }

        if (
            key
            is Key.LeftCtrl
                or Key.RightCtrl
                or Key.LeftAlt
                or Key.RightAlt
                or Key.LeftShift
                or Key.RightShift
                or Key.LWin
                or Key.RWin
                or Key.Clear
                or Key.OemClear
                or Key.Apps
        )
        {
            return;
        }

        if (key is Key.Enter or Key.Space or Key.Tab && modifiers == ModifierKeys.None)
        {
            return;
        }

        if (HasKeyChar(key) && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            return;
        }

        HotKey = new HotKey(key, modifiers);
    }
}
