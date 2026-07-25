namespace Darkraise.Win32UI.Dialogs;

using System.Threading;
using System.Threading.Tasks;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>How a file dialog is presented.</summary>
public enum DialogPresentation
{
    /// <summary>A separate themed top-level <see cref="WindowDialog"/> (default).</summary>
    Window,

    /// <summary>An in-tree <see cref="ModalDialog"/> overlay card inside the owner window.</summary>
    Overlay,
}

/// <summary>
/// Async, presentation-aware system file dialogs built from Win32UI controls — Open file, Save file,
/// and Open folder. Each hosts the shared <see cref="FileBrowserView"/> in either a
/// <see cref="WindowDialog"/> (separate window) or a <see cref="ModalDialog"/> overlay, per
/// <see cref="DialogPresentation"/>. Returns the chosen path, or null on cancel. (The synchronous,
/// blocking equivalents are <see cref="ThemedDialogs"/>.)
/// </summary>
public static class FileDialogs
{
    public static Task<string?> OpenFileAsync(
        Window owner,
        string? filter = null,
        string? initialDir = null,
        DialogPresentation presentation = DialogPresentation.Window,
        CancellationToken cancellationToken = default
    ) => Show(owner, FileBrowserMode.Open, "Open file", filter, initialDir, null, presentation, cancellationToken);

    public static Task<string?> SaveFileAsync(
        Window owner,
        string? filter = null,
        string? initialDir = null,
        string? defaultName = null,
        DialogPresentation presentation = DialogPresentation.Window,
        CancellationToken cancellationToken = default
    ) => Show(owner, FileBrowserMode.Save, "Save file", filter, initialDir, defaultName, presentation, cancellationToken);

    public static Task<string?> OpenFolderAsync(
        Window owner,
        string? initialDir = null,
        DialogPresentation presentation = DialogPresentation.Window,
        CancellationToken cancellationToken = default
    ) => Show(owner, FileBrowserMode.Folder, "Select folder", null, initialDir, null, presentation, cancellationToken);

    private static Task<string?> Show(
        Window owner,
        FileBrowserMode mode,
        string title,
        string? filter,
        string? initialDir,
        string? defaultName,
        DialogPresentation presentation,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(owner);
        var view = new FileBrowserView(mode, filter, initialDir, defaultName);
        return presentation == DialogPresentation.Overlay
            ? ShowOverlay(owner, title, view, ct)
            : ShowWindow(owner, title, mode, view, ct);
    }

    private static async Task<string?> ShowWindow(
        Window owner,
        string title,
        FileBrowserMode mode,
        FileBrowserView view,
        CancellationToken ct
    )
    {
        bool wide = mode != FileBrowserMode.Folder;
        view.Width = wide ? 1040 : 680; // wide enough (>= 640) for the three-pane preview layout
        view.Height = wide ? 660 : 540;

        var dialog = new WindowDialog
        {
            Title = title,
            Content = view,
            Buttons = null,
            Size = DialogSize.Auto,
            Resizable = true, // user-resizable; the minimum is pinned to this default size
            ContentPadding = new Padding(0), // edge-to-edge; the regions supply their own internal padding
            ShowFooterDivider = false, // FileBrowserView paints its own hairlines; a second one would double up
        };

        string? captured = null;
        view.Confirmed += p =>
        {
            captured = p;
            dialog.Close(DialogResult.OK);
        };
        view.Cancelled += () =>
        {
            captured = null;
            dialog.Close(DialogResult.Cancel);
        };

        await dialog.ShowAsync(owner, ct);
        return captured;
    }

    private static Task<string?> ShowOverlay(Window owner, string title, FileBrowserView view, CancellationToken ct)
    {
        // Hint large so the ModalDialog card grows to its max; the card force-arranges the view into
        // its inner body box (~534x512) and the view's DockLayout flows into that.
        view.Width = 560;
        view.Height = 600;

        var dialog = new ModalDialog
        {
            Title = title,
            Content = view,
            ShowCloseButton = false,
        };

        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? captured = null;
        view.Confirmed += p =>
        {
            captured = p;
            dialog.IsOpen = false;
        };
        view.Cancelled += () =>
        {
            captured = null;
            dialog.IsOpen = false;
        };

        // ModalDialog.Closed is parameterless — it's only the completion signal; the path was
        // captured above before IsOpen=false. The token closes via IsOpen=false (never Dispose),
        // so Closed always fires and the task always completes.
        CancellationTokenRegistration reg = ct.CanBeCanceled ? ct.Register(() => dialog.IsOpen = false) : default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            owner.Remove(dialog); // one-shot: drop the overlay from the owner's tree (UI-thread frame tick)
            tcs.TrySetResult(captured);
        };

        owner.Add(dialog);
        dialog.IsOpen = true;
        return tcs.Task;
    }
}
