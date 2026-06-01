namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Core;

internal sealed class DialogService : IDialogService
{
    public Task ShowMessageAsync(string message, string? title = null, MessageIcon icon = MessageIcon.None)
    {
        var dialog = new MessageDialog();
        dialog.Show(GetActiveOwner(), message, title ?? "Message", DialogButtons.OK, icon);
        return Task.CompletedTask;
    }

    public Task ShowInformationAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Information", MessageIcon.Information);

    public Task ShowWarningAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Warning", MessageIcon.Warning);

    public Task ShowErrorAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Error", MessageIcon.Error);

    public Task<bool> ShowConfirmationAsync(string message, string? title = null)
    {
        var dialog = new MessageDialog();
        var result = dialog.Show(GetActiveOwner(), message, title ?? "Confirm", DialogButtons.YesNo, MessageIcon.Question);
        return Task.FromResult(result == DialogResult.Yes);
    }

    public Task<DialogResult> ShowDialogAsync(
        string message,
        string title,
        DialogButtons buttons,
        MessageIcon icon = MessageIcon.None
    )
    {
        var dialog = new MessageDialog();
        var result = dialog.Show(GetActiveOwner(), message, title, buttons, icon);
        return Task.FromResult(result);
    }

    public Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings = null)
    {
        // Future: use ViewLocator to create view for viewModel, show in modal window
        return Task.FromResult<bool?>(null);
    }

    private static IntPtr GetActiveOwner() => NativeMethods.GetForegroundWindow();
}
