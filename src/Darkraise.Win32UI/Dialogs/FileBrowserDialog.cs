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
        var dialog = new ModalHostWindow
        {
            Title = title,
            Width = wide ? 760 : 560,
            Height = wide ? 560 : 480,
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
        dialog.OnShown = view.FocusList;

        DialogModalHost.Run(dialog, owner);
        return Result;
    }
}
