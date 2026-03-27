namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Core;

internal sealed class DialogService : IDialogService
{
    private const uint MB_OK = 0x00000000;
    private const uint MB_YESNO = 0x00000004;
    private const uint MB_ICONINFORMATION = 0x00000040;
    private const uint MB_ICONWARNING = 0x00000030;
    private const uint MB_ICONERROR = 0x00000010;
    private const int IDYES = 6;

    public Task ShowMessageAsync(string message, string? title = null, MessageIcon icon = MessageIcon.None)
    {
        uint flags = MB_OK | ToNativeIcon(icon);
        NativeMethods.MessageBoxW(IntPtr.Zero, message, title ?? "Message", flags);
        return Task.CompletedTask;
    }

    public Task ShowInformationAsync(string message, string? title = null)
        => ShowMessageAsync(message, title ?? "Information", MessageIcon.Information);

    public Task ShowWarningAsync(string message, string? title = null)
        => ShowMessageAsync(message, title ?? "Warning", MessageIcon.Warning);

    public Task ShowErrorAsync(string message, string? title = null)
        => ShowMessageAsync(message, title ?? "Error", MessageIcon.Error);

    public Task<bool> ShowConfirmationAsync(string message, string? title = null)
    {
        var result = NativeMethods.MessageBoxW(IntPtr.Zero, message, title ?? "Confirm", MB_YESNO);
        return Task.FromResult(result == IDYES);
    }

    public Task<DialogResult> ShowDialogAsync(string message, string title, DialogButtons buttons, MessageIcon icon = MessageIcon.None)
    {
        // Placeholder — full themed implementation in a later plan
        uint flags = MB_OK | ToNativeIcon(icon);
        NativeMethods.MessageBoxW(IntPtr.Zero, message, title, flags);
        return Task.FromResult(DialogResult.OK);
    }

    public Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings = null)
    {
        // Placeholder — full implementation in a later plan
        return Task.FromResult<bool?>(null);
    }

    private static uint ToNativeIcon(MessageIcon icon) => icon switch
    {
        MessageIcon.Information => MB_ICONINFORMATION,
        MessageIcon.Warning => MB_ICONWARNING,
        MessageIcon.Error => MB_ICONERROR,
        _ => 0,
    };
}
