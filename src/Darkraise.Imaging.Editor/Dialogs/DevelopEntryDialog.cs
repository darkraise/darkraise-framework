namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The question asked before a session opens on a bottom layer painted since it was last developed. One file and no
/// view-model, in the shape of the editor's other small prompts.
/// </summary>
public static class DevelopEntryDialog
{
    // Left to right: Cancel, the safe answer, where initial focus lands, then the two that open the session.
    internal static readonly (DevelopEntryChoice Choice, string Label)[] Order =
    [
        (DevelopEntryChoice.Cancel, "Cancel"),
        (DevelopEntryChoice.StartFromCurrent, "Start from the picture as it is now"),
        (DevelopEntryChoice.DevelopOriginal, "Develop the original"),
    ];

    internal static string Message(string documentTitle) =>
        $"The bottom layer of \"{documentTitle}\" has been painted since it was last developed. Developing the "
        + "original keeps the earlier settings and the link to the raw file, and Edit in Editor will replace the "
        + "paint. Starting from the picture as it is now keeps the paint, returns the settings to their defaults "
        + "and drops the link to the raw file.";

    /// <summary>Completes with the button pressed, or Cancel for Escape, the close button, a backdrop click or the token.</summary>
    public static Task<DevelopEntryChoice> AskAsync(ContainerControl host, string documentTitle, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        var tcs = new TaskCompletionSource<DevelopEntryChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var captured = DevelopEntryChoice.Cancel;

        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = "Develop",
            Dismissible = true,
            ShowCloseButton = true,
            Content = new Label { Text = Message(documentTitle), Wrap = true },
        };

        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        foreach (var (choice, label) in Order)
        {
            var button = new Button { Text = label };
            if (choice == DevelopEntryChoice.DevelopOriginal)
                button.Variant = ButtonVariant.Primary;
            button.Click += () =>
            {
                captured = choice;
                dialog.IsOpen = false;
            };
            footer.Add(button);
            if (choice == DevelopEntryChoice.Cancel)
                cancelButton = button;
        }
        dialog.Footer = footer;

        // The token closes through IsOpen (never Dispose), so Closed always fires and the task always completes.
        CancellationTokenRegistration registration = default;
        dialog.Closed += () =>
        {
            registration.Dispose();
            host.Remove(dialog);
            tcs.TrySetResult(captured);
        };

        host.Add(dialog);
        dialog.IsOpen = true;
        // After IsOpen: an already-cancelled token runs its callback inside Register, and IsOpen's equal-value no-op
        // would otherwise swallow it.
        if (ct.CanBeCanceled)
            registration = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }

    private sealed class PromptDialog(Func<Button?> getCancelButton) : ModalDialog
    {
        protected override Control? GetInitialFocus() => getCancelButton();
    }
}
