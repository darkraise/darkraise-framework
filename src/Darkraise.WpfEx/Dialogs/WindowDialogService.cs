using Darkraise.Dialogs;
using Darkraise.WpfEx.Dialogs.ViewModels;

namespace Darkraise.WpfEx;

/// <summary>
/// Default <see cref="IDialogService"/> implementation that shows dialogs as modal WPF Windows.
/// </summary>
public class WindowDialogService(IWindowManager windowManager) : IWpfDialogService
{
    /// <inheritdoc />
    public async Task ShowMessageAsync(string message, string? title, MessageIcon icon)
    {
        var vm = new MessageDialogViewModel(message, title ?? "Message", icon, DialogButtons.OK);
        await windowManager.ShowDialogAsync(vm, CreateSettings());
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
        var result = await windowManager.ShowDialogAsync(vm, CreateSettings());
        return result == true;
    }

    /// <inheritdoc />
    public async Task<DialogResult> ShowDialogAsync(string message, string title, DialogButtons buttons, MessageIcon icon)
    {
        var vm = new MessageDialogViewModel(message, title, icon, buttons);
        await windowManager.ShowDialogAsync(vm, CreateSettings());
        return vm.Result;
    }

    /// <inheritdoc />
    public async Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings)
    {
        return await windowManager.ShowDialogAsync(viewModel, settings?.WindowSettings);
    }

    /// <inheritdoc />
    public async Task ShowEditorAsync<TModel>(EditorViewModelBase<TModel> editor, DialogSettings? settings)
        where TModel : class, new()
    {
        await windowManager.ShowDialogAsync(editor, settings?.WindowSettings);
    }

    private static Dictionary<string, object> CreateSettings()
    {
        return new Dictionary<string, object>
        {
            ["SizeToContent"] = System.Windows.SizeToContent.WidthAndHeight,
            ["ResizeMode"] = System.Windows.ResizeMode.NoResize,
        };
    }
}
