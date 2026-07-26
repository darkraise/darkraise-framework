namespace Darkraise.Win32UI.Dialogs;

/// <summary>
/// Synchronous, blocking-modal file/folder browser — hosts the shared <see cref="FileBrowserView"/>
/// in a <see cref="ModalHostWindow"/> (separate window, nested message loop) and returns the chosen
/// path, or null on cancel. The async, presentation-aware entry points live in <see cref="FileDialogs"/>.
/// </summary>
internal sealed class FileBrowserDialog
{
    public string? Result { get; private set; }

    public string? Show(IntPtr owner, FileBrowserMode mode, string title, string? filter, string? initialDir, string? defaultName)
    {
        bool wide = mode != FileBrowserMode.Folder;
        int w = wide ? 1080 : 700;
        int h = wide ? 680 : 540;
        var dialog = new ModalHostWindow
        {
            Title = title,
            Width = w,
            Height = h,
            // User-resizable, with the minimum pinned to the default size and a maximize box.
            CanResize = true,
            CanMaximize = true,
            MinWidth = w,
            MinHeight = h,
        };

        var view = new FileBrowserView(mode, filter, initialDir, defaultName);
        view.Confirmed += path =>
        {
            Result = path;
            dialog.Close();
        };
        view.Cancelled += () =>
        {
            Result = null;
            dialog.Close();
        };
        dialog.Add(view);

        dialog.DefaultAction = view.TriggerConfirm;
        // The pump swallows Enter/Esc before they reach any control, so the open inline new-folder
        // editor has to claim them here or Esc would close this dialog instead of the edit.
        dialog.KeyClaim = view.TryClaimInlineEditorKey;
        dialog.OnShown = view.FocusList;

        DialogModalHost.Run(dialog, owner);
        return Result;
    }
}
