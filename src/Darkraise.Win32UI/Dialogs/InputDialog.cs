namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Themed single-line text-input dialog built with Win32UI controls. Returns the entered
/// text on OK / Enter, or null on Cancel / Esc / close.
/// </summary>
internal sealed class InputDialog
{
    private const int DialogWidth = 440;
    private const int DialogHeight = 210;
    private const int Pad = 24;

    public string? Result { get; private set; }

    public string? Show(IntPtr owner, string message, string title, string? defaultValue)
    {
        var dialog = new ModalHostWindow
        {
            Title = title,
            Width = DialogWidth,
            Height = DialogHeight,
        };

        var input = new TextBox { Text = defaultValue ?? "", Width = DialogWidth - Pad * 2 };
        input.Margin = new Margin(Pad, 12, Pad, 0);

        var label = new Label { Text = message, Wrap = true };
        label.Margin = new Margin(Pad, Pad, Pad, 0);

        void Accept()
        {
            Result = input.Text;
            dialog.Close();
        }

        var ok = new Button
        {
            Text = "OK",
            Variant = ButtonVariant.Primary,
            Width = 84,
            Height = ThemeManager.Current.ControlHeight,
        };
        ok.Click += Accept;

        var cancel = new Button
        {
            Text = "Cancel",
            Variant = ButtonVariant.Secondary,
            Width = 84,
            Height = ThemeManager.Current.ControlHeight,
        };
        cancel.Click += () =>
        {
            Result = null;
            dialog.Close();
        };

        var buttonRow = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) };
        buttonRow.Add(new SpacerControl());
        buttonRow.Add(cancel);
        buttonRow.Add(ok);
        buttonRow.Margin = new Margin(Pad, 0, Pad, Pad);

        var root = new Panel { Layout = new StackLayout(Orientation.Vertical, 0) };
        root.Add(label);
        root.Add(input);
        root.Add(new SpacerControl(20));
        root.Add(buttonRow);

        dialog.Layout = new StackLayout(Orientation.Vertical);
        dialog.Add(root);
        dialog.DefaultAction = Accept;
        dialog.OnShown = () => input.Focus();

        DialogModalHost.Run(dialog, owner);
        return Result;
    }
}
