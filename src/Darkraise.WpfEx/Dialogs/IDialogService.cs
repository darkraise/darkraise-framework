namespace Darkraise.WpfEx;

/// <summary>
/// Service for showing dialogs and getting results. Injectable and mockable for unit testing.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Shows a message dialog.
    /// </summary>
    Task ShowMessageAsync(string message, string? title = null, MessageIcon icon = MessageIcon.None);

    /// <summary>
    /// Shows an information message dialog.
    /// </summary>
    Task ShowInformationAsync(string message, string? title = null);

    /// <summary>
    /// Shows a warning message dialog.
    /// </summary>
    Task ShowWarningAsync(string message, string? title = null);

    /// <summary>
    /// Shows an error message dialog.
    /// </summary>
    Task ShowErrorAsync(string message, string? title = null);

    /// <summary>
    /// Shows a confirmation dialog and returns whether the user confirmed.
    /// </summary>
    Task<bool> ShowConfirmationAsync(string message, string? title = null);

    /// <summary>
    /// Shows a dialog with configurable buttons and returns the result.
    /// </summary>
    Task<DialogResult> ShowDialogAsync(string message, string title, DialogButtons buttons, MessageIcon icon = MessageIcon.None);

    /// <summary>
    /// Shows a custom ViewModel as a dialog. The ViewModel should call
    /// <c>TryCloseAsync(true/false)</c> to close.
    /// </summary>
    Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings = null);

    /// <summary>
    /// Shows an editor ViewModel as a dialog.
    /// </summary>
    Task ShowEditorAsync<TModel>(EditorViewModelBase<TModel> editor, DialogSettings? settings = null)
        where TModel : class, new();
}
