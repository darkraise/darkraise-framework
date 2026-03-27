using System.ComponentModel;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// ViewModel for dialog windows.
/// </summary>
public class DialogWindowViewModel(INotifyPropertyChanged dialogContent) : DarkraiseScreen
{
    /// <summary>
    /// Gets the dialog content.
    /// </summary>
    public INotifyPropertyChanged DialogContent => dialogContent;

    private string _okContent = "OK";
    private string _cancelContent = "Cancel";

    /// <summary>
    /// Gets or sets the OK button content.
    /// </summary>
    public string OKButtonContent
    {
        get => _okContent;
        set => Set(ref _okContent, value, nameof(OKButtonContent));
    }

    /// <summary>
    /// Gets or sets the Cancel button content.
    /// </summary>
    public string CancelButtonContent
    {
        get => _cancelContent;
        set => Set(ref _cancelContent, value, nameof(CancelButtonContent));
    }

    private bool _showOkButton = true;

    /// <summary>
    /// Gets or sets whether to show the OK button.
    /// </summary>
    public bool ShowOKButton
    {
        get => _showOkButton;
        set => Set(ref _showOkButton, value, nameof(ShowOKButton));
    }

    private bool _showCancelButton = true;

    /// <summary>
    /// Gets or sets whether to show the Cancel button.
    /// </summary>
    public bool ShowCancelButton
    {
        get => _showCancelButton;
        set => Set(ref _showCancelButton, value, nameof(ShowCancelButton));
    }

    private bool _showAdditionalButton;

    /// <summary>
    /// Gets or sets whether to show the additional button.
    /// </summary>
    public bool ShowAdditionalButton
    {
        get => _showAdditionalButton;
        set => Set(ref _showAdditionalButton, value, nameof(ShowAdditionalButton));
    }

    private string? _additionalButtonContent;

    /// <summary>
    /// Gets or sets the additional button content.
    /// </summary>
    public string? AdditionalButtonContent
    {
        get => _additionalButtonContent;
        set => Set(ref _additionalButtonContent, value, nameof(AdditionalButtonContent));
    }

    /// <summary>
    /// Closes the dialog with OK result.
    /// </summary>
    public async Task CloseDialogOk()
    {
        await TryCloseAsync(true);
    }

    /// <summary>
    /// Closes the dialog with Cancel result.
    /// </summary>
    public async Task CloseDialogCancel()
    {
        await TryCloseAsync(false);
    }

    /// <summary>
    /// Closes the dialog with Additional result.
    /// </summary>
    public async Task CloseDialogAdditional()
    {
        await TryCloseAsync(null);
    }
}
