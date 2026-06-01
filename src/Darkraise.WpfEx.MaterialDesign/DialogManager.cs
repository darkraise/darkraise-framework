using System.ComponentModel;
using Caliburn.Micro;
using Darkraise.WpfEx.MaterialDesign.Extensions;
using Darkraise.WpfEx.ViewModels;

namespace Darkraise.WpfEx;

/// <summary>
/// Manager for showing dialogs using Caliburn.Micro's WindowManager.
/// </summary>
public class DialogManager(IWindowManager windowManager)
{
    /// <summary>
    /// Shows a dialog window with the specified content.
    /// </summary>
    public async Task<bool?> ShowDialogContentAsync<TDialogContentViewModel>(
        TDialogContentViewModel dialogContentViewModel,
        DialogOptions? dialogOptions = null
    )
        where TDialogContentViewModel : INotifyPropertyChanged
    {
        var options = dialogOptions ?? new();
        var dialogWindowVm = new DialogWindowViewModel(dialogContentViewModel)
        {
            DisplayName = options.Title,
            OKButtonContent = options.OkButtonContent,
            CancelButtonContent = options.CancelButtonContent,
            ShowOKButton = options.ShowOkButton,
            ShowCancelButton = options.ShowCancelButton,
            ShowAdditionalButton = options.ShowAdditionalButton,
            AdditionalButtonContent = options.AdditionalButtonContent,
        };

        var result = await windowManager.ShowDialogAsync(
            dialogWindowVm,
            settings: new Dictionary<string, object> { { "HideDialogOwner", options.HideDialogOwner } }
        );

        return result;
    }
}
