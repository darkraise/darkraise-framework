namespace Darkraise.WpfEx;

/// <summary>
/// Manages the display of windows and dialogs for ViewModels.
/// </summary>
public interface IWindowManager
{
    /// <summary>
    /// Shows a modal dialog for the specified ViewModel.
    /// </summary>
    /// <param name="rootModel">The ViewModel to display.</param>
    /// <param name="settings">Optional window property settings (e.g. Width, Height).</param>
    /// <returns>The dialog result.</returns>
    Task<bool?> ShowDialogAsync(object rootModel, IDictionary<string, object>? settings = null);

    /// <summary>
    /// Shows a non-modal window for the specified ViewModel.
    /// </summary>
    /// <param name="rootModel">The ViewModel to display.</param>
    /// <param name="settings">Optional window property settings.</param>
    Task ShowWindowAsync(object rootModel, IDictionary<string, object>? settings = null);
}
