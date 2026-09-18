namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// The blocking single-line text prompt behind <see cref="ThemedDialogs.Prompt"/>: a
/// <see cref="WindowDialog"/> with the OK/Cancel preset around a label and a text box.
/// </summary>
internal static class InputDialog
{
    internal sealed record Parts(WindowDialog Dialog, TextBox Input);

    internal static Parts Build(string message, string title, string? defaultValue)
    {
        var input = new TextBox { Text = defaultValue ?? "" };
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, 12) };
        body.Add(new Label { Text = message, Wrap = true });
        body.Add(input);

        var dialog = new WindowDialog
        {
            Title = title,
            Content = body,
            Buttons = DialogButtons.OKCancel,
        };

        // The text box holds OS focus in its native EDIT, so Enter and Esc typed there never reach the
        // dialog's own key handling. RequestClose keeps Closing, Dismissible and IsBusy in force.
        input.Submitted += () => dialog.RequestClose(DialogResult.OK);
        input.Cancelled += () => dialog.RequestClose(DialogResult.Cancel);
        return new Parts(dialog, input);
    }

    internal static string? ResultFor(DialogResult result, TextBox input) => result == DialogResult.OK ? input.Text : null;

    internal static string? Show(string message, string title, string? defaultValue)
    {
        var parts = Build(message, title, defaultValue);
        var result = DialogModalHost.Run(parts.Dialog, DialogModalHost.ActiveOwnerWindow(), parts.Input.Focus);
        return ResultFor(result, parts.Input);
    }
}
