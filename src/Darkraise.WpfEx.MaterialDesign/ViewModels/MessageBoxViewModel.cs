using System.Windows;
using System.Windows.Media;
using Darkraise.WpfEx.MaterialDesign.ViewModels;
using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.ViewModels;

/// <summary>
/// ViewModel for message box dialogs.
/// </summary>
public class MessageBoxViewModel : DialogViewModel
{
    private static readonly BrushConverter _brushConverter = new();

    private string _message = string.Empty;

    /// <summary>
    /// Gets or sets the message.
    /// </summary>
    public string Message
    {
        get => _message;
        set => Set(ref _message, value);
    }

    /// <summary>
    /// Creates a new message box ViewModel.
    /// </summary>
    public MessageBoxViewModel(
        string message,
        string title,
        MessageBoxImage messageBoxImage,
        MessageBoxButton messageBoxButton,
        string? okButtonContent = null,
        string? cancelButtonContent = null
    )
    {
        Message = message;
        DisplayName = title;
        ShowIcon = true;

        switch (messageBoxImage)
        {
            case MessageBoxImage.Error:
                IconKind = PackIconKind.Error;
                IconColor = (SolidColorBrush)(_brushConverter.ConvertFrom("#e53935") ?? Brushes.Red);
                break;
            case MessageBoxImage.Information:
                IconKind = PackIconKind.Information;
                IconColor = (SolidColorBrush)(_brushConverter.ConvertFrom("#42a5f5") ?? Brushes.Blue);
                break;
            case MessageBoxImage.Warning:
                IconKind = PackIconKind.Warning;
                IconColor = (SolidColorBrush)(_brushConverter.ConvertFrom("#ef6c00") ?? Brushes.Orange);
                break;
            default:
                ShowIcon = false;
                break;
        }

        switch (messageBoxButton)
        {
            case MessageBoxButton.OK:
                ShowOKButton = false;
                CancelButtonContent = okButtonContent ?? "OK";
                break;
            case MessageBoxButton.OKCancel:
            case MessageBoxButton.YesNo:
            case MessageBoxButton.YesNoCancel:
                ShowOKButton = true;
                CancelButtonContent = cancelButtonContent ?? "Cancel";
                OKButtonContent = okButtonContent ?? "Confirm";
                break;
        }
    }

    /// <summary>
    /// Closes the dialog with OK result.
    /// </summary>
    public static void OK()
    {
        DialogHost.CloseDialogCommand.Execute(true, null);
    }

    /// <summary>
    /// Closes the dialog.
    /// </summary>
    public static void Close()
    {
        DialogHost.CloseDialogCommand.Execute(null, null);
    }
}
