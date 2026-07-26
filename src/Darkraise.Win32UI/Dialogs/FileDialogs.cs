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

    /// <summary>
    /// Multi-file counterpart of <see cref="OpenFileAsync"/> — Open mode only. Returns every chosen
    /// path, or null on cancel (never an empty, non-null list: the view only fires
    /// <see cref="FileBrowserView.ConfirmedMany"/> when it resolved at least one path).
    /// </summary>
    public static Task<IReadOnlyList<string>?> OpenFilesAsync(
        Window owner,
        string? filter = null,
        string? initialDir = null,
        DialogPresentation presentation = DialogPresentation.Window,
        CancellationToken cancellationToken = default
    ) => ShowMany(owner, "Open files", filter, initialDir, presentation, cancellationToken);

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
        // view.Width must stay > 0 alongside view.Height for ContainerControl.MeasureOverride's
        // fixed-size branch to activate at all (it requires BOTH dimensions set) -- 560 itself no
        // longer drives the card's width (CardWidth below overrides that), but dropping this line
        // would silently switch the height measurement to DockLayout.Measure instead.
        view.Width = 560;
        view.Height = 600;

        var dialog = new ModalDialog
        {
            Title = title,
            Content = view,
            // Wide enough (inner width ~954) to clear FileBrowserView's 640 preview-pane threshold,
            // matching ShowWindow's 3-pane layout. ModalDialog.CardRect clamps this to the owner's
            // bounds minus its margin, so a narrower owner window shrinks the card instead of
            // overflowing it. ShowCloseButton stays at its class default (true) — the host/content
            // split already renders the header; only Window's opt-out needed removing.
            CardWidth = 980,
            // Matches ShowWindow's view.Height = 660 for real height parity between the two
            // presentations, and — because CardRect's CardHeight-is-not-null branch never reads
            // the content's measured height — closes off a ratchet: with height left content-
            // derived, shrinking the owner and growing it back again left the card permanently
            // stuck at the shrunk height (ContainerControl.MeasureOverride's fixed-size branch
            // echoes the view's last-arranged height back once both Width/Height are > 0).
            CardHeight = 660,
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
        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            owner.Remove(dialog); // one-shot: drop the overlay from the owner's tree (UI-thread frame tick)
            tcs.TrySetResult(captured);
        };

        owner.Add(dialog);
        dialog.IsOpen = true;
        // Registered only after IsOpen flips true: an already-cancelled ct fires its callback
        // synchronously inside Register, and the IsOpen setter early-returns on the equal-value
        // no-op it would otherwise be if registered beforehand — this ordering makes the
        // already-cancelled case close the dialog immediately instead of leaving it stranded open.
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }

    private static Task<IReadOnlyList<string>?> ShowMany(
        Window owner,
        string title,
        string? filter,
        string? initialDir,
        DialogPresentation presentation,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(owner);
        var view = new FileBrowserView(FileBrowserMode.Open, filter, initialDir, null, multiSelect: true);
        return presentation == DialogPresentation.Overlay
            ? ShowOverlayMany(owner, title, view, ct)
            : ShowWindowMany(owner, title, view, ct);
    }

    // Mirrors ShowWindow, but a multiSelect view fires ONLY ConfirmedMany on confirm (never Confirmed —
    // see FileBrowserView.Confirm), so both are wired: whichever fires, this host completes the same
    // way. Confirmed is otherwise dead for this call path today, kept only so this host cannot strand
    // an awaiting caller if that firing contract is ever loosened.
    private static async Task<IReadOnlyList<string>?> ShowWindowMany(
        Window owner,
        string title,
        FileBrowserView view,
        CancellationToken ct
    )
    {
        view.Width = 1040; // Open mode is always the wide (>= 640) three-pane layout
        view.Height = 660;

        var dialog = new WindowDialog
        {
            Title = title,
            Content = view,
            Buttons = null,
            Size = DialogSize.Auto,
            Resizable = true,
            ContentPadding = new Padding(0),
            ShowFooterDivider = false,
        };

        IReadOnlyList<string>? captured = null;
        view.Confirmed += p =>
        {
            captured = p is null ? null : [p];
            dialog.Close(DialogResult.OK);
        };
        view.ConfirmedMany += paths =>
        {
            captured = paths;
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

    // Mirrors ShowOverlay — see ShowWindowMany for the Confirmed/ConfirmedMany firing contract.
    private static Task<IReadOnlyList<string>?> ShowOverlayMany(
        Window owner,
        string title,
        FileBrowserView view,
        CancellationToken ct
    )
    {
        // See ShowOverlay's remarks above — both lines below carry the same reasoning.
        view.Width = 560;
        view.Height = 600;

        var dialog = new ModalDialog
        {
            Title = title,
            Content = view,
            CardWidth = 980,
            CardHeight = 660, // see ShowOverlay's remarks above — same ratchet, same fix.
        };

        var tcs = new TaskCompletionSource<IReadOnlyList<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<string>? captured = null;
        view.Confirmed += p =>
        {
            captured = p is null ? null : [p];
            dialog.IsOpen = false;
        };
        view.ConfirmedMany += paths =>
        {
            captured = paths;
            dialog.IsOpen = false;
        };
        view.Cancelled += () =>
        {
            captured = null;
            dialog.IsOpen = false;
        };

        // See ShowOverlay's remarks above — same already-cancelled-ct ordering hazard, same fix.
        CancellationTokenRegistration reg = default;
        dialog.Closed += () =>
        {
            reg.Dispose();
            owner.Remove(dialog);
            tcs.TrySetResult(captured);
        };

        owner.Add(dialog);
        dialog.IsOpen = true;
        if (ct.CanBeCanceled)
            reg = ct.Register(() => dialog.IsOpen = false);
        return tcs.Task;
    }
}
