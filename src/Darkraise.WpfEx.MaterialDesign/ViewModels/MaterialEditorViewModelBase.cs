using System.ComponentModel;
using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// Base ViewModel for Material Design editors.
/// </summary>
public abstract class MaterialEditorViewModelBase<TModel> : EditorViewModelBase<TModel>, INotifyDataErrorInfo
    where TModel : class, new()
{
    /// <summary>
    /// Gets the header icon based on edit mode.
    /// </summary>
    public PackIconKind HeaderIcon => IsInEditMode ? PackIconKind.Edit : PackIconKind.PencilAdd;

    /// <inheritdoc />
    protected override void OnSavingSuccess()
    {
        DialogHost.CloseDialogCommand.Execute(_item, null);
    }

    /// <inheritdoc />
    public override Task Cancel()
    {
        DialogHost.CloseDialogCommand.Execute(null, null);
        return Task.CompletedTask;
    }
}
