using Darkraise.WpfEx.Helpers;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Base ViewModel for Material Design list views with editor support.
/// </summary>
public abstract class MaterialListViewModelBase<TModel, TEditor> : ListViewModelBase<TModel, TEditor>
    where TModel : class, new()
    where TEditor : MaterialEditorViewModelBase<TModel>
{
    /// <inheritdoc />
    protected override Task ShowEditor(TEditor editor)
    {
        return DialogHostHelper.ShowDialog(editor);
    }

    /// <summary>
    /// Gets the delete confirmation statement.
    /// </summary>
    protected virtual string DeleteConfirmationStatement => $"Do you want to delete this {EntityName}?";

    /// <inheritdoc />
    protected override Task<bool> DeleteConfirmation()
    {
        return DialogHostHelper.ShowConfirmation(DeleteConfirmationStatement);
    }
}
