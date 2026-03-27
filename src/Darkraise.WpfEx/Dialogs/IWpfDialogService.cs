using Darkraise.Dialogs;

namespace Darkraise.WpfEx;

/// <summary>
/// Extends <see cref="IDialogService"/> with WPF-specific dialog capabilities.
/// </summary>
public interface IWpfDialogService : IDialogService
{
    /// <summary>
    /// Shows an editor ViewModel as a dialog.
    /// </summary>
    Task ShowEditorAsync<TModel>(EditorViewModelBase<TModel> editor, DialogSettings? settings = null)
        where TModel : class, new();
}
