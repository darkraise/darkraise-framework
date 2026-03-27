using System.Windows.Input;
using Darkraise.Dialogs;
using Darkraise.Mvvm;

namespace Darkraise.WpfEx.Dialogs.ViewModels;

/// <summary>
/// ViewModel for the built-in message dialog.
/// </summary>
public class MessageDialogViewModel : DarkraiseScreen
{
    /// <summary>
    /// Gets the message text.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Gets the dialog icon.
    /// </summary>
    public MessageIcon Icon { get; }

    /// <summary>
    /// Gets the dialog buttons configuration.
    /// </summary>
    public DialogButtons Buttons { get; }

    /// <summary>
    /// Gets the dialog result after the dialog is closed.
    /// </summary>
    public DialogResult Result { get; private set; } = DialogResult.None;

    /// <summary>
    /// Gets whether the OK button should be shown.
    /// </summary>
    public bool ShowOk => Buttons is DialogButtons.OK or DialogButtons.OKCancel;

    /// <summary>
    /// Gets whether the Cancel button should be shown.
    /// </summary>
    public bool ShowCancel => Buttons is DialogButtons.OKCancel or DialogButtons.YesNoCancel;

    /// <summary>
    /// Gets whether the Yes button should be shown.
    /// </summary>
    public bool ShowYes => Buttons is DialogButtons.YesNo or DialogButtons.YesNoCancel;

    /// <summary>
    /// Gets whether the No button should be shown.
    /// </summary>
    public bool ShowNo => Buttons is DialogButtons.YesNo or DialogButtons.YesNoCancel;

    /// <summary>
    /// Gets whether the icon should be shown.
    /// </summary>
    public bool ShowIcon => Icon != MessageIcon.None;

    /// <summary>
    /// Command to close the dialog with OK result.
    /// </summary>
    public ICommand OkCommand { get; }

    /// <summary>
    /// Command to close the dialog with Cancel result.
    /// </summary>
    public ICommand CancelCommand { get; }

    /// <summary>
    /// Command to close the dialog with Yes result.
    /// </summary>
    public ICommand YesCommand { get; }

    /// <summary>
    /// Command to close the dialog with No result.
    /// </summary>
    public ICommand NoCommand { get; }

    /// <summary>
    /// Creates a new MessageDialogViewModel.
    /// </summary>
    public MessageDialogViewModel(string message, string title, MessageIcon icon, DialogButtons buttons)
    {
        Message = message;
        DisplayName = title;
        Icon = icon;
        Buttons = buttons;

        OkCommand = new RelayCommand(async () =>
        {
            Result = DialogResult.OK;
            await TryCloseAsync(true);
        });

        CancelCommand = new RelayCommand(async () =>
        {
            Result = DialogResult.Cancel;
            await TryCloseAsync(false);
        });

        YesCommand = new RelayCommand(async () =>
        {
            Result = DialogResult.Yes;
            await TryCloseAsync(true);
        });

        NoCommand = new RelayCommand(async () =>
        {
            Result = DialogResult.No;
            await TryCloseAsync(false);
        });
    }
}
