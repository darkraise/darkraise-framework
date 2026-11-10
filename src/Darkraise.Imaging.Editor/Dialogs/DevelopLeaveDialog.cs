using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>
/// Develop's question about edits not yet applied (D133, D134), in the shape of the host's own unsaved-changes prompt:
/// Discard, Cancel and Apply, or Cancel and Apply and Save for Save's. Cancel takes the first focus, and Escape and the
/// close button mean Cancel, the answer that loses nothing.
/// </summary>
internal static class DevelopLeaveDialog
{
    internal const string Title = "Unsaved changes";

    private static readonly (DevelopLeaveChoice Choice, string Label)[] LeaveOrder =
    [
        (DevelopLeaveChoice.Discard, "Discard"),
        (DevelopLeaveChoice.Cancel, "Cancel"),
        (DevelopLeaveChoice.Apply, "Apply"),
    ];

    private static readonly (DevelopLeaveChoice Choice, string Label)[] SaveOrder =
    [
        (DevelopLeaveChoice.Cancel, "Cancel"),
        (DevelopLeaveChoice.Apply, "Apply and Save"),
    ];

    public static Task<DevelopLeaveChoice> AskAsync(ContainerControl host, string message, bool saving, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(host);
        var tcs = new TaskCompletionSource<DevelopLeaveChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var captured = DevelopLeaveChoice.Cancel;
        Button? cancelButton = null;
        var dialog = new PromptDialog(() => cancelButton)
        {
            Title = Title,
            Dismissible = true,
            ShowCloseButton = true,
            Content = new Label { Text = message, Wrap = true },
        };
        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        foreach (var (choice, label) in saving ? SaveOrder : LeaveOrder)
        {
            var button = new Button { Text = label };
            button.Click += () =>
            {
                captured = choice;
                dialog.IsOpen = false;
            };
            footer.Add(button);
            if (choice == DevelopLeaveChoice.Cancel)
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
