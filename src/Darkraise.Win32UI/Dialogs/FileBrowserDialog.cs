namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Synchronous, blocking-modal file/folder browser — hosts the shared <see cref="FileBrowserView"/>
/// in a <see cref="ModalHostWindow"/> (separate window, nested message loop) and returns the chosen
/// path, or null on cancel. The async, presentation-aware entry points live in <see cref="FileDialogs"/>.
/// </summary>
internal sealed class FileBrowserDialog
{
    public string? Result { get; private set; }

    /// <summary>The multi-select counterpart of <see cref="Result"/>, set by <see cref="ShowMany"/>.</summary>
    public IReadOnlyList<string>? ResultMany { get; private set; }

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

    /// <summary>
    /// Multi-file counterpart of <see cref="Show"/> — always Open mode (Save/Folder pick exactly one
    /// destination by construction). Public sync caller: <see cref="ThemedDialogs.OpenFiles"/>.
    /// </summary>
    public IReadOnlyList<string>? ShowMany(IntPtr owner, string title, string? filter, string? initialDir)
    {
        const int w = 1080;
        const int h = 680;
        var dialog = new ModalHostWindow
        {
            Title = title,
            Width = w,
            Height = h,
            CanResize = true,
            CanMaximize = true,
            MinWidth = w,
            MinHeight = h,
        };

        var view = new FileBrowserView(FileBrowserMode.Open, filter, initialDir, null, multiSelect: true);
        view.Confirmed += path =>
        {
            ResultMany = path is null ? null : [path];
            dialog.Close();
        };
        view.ConfirmedMany += paths =>
        {
            ResultMany = paths;
            dialog.Close();
        };
        view.Cancelled += () =>
        {
            ResultMany = null;
            dialog.Close();
        };
        dialog.Add(view);

        dialog.DefaultAction = view.TriggerConfirm;
        dialog.KeyClaim = view.TryClaimInlineEditorKey;
        dialog.OnShown = view.FocusList;

        DialogModalHost.Run(dialog, owner);
        return ResultMany;
    }
}

/// <summary>
/// A themed modal dialog window. Derives from <see cref="Window"/> for the full Direct2D
/// render + input pipeline, but presents a fixed-size native caption (no custom title bar,
/// no resize/min/max). Critically it does NOT post WM_QUIT on close, so dismissing a modal
/// dialog never tears down the app's main message loop. Child HWNDs are freed by the OS
/// destroy cascade. Closing via the caption button leaves the owner's chosen <c>Result</c>
/// at its default (cancel), since affirmative actions set it explicitly before closing.
/// </summary>
internal sealed class ModalHostWindow : Window
{
    internal override bool ParticipatesInShutdown => false;

    internal override bool SizeIsContentDerived => true;

    /// <summary>Invoked when Enter is pressed while the dialog is modal (e.g. confirm / OK).</summary>
    public Action? DefaultAction { get; set; }

    /// <summary>
    /// Consulted for Enter/Esc BEFORE the modal pump acts on them (see
    /// <see cref="DialogModalHost.ClassifyKeyDown"/>): return true when the dialog's content owns that
    /// press — an open inline editor commits on Enter and cancels on Esc — which suppresses
    /// <see cref="DefaultAction"/> / closing the dialog for it. The pump intercepts both keys before
    /// <c>TranslateMessage</c>, so this is the only place content can claim them; a focused control
    /// never sees them. Null (the default) leaves the pump's behaviour exactly as it is.
    /// </summary>
    public Func<int, bool>? KeyClaim { get; set; }

    /// <summary>Invoked once after the window handle exists and is shown (e.g. to focus a field).</summary>
    public Action? OnShown { get; set; }

    public ModalHostWindow()
    {
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
    }

    protected override string GetWindowClassName() => "DarkraiseModalHostWindow";

    public new void Show()
    {
        base.Show();
        OnShown?.Invoke();
    }

    // WM_DESTROY intentionally flows to the base handler: with ParticipatesInShutdown=false it
    // never posts WM_QUIT, and the base teardown disposes the dialog's content tree.
}
