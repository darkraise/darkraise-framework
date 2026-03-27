using Darkraise.Dialogs;
using Darkraise.WpfEx.Dialogs.ViewModels;

namespace Darkraise.WpfEx;

/// <summary>
/// <see cref="IDialogService"/> implementation that shows dialogs as in-window overlays
/// using <see cref="OverlayDialogHost"/>.
/// </summary>
public class OverlayDialogService : IWpfDialogService
{
    private static OverlayDialogHost Host =>
        OverlayDialogHost.Current ?? throw new InvalidOperationException(
            "No OverlayDialogHost found. Wrap your shell content in <OverlayDialogHost>.");

    /// <inheritdoc />
    public async Task ShowMessageAsync(string message, string? title, MessageIcon icon)
    {
        var vm = new MessageDialogViewModel(message, title ?? "Message", icon, DialogButtons.OK);
        await Host.ShowAsync(vm);
    }

    /// <inheritdoc />
    public Task ShowInformationAsync(string message, string? title)
        => ShowMessageAsync(message, title ?? "Information", MessageIcon.Information);

    /// <inheritdoc />
    public Task ShowWarningAsync(string message, string? title)
        => ShowMessageAsync(message, title ?? "Warning", MessageIcon.Warning);

    /// <inheritdoc />
    public Task ShowErrorAsync(string message, string? title)
        => ShowMessageAsync(message, title ?? "Error", MessageIcon.Error);

    /// <inheritdoc />
    public async Task<bool> ShowConfirmationAsync(string message, string? title)
    {
        var vm = new MessageDialogViewModel(message, title ?? "Confirmation", MessageIcon.Question, DialogButtons.YesNo);
        var result = await Host.ShowAsync(vm);
        return result == true;
    }

    /// <inheritdoc />
    public async Task<DialogResult> ShowDialogAsync(string message, string title, DialogButtons buttons, MessageIcon icon)
    {
        var vm = new MessageDialogViewModel(message, title, icon, buttons);
        await Host.ShowAsync(vm);
        return vm.Result;
    }

    /// <inheritdoc />
    public async Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings)
    {
        return await Host.ShowAsync(viewModel);
    }

    /// <inheritdoc />
    public async Task ShowEditorAsync<TModel>(EditorViewModelBase<TModel> editor, DialogSettings? settings)
        where TModel : class, new()
    {
        await Host.ShowAsync(editor);
    }
}
