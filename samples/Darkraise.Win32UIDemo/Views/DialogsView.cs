using Darkraise.Dialogs;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class DialogsView : ViewBase<DialogsViewModel>
{
    protected override Control BuildView(DialogsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Dialogs").FontSize(FontSize.Xl).Bold(),
                View.Label("Modal dialogs and non-modal toast notifications.").Muted(),

                View.Divider(),

                // Message Dialogs
                View.Label("Message Dialogs").FontSize(FontSize.Lg).Bold(),
                View.Label("Modal dialogs that block interaction until dismissed.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Information")
                        .Variant(ButtonVariant.Primary)
                        .OnClick(() => vm.DialogService.ShowInformationAsync("This is an informational message.", "Information")),
                    View.Button("Warning")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(() => vm.DialogService.ShowWarningAsync("This action may have consequences.", "Warning")),
                    View.Button("Error")
                        .Variant(ButtonVariant.Destructive)
                        .OnClick(() => vm.DialogService.ShowErrorAsync("Something went wrong.", "Error"))
                ),

                View.Divider(),

                // Confirmation Dialog
                View.Label("Confirmation").FontSize(FontSize.Lg).Bold(),
                View.Label("Ask for user confirmation before proceeding.").Muted(),
                View.Button("Show Confirmation")
                    .Variant(ButtonVariant.Outline)
                    .OnClick(async () =>
                    {
                        var confirmed = await vm.DialogService.ShowConfirmationAsync(
                            "Are you sure you want to proceed?", "Confirm Action");
                        Toast.Show(confirmed ? "Confirmed!" : "Cancelled.", confirmed ? ToastType.Success : ToastType.Info);
                    }),

                View.Divider(),

                // Custom Buttons Dialog
                View.Label("Custom Buttons").FontSize(FontSize.Lg).Bold(),
                View.Label("Dialog with configurable button sets.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Yes / No")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(async () =>
                        {
                            var result = await vm.DialogService.ShowDialogAsync(
                                "Save changes before closing?", "Unsaved Changes",
                                DialogButtons.YesNo, MessageIcon.Warning);
                            Toast.Show($"Result: {result}", ToastType.Info);
                        }),
                    View.Button("Yes / No / Cancel")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(async () =>
                        {
                            var result = await vm.DialogService.ShowDialogAsync(
                                "Save changes before closing?", "Unsaved Changes",
                                DialogButtons.YesNoCancel, MessageIcon.Question);
                            Toast.Show($"Result: {result}", ToastType.Info);
                        }),
                    View.Button("OK / Cancel")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(async () =>
                        {
                            var result = await vm.DialogService.ShowDialogAsync(
                                "Apply the current settings?", "Apply Settings",
                                DialogButtons.OKCancel, MessageIcon.Information);
                            Toast.Show($"Result: {result}", ToastType.Info);
                        })
                ),

                View.Divider(),

                // Toast Notifications
                View.Label("Toast Notifications").FontSize(FontSize.Lg).Bold(),
                View.Label("Non-modal, auto-dismissing notifications that appear at screen edge.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Info")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(() => Toast.Show("This is an info toast.", ToastType.Info)),
                    View.Button("Success")
                        .Variant(ButtonVariant.Primary)
                        .OnClick(() => Toast.Show("Operation completed successfully!", ToastType.Success)),
                    View.Button("Warning")
                        .Variant(ButtonVariant.Outline)
                        .OnClick(() => Toast.Show("Disk space running low.", ToastType.Warning)),
                    View.Button("Error")
                        .Variant(ButtonVariant.Destructive)
                        .OnClick(() => Toast.Show("Connection to server failed.", ToastType.Error))
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
