namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class TextBox : Control, IFrameTickable
{
    // Subclass the native EDIT so its mouse-wheel reaches the window's retained-mode router
    // (which scrolls an enclosing ScrollViewer), and so Enter/Esc can raise Submitted/Cancelled.
    // A focused or hovered EDIT would otherwise swallow WM_MOUSEWHEEL in the default EDIT proc, so
    // the wheel does nothing over a field; a single-line EDIT also beeps on an unhandled Enter.
    private static readonly WndProcDelegate _editSubclassProc = EditSubclassProc;
    private static readonly IntPtr _editSubclassProcPtr = Marshal.GetFunctionPointerForDelegate(_editSubclassProc);
    private static readonly System.Collections.Generic.Dictionary<IntPtr, IntPtr> _editOrigProcs = new();
    private static readonly System.Collections.Generic.Dictionary<IntPtr, TextBox> _editInstances = new();

    private const int VkEscape = 0x1B;
    private const int VkTab = 0x09;
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;

    /// <summary>Ctrl+Enter's WM_CHAR payload: TranslateMessage maps Enter with Ctrl held to a line
    /// feed, not a carriage return.</summary>
    private const int VkLineFeed = 0x0A;

    /// <summary>Ctrl+V's WM_CHAR payload — TranslateMessage maps the V key with Ctrl held to the ASCII
    /// SYN control code instead of 'v', which is how the EDIT's own default WM_CHAR handler recognizes
    /// a paste request (there is no separate WM_KEYDOWN-level signal for it).</summary>
    private const int VkPasteChar = 0x16;

    /// <summary>Decide whether an Enter keypress submits (true) or inserts a newline (false).</summary>
    internal static bool EnterSubmits(bool multiline, bool submitOnEnter, bool shiftDown, bool ctrlDown) =>
        !multiline ? true
        : submitOnEnter ? !shiftDown
        : ctrlDown;

    /// <summary>The fixed 9-key allowlist <see cref="KeyInterceptor"/> is consulted for.</summary>
    private static bool IsInterceptableVk(int vk) =>
        vk
            is VirtualKeys.Up
                or VirtualKeys.Down
                or VirtualKeys.Prior
                or VirtualKeys.Next
                or VirtualKeys.Left
                or VirtualKeys.Right
                or VirtualKeys.Back
                or VirtualKeys.Delete
                or VirtualKeys.F3;

    /// <summary>
    /// Optional hook consulted by the <c>WM_KEYDOWN</c> branch of <see cref="EditSubclassProc"/> for a
    /// fixed 9-key allowlist (Up/Down/PageUp/PageDown/Left/Right/Backspace/Delete/F3). The argument is the
    /// raw virtual-key code; the hook reads its own modifier state (GetKeyState) rather than taking it as a
    /// parameter. Public so a field outside this assembly can take keys its native EDIT would otherwise keep,
    /// which the window's <see cref="Window.PreviewKeyDown"/> never sees while the EDIT has focus. Returning
    /// true consumes the key (the EDIT's default handling — caret movement, character deletion — is
    /// skipped); returning false leaves it with the
    /// EDIT untouched. Null for every plain <see cref="TextBox"/>/<see cref="Textarea"/> — zero behavior
    /// change, the same precedent as <see cref="Submitted"/>/<see cref="Cancelled"/> having no default
    /// subscriber. <see cref="NumberInput"/> wires Up/Down/PageUp/PageDown (returns true) and leaves
    /// Left/Right/Backspace/Delete alone (returns false — caret editing untouched);
    /// <see cref="FindReplaceBar"/>'s find/replace fields wire F3 (step to the next/previous match, per
    /// code.md's "F3/Shift+F3 work while focus is inside the bar") and leave every other key alone.
    /// </summary>
    public Func<int, bool>? KeyInterceptor { get; set; }

    /// <summary>
    /// For a host that passes this field's keys on, as a WebView does with its live editor: asked with the virtual-key code
    /// of every key after the window's preview hooks and before the field or its EDIT acts on it. True keeps the key from
    /// both. The host drops the key's queued character itself (<see cref="Window.DropQueuedChar"/>).
    /// </summary>
    internal Func<int, bool>? HostKeyDown { get; set; }

    /// <summary>Told of every key released in the field, for the host of <see cref="HostKeyDown"/>.</summary>
    internal Action<int>? HostKeyUp { get; set; }

    /// <summary>
    /// Told of the pointer over the field in the field's coordinates, before the field acts on a press, for the host of
    /// <see cref="HostKeyDown"/>. The answer to a press is whether the field acts on it too. It may dispose of the field.
    /// </summary>
    internal Func<HostPointerInput, bool>? HostPointer { get; set; }

    /// <summary>
    /// Whether the field is telling of a change from inside its EDIT's window procedure, so that the EDIT has to stay.
    /// </summary>
    internal bool IsReportingChange { get; private set; }

    /// <summary>The first step of a key-down in the EDIT: true when the host took the key, or closed this field on it.</summary>
    internal bool OfferKeyToHost(int vk) => HostKeyDown is { } host && (host(vk) || IsDisposed);

    /// <summary>Ctrl+A in the field, whose host may keep it.</summary>
    internal void SelectAllByKey(int vk)
    {
        if (!OfferKeyToHost(vk))
            SelectAll();
    }

    /// <summary>
    /// Ctrl+A in a native EDIT, which the message loop takes before the EDIT's subclass sees it. False for an EDIT that is
    /// not a field's.
    /// </summary>
    internal static bool SelectAllInEdit(IntPtr edit, uint msg, nint wParam, IntPtr lParam)
    {
        if (!_editInstances.TryGetValue(edit, out var box))
            return false;
        NoteModifierKeyFromEdit(edit, msg, wParam, lParam);
        box.SelectAllByKey((int)wParam);
        return true;
    }

    /// <summary>
    /// Set by the WM_KEYDOWN branch immediately after a <see cref="KeyInterceptor"/> consumes
    /// Backspace, so the very next WM_CHAR — a synthetic 0x08 that TranslateMessage still queues
    /// regardless of the key-down's handled return value, the same "paired WM_CHAR" gotcha as Ctrl+V —
    /// is dropped too, instead of falling through to the EDIT's own backspace-a-character default.
    /// Read-and-cleared, so a plain typed Backspace (KeyInterceptor null or returning false) never sets
    /// it and this never fires for any consumer besides one that just consumed Backspace itself.
    /// </summary>
    private bool _pendingBackspaceCharSwallow;

    /// <summary>
    /// Armed before the Enter handlers run, because a nested message loop inside them dispatches the
    /// queued WM_CHAR first, and cleared again when Enter turns out unhandled. The WM_CHAR that
    /// TranslateMessage queued for the same keystroke is dropped instead of reaching the EDIT, which
    /// would beep. Cleared by the character it swallows and by the next WM_KEYDOWN, so it never eats
    /// a later keystroke.
    /// </summary>
    private bool _pendingEnterCharSwallow;

    /// <summary>
    /// Optional hook consulted by the WM_PASTE and Ctrl+V (WM_CHAR 0x16) branches of
    /// <see cref="EditSubclassProc"/>, invoked with the clipboard's current text (via
    /// <see cref="CodeClipboard.GetText"/> — same assembly; a null clipboard never calls it). Returning
    /// true consumes the paste — the EDIT's native insertion is skipped; false falls through to native
    /// paste. Null for every plain <see cref="TextBox"/> — zero behavior change. <see cref="TagsInput"/>
    /// wires this to split a comma-bearing paste into chips.
    /// </summary>
    internal Func<string, bool>? PasteInterceptor { get; set; }

    /// <summary>Read the clipboard and offer it to <paramref name="interceptor"/>; false (no consume,
    /// fall through to native paste) when there is no interceptor or no clipboard text.</summary>
    private static bool TryConsumePaste(Func<string, bool>? interceptor) =>
        interceptor is not null && CodeClipboard.GetText() is { } text && interceptor(text);

    /// <summary>
    /// Optional per-character allowlist consulted by the <c>WM_CHAR</c> branch of
    /// <see cref="EditSubclassProc"/> — the keystroke-level analogue of <see cref="PasteInterceptor"/>.
    /// Returning false swallows the typed character before the EDIT's default insertion; returning
    /// true leaves it with the EDIT. Control characters (Backspace, Enter/Esc/Tab, the Ctrl+letter
    /// clipboard chords) never reach the filter, so editing keys keep working, and a paste is NOT
    /// filtered — gate that via <see cref="PasteInterceptor"/> if needed. Null for every plain
    /// <see cref="TextBox"/> — zero behavior change. <see cref="NumberInput"/> forwards this to its
    /// inner field so a numeric editor (e.g. a DataGrid Number cell) can enforce
    /// digits/sign/decimal-separator per keystroke.
    /// </summary>
    public Func<char, bool>? CharacterFilter { get; set; }

    /// <summary>The <see cref="CharacterFilter"/> gate, extracted like <see cref="EnterSubmits"/> so it
    /// is exercisable without a live EDIT: true = swallow (a printable character the filter rejects),
    /// false = fall through to the EDIT's default insertion.</summary>
    internal static bool RejectsCharacter(Func<char, bool>? filter, char ch) =>
        filter is not null && !char.IsControl(ch) && !filter(ch);

    /// <summary>
    /// When true, Tab (or Shift+Tab when <paramref name="shift"/>) is yielded to focus navigation: a key-down
    /// forwards it to <see cref="InputRouter.HandleTabKey"/> (moving focus off the field) and the resulting 0x09
    /// <c>WM_CHAR</c> is swallowed so a multi-line <see cref="Textarea"/> never inserts a literal tab. An editor that
    /// keeps the key for its own use (<see cref="Control.WantsTabKey"/> for Tab, <see cref="Control.WantsShiftTabKey"/>
    /// for Shift+Tab, e.g. a hosted DataGrid cell editor indenting) yields nothing — the key stays with the native EDIT.
    /// Extracted like <see cref="EnterSubmits"/> so the gate is exercisable without a live EDIT.
    /// </summary>
    internal bool TabMovesFocus(bool shift) => shift ? !WantsShiftTabKey : !WantsTabKey;

    /// <summary>
    /// The EDIT holds OS keyboard focus while its field is focused, so the window procedure never sees Shift,
    /// Ctrl or Alt go down; the subclass hands them over so the control under the pointer still hears them.
    /// </summary>
    internal static void NoteModifierKeyFromEdit(Window? window, uint msg, nint wParam, IntPtr lParam) =>
        window?.NoteModifierKey(msg, (int)wParam, lParam);

    internal static void NoteModifierKeyFromEdit(IntPtr hWnd, uint msg, nint wParam, IntPtr lParam)
    {
        if (Window.KeyDirection(msg) is null || !_editInstances.TryGetValue(hWnd, out var owner))
            return;
        NoteModifierKeyFromEdit(owner.OwnerWindow ?? owner.FindOwnerWindow(), msg, wParam, lParam);
    }

    internal static void RegisterEditForTest(IntPtr hWnd, TextBox box) => _editInstances[hWnd] = box;

    internal static void UnregisterEditForTest(IntPtr hWnd) => _editInstances.Remove(hWnd);

    /// <summary>
    /// The EDIT holds OS keyboard focus while its field is focused, so Alt reaches it rather than the window,
    /// and its default proc would turn the release into SC_KEYMENU. Alt goes to the window's router instead.
    /// Any other Alt+key is offered to the window's preview chords, and a claimed chord's WM_SYSCHAR swallowed;
    /// anything unclaimed keeps its native handling (Shift+F10 included) and only disarms a pending Alt.
    /// </summary>
    internal static bool RouteSystemKey(Window? window, uint msg, int vk, IntPtr lParam)
    {
        if (window?.InputRouter is not { } router)
            return false;
        if (msg == NativeConstants.WM_SYSCHAR)
            return window.SwallowSysChar();
        if (vk != VirtualKeys.Alt)
        {
            if (msg != NativeConstants.WM_SYSKEYDOWN)
                return false;
            router.DisarmAlt();
            return window.DispatchSystemChord(
                vk,
                InputState.IsKeyDown(VkControl),
                InputState.IsKeyDown(0x10),
                Window.AltContext(lParam)
            );
        }
        return msg == NativeConstants.WM_SYSKEYDOWN
            ? router.HandleSystemKeyDown(vk, Window.IsKeyRepeat(lParam), InputState.IsKeyDown(VkControl))
            : router.HandleSystemKeyUp(vk);
    }

    /// <summary>
    /// The EDIT holds OS keyboard focus while its field is focused, so the window's own WM_KEYDOWN never sees the
    /// key. Offers it to the window's preview hooks (app zoom, <see cref="Window.AppPreviewKeyDown"/>,
    /// <see cref="Window.PreviewKeyDown"/>) ahead of Enter/Esc/Tab handling; a claimed key's WM_CHAR is swallowed
    /// too, so a Ctrl+S or '/' hotkey never types into the field. True means swallow the message.
    /// </summary>
    internal static bool RoutePreviewKey(Window? window, uint msg, int vkOrChar) =>
        window is not null && (msg == NativeConstants.WM_CHAR ? window.SwallowChar() : window.DispatchKeyDownChord(vkOrChar));

    // Windows calls it: an exception ends here, as in the procedure of the framework's own windows (WindowClass).
    internal static IntPtr EditSubclassProc(IntPtr hWnd, uint msg, nint wParam, IntPtr lParam)
    {
        try
        {
            return HandleEditMessage(hWnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            MessageLoop.HandleDispatchException(ex);
            return IntPtr.Zero;
        }
    }

    private static IntPtr HandleEditMessage(IntPtr hWnd, uint msg, nint wParam, IntPtr lParam)
    {
        NoteModifierKeyFromEdit(hWnd, msg, wParam, lParam);

        if (msg is NativeConstants.WM_MOUSEWHEEL or NativeConstants.WM_MOUSEHWHEEL)
        {
            var parent = NativeMethods.GetParent(hWnd);
            if (parent != IntPtr.Zero)
                return NativeMethods.SendMessage(parent, msg, wParam, lParam);
        }
        else if (
            (
                msg
                is NativeConstants.WM_SYSKEYDOWN
                    or NativeConstants.WM_SYSKEYUP
                    or NativeConstants.WM_KEYUP
                    or NativeConstants.WM_SYSCHAR
            )
            && _editInstances.TryGetValue(hWnd, out var altOwner)
            && RouteSystemKey(altOwner.OwnerWindow ?? altOwner.FindOwnerWindow(), msg, (int)wParam, lParam)
        )
        {
            return IntPtr.Zero;
        }
        else if (msg == NativeConstants.WM_KEYDOWN && _editInstances.TryGetValue(hWnd, out var owner))
        {
            var ownerWindow = owner.OwnerWindow ?? owner.FindOwnerWindow();
            ownerWindow?.InputRouter?.DisarmAlt();
            owner._pendingEnterCharSwallow = false;
            int vk = (int)wParam;
            if (RoutePreviewKey(ownerWindow, msg, vk) || owner.OfferKeyToHost(vk))
                return IntPtr.Zero;
            if (vk == VkReturn)
            {
                if (owner.HandleEnterKeyDown(InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VkControl)))
                    return IntPtr.Zero;
            }
            else if (vk == VkEscape && owner.HandleEscapeKey())
            {
                return IntPtr.Zero;
            }
            else if (vk == VkTab)
            {
                if (owner.HandleTabKeyDown(InputState.IsKeyDown(VkControl), InputState.IsKeyDown(VkShift)))
                    return IntPtr.Zero;
            }
            else if (IsInterceptableVk(vk) && owner.KeyInterceptor is { } intercept && intercept(vk))
            {
                if (vk == VirtualKeys.Back)
                    owner._pendingBackspaceCharSwallow = true;
                owner.SyncAndInvalidate();
                return IntPtr.Zero;
            }
        }
        else if (msg == NativeConstants.WM_KEYUP && _editInstances.TryGetValue(hWnd, out var releasedOwner))
        {
            releasedOwner.HostKeyUp?.Invoke((int)wParam);
        }
        else if (
            msg == NativeConstants.WM_PASTE
            && _editInstances.TryGetValue(hWnd, out var pasteOwner)
            && TryConsumePaste(pasteOwner.PasteInterceptor)
        )
        {
            pasteOwner.SyncAndInvalidate();
            return IntPtr.Zero;
        }
        else if (msg == NativeConstants.WM_CHAR && _editInstances.TryGetValue(hWnd, out var charOwner))
        {
            if (RoutePreviewKey(charOwner.OwnerWindow ?? charOwner.FindOwnerWindow(), msg, (int)wParam))
                return IntPtr.Zero;
            if (charOwner.SwallowsEditChar((int)wParam))
                return IntPtr.Zero;
        }

        if (IsImeMessage(msg) && _editInstances.TryGetValue(hWnd, out var imeOwner))
        {
            // The EDIT re-anchors the IME windows at its offscreen caret while it handles these; anchor them after it.
            var result = CallEditProc(hWnd, msg, wParam, lParam);
            imeOwner.OnImeMessage(msg);
            return result;
        }

        return CallEditProc(hWnd, msg, wParam, lParam);
    }

    private static IntPtr CallEditProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        _editInstances.TryGetValue(hWnd, out var owner);
        owner?.EnterEdit();
        try
        {
            return _editOrigProcs.TryGetValue(hWnd, out var orig) && orig != IntPtr.Zero
                ? NativeMethods.CallWindowProcW(orig, hWnd, msg, wParam, lParam)
                : NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
        finally
        {
            owner?.LeaveEdit();
        }
    }

    private int _editDepth;
    private bool _editChanged;

    /// <summary>The EDIT begins to handle a message: what it changes is told once it is done.</summary>
    internal void EnterEdit() => _editDepth++;

    /// <summary>The EDIT is done with a message, or with one inside another.</summary>
    internal void LeaveEdit()
    {
        if (--_editDepth > 0 || !_editChanged)
            return;
        _editChanged = false;
        if (!IsDisposed)
            OnEditChanged();
    }

    // A multi-line EDIT tells of the selection it takes out and again of the text it puts there, which is one change.
    private void NoteEditChange()
    {
        if (_editDepth > 0)
            _editChanged = true;
        else
            OnEditChanged();
    }

    private protected virtual void OnEditChanged() => SyncTextFromEdit();

    public TextBox()
    {
        Cursor = CursorType.IBeam;
        Focusable = true;
        UsesBoxModel = true;
    }

    private IntPtr _editHandle;
    private IntPtr _backgroundBrush;
    private IntPtr _editFont;
    private bool _editHasFocus;

    /// <summary>
    /// A caret/selection range queued by <see cref="Select"/> while no native EDIT exists yet, in
    /// the EDIT's own native buffer coordinates (see <see cref="ToNativeIndex"/>) — applied via
    /// <c>EM_SETSEL</c> the moment <see cref="CreateEditControlWithParent"/> creates the EDIT, then
    /// cleared. Also cleared by <see cref="DestroyEditResources"/>: a queued selection does not
    /// survive the EDIT it was queued for being torn down, so a later handle re-creation never
    /// silently replays a stale caret position from a previous session.
    /// </summary>
    private (int Start, int End)? _pendingSelection;

    // The end the last selection this field made starts from, in the EDIT's own indices; -1 before the first.
    private int _selectionAnchor = -1;

    /// <summary>Native EDIT control handle for keyboard forwarding.</summary>
    internal IntPtr NativeEditHandle => _editHandle;

    /// <summary>Overrides the live EM_GETSEL query in <see cref="OnPaintContent"/> — selection-fill
    /// rendering can't be exercised in unit tests without a real native EDIT handle and message loop.</summary>
    internal (int Start, int End)? SelectionOverrideForTest { get; set; }

    /// <summary>Test seam: the selection queued by <see cref="Select"/> ahead of EDIT creation, in
    /// native EDIT-buffer coordinates — <c>null</c> once applied, or once
    /// <see cref="DestroyEditResources"/> tears the EDIT down. Headless has no live EDIT, so this is
    /// the only way to assert <see cref="Select"/>'s intent (including its multiline CRLF
    /// translation) without a message loop.</summary>
    internal (int Start, int End)? PendingSelectionForTest => _pendingSelection;

    /// <summary>
    /// Sets the caret/selection range, in indices over the public <see cref="Text"/> (LF-normalised,
    /// even for a multiline <see cref="Textarea"/>). <paramref name="start"/> is clamped to
    /// <c>[0, Text.Length]</c> first; <paramref name="length"/> then extends the range from that
    /// clamped start and may be negative to select backward — e.g. <c>Select(10, -3)</c> on a
    /// 5-character value clamps <paramref name="start"/> to 5 first, then walks back 3, giving
    /// <c>(2, 5)</c>, never an inverted <c>Start &gt; End</c> pair (matching WinForms'
    /// <c>TextBoxBase.Select</c> normalisation, since this signature is deliberately the same one).
    /// Pass <paramref name="length"/> as <c>0</c> for a plain caret with no selection — e.g.
    /// <c>Select(Text.Length, 0)</c> places the caret at the end of the text (the DataGrid inline
    /// text-cell editor's entry behaviour).
    /// </summary>
    /// <remarks>
    /// A multiline field's native EDIT stores <c>\r\n</c> where <see cref="Text"/> stores a bare
    /// <c>\n</c> (see <see cref="ToCrlf"/>), so an LF-space index is not the EDIT's own index once
    /// any line break precedes it. <see cref="ToNativeIndex"/> translates both clamped endpoints
    /// before they are sent to <c>EM_SETSEL</c> or queued, so <c>Select(Text.Length, 0)</c> reaches
    /// the true end of a <see cref="Textarea"/>'s buffer, not two characters short per preceding
    /// newline. A single-line field has no newlines, so the translation is a no-op there.
    /// </remarks>
    public void Select(int start, int length)
    {
        int len = _text.Length;
        int clampedStart = Math.Clamp(start, 0, len);
        int clampedEnd = Math.Clamp(clampedStart + length, 0, len);
        int lfStart = Math.Min(clampedStart, clampedEnd);
        int lfEnd = Math.Max(clampedStart, clampedEnd);

        SetNativeSelection(ToNativeIndex(lfStart), ToNativeIndex(lfEnd));
    }

    /// <summary>Selects the entire value.</summary>
    public void SelectAll()
    {
        Select(0, _text.Length);
        Invalidate();
    }

    private void SetNativeSelection(int start, int end)
    {
        _selectionAnchor = start;
        _pendingSelection = _editHandle == IntPtr.Zero ? (start, end) : null;
        if (_editHandle != IntPtr.Zero)
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_SETSEL, (IntPtr)start, (IntPtr)end);
    }

    /// <summary>
    /// Puts text in the place of the selection as typing does: undo takes it back, and <see cref="TextChanged"/> tells of it.
    /// </summary>
    internal void InsertText(string text)
    {
        if (IsReadOnly)
            return;
        if (_editHandle != IntPtr.Zero)
        {
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_REPLACESEL, (IntPtr)1, IsMultiline ? ToCrlf(text) : text);
            SyncAndInvalidate();
            return;
        }
        (int start, int end) = SelectedRange;
        _text = _text[..start] + text + _text[end..];
        Select(start + text.Length, 0);
        ReportChange();
        Invalidate();
    }

    /// <summary>
    /// Translates an index over <see cref="Text"/> into the corresponding index in a multiline
    /// field's native EDIT buffer. <see cref="ToCrlf"/> only ever EXPANDS a bare <c>\n</c> (one not
    /// already paired with a preceding <c>\r</c>) into <c>\r\n</c> — an already-CRLF pair passes
    /// through unchanged — so only a newline strictly before <paramref name="lfIndex"/> that is
    /// <em>not</em> already preceded by <c>\r</c> counts as one extra character. <see cref="Text"/>
    /// is not guaranteed LF-only: the <see cref="Text"/> setter stores its value verbatim, so a
    /// bound model string (a file read, a database column) can reach <c>_text</c> already
    /// containing <c>\r\n</c>. A single-line field stores no newlines in either space, so this is
    /// the identity function there.
    /// </summary>
    private int ToNativeIndex(int lfIndex)
    {
        if (!IsMultiline)
            return lfIndex;
        int extra = 0;
        for (int i = 0; i < lfIndex; i++)
            if (_text[i] == '\n' && (i == 0 || _text[i - 1] != '\r'))
                extra++;
        return lfIndex + extra;
    }

    /// <summary>
    /// Current caret/selection range — the same override/EM_GETSEL precedence <see cref="OnPaintContent"/>
    /// uses for its selection fill, exposed so a host composite (e.g. <see cref="TagsInput"/>'s Left/Right
    /// chip navigation) can read caret position without a live EDIT in tests. Raw <c>EM_GETSEL</c>
    /// values, in the native EDIT buffer's own index space — CRLF for a multiline field, unlike
    /// <see cref="Select"/>'s LF-normalised <see cref="Text"/> space on the write side, in which
    /// <see cref="SelectedRange"/> reads the same selection back.
    /// </summary>
    internal (int Start, int End) GetSelectionRange()
    {
        if (SelectionOverrideForTest is { } over)
            return over;
        if (_editHandle == IntPtr.Zero)
            return (0, 0);
        unsafe
        {
            int s = 0,
                e = 0;
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_GETSEL, (IntPtr)(&s), (IntPtr)(&e));
            return (s, e);
        }
    }

    // The selection in the EDIT's own indices, the queued one before the EDIT exists.
    private (int Start, int End) NativeSelection => SelectionOverrideForTest ?? _pendingSelection ?? GetSelectionRange();

    /// <summary>The selection in indices over <see cref="Text"/>, as <see cref="Select"/> takes them, the queued one before the EDIT exists.</summary>
    internal (int Start, int End) SelectedRange
    {
        get
        {
            (int start, int end) = NativeSelection;
            return (ToTextIndex(Math.Min(start, end)), ToTextIndex(Math.Max(start, end)));
        }
    }

    /// <summary>Where the caret stands in <see cref="Text"/>: the end of the selection.</summary>
    internal int CaretIndex => SelectedRange.End;

    // A never-shown EDIT keeps its native caret at 0,0 whatever the selection, so a headless test supplies the point.
    internal POINT? CaretPointForTest { get; set; }

    // EM_GETSEL reports the selection sorted, so only the native caret shows which end moved. Where that tells nothing, it is
    // the end opposite the one this field's last selection started from, while the selection still has that, else the higher.
    private protected int MovingSelectionEnd(int selStart, int selEnd) =>
        PickMovingEnd(NativeCaretIndex(), selStart, selEnd, _selectionAnchor);

    // The low 16 bits of the index at the native caret, all that EM_CHARFROMPOS carries. -1 where there is none: the EDIT has
    // a caret only while it holds keyboard focus, and names no character outside its client area, where a drag can take it.
    private int NativeCaretIndex()
    {
        if (_editHandle == IntPtr.Zero)
            return -1;
        POINT pt;
        if (CaretPointForTest is { } testPoint)
            pt = testPoint;
        else if (Window.NativeFocus() != _editHandle || !NativeMethods.GetCaretPos(out pt))
            return -1;
        var point = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
        int found = (int)NativeMethods.SendMessage(_editHandle, NativeConstants.EM_CHARFROMPOS, IntPtr.Zero, point);
        return found == -1 ? -1 : found & 0xFFFF;
    }

    // An index is compared by its low 16 bits, so only a match with one of the ends alone settles it.
    internal static int PickMovingEnd(int charLow16, int selStart, int selEnd, int anchor = -1)
    {
        bool atStart = charLow16 == (selStart & 0xFFFF);
        bool atEnd = charLow16 == (selEnd & 0xFFFF);
        if (atStart != atEnd)
            return atStart ? selStart : selEnd;
        return anchor == selEnd ? selStart : selEnd;
    }

    // The inverse of ToNativeIndex.
    private int ToTextIndex(int nativeIndex)
    {
        if (!IsMultiline)
            return Math.Min(nativeIndex, _text.Length);
        int index = 0;
        for (int native = 0; index < _text.Length && native < nativeIndex; index++)
            native += _text[index] == '\n' && (index == 0 || _text[index - 1] != '\r') ? 2 : 1;
        return index;
    }

    /// <summary>Sync text from EDIT and repaint. Called after forwarding keyboard messages.</summary>
    internal void SyncAndInvalidate()
    {
        SyncTextFromEdit();
        Invalidate();
    }

    /// <summary>Test seam: simulate the native EDIT's EN_CHANGE without a live message loop — sets the
    /// value and fires <see cref="TextChanged"/>, mirroring what a live EDIT's typed keystroke would do
    /// via <see cref="SyncTextFromEdit"/>. Used by composites (e.g. <see cref="TagsInput"/>) whose
    /// ghost-input logic reacts to <see cref="TextChanged"/>.</summary>
    internal void SimulateTypedTextForTest(string text)
    {
        _text = text;
        ReportChange();
        Invalidate();
    }

    /// <summary>
    /// Test hook for hosts in other assemblies: stands in for typing <paramref name="text"/> into the native EDIT,
    /// which needs a window. Sets <see cref="Text"/> and raises <see cref="TextChanged"/> once, as
    /// <c>SimulateTypedTextForTest</c> does.
    /// </summary>
    public void TypeTextForHostTest(string text) => SimulateTypedTextForTest(text);

    /// <summary>Test seam: when set, the handle-less <see cref="Text"/> setter fires
    /// <see cref="TextChanged"/> as a materialized native EDIT would (WM_SETTEXT -> EN_CHANGE), letting a
    /// test exercise the live-EDIT echo path that the setter is otherwise silent about HWND-free.</summary>
    internal bool EchoTextChangedOnSetForTest { get; set; }

    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            if (_editHandle != IntPtr.Zero)
            {
                // A multi-line native EDIT only treats CRLF as a line break — feed it CRLF while the
                // public value keeps bare LF. Single-line fields pass the value through unchanged.
                var native = IsMultiline ? ToCrlf(value) : value;
                NativeMethods.SendMessage(_editHandle, NativeConstants.WM_SETTEXT, IntPtr.Zero, native);
            }
            else if (EchoTextChangedOnSetForTest)
            {
                // Test seam: a live EDIT's WM_SETTEXT raises EN_CHANGE -> SyncTextFromEdit -> TextChanged;
                // HWND-free the setter is otherwise silent, so a test that needs the live-EDIT echo path
                // (the find bar's SeedQuery once-only guard) opts in here.
                TextChanged?.Invoke(_text);
            }
            Invalidate();
        }
    }

    /// <summary>Replaces the text as typing would: <see cref="TextChanged"/> fires whether or not the native EDIT is
    /// live (a live EDIT raises it through EN_CHANGE).</summary>
    internal void ReplaceTextAsInput(string value)
    {
        if (_text == value)
            return;
        var editIsLive = _editHandle != IntPtr.Zero;
        Text = value;
        if (!editIsLive)
            TextChanged?.Invoke(_text);
    }

    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.TextBoxElementProvider(this);

    private static string ToCrlf(string s) => s.Contains('\n') ? s.Replace("\r\n", "\n").Replace("\n", "\r\n") : s;

    public string Placeholder { get; set; } = "";

    private bool _placeholderWhileFocused;

    /// <summary>Keeps the <see cref="Placeholder"/> painted while the field is focused and empty, for a field that opens
    /// focused or always is. Default false: focus hides it.</summary>
    public bool PlaceholderWhileFocused
    {
        get => _placeholderWhileFocused;
        set
        {
            if (_placeholderWhileFocused == value)
                return;
            _placeholderWhileFocused = value;
            Invalidate();
        }
    }

    internal bool PlaceholderVisible =>
        string.IsNullOrEmpty(_text) && !string.IsNullOrEmpty(Placeholder) && (!_editHasFocus || PlaceholderWhileFocused);
    private int _maxLength;

    /// <summary>The most characters the user can enter; 0, the default, sets no limit.</summary>
    public int MaxLength
    {
        get => _maxLength;
        set
        {
            if (_maxLength == value)
                return;
            _maxLength = value;
            LimitText();
        }
    }

    // Asked for 0 an EDIT takes the most it can hold; never asked, it stops at 32,767 characters.
    internal void LimitText()
    {
        if (_editHandle != IntPtr.Zero)
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_SETLIMITTEXT, (IntPtr)Math.Max(0, _maxLength), IntPtr.Zero);
    }

    private bool _isReadOnly;

    /// <summary>
    /// The text can be selected and copied but not typed over, cut or pasted into, and the clear button is hidden.
    /// A field that is already on screen follows a change at once. Setting it to true also drops what the field could undo.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            if (_editHandle != IntPtr.Zero)
            {
                NativeMethods.SendMessage(_editHandle, NativeConstants.EM_SETREADONLY, value ? 1 : 0, IntPtr.Zero);
                // A read-only single-line EDIT still carries out an undo, which Alt+Backspace asks for.
                if (value)
                    NativeMethods.SendMessage(_editHandle, NativeConstants.EM_EMPTYUNDOBUFFER, IntPtr.Zero, IntPtr.Zero);
            }
            Invalidate();
        }
    }

    /// <summary>
    /// Multi-line submit mode. When false (default), the field follows text-input.md's multi-line
    /// mapping: Enter inserts a newline and Ctrl+Enter submits — the spec bans plain-Enter submit for
    /// prose entry (chat composers included), so the default is the compliant mapping. When true, the
    /// field behaves like a single-line input: Enter raises <see cref="Submitted"/> and Shift+Enter
    /// inserts a newline — opt in only where the content is a single value rather than prose.
    /// Single-line fields always submit on Enter regardless of this flag.
    /// </summary>
    public bool SubmitOnEnter { get; set; }

    /// <summary>
    /// When true, an "×" clear button appears at the right edge while the field has text (and is not
    /// read-only). Clicking it empties the field, raises <see cref="TextChanged"/>, and keeps focus —
    /// the common search/filter affordance. Off by default.
    /// </summary>
    public bool ShowClearButton { get; set; }

    private const int ClearButtonSize = 16;
    private bool _clearHovered;

    private bool _isBusy;
    private readonly BusySpinner _busySpinner = new();

    /// <summary>
    /// text-input.md TextBox Busy row (async validation): a 16px spinner occupies the suffix
    /// slot, the clear button hides, and typing STAYS enabled — busy never locks the field.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value)
                BusySpinner.Start(this);
            else
                BusySpinner.Stop(this);
            Invalidate();
        }
    }

    /// <summary>
    /// Horizontal inset of the field's text from its content edge. Exposed so a wrapper (e.g.
    /// <see cref="AdornedInput"/>) can inset an affix by the same amount, keeping the affix aligned
    /// with where the text sits. Density-tracked via <see cref="Control.Tokens"/>.
    /// </summary>
    internal static int InnerTextPadding => Tokens.SpacingSm + 1;

    /// <summary>The clear button is shown only when enabled, editable, the field has text, and no
    /// busy spinner occupies the suffix slot (the spinner replaces it, text-input.md Busy row).</summary>
    internal bool ClearButtonVisible => ShowClearButton && !IsReadOnly && _text.Length > 0 && !_isBusy;

    /// <summary>Width reserved on the right for the suffix slot (clear button or busy spinner) so
    /// painted text never runs under it.</summary>
    private int ClearReserve => ClearButtonVisible || _isBusy ? ClearButtonSize + Tokens.SpacingXs : 0;

    /// <summary>
    /// When true, the field draws no border/background/focus-ring of its own — a wrapper control
    /// (e.g. <see cref="NumberInput"/>) owns the bordered surface and the field renders inside it.
    /// </summary>
    public bool Flat { get; set; }

    /// <summary>
    /// When true, the native EDIT is shown VISIBLE at the control's absolute window position
    /// instead of offscreen — a fully interactive raw native field (native double/triple-click,
    /// drag-select, clipboard, and right-click context menu) with no framework D2D rendering. An
    /// escape hatch for hosts that want the OS field as-is; the framework's own inline editors
    /// (<see cref="InlineEditorHost"/>) render the normal painted path with the EDIT hidden
    /// instead. Colours still theme via WM_CTLCOLOREDIT.
    /// </summary>
    public bool InlineHost { get; set; }
    private bool _isPassword;

    /// <summary>
    /// Masks the value with <see cref="PasswordChar"/> when true. Settable at runtime (a
    /// reveal/hide toggle) — the field repaints because the visible text is D2D-painted from
    /// this flag, not the offscreen native EDIT.
    /// </summary>
    public bool IsPassword
    {
        get => _isPassword;
        set
        {
            if (_isPassword == value)
                return;
            _isPassword = value;
            Invalidate();
        }
    }

    public char PasswordChar { get; set; } = '●';

    private bool _mono;

    /// <summary>
    /// Renders and edits the text in the theme's monospace family (<see cref="ThemeTokens.FontFamilyMono"/>)
    /// instead of the UI font — for code, key strings and patterns. The placeholder keeps the UI font.
    /// </summary>
    public bool Mono
    {
        get => _mono;
        set
        {
            if (_mono == value)
                return;
            _mono = value;
            OnTextFontChanged();
        }
    }

    private HostTextStyle? _hostText;

    /// <summary>The look a host gives the field's text; null for the field's own.</summary>
    internal HostTextStyle? HostText
    {
        get => _hostText;
        set
        {
            if (_hostText == value)
                return;
            _hostText = value;
            OnTextFontChanged();
        }
    }

    /// <summary>The family the field's text is painted, measured and hit-tested in.</summary>
    private protected string TextFontFamily => _hostText?.Family ?? (_mono ? ThemeTokens.FontFamilyMono : Tokens.FontFamily);

    private protected float TextFontSize => _hostText?.Size ?? Tokens.FontSizeMd;

    private protected int TextFontStyle => _hostText?.FontStyle ?? 0;

    private protected Color TextColor => _hostText?.Color ?? Tokens.Foreground;

    // The gap between the content box and the text on each side.
    private int TextInset => _hostText is null ? InnerTextPadding : 0;

    private protected virtual void OnTextFontChanged()
    {
        UpdateEditFont();
        Invalidate();
    }

    private bool _hasError;

    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public event Action<string>? TextChanged;

    /// <summary>Raised when the user presses Enter in the field (e.g. submit a URL or run a search).</summary>
    public event Action? Submitted;

    /// <summary>Raised when the user presses Esc in the field (e.g. reset a search).</summary>
    public event Action? Cancelled;

    /// <summary>Test seam: invoke <see cref="Submitted"/> directly, mirroring how <see cref="HandleEscapeKey"/>
    /// exposes <see cref="Cancelled"/> — exercises Enter-triggered subscribers (e.g. NumberInput's
    /// commit-before-forward wiring) without a live EDIT/message loop.</summary>
    internal void RaiseSubmittedForTest() => Submitted?.Invoke();

    /// <summary>Test seam: invoke <see cref="FocusLost"/> without a live window, for hosts that commit on blur.</summary>
    internal void RaiseFocusLostForTest() => FocusLost?.Invoke();

    /// <summary>
    /// Whether a wired <see cref="Submitted"/> consumes Enter (the default) or commits and lets the
    /// key continue to the enclosing dialog's default action. Set false on a field whose handler
    /// only commits its own value.
    /// </summary>
    public bool SubmitConsumesEnter { get; set; } = true;

    /// <summary>
    /// Whether a <see cref="Cancelled"/> handler keeps Escape at this field (the default). Set false on a
    /// field whose handler only restores its own value, so the key continues to the enclosing dialog,
    /// drawer or popover.
    /// </summary>
    public bool CancelConsumesEscape { get; set; } = true;

    /// <summary>Forwards Enter to the owner window's <see cref="InputRouter.HandleEnter"/>, starting
    /// at this control, the way <see cref="HandleEscapeKey"/> forwards Escape.</summary>
    internal bool HandleEnterKey() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEnter(this) == true;

    /// <summary>
    /// VK_RETURN branch of <see cref="EditSubclassProc"/>, extracted like <see cref="HandleEscapeKey"/>
    /// so it runs without a live EDIT. Returns whether the key was handled; false leaves it to the
    /// EDIT, which inserts a newline in a multi-line field.
    /// </summary>
    internal bool HandleEnterKeyDown(bool shift, bool ctrl)
    {
        if (!EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl))
            return false;

        _pendingEnterCharSwallow = true;
        bool submitted = false;
        bool gestureEnded = false;
        if (Submitted is { } submit)
        {
            var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
            var focusedBefore = router?.FocusedControl;
            SyncAndInvalidate();
            submit();
            submitted = true;
            // A handler that disposed this box or moved focus has finished the gesture.
            gestureEnded = IsDisposed || !ReferenceEquals(router?.FocusedControl, focusedBefore);
        }
        bool forwarded = (!submitted || (!SubmitConsumesEnter && !gestureEnded)) && HandleEnterKey();
        bool handled = submitted || forwarded;
        if (!handled)
            _pendingEnterCharSwallow = false;
        return handled;
    }

    /// <summary>Reads and clears the pending Enter-character swallow.</summary>
    internal bool TakePendingEnterCharSwallow()
    {
        bool pending = _pendingEnterCharSwallow;
        _pendingEnterCharSwallow = false;
        return pending;
    }

    // Keep the Submitted fallback: a box with a Submitted handler must drop the carriage return even when no
    // swallow is pending, because a handler that runs a nested message loop can let a key-down on this EDIT
    // clear the pending swallow before this character arrives.
    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
    internal bool SwallowsEnterChar(bool shift, bool ctrl) =>
        TakePendingEnterCharSwallow() || (EnterSubmits(IsMultiline, SubmitOnEnter, shift, ctrl) && Submitted is not null);

    /// <summary>
    /// The <c>WM_CHAR</c> branch of <see cref="EditSubclassProc"/>, extracted like <see cref="HandleEnterKeyDown"/> so it
    /// runs without a live EDIT: whether a character of <paramref name="ch"/> is dropped instead of reaching the EDIT.
    /// </summary>
    internal bool SwallowsEditChar(int ch)
    {
        // Swallow the Enter/Esc character only when we handled it, so the EDIT does not beep.
        // A multi-line field must still receive a plain Enter to insert the newline.
        if (ch == VkReturn)
        {
            if (SwallowsEnterChar(InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VkControl)))
                return true;
        }
        else if (ch == VkLineFeed && TakePendingEnterCharSwallow())
        {
            return true;
        }
        else if (ch == VkEscape && Cancelled is not null)
        {
            return true;
        }
        else if (ch == VirtualKeys.Back && _pendingBackspaceCharSwallow)
        {
            _pendingBackspaceCharSwallow = false;
            return true;
        }
        else if (ch == VkPasteChar && TryConsumePaste(PasteInterceptor))
        {
            SyncAndInvalidate();
            return true;
        }
        else if (ch == VkTab && TabMovesFocus(InputState.IsKeyDown(VkShift)))
        {
            // Focus already moved on the key-down; drop the tab char so a multi-line field
            // never inserts a literal \t. (A single-line EDIT ignores it anyway — swallowing
            // keeps both paths symmetric with the Enter/Esc char handling above.)
            return true;
        }
        else if (RejectsCharacter(CharacterFilter, (char)ch))
        {
            return true;
        }
        return false;
    }

    /// <summary>
    /// VK_ESCAPE branch of <see cref="EditSubclassProc"/>, extracted so this is exercisable without
    /// a live native EDIT/message loop. A local <see cref="Cancelled"/> handler wins (existing
    /// behavior, unchanged); otherwise the key is forwarded to the owner window's
    /// <see cref="InputRouter.HandleEscape"/> starting at this control — the SAME crossing point
    /// <see cref="InputRouter.HandleKeyDown"/> uses for its own WM_KEYDOWN dispatch, so a field
    /// hosted inside a Popover closes that popover here too (the router's overlay-stack check runs
    /// before the <see cref="Control.Parent"/> bubble, which would otherwise dead-end inside a
    /// popover's detached content tree). Falling through to that same method also means an
    /// enclosing ModalDialog/Drawer still closes on Esc even though OS keyboard focus sits on this
    /// control's offscreen EDIT, which the router's own WM_KEYDOWN dispatch never sees.
    /// </summary>
    internal bool HandleEscapeKey()
    {
        if (Cancelled is { } cancel)
        {
            cancel();
            if (!CancelConsumesEscape && !IsDisposed)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEscape(this);
            return true;
        }
        return (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleEscape(this) == true;
    }

    /// <summary>
    /// VK_TAB branch of <see cref="EditSubclassProc"/>, extracted (like <see cref="HandleEscapeKey"/>)
    /// so it is exercisable without a live native EDIT/message loop. Forwards to the owner window's
    /// <see cref="InputRouter.HandleTabKey"/> — the router owns focus traversal, Shift+Tab, Ctrl+Tab
    /// passthrough, and focus-scope confinement (Task 4.2), so this only relays. Returns whether the
    /// router consumed the key: <c>false</c> for Ctrl+Tab (which the proc then leaves with the EDIT).
    /// The <see cref="TabMovesFocus"/> gate is applied by the caller, not here.
    /// </summary>
    internal bool HandleTabForward(bool ctrl, bool shift) =>
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.HandleTabKey(ctrl, shift) == true;

    /// <summary>
    /// The VK_TAB key-down branch of <see cref="EditSubclassProc"/>, extracted so it runs without a live EDIT. True means
    /// the key was handled and the EDIT does not see it. Ctrl+Tab and Ctrl+Shift+Tab bubble from this field as they do
    /// from any visual control, so an enclosing TabControl cycles its pages; <see cref="Control.WantsTabKey"/> claims
    /// plain Tab only, as in the router. A chord nothing claims stays with the EDIT.
    /// </summary>
    internal bool HandleTabKeyDown(bool ctrl, bool shift)
    {
        if (!ctrl)
            return TabMovesFocus(shift) && HandleTabForward(ctrl: false, shift);
        return HandleTabForward(ctrl: true, shift) || InputRouter.BubbleKeyDown(this, VkTab);
    }

    /// <summary>Raised when the field gains focus (lets a wrapper show a focus-within ring).</summary>
    public event Action? FocusGained;

    /// <summary>Raised when the field loses focus (lets an inline host commit on blur).</summary>
    public event Action? FocusLost;

    /// <summary>Give this text box keyboard focus.</summary>
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        CreateEditControl();
    }

    protected override void OnHandleDestroyed()
    {
        DestroyEditResources();
        base.OnHandleDestroyed();
    }

    /// <summary>
    /// In retained mode, create the native EDIT as a child of the Window's HWND.
    /// Called from ArrangeOverride when the control is first laid out.
    /// </summary>
    private void EnsureEditInRetainedMode()
    {
        if (_editHandle != IntPtr.Zero || !IsVisualNode)
            return;
        if (OwnerWindow?.Handle is not { } windowHandle || windowHandle == IntPtr.Zero)
            return;

        CreateEditControlWithParent(windowHandle);
        RepositionEditInWindow();
    }

    /// <summary>
    /// When true, the hosted EDIT is multi-line: Enter inserts a newline and only Ctrl+Enter
    /// raises <see cref="Submitted"/>. <see cref="Textarea"/> overrides this; a plain TextBox is
    /// single-line and submits on Enter.
    /// </summary>
    protected virtual bool IsMultiline => false;

    internal bool IsMultilineField => IsMultiline;

    /// <summary>
    /// Build the native EDIT window style. The single-line TextBox uses ES_AUTOHSCROLL;
    /// <see cref="Textarea"/> overrides this to a multi-line, word-wrapping style.
    /// </summary>
    protected virtual uint BuildEditStyle()
    {
        uint style =
            NativeConstants.WS_CHILD | NativeConstants.WS_VISIBLE | NativeConstants.ES_AUTOHSCROLL | NativeConstants.ES_LEFT;
        if (IsPassword)
            style |= NativeConstants.ES_PASSWORD;
        if (IsReadOnly)
            style |= NativeConstants.ES_READONLY;
        // InlineHost adds no WS_BORDER: a host showing the EDIT in place owns any surrounding
        // chrome; the EDIT itself stays bare.
        return style;
    }

    /// <summary>
    /// Where the native EDIT is created, and whether it is shown. Extracted as a pure function so
    /// the rule can be pinned without a live HWND — the <see cref="Core.PopupCaptureArbiter"/>
    /// precedent, where the policy is a static and only the wiring needs a window. It has to be:
    /// <see cref="EnsureEditInRetainedMode"/> creates nothing unless <c>OwnerWindow.Handle</c> is
    /// real, and no test in this suite shows a window, so a test that asserted on the native EDIT
    /// would pass whether or not the rule held.
    /// </summary>
    internal static EditPlacement PlaceEdit(int controlWidth, int controlHeight, int hPadding, int vPadding, int borderWidth)
    {
        var innerX = borderWidth + hPadding;
        var innerY = borderWidth + vPadding;
        var innerW = controlWidth > 0 ? controlWidth - 2 * innerX : 100;
        var innerH = controlHeight > 0 ? controlHeight - 2 * innerY : 20;

        // EITHER dimension non-positive means this arrange cannot place the EDIT. The size defaults
        // above then apply — and creating it visible at (innerX, innerY) is what put a normally
        // proportioned, WS_VISIBLE field at the window's top-left and LEFT it there, because
        // RepositionEditInWindow bails on exactly the same condition and so never parks it.
        // Park it offscreen and hidden instead; the first real arrange shows it.
        if (controlWidth <= 0 || controlHeight <= 0)
            return new EditPlacement(OffscreenX, OffscreenY, innerW, innerH, Visible: false);

        return new EditPlacement(innerX, innerY, innerW, innerH, Visible: true);
    }

    // Where a functional-but-invisible EDIT lives. RepositionEditInWindow already parks the ordinary
    // offscreen case here, so the guard reuses the convention rather than inventing a second one.
    private const int OffscreenX = -9999;
    private const int OffscreenY = -9999;

    /// <summary>Where a native EDIT goes, and whether it is shown there.</summary>
    internal readonly record struct EditPlacement(int X, int Y, int Width, int Height, bool Visible);

    private void CreateEditControl() => CreateEditControlWithParent(Handle);

    private void CreateEditControlWithParent(IntPtr parentHandle)
    {
        if (parentHandle == IntPtr.Zero)
            return;

        var editStyle = BuildEditStyle();
        var placement = PlaceEdit(Width, Height, Tokens.SpacingSm, Tokens.SpacingXs, borderWidth: 1);

        _editHandle = NativeMethods.CreateWindowExW(
            0,
            "EDIT",
            IsMultiline ? ToCrlf(_text) : _text,
            editStyle,
            placement.X,
            placement.Y,
            placement.Width,
            placement.Height,
            parentHandle,
            IntPtr.Zero,
            NativeMethods.GetModuleHandle(null),
            IntPtr.Zero
        );

        if (_editHandle == IntPtr.Zero)
            return;

        // Belt and braces alongside the offscreen park: the EDIT is created WS_VISIBLE
        // (BuildEditStyle), so hide it outright when this arrange could not place it.
        if (!placement.Visible)
        {
            NativeMethods.ShowWindow(_editHandle, NativeConstants.SW_HIDE);
            _editParked = true;
        }

        // Apply a caret/selection queued by Select() before this EDIT existed — creation-order
        // counterpart to the initial window text passed to CreateWindowExW above.
        if (_pendingSelection is { } pending)
            SetNativeSelection(pending.Start, pending.End);

        // Register for message routing in retained mode
        if (IsVisualNode && OwnerWindow is { } router)
            RegisterNativeChild(router, _editHandle);

        // Forward the EDIT's mouse-wheel to the window so an enclosing ScrollViewer scrolls, and
        // route Enter/Esc to Submitted/Cancelled.
        var prevProc = NativeMethods.SetWindowLongPtrW(_editHandle, NativeConstants.GWLP_WNDPROC, _editSubclassProcPtr);
        if (prevProc != IntPtr.Zero)
            _editOrigProcs[_editHandle] = prevProc;
        _editInstances[_editHandle] = this;

        // Apply dark/light theme to the EDIT for themed selection highlight colors
        ApplyEditTheme();

        LimitText();

        UpdateEditFont();
    }

    private void UpdateEditFont()
    {
        if (_editHandle == IntPtr.Zero)
            return;

        FreeEditFont();

        float fontSize = MathF.Round(TextFontSize);
        int weight = _hostText is { } host ? host.FontStyle >> 16 : Tokens.FontWeightNormal;
        uint italic = (TextFontStyle & 2) != 0 ? 1u : 0u;

        _editFont = NativeMethods.CreateFontW(
            -(int)fontSize,
            0,
            0,
            0,
            weight,
            italic,
            0,
            0,
            NativeConstants.DEFAULT_CHARSET,
            0,
            0,
            NativeConstants.CLEARTYPE_QUALITY,
            0,
            // GDI has no fallback for a missing face, so the EDIT asks for the one DirectWrite paints.
            FontRegistry.ResolveMonoFallback(TextFontFamily)
        );

        NativeMethods.SendMessage(_editHandle, NativeConstants.WM_SETFONT, _editFont, (IntPtr)1);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_CTLCOLOREDIT:
            {
                // Offscreen EDIT: matching colors avoid artifacts if it briefly becomes visible
                // during focus transitions. Inline-hosted EDIT: VISIBLE, resting on whatever plate
                // its host paints — SurfaceRaised.
                var hdc = wParam;
                var bg = InlineHost ? Tokens.SurfaceRaised : Tokens.SurfaceSunken;
                _ = NativeMethods.SetTextColor(hdc, (uint)Tokens.Foreground.ToColorRef());
                _ = NativeMethods.SetBkColor(hdc, (uint)bg.ToColorRef());

                if (_backgroundBrush != IntPtr.Zero)
                    NativeMethods.DeleteObject(_backgroundBrush);
                _backgroundBrush = NativeMethods.CreateSolidBrush((uint)bg.ToColorRef());
                return _backgroundBrush;
            }
            case NativeConstants.WM_COMMAND when HighWord(wParam) == NativeConstants.EN_CHANGE:
            {
                NoteEditChange();
                return IntPtr.Zero;
            }
            case NativeConstants.WM_COMMAND when HighWord(wParam) == NativeConstants.EN_UPDATE:
            {
                // EDIT content or selection changed — repaint our D2D text rendering
                Invalidate();
                return IntPtr.Zero;
            }
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private void ReportChange()
    {
        IsReportingChange = true;
        try
        {
            TextChanged?.Invoke(_text);
        }
        finally
        {
            IsReportingChange = false;
        }
    }

    private void SyncTextFromEdit()
    {
        if (_editHandle == IntPtr.Zero)
            return;

        var len = (int)NativeMethods.SendMessage(_editHandle, NativeConstants.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero);

        if (len == 0)
        {
            _text = "";
            ReportChange();
            Invalidate();
            return;
        }

        // A multiline EDIT can hold far more than the thread stack can take, and a stack
        // overflow is not catchable — anything past a small buffer goes on the heap.
        const int MaxStackChars = 512;

        string raw;
        if (len < MaxStackChars)
        {
            unsafe
            {
                var buffer = stackalloc char[len + 1];
                NativeMethods.SendMessage(_editHandle, NativeConstants.WM_GETTEXT, (IntPtr)(len + 1), (IntPtr)buffer);
                raw = new string(buffer, 0, len);
            }
        }
        else
        {
            var rented = new char[len + 1];
            unsafe
            {
                fixed (char* pinned = rented)
                {
                    NativeMethods.SendMessage(_editHandle, NativeConstants.WM_GETTEXT, (IntPtr)(len + 1), (IntPtr)pinned);
                }
            }

            raw = new string(rented, 0, len);
        }

        // The EDIT stores CRLF; the public value uses bare LF. Single-line text has neither.
        _text = IsMultiline ? raw.Replace("\r\n", "\n") : raw;

        ReportChange();
        Invalidate();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Flat: a wrapper owns the chrome — the field paints only its text.
        if (Flat)
            return new BoxStyle { Background = null, BorderWidth = 0f };

        var borderColor =
            HasError ? Tokens.Destructive.Base
            : IsFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        // §6/TI-6: any-focus feedback is the BorderFocus border above (text-input intro rule 1);
        // the outside halo is KEYBOARD-only, destructive-tinted while invalid.
        FocusRing? ring = null;
        if (IsFocusVisible)
            ring = FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null);
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
        };
    }

    // Pixels of preceding text revealed when the caret scrolls back toward the left edge.
    private const float ScrollLeadMargin = 8f;
    private float _scrollX;

    // The text as it is painted, measured and hit-tested: a password's dots, else the value in the case a host shows it in.
    private string DisplayText =>
        IsPassword && !string.IsNullOrEmpty(_text) ? new string(PasswordChar, _text.Length) : HostText?.Shown(_text) ?? _text;

    // The space a host puts after each character of the text shown.
    private float SpacingOf(string displayText) => HostText?.SpacingOf(displayText) ?? 0f;

    // The width of a part of the text shown. The space after its last character counts, as on a web page.
    private float ShownWidth(IDrawingContext ctx, string part, float spacing, float room)
    {
        float width = ctx.MeasureText(part, TextFontFamily, TextFontSize, TextFontStyle, room).Width;
        return spacing == 0 ? width : width + spacing * SpacedLine.CharactersIn(part);
    }

    // A control squeezed below its minimum size (e.g. the DockPane collapsed under this
    // TextBox) can drive padding + affix width past the available content width. MeasureText
    // now clamps a negative maxWidth at its own boundary, but flooring the width here too keeps
    // every downstream consumer (SetClip's int cast in paint, the caret/selection math) in the
    // same non-negative domain instead of relying solely on the measurer to paper over it.
    private float TextRoom(Layout.Rectangle content) => MathF.Max(0f, content.Width - TextInset * 2 - ClearReserve);

    // Whether a host moves the text off its left edge, which text that has scrolled is past.
    private bool IsAligned => _scrollX == 0 && HostText is { Align: > 0 };

    // How far into its room the text starts: before it by the scroll, or where a host aligns text of this width.
    private float TextStart(float room, float width) => _scrollX > 0 ? -_scrollX : HostText?.Offset(room, width) ?? 0f;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var padding = TextInset;
        float textX = contentArea.X + padding;
        float textW = TextRoom(contentArea);
        float fontSize = TextFontSize;
        int fontStyle = TextFontStyle;
        string displayText = DisplayText;
        float spacing = SpacingOf(displayText);
        float WidthOf(string part) => ShownWidth(ctx, part, spacing, textW);

        // Placeholder
        if (PlaceholderVisible)
        {
            ThemeRenderer.DrawText(
                ctx,
                Placeholder,
                Enabled && !Flat && !InlineHost ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle,
                textX,
                contentArea.Y,
                textW,
                contentArea.Height,
                fontSize,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
            if (!_editHasFocus)
                return;
        }

        // Get selection range from the offscreen EDIT
        (int selStart, int selEnd) = GetSelectionRange();

        bool hasSelection = _editHasFocus && selStart != selEnd;
        // The caret rides the moving end of the selection.
        int caretPos = hasSelection ? MovingSelectionEnd(selStart, selEnd) : selEnd;

        if (hasSelection && selStart > selEnd)
            (selStart, selEnd) = (selEnd, selStart);

        float lineH = ctx.MeasureText("M", TextFontFamily, fontSize, fontStyle, textW).Height;
        float textY = contentArea.Y + (contentArea.Height - lineH) / 2f;

        const float caretW = 1.5f;
        float caretOffset = 0f;
        if (_editHasFocus && !string.IsNullOrEmpty(displayText) && caretPos > 0)
        {
            string beforeCaret = displayText[..Math.Min(caretPos, displayText.Length)];
            caretOffset = WidthOf(beforeCaret);
        }

        // Horizontal scroll keeps the caret inside the visible content area; the offset shifts
        // text, selection, and caret together and CharIndexFromPoint adds it back when hit-testing.
        // An unfocused field snaps back to the start of the text, like a native ES_AUTOHSCROLL EDIT.
        if (!_editHasFocus || string.IsNullOrEmpty(displayText))
        {
            _scrollX = 0f;
        }
        else
        {
            float fullW = WidthOf(displayText);
            if (caretOffset - _scrollX > textW - caretW)
                _scrollX = caretOffset - (textW - caretW);
            else if (caretOffset < _scrollX)
                _scrollX = Math.Max(0f, caretOffset - ScrollLeadMargin);
            _scrollX = Math.Clamp(_scrollX, 0f, Math.Max(0f, fullW + caretW - textW));
        }

        float alignedW = IsAligned && !string.IsNullOrEmpty(displayText) ? WidthOf(displayText) : 0f;
        float drawX = textX + TextStart(textW, alignedW);
        float caretX = Math.Min(drawX + caretOffset, Math.Max(textX, textX + textW - caretW));
        // This guard is NOT redundant with the MeasureText boundary clamp: SetClip is fed by this
        // method's own textW, never by the measurer, so that clamp (a by-value maxWidth argument
        // inside MeasureText) cannot reach it under any circumstance. Without this Math.Max, a
        // negative textW would cast to a negative int and SetClip would build an inverted
        // D2D1_RECT_F (right < left) — pushing a corrupted clip region instead of crashing. textW
        // is already floored to 0 above; this stays as the last line of defense if that upstream
        // floor is ever removed or bypassed.
        ctx.SetClip((int)textX, contentArea.Y, Math.Max(0, (int)textW), contentArea.Height);

        if (!string.IsNullOrEmpty(displayText))
        {
            if (hasSelection)
            {
                // Selection fill is a translucent rectangle drawn BEHIND the text in one pass —
                // never redraw a recolored substring on top (that double-draws the glyphs and
                // ghosts, per text-input.md's D2D notes).
                string before = displayText[..Math.Min(selStart, displayText.Length)];
                string selected = displayText[Math.Min(selStart, displayText.Length)..Math.Min(selEnd, displayText.Length)];

                float beforeW = before.Length > 0 ? WidthOf(before) : 0;
                float selectedW = WidthOf(selected);

                ctx.FillRectangle(drawX + beforeW, textY, selectedW, lineH, Tokens.TextSelectionFill);
            }

            // Render the full string once in the foreground color, on top of any selection fill.
            // The earlier 3-segment renderer left a 1px overlap at each boundary because every
            // segment was drawn with width = measured + 1 to keep DirectWrite from clipping the
            // trailing glyph.
            void DrawShown(string part, float partX, float partW) =>
                ctx.DrawText(
                    part,
                    TextFontFamily,
                    fontSize,
                    fontStyle,
                    TextColor,
                    partX,
                    contentArea.Y,
                    partW,
                    contentArea.Height,
                    hAlign: 0,
                    vAlign: 1
                );

            if (spacing == 0)
            {
                DrawShown(displayText, drawX, textW + _scrollX);
            }
            else
            {
                // A drawing context has no spacing of its own. The scroll keeps the caret of a field with the focus in view.
                float left = textX - drawX;
                int inView = _editHasFocus ? caretPos : 0;
                foreach ((string character, float at) in new SpacedLine(displayText, WidthOf).Between(left, left + textW, inView))
                    DrawShown(character, drawX + at, textW);
            }
        }

        if (_editHasFocus)
            UpdateImeCaret(new RectangleF(caretX, textY, caretW, lineH));

        // Blinking caret. Visibility is driven by the Window-managed shared
        // blink timer (RegisterCaretBlinker on focus gain) — paint just reads
        // the current state. The earlier code self-invalidated each paint,
        // which produced a render-driven CPU loop.
        if (_editHasFocus && !hasSelection && (OwnerWindow?.CaretBlinkVisible ?? true))
            ctx.FillRectangle(caretX, textY, caretW, lineH, TextColor);

        ctx.ResetClip();

        if (_isBusy)
        {
            // Busy suffix: the 16px spinner occupies the clear button's slot, in suffix ink.
            float gx = contentArea.Right - padding - ClearButtonSize;
            float gy = contentArea.Y + (contentArea.Height - ClearButtonSize) / 2f;
            _busySpinner.Paint(
                ctx,
                new Layout.Rectangle((int)gx, (int)gy, ClearButtonSize, ClearButtonSize),
                Tokens.ForegroundMuted
            );
        }
        else if (ClearButtonVisible)
        {
            float gx = contentArea.Right - padding - ClearButtonSize;
            float gy = contentArea.Y + (contentArea.Height - ClearButtonSize) / 2f;
            var glyph = _clearHovered ? Tokens.Foreground : Tokens.ForegroundMuted;
            IconPainter.Stroke(ctx, IconKind.X, gx, gy, ClearButtonSize, glyph);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // TextBox is always in HWND mode (hosts a native EDIT), so it can't go through the visual-tree
        // render pass. It consumes the SAME central painters instead of re-implementing chrome — so the
        // border (uniform/per-edge, square per-edge corners, thick concentric fills) and the focus ring
        // behave identically to every box-model control.
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        VisualTreeRenderer.PaintBoxChrome(e.Context, style, w, h);
        // The renderer hands a visual node its content box; this path paints into the same box, or the border and
        // Padding are painted over and a press lands off the character drawn under it.
        OnPaintContent(e.Context, LocalContentBox());
        VisualTreeRenderer.PaintFocusRing(e.Context, w, h, style);
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        RepositionEditInWindow();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (IsVisualNode)
        {
            EnsureEditInRetainedMode();
            RepositionEditInWindow();
        }
        // Visual-node controls have no HWND to trigger registration earlier — lazily register the
        // first time OwnerWindow/FrameScheduler become available (Button's busy hook).
        if (_isBusy)
            BusySpinner.Start(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        _busySpinner.OnFrameTick(deltaMs);
        Invalidate();
    }

    /// <summary>
    /// Position the native EDIT offscreen. It handles input, selection, clipboard
    /// but is invisible — all rendering is done via D2D in OnPaintContent.
    /// </summary>
    // True while the EDIT was created (or left) hidden because no arrange could place it.
    private bool _editParked;

    protected virtual void RepositionEditInWindow()
    {
        if (_editHandle == IntPtr.Zero || Width <= 0 || Height <= 0)
            return;

        // The guard is not a one-way latch: a control arranged at zero during a collapsed layout
        // pass and properly a frame later still has to accept typing.
        if (_editParked)
        {
            NativeMethods.ShowWindow(_editHandle, NativeConstants.SW_SHOWNOACTIVATE);
            _editParked = false;
        }

        // Inline-host mode: show the native EDIT in place at the control's absolute window
        // position so the user interacts with the real native field. Native children live in
        // physical pixels, so convert from the logical tree coordinates.
        if (InlineHost)
        {
            var (ax, ay) = GetAbsolutePosition();
            if (OwnerWindow is { } win)
                NativeMethods.MoveWindow(
                    _editHandle,
                    win.ToPhysical(ax),
                    win.ToPhysical(ay),
                    win.ToPhysical(Width),
                    win.ToPhysical(Height),
                    true
                );
            else
                NativeMethods.MoveWindow(_editHandle, ax, ay, Width, Height, true);
            return;
        }

        // There is no frame around a host's text. At least a pixel stays, because the EDIT names the character only at a point
        // inside it (NativeCaretIndex).
        int inset = HostText is null ? 1 + Tokens.SpacingSm : 0;
        int innerW = Math.Max(1, Width - 2 * inset);
        int innerH = Math.Max(1, Height - 2 * inset);

        // Place EDIT offscreen (-9999) so it's functional but invisible.
        // D2D renders the text, selection, and caret in OnPaintContent.
        NativeMethods.MoveWindow(_editHandle, -9999, -9999, innerW, innerH, false);
    }

    /// <summary>Walk the parent chain to compute position relative to the Window.</summary>
    private (int X, int Y) GetAbsolutePosition()
    {
        int ax = 0,
            ay = 0;
        Control? c = this;
        while (c is not null && c is not Window)
        {
            ax += c.X;
            ay += c.Y;
            c = c.Parent;
        }
        return (ax, ay);
    }

    protected internal override bool TakesTextInput => true;

    /// <summary>Test seam: how many times the focus asked the OS for the keyboard for this field's EDIT.</summary>
    internal int NativeFocusGrabsForTest { get; private set; }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        _editHasFocus = true;
        if (_editHandle != IntPtr.Zero && OwnerWindow is not { LeavesKeyboardOnRestore: true })
        {
            NativeFocusGrabsForTest++;
            Window.TakeNativeFocus(_editHandle);
        }
        OwnerWindow?.RegisterCaretBlinker(this);
        _caretBlinkRegistrar = OwnerWindow;
        InvalidateBoxStyle(animate: false);
        FocusGained?.Invoke();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        _editHasFocus = false;
        ReleaseCaretBlinker();
        InvalidateBoxStyle(animate: false);
        FocusLost?.Invoke();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        HostPointer?.Invoke(new HostPointerInput(HostPointerKind.Leave));
        if (_clearHovered)
        {
            _clearHovered = false;
            Cursor = CursorType.IBeam;
            Invalidate();
        }
        InvalidateBoxStyle();
    }

    // ── Mouse interaction (web-like: click, double-click, triple-click, drag) ──

    private long _lastClickTime;
    private long _prevClickTime;
    private int _lastClickX;
    private int _lastClickY;
    private int _dragAnchor = -1; // char index the drag selects from; -1 = none
    private bool _isDragging;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        bool acts = HostPointer?.Invoke(new HostPointerInput(HostPointerKind.Down, button, x, y)) ?? true;
        if (!acts || IsDisposed)
            return;

        if (button == MouseButton.Right)
        {
            // The menu takes the mouse, and with it the release of a button that is still down.
            if (HasMouseCapture)
                ReleaseMouseCapture();
            OnMouseCaptureLost();
            ShowEditContextMenu();
            return;
        }

        if (button != MouseButton.Left)
            return;

        if (ClearButtonVisible && ClearButtonHit(x, y))
        {
            OnClearClicked();
            return;
        }

        PressAt(x, y);
    }

    /// <summary>
    /// What a press of the primary button does to the text: it places the caret, or selects as a double or triple click, and
    /// begins a drag. A host calls it for a press beside the field that is the field's all the same.
    /// </summary>
    internal void PressAt(int x, int y)
    {
        int charIndex = CharIndexFromPoint(x, y);
        long now = Environment.TickCount64;

        // Both axes: on a multiline field, clicking the same column on a different line is a
        // separate click, not a double click, and treating it as one word-selects the wrong row.
        bool near = Math.Abs(x - _lastClickX) < 4 && Math.Abs(y - _lastClickY) < 4;
        bool isTriple = (now - _prevClickTime < 900) && near;
        bool isDouble = !isTriple && (now - _lastClickTime < 500) && near;

        NoteClick(now, x, y);

        if (isTriple || isDouble)
        {
            // Triple-click: select the paragraph; double-click: select the word
            int at = ToTextIndex(charIndex);
            (int start, int end) = isTriple ? ParagraphAt(at) : WordAt(at);
            Select(start, end - start);
            _isDragging = false;
        }
        else
        {
            // Single click: place caret and start drag
            StartDrag(InputState.IsKeyDown(VkShift) ? SelectionAnchor() : charIndex, charIndex);
        }

        CaptureForHost();
        Invalidate();
    }

    // The host hears of the pointer and of the release from outside the field too. Another field does without: a popover
    // brings it the pointer itself, and takes the capture back from the window at once.
    private void CaptureForHost()
    {
        if (HostPointer is not null)
            CaptureMouse();
    }

    /// <summary>
    /// Goes on with a press at a point of a host's field that began before the field was there: the pointer selects from the
    /// caret the host placed, unless it selected text, and the next press there is a double click.
    /// </summary>
    internal void TakePress(int x, int y)
    {
        NoteClick(Environment.TickCount64, x, y);
        (int start, int end) = SelectedRange;
        // By this field's own measure, as the moves that follow: the slightest one then selects nothing.
        _dragAnchor = _editHandle == IntPtr.Zero ? ToNativeIndex(start) : CharIndexFromPoint(x, y);
        _isDragging = start == end;
        CaptureForHost();
    }

    /// <summary>Ends a press of the primary button, also for a host that hears of the release in the field's place.</summary>
    internal void EndPress()
    {
        _isDragging = false;
        if (HasMouseCapture)
            ReleaseMouseCapture();
    }

    private void NoteClick(long now, int x, int y)
    {
        _prevClickTime = _lastClickTime;
        _lastClickTime = now;
        _lastClickX = x;
        _lastClickY = y;
    }

    private void StartDrag(int anchor, int charIndex)
    {
        SetNativeSelection(anchor, charIndex);
        _dragAnchor = anchor;
        _isDragging = true;
    }

    // The end of the selection that stays when a press with Shift extends it.
    private int SelectionAnchor()
    {
        (int start, int end) = NativeSelection;
        (int low, int high) = (Math.Min(start, end), Math.Max(start, end));
        return MovingSelectionEnd(low, high) == high ? low : high;
    }

    private (int Start, int End) WordAt(int index)
    {
        int start = index;
        int end = index;
        while (start > 0 && !char.IsWhiteSpace(_text[start - 1]))
            start--;
        while (end < _text.Length && !char.IsWhiteSpace(_text[end]))
            end++;
        return (start, end);
    }

    // The text up to a line break and the break itself: all the text of a single line.
    private (int Start, int End) ParagraphAt(int index)
    {
        if (!IsMultiline)
            return (0, _text.Length);
        int start = index == 0 ? 0 : _text.LastIndexOf('\n', index - 1) + 1;
        int end = _text.IndexOf('\n', index);
        return (start, end < 0 ? _text.Length : end + 1);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
            EndPress();
        HostPointer?.Invoke(new HostPointerInput(HostPointerKind.Up, button, x, y));
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _isDragging = false;
        HostPointer?.Invoke(new HostPointerInput(HostPointerKind.Cancel));
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        HostPointer?.Invoke(new HostPointerInput(HostPointerKind.Move, X: x, Y: y));

        if (ShowClearButton && !_isDragging)
        {
            bool over = ClearButtonVisible && ClearButtonHit(x, y);
            if (over != _clearHovered)
            {
                _clearHovered = over;
                Cursor = over ? CursorType.Hand : CursorType.IBeam;
                Invalidate();
            }
        }

        if (!_isDragging || _dragAnchor < 0 || IsDisposed)
            return;

        SetNativeSelection(_dragAnchor, CharIndexFromPoint(x, y));
        // Past the edge of a text area its lines follow the pointer.
        if (IsMultiline && (y < 0 || y >= Height) && _editHandle != IntPtr.Zero)
            NativeMethods.SendMessage(_editHandle, NativeConstants.EM_SCROLLCARET, IntPtr.Zero, IntPtr.Zero);
        Invalidate();
    }

    /// <summary>Hit-test the clear button: a forgiving strip from just before the painted glyph to the content edge.</summary>
    private bool ClearButtonHit(int x, int y)
    {
        var box = LocalContentBox();
        int zoneLeft = box.Right - InnerTextPadding - ClearButtonSize - Tokens.SpacingXs;
        return x >= zoneLeft && x <= box.Right && y >= 0 && y <= Height;
    }

    /// <summary>Empty the field via the clear button (a user action — notifies and keeps focus).</summary>
    private void OnClearClicked()
    {
        if (_text.Length == 0)
            return;
        Text = ""; // updates _text and pushes the empty value into the native EDIT
        _clearHovered = false;
        Cursor = CursorType.IBeam;
        // A live EDIT raises EN_CHANGE on WM_SETTEXT, which already fires TextChanged via
        // SyncTextFromEdit — only notify directly on the handle-less (test) path to avoid a double fire.
        if (_editHandle == IntPtr.Zero)
            TextChanged?.Invoke("");
        Focus();
    }

    /// <summary>Test seam — simulate a clear-button click without a live message loop.</summary>
    internal void ClickClearForTest() => OnClearClicked();

    /// <summary>Test seam — the character index a press at local (x, y) places the caret before.</summary>
    internal int CharIndexFromPointForTest(int x, int y) => CharIndexFromPoint(x, y);

    /// <summary>Right-click clipboard menu (Cut/Copy/Paste/Select All) wired to the native EDIT.</summary>
    private void ShowEditContextMenu()
    {
        if (_editHandle == IntPtr.Zero)
            return;

        Window.TakeNativeFocus(_editHandle); // target this field for the clipboard/selection commands

        (int selStart, int selEnd) = GetSelectionRange();
        bool hasSelection = selStart != selEnd;
        bool hasText = !string.IsNullOrEmpty(_text);

        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Cut",
                IsEnabled = hasSelection && !IsReadOnly,
                Command = new Darkraise.Mvvm.RelayCommand(() => SendEditCommand(NativeConstants.WM_CUT)),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Copy",
                IsEnabled = hasSelection,
                Command = new Darkraise.Mvvm.RelayCommand(() => SendEditCommand(NativeConstants.WM_COPY)),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Paste",
                IsEnabled = !IsReadOnly,
                Command = new Darkraise.Mvvm.RelayCommand(() => SendEditCommand(NativeConstants.WM_PASTE)),
            }
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Select All",
                IsEnabled = hasText,
                Command = new Darkraise.Mvvm.RelayCommand(SelectAll),
            }
        );

        var parent = (OwnerWindow ?? FindOwnerWindow())?.Handle ?? IntPtr.Zero;
        InputState.GetCursorPos(out var pt);
        menu.Show(parent, pt.X, pt.Y, this);
    }

    private void SendEditCommand(uint msg)
    {
        if (_editHandle == IntPtr.Zero)
            return;
        NativeMethods.SendMessage(_editHandle, msg, IntPtr.Zero, IntPtr.Zero);
        SyncAndInvalidate();
    }

    /// <summary>
    /// Map a control-local point to a character index in <see cref="Text"/>. The single-line
    /// TextBox ignores <paramref name="y"/>; <see cref="Textarea"/> overrides this to resolve the
    /// clicked line before measuring the column.
    /// </summary>
    protected virtual int CharIndexFromPoint(int x, int y)
    {
        string displayText = DisplayText;
        if (string.IsNullOrEmpty(displayText))
            return 0;
        var box = LocalContentBox();
        float room = TextRoom(box);
        float spacing = SpacingOf(displayText);
        using var measuring = new MeasuringDrawingContext();
        float WidthOf(string part) => ShownWidth(measuring, part, spacing, room);

        // Not what the last paint found: a press can come before the first one.
        float alignedW = IsAligned ? WidthOf(displayText) : 0f;
        float clickX = x - box.X - TextInset - TextStart(room, alignedW);
        if (spacing != 0)
            return new SpacedLine(displayText, WidthOf).IndexAt(clickX);
        // DWrite's HitTestPoint resolves the click in a single layout pass —
        // replacing the prior O(N²) per-character substring measurement loop.
        return DWriteTextMeasurer.Instance.HitTestPoint(displayText, TextFontFamily, TextFontSize, TextFontStyle, clickX, 0f);
    }

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        // AuthoredWidth, not Width: as a DockLayout Fill child (AdornedInput/NumberInput),
        // ArrangeOverride overwrites Width with the last-arranged size every pass, so reading it
        // back here would report a stale, one-pass-behind width instead of the caller's own setting.
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();

        if (_backgroundBrush != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_backgroundBrush);
            _backgroundBrush = IntPtr.Zero;
        }

        ApplyEditTheme();
        UpdateEditFont();

        if (_editHandle != IntPtr.Zero)
            NativeMethods.InvalidateRect(_editHandle, IntPtr.Zero, true);
    }

    private void ApplyEditTheme()
    {
        if (_editHandle == IntPtr.Zero)
            return;
        bool isDark = Theming.ThemeManager.Theme == Theming.AppTheme.Dark;
        NativeMethods.SetWindowTheme(_editHandle, isDark ? "DarkMode_CFD" : "CFD", null);
    }

    private void FreeEditFont()
    {
        if (_editFont != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_editFont);
            _editFont = IntPtr.Zero;
        }
    }

    private void DestroyEditResources()
    {
        // A queued Select() belongs to the EDIT it was queued for — do not let it survive to be
        // replayed against a later, unrelated one (see _pendingSelection's doc).
        _pendingSelection = null;

        if (_backgroundBrush != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_backgroundBrush);
            _backgroundBrush = IntPtr.Zero;
        }

        // Outside the handle guard, and through the recorded registration rather than the live
        // tree: this runs from OnDisposing, where DisposeTree has already nulled IsVisualNode,
        // OwnerWindow and Parent. Resolving the window again finds nothing, so the entry outlived
        // the handle it named — and the window kept routing to, and holding, a disposed control.
        ReleaseNativeChild();

        if (_editHandle != IntPtr.Zero)
        {
            // Restore the original EDIT proc before destroying (undo the subclass).
            if (_editOrigProcs.TryGetValue(_editHandle, out var origProc))
            {
                NativeMethods.SetWindowLongPtrW(_editHandle, NativeConstants.GWLP_WNDPROC, origProc);
                _editOrigProcs.Remove(_editHandle);
            }
            _editInstances.Remove(_editHandle);
            NativeMethods.DestroyWindow(_editHandle);
        }

        FreeEditFont();
        _editHandle = IntPtr.Zero;
    }

    /// <summary>
    /// The window this control registered its native EDIT with, and the handle it registered under.
    /// Recorded rather than re-resolved: the release runs from <c>OnDisposing</c>, and
    /// <c>ContainerControl.DisposeTree</c> nulls <c>IsVisualNode</c>, <c>OwnerWindow</c> and
    /// <c>Parent</c> before that. The handle rides along so the release names exactly what the
    /// registration named, whatever <c>_editHandle</c> has since become.
    /// </summary>
    private (Window Window, IntPtr Handle)? _nativeChildRegistration;

    /// <summary>The window this control's caret blink is subscribed to, recorded for the same
    /// reason. A blinker left in the set is worse than a stale routing entry: the window walks that
    /// set on every blink tick and invalidates a disposed control.</summary>
    private Window? _caretBlinkRegistrar;

    private void RegisterNativeChild(Window window, IntPtr handle)
    {
        window.RegisterNativeChild(handle, this);
        _nativeChildRegistration = (window, handle);
    }

    private void ReleaseNativeChild()
    {
        if (_nativeChildRegistration is not { } registration)
            return;

        registration.Window.UnregisterNativeChild(registration.Handle);
        _nativeChildRegistration = null;
    }

    private void ReleaseCaretBlinker()
    {
        _caretBlinkRegistrar?.UnregisterCaretBlinker(this);
        _caretBlinkRegistrar = null;
    }

    /// <summary>Test seam: a headless suite has no real EDIT, so it cannot reach the registration
    /// through the creation path. Registers exactly as that path does.</summary>
    internal void RegisterNativeChildForTest(Window window, IntPtr handle) => RegisterNativeChild(window, handle);

    protected override void OnDisposing()
    {
        BusySpinner.Stop(this);
        ReleaseCaretBlinker();
        DestroyEditResources();
    }

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
