using Darkraise.WpfEx.Helpers;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Base ViewModel for Material Design collection views with editor support.
/// </summary>
public abstract class MaterialCollectionViewModelBase<TModel, TEditor> : CollectionViewModelBase<TModel, TEditor>
    where TModel : class, new()
    where TEditor : MaterialEditorViewModelBase<TModel>
{
    /// <summary>
    /// Gets the delete confirmation message.
    /// </summary>
    protected virtual string DeleteConfirmationMessage =>
        $"Do you want to delete this {ModelDisplayName}? This action cannot be undone.";

    /// <summary>
    /// Gets the delete confirmation header.
    /// </summary>
    protected virtual string DeleteConfirmationHeader => "Delete Confirmation";

    /// <summary>
    /// Gets the dialog identifier.
    /// </summary>
    protected virtual string? DialogIdentifier => null;

    /// <inheritdoc />
    protected override Task ShowEditor(TEditor editor)
    {
        return DialogHostHelper.ShowDialog(editor, DialogIdentifier);
    }

    /// <inheritdoc />
    protected override Task<bool> DeleteConfirmation()
    {
        return DialogHostHelper.ShowConfirmation(DeleteConfirmationMessage, DeleteConfirmationHeader, DialogIdentifier);
    }
}
