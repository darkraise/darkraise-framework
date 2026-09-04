namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Mvvm;

internal sealed class DialogService : IDialogService
{
    public Task ShowMessageAsync(string message, string? title = null, MessageIcon icon = MessageIcon.None)
    {
        var dialog = new MessageDialog();
        dialog.Show(GetActiveOwner(), message, title ?? "Message", DialogButtons.OK, icon);
        return Task.CompletedTask;
    }

    public Task ShowInformationAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Information", MessageIcon.Information);

    public Task ShowWarningAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Warning", MessageIcon.Warning);

    public Task ShowErrorAsync(string message, string? title = null) =>
        ShowMessageAsync(message, title ?? "Error", MessageIcon.Error);

    public Task<bool> ShowConfirmationAsync(string message, string? title = null)
    {
        var dialog = new MessageDialog();
        var result = dialog.Show(GetActiveOwner(), message, title ?? "Confirm", DialogButtons.YesNo, MessageIcon.Question);
        return Task.FromResult(result == DialogResult.Yes);
    }

    /// <summary>
    /// Shows a modal message dialog.
    /// <para>
    /// The returned task is already completed: the dialog runs a nested message pump and this
    /// call blocks until the user answers. Awaiting it therefore does not yield, which matters
    /// if the caller expected to keep processing while the dialog is open.
    /// </para>
    /// </summary>
    public Task<DialogResult> ShowDialogAsync(
        string message,
        string title,
        DialogButtons buttons,
        MessageIcon icon = MessageIcon.None
    )
    {
        var dialog = new MessageDialog();
        var result = dialog.Show(GetActiveOwner(), message, title, buttons, icon);
        return Task.FromResult(result);
    }

    // CreateViewForModel is [RequiresUnreferencedCode]; this mirrors NavigationHost's single
    // reflection boundary. AOT consumers pre-register views via DataTemplateBinder.Register<,>().
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "MVVM view resolution uses reflection by design; AOT consumers pre-register via DataTemplateBinder."
    )]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "AOT",
        "IL3050",
        Justification = "This convention-only dialog path is not used by explicit NativeAOT view registrations."
    )]
    public async Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (viewModel is not DarkraiseScreen screen)
            throw new ArgumentException(
                $"ShowCustomAsync requires a DarkraiseScreen ViewModel; got '{viewModel.GetType().Name}'.",
                nameof(viewModel)
            );

        var content = DataTemplateBinder.CreateViewForModel(screen);

        var dialog = new WindowDialog
        {
            Title = settings?.Title ?? (screen.DisplayName.Length > 0 ? screen.DisplayName : "Dialog"),
            Content = content,
            // Explicit now that the default is null, to preserve this API's behaviour exactly.
            // Whether a screen-hosted dialog should carry a preset footer at all is a separate
            // question: this OK closes past the screen's own CloseAction below.
            Buttons = DialogButtons.OK,
        };
        if (settings?.WindowSettings is { } overrides)
        {
            if (overrides.TryGetValue("Width", out var w) && w is int width)
                dialog.Width = width;
            if (overrides.TryGetValue("Height", out var h) && h is int height)
                dialog.Height = height;
        }

        screen.CloseAction = result =>
            dialog.Close(
                result switch
                {
                    true => DialogResult.OK,
                    false => DialogResult.Cancel,
                    null => DialogResult.None,
                }
            );

        _ = ApplicationBootstrapper.ObserveActivation(screen.ActivateAsync());
        var dialogResult = await dialog.ShowAsync(GetActiveOwner());
        screen.CloseAction = null;
        _ = ApplicationBootstrapper.ObserveActivation(screen.DeactivateAsync(close: true));

        return dialogResult switch
        {
            DialogResult.OK or DialogResult.Yes => true,
            DialogResult.Cancel or DialogResult.No => false,
            _ => null,
        };
    }

    private static IntPtr GetActiveOwner() => NativeMethods.GetForegroundWindow();
}
