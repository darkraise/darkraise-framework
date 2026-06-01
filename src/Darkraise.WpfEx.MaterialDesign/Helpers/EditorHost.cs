using System.Windows;
using System.Windows.Controls;
using Caliburn.Micro;
using Darkraise.WpfEx.Extensions;
using Darkraise.WpfEx.ViewModels;
using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.Helpers;

public static class EditorHost
{
    public static async Task<TModel?> ShowEditor<TModel, TEditor>(
        string modelDisplayName,
        string? dialogIdentifier = null,
        TModel? model = null,
        Action<TEditor>? onAfterInitItem = null
    )
        where TModel : class, new()
        where TEditor : MaterialEditorViewModelBase<TModel>
    {
        var viewModel = Application.Current.Resolve<TEditor>();
        viewModel.InitializeEditingItem(modelDisplayName, model);
        onAfterInitItem?.Invoke(viewModel);
        return (TModel?)await DialogHostHelper.ShowDialog(viewModel, dialogIdentifier);
    }

    public static async Task<TModel?> ShowEditor<TModel, TEditor>(
        TModel? model = null,
        string? dialogIdentifier = null,
        Action<TEditor>? onAfterInitItem = null
    )
        where TModel : class, new()
        where TEditor : MaterialEditorViewModelBase<TModel>
    {
        var entityName = typeof(TEditor).GetModelDisplayName();

        return await ShowEditor(entityName, dialogIdentifier, model, onAfterInitItem);
    }

    public static async Task<TModel?> ShowEditorContent<TModel, TEditor>(
        TEditor viewModel,
        string modelDisplayName,
        string? dialogIdentifier = null,
        TModel? model = null,
        Action<TEditor>? onAfterInitItem = null,
        string dialogStyle = "EditorDialogStyle"
    )
        where TModel : class, new()
        where TEditor : MaterialEditorViewModelBase<TModel>
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        viewModel.InitializeEditingItem(modelDisplayName, model);
        onAfterInitItem?.Invoke(viewModel);
        var editorContent = ViewLocator.LocateForModel(viewModel, null, null);
        ViewModelBinder.Bind(viewModel, editorContent, null);
        var view = new GroupBox
        {
            Content = editorContent,
            DataContext = viewModel,
            Style = DarkraiseApplication.Current?.Resources[dialogStyle] as Style,
        };

        return dialogIdentifier == null
            ? (TModel?)await DialogHost.Show(view)
            : (TModel?)await DialogHost.Show(view, dialogIdentifier);
    }
}
