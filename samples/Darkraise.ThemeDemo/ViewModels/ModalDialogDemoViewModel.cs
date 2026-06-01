using System.Windows.Input;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.WpfEx;
using RelayCommand = Darkraise.Mvvm.RelayCommand;

namespace Darkraise.ThemeDemo.ViewModels;

public class ModalDialogDemoViewModel : DarkraiseScreen
{
    private string _lastResult = "No modal shown yet.";

    public ModalDialogDemoViewModel()
    {
        DisplayName = "Modal Dialogs";

        ShowMessageCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "This is a plain message rendered as an in-window overlay.",
                    "Overlay Message",
                    MessageIcon.None,
                    DialogButtons.OK
                );
                await host.ShowAsync(vm);
                LastResult = "Overlay message closed.";
            });
        });

        ShowInformationCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "The operation completed successfully.",
                    "Information",
                    MessageIcon.Information,
                    DialogButtons.OK
                );
                await host.ShowAsync(vm);
                LastResult = "Information overlay closed.";
            });
        });

        ShowWarningCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "This action may have unintended side effects.",
                    "Warning",
                    MessageIcon.Warning,
                    DialogButtons.OK
                );
                await host.ShowAsync(vm);
                LastResult = "Warning overlay closed.";
            });
        });

        ShowErrorCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "An unexpected error occurred while processing the request.",
                    "Error",
                    MessageIcon.Error,
                    DialogButtons.OK
                );
                await host.ShowAsync(vm);
                LastResult = "Error overlay closed.";
            });
        });

        ShowConfirmationCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "Are you sure you want to delete this item?",
                    "Confirm Delete",
                    MessageIcon.Question,
                    DialogButtons.YesNo
                );
                var result = await host.ShowAsync(vm);
                LastResult = result == true ? "Confirmed (Yes)" : "Declined (No)";
            });
        });

        ShowNestedCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm1 = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "This is the first (outer) modal. Click OK to open a nested modal on top.",
                    "Outer Modal",
                    MessageIcon.Information,
                    DialogButtons.OK
                );
                // Show first modal — when it closes (OK clicked), show nested
                await host.ShowAsync(vm1);

                var vm2 = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "This is a nested modal on top of the first one!",
                    "Nested Modal",
                    MessageIcon.Question,
                    DialogButtons.YesNo
                );
                var nestedResult = await host.ShowAsync(vm2);
                LastResult = $"Nested modal result: {(nestedResult == true ? "Yes" : "No")}";
            });
        });

        ShowOkCancelCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "Do you want to save changes before closing?",
                    "Unsaved Changes",
                    MessageIcon.Question,
                    DialogButtons.OKCancel
                );
                await host.ShowAsync(vm);
                LastResult = $"OK/Cancel result: {vm.Result}";
            });
        });

        ShowYesNoCancelCommand = new RelayCommand(async () =>
        {
            await ShowOverlay(async host =>
            {
                var vm = new Darkraise.WpfEx.Dialogs.ViewModels.MessageDialogViewModel(
                    "You have unsaved changes. Do you want to save before exiting?",
                    "Save Changes",
                    MessageIcon.Warning,
                    DialogButtons.YesNoCancel
                );
                await host.ShowAsync(vm);
                LastResult = $"Yes/No/Cancel result: {vm.Result}";
            });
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
    public ICommand ShowNestedCommand { get; }
    public ICommand ShowOkCancelCommand { get; }
    public ICommand ShowYesNoCancelCommand { get; }

    private static async Task ShowOverlay(Func<OverlayDialogHost, Task> action)
    {
        var host = OverlayDialogHost.Current;
        if (host is null)
            return;
        await action(host);
    }
}
