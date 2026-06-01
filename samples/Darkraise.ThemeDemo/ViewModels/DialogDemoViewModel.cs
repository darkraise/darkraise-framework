using System.Windows.Input;
using Darkraise.Dialogs;
using Darkraise.Mvvm;

namespace Darkraise.ThemeDemo.ViewModels;

public class DialogDemoViewModel : DarkraiseScreen
{
    private string _lastResult = "No dialog shown yet.";

    public DialogDemoViewModel()
    {
        DisplayName = "Dialogs";

        ShowMessageCommand = new RelayCommand(async () =>
        {
            await Dialog.ShowMessageAsync("This is a plain message with no icon.", "Message");
            LastResult = "Message dialog closed.";
        });

        ShowInformationCommand = new RelayCommand(async () =>
        {
            await Dialog.ShowInformationAsync("The operation completed successfully.", "Information");
            LastResult = "Information dialog closed.";
        });

        ShowWarningCommand = new RelayCommand(async () =>
        {
            await Dialog.ShowWarningAsync("This action may have unintended side effects.", "Warning");
            LastResult = "Warning dialog closed.";
        });

        ShowErrorCommand = new RelayCommand(async () =>
        {
            await Dialog.ShowErrorAsync("An unexpected error occurred while processing the request.", "Error");
            LastResult = "Error dialog closed.";
        });

        ShowConfirmationCommand = new RelayCommand(async () =>
        {
            var confirmed = await Dialog.ShowConfirmationAsync("Are you sure you want to delete this item?", "Confirm Delete");
            LastResult = confirmed ? "Confirmed (Yes)" : "Declined (No)";
        });

        ShowOkCancelCommand = new RelayCommand(async () =>
        {
            var result = await Dialog.ShowDialogAsync(
                "Do you want to save changes before closing?",
                "Unsaved Changes",
                DialogButtons.OKCancel,
                MessageIcon.Question
            );
            LastResult = $"OK/Cancel result: {result}";
        });

        ShowYesNoCancelCommand = new RelayCommand(async () =>
        {
            var result = await Dialog.ShowDialogAsync(
                "You have unsaved changes. Do you want to save before exiting?",
                "Save Changes",
                DialogButtons.YesNoCancel,
                MessageIcon.Warning
            );
            LastResult = $"Yes/No/Cancel result: {result}";
        });

        ShowQuestionCommand = new RelayCommand(async () =>
        {
            var result = await Dialog.ShowDialogAsync(
                "Would you like to enable automatic updates?",
                "Auto Updates",
                DialogButtons.YesNo,
                MessageIcon.Question
            );
            LastResult = $"Question result: {result}";
        });
    }

    public string LastResult
    {
        get => _lastResult;
        private set => Set(ref _lastResult, value);
    }

    public ICommand ShowMessageCommand { get; }
    public ICommand ShowInformationCommand { get; }
    public ICommand ShowWarningCommand { get; }
    public ICommand ShowErrorCommand { get; }
    public ICommand ShowConfirmationCommand { get; }
    public ICommand ShowOkCancelCommand { get; }
    public ICommand ShowYesNoCancelCommand { get; }
    public ICommand ShowQuestionCommand { get; }
}
