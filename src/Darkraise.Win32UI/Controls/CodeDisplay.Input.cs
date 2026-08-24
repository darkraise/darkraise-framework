namespace Darkraise.Win32UI.Controls;

using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.CodeLenses;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Diff;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.InlayHints;
using Darkraise.Win32UI.Controls.Refactoring;
using Darkraise.Win32UI.Controls.Snippets;
using Darkraise.Win32UI.Controls.Symbols;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class CodeDisplay
{
    // ── Input ──

    private void EnsureInputLayout()
    {
        EnsureMetrics();
        EnsureTokens();
        if (_contentRect.Width <= 0 || _contentRect.Height <= 0)
            UpdateLayout(InnerBox());
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        EnsureInputLayout();

        if (TryFindBarMouseMove(x, y))
            return;

        if (_boxSelecting)
        {
            AutoScrollForDrag(x, y);
            var (vl, vc) = VisualPositionFromPoint(x, y);
            ApplyBoxSelection(vl, vc);
            return;
        }
        if (_selecting)
        {
            AutoScrollForDrag(x, y);
            ExtendSelectionTo(x, y);
            return;
        }
        if (_draggingV)
        {
            _vScroller.SnapTo(
                Math.Clamp(
                    _vScrollbarPainter.DragTo(VScrollbarTrack(), x, y, _viewTextH + _maxScrollY, _viewTextH),
                    0,
                    _maxScrollY
                )
            );
            Invalidate();
            return;
        }
        if (_draggingH)
        {
            _hScroller.SnapTo(
                Math.Clamp(
                    _hScrollbarPainter.DragTo(HScrollbarTrack(), x, y, _viewTextW + _maxScrollX, _viewTextW),
                    0,
                    _maxScrollX
                )
            );
            Invalidate();
            return;
        }

        var desiredCursor = CursorForPoint(x, y);
        if (Cursor != desiredCursor)
            Cursor = desiredCursor;

        bool overCopy = ShowCopyButton && Contains(CopyButtonRect(), x, y);
        if (overCopy != _copyHover)
        {
            _copyHover = overCopy;
            if (!overCopy)
                _copied = false;
            Invalidate();
        }

        bool overBulb = _lightbulbVisibleNow && Contains(LightbulbRect(), x, y);
        if (overBulb != _lightbulbHover)
        {
            _lightbulbHover = overBulb;
            Invalidate();
        }

        bool overV = OverVScrollbar(x, y);
        bool overH = OverHScrollbar(x, y);
        // Route the point through the painters so they track which stepper button is hovered.
        bool barHoverChanged = overV ? _vScrollbarPainter.UpdateHover(VScrollbarTrack(), x, y) : _vScrollbarPainter.ClearHover();
        barHoverChanged |= overH ? _hScrollbarPainter.UpdateHover(HScrollbarTrack(), x, y) : _hScrollbarPainter.ClearHover();
        if (overV != _hoverV || overH != _hoverH || barHoverChanged)
        {
            _hoverV = overV;
            _hoverH = overH;
            Invalidate();
        }

        // Hover tooltips: arm a dwell timer over the word under the pointer (only in the text area).
        if (
            (_hoverProviders.Count > 0 || _diagnostics.Count > 0)
            && !_completionActive
            && x >= _textX
            && x < _textX + _viewTextW
            && y >= _textTop
            && y < _textTop + _viewTextH
        )
            UpdateHoverTarget(x, y);
        else if (_hoverActive || _hoverWordLine >= 0)
            DismissHover();
    }

    // The cursor to show for a point, by region: a hand over the clickable widgets (fold chevrons, copy
    // button, lightbulb, minimap, code-lens links), a plain arrow over the gutter and scrollbars, and an
    // I-beam over the editable text. Mirrors the hit-test precedence in OnMouseDown so the cursor always
    // matches what a click would do. Read at WM_SETCURSOR via the control's Cursor property.
    private CursorType CursorForPoint(int x, int y)
    {
        if (_lightbulbVisibleNow && Contains(LightbulbRect(), x, y))
            return CursorType.Hand;
        if (ShowCopyButton && Contains(CopyButtonRect(), x, y))
            return CursorType.Hand;
        if (_showMinimap && Contains(MinimapRect(), x, y))
            return CursorType.Hand;

        if (_showLineNumbers && _gutterW > 0 && x >= _contentRect.X && x < _contentRect.X + _gutterW && y >= _textTop)
        {
            int row = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
            int line = RowToLine(row);
            if (IsFoldable(line))
                return CursorType.Hand;
            if (
                _baseline is not null
                && x < _contentRect.X + 8
                && (ChangeKindAt(line) != ChangeKind.None || HasDeletionAbove(line))
            )
                return CursorType.Hand;
            return CursorType.Arrow;
        }

        if (OverVScrollbar(x, y) || OverHScrollbar(x, y))
            return CursorType.Arrow;

        if (_codeLensByLine.Count > 0 && y >= _textTop && x >= _textX)
        {
            int row = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
            if (IsLensRow(row))
                return CursorType.Hand;
        }

        if (x >= _textX && x < _textX + _viewTextW && y >= _textTop && y < _textTop + _viewTextH)
            return CursorType.IBeam;

        return CursorType.Arrow;
    }

    private bool OverVScrollbar(int x, int y) =>
        _vbar
        && x >= _contentRect.X + _contentRect.Width - _minimapW - ScrollbarSize
        && x < _contentRect.X + _contentRect.Width - _minimapW
        && y >= _textTop
        && y < _textTop + _viewTextH;

    private bool OverHScrollbar(int x, int y) =>
        _hbar && y >= _contentRect.Y + _contentRect.Height - ScrollbarSize && x >= _textX && x < _textX + _viewTextW;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Right)
        {
            HandleRightClick(x, y);
            return;
        }

        if (button != MouseButton.Left)
            return;
        EnsureInputLayout();

        // The bar paints topmost (RenderFindBar, called last from OnPaintForeground), so it also claims
        // hit-testing first — mirrors "hit-test naturally prefers the deeper child" (decision 1).
        if (TryFindBarMouseDown(x, y))
            return;

        DismissHover();
        DismissSymbolPicker();

        // A click on the lightbulb opens the quick-fix menu; a click anywhere else dismisses an open menu /
        // rename box first, then proceeds as a normal text click.
        if (_lightbulbVisibleNow && Contains(LightbulbRect(), x, y))
        {
            ShowCodeActions();
            return;
        }
        if (_codeActionMenuActive)
            DismissCodeActions();
        if (_renameActive)
            CancelRename();

        if (ShowCopyButton && Contains(CopyButtonRect(), x, y))
        {
            _copyPressed = true; // pressed fill, instant (code.md copy pressed); cleared on release/leave
            CopyAll();
            return;
        }

        if (_showMinimap && Contains(MinimapRect(), x, y))
        {
            MinimapScrollTo(y);
            return;
        }

        // Click a fold chevron in the gutter to collapse/expand that region.
        if (_showLineNumbers && _gutterW > 0 && x >= _contentRect.X && x < _contentRect.X + _gutterW && y >= _textTop)
        {
            int gutterRow = Math.Clamp(
                (y - _textTop + _scrollY) / Math.Max(1, _lineHeight),
                0,
                Math.Max(0, VisibleRowCount() - 1)
            );
            int gutterLine = RowToLine(gutterRow);
            // Click the change bar (left edge) to peek the original text of that change.
            if (
                _baseline is not null
                && x < _contentRect.X + 8
                && (ChangeKindAt(gutterLine) != ChangeKind.None || HasDeletionAbove(gutterLine))
            )
            {
                TogglePeek(gutterLine);
                return;
            }
            if (IsFoldable(gutterLine))
            {
                ToggleFold(gutterLine);
                return;
            }
        }

        if (OverVScrollbar(x, y))
        {
            if (_vScrollbarPainter.BeginDrag(VScrollbarTrack(), x, y, _scrollY, _viewTextH + _maxScrollY, _viewTextH) is int newY)
            {
                _vScroller.SnapTo(Math.Clamp(newY, 0, _maxScrollY));
                _draggingV = _vScrollbarPainter.IsDragging;
                if (_draggingV)
                    CaptureMouse(); // stepper clicks step without dragging — capturing here would leak
                Invalidate();
            }
            return;
        }
        if (OverHScrollbar(x, y))
        {
            if (_hScrollbarPainter.BeginDrag(HScrollbarTrack(), x, y, _scrollX, _viewTextW + _maxScrollX, _viewTextW) is int newX)
            {
                _hScroller.SnapTo(Math.Clamp(newX, 0, _maxScrollX));
                _draggingH = _hScrollbarPainter.IsDragging;
                if (_draggingH)
                    CaptureMouse();
                Invalidate();
            }
            return;
        }

        // A click on a code-lens annotation row runs that lens's command instead of moving the caret.
        if (_codeLensByLine.Count > 0 && y >= _textTop && x >= _textX)
        {
            int lensRow = Math.Clamp((y - _textTop + _scrollY) / Math.Max(1, _lineHeight), 0, Math.Max(0, VisibleRowCount() - 1));
            if (IsLensRow(lensRow))
            {
                InvokeCodeLensAt(RowToLine(lensRow), x);
                return;
            }
        }

        _coalesceBroken = true;
        DismissPeek(); // a click in the text area dismisses the original-text peek
        bool altDown = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
        bool shiftDown = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
        var (line, col) = PositionFromPoint(x, y);

        if (altDown && shiftDown)
        {
            // Shift+Alt+drag → column (box) selection: a caret per line across the dragged rectangle.
            var (vl, vc) = VisualPositionFromPoint(x, y);
            _boxAnchorLine = vl;
            _boxAnchorVisCol = vc;
            _boxSelecting = true;
            _secondaryCarets.Clear();
            CaptureMouse();
            ApplyBoxSelection(vl, vc);
            return;
        }

        if (altDown)
        {
            // Alt+Click adds a caret at the clicked position; it becomes primary and a drag extends it.
            _secondaryCarets.Add(PrimaryCaret());
            (_anchorLine, _anchorCol) = (line, col);
            (_caretLine, _caretCol) = (line, col);
            _hasSelection = false;
            _wordAnchorStart = _wordAnchorEnd = -1;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            MergeCarets();
            _selecting = true;
            CaptureMouse();
            Invalidate();
            RaiseStateChanged();
            return;
        }

        _secondaryCarets.Clear(); // a plain click collapses any multi-cursor state

        long now = Environment.TickCount64;
        bool near = Math.Abs(x - _lastClickX) <= 4 && Math.Abs(y - _lastClickY) <= 4;
        _clickCount = now - _lastClickTick <= MultiClickMs && near ? _clickCount + 1 : 1;
        _lastClickTick = now;
        _lastClickX = x;
        _lastClickY = y;

        int mode = (_clickCount - 1) % 3; // 0 = caret, 1 = word, 2 = line

        if (mode == 1)
        {
            SelectWordAt(line, col);
        }
        else if (mode == 2)
        {
            SelectLineAt(line);
        }
        else
        {
            (_anchorLine, _anchorCol) = (line, col);
            (_caretLine, _caretCol) = (line, col);
            _hasSelection = false;
            _wordAnchorStart = _wordAnchorEnd = -1;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            Invalidate();
            RaiseStateChanged();
        }

        _selecting = true;
        CaptureMouse();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        if (_copyPressed)
        {
            _copyPressed = false;
            Invalidate();
        }
        if (TryFindBarMouseUp(x, y))
            return;
        if (_selecting || _draggingV || _draggingH || _boxSelecting)
            ReleaseMouseCapture();
        if (_draggingV || _draggingH)
            Invalidate(); // repaint the thumb out of its pressed state
        _vScrollbarPainter.EndDrag();
        _hScrollbarPainter.EndDrag();
        _selecting = false;
        _draggingV = false;
        _draggingH = false;
        _boxSelecting = false;
    }

    // ── Context menu ──

    /// <summary>
    /// When false, right-click does NOT show the built-in menu (Cut/Copy/Paste, Undo/Redo, Find, ...) — a
    /// host can then set its own <see cref="Control.ContextMenu"/> for keyboard invocation (Apps/Shift+F10)
    /// without a competing built-in popup. True by default. Mirrors <see cref="UseBuiltInFindBar"/>. A
    /// right-click still moves the caret (see <see cref="HandleRightClick"/>) regardless of this flag.
    /// </summary>
    public bool UseBuiltInContextMenu { get; set; } = true;

    /// <summary>Test hook — the menu built by the most recent right-click, or <c>null</c> when none has
    /// reached <see cref="BuildContextMenu"/> yet (including every click while opted out).</summary>
    internal ContextMenu? DebugLastContextMenu { get; private set; }

    /// <summary>
    /// Right-click (VS behaviour): inside the current selection, the selection is preserved (so Cut/Copy
    /// act on it); outside it, the caret jumps to the click first, collapsing any selection — matching what
    /// a plain left click would do. The built-in menu then opens at the cursor unless opted out.
    /// </summary>
    private void HandleRightClick(int x, int y)
    {
        EnsureInputLayout();

        // The open find bar's own chrome (background, Aa/whole-word/regex toggles, next/prev, close) is
        // painted and hand-hit-tested by CodeDisplay itself (only its inner EDIT field is a real child HWND)
        // — mirrors TryFindBarMouseDown's left-click gate. A right-click there must not fall through to the
        // text below: that would silently jump the caret and collapse the selection the user is searching
        // within, then pop the code menu on top of the bar.
        if (_findBarOpen && Contains(_findBarRect, x, y))
            return;

        DismissHover();
        DismissSymbolPicker();
        if (_codeActionMenuActive)
            DismissCodeActions();
        if (_renameActive)
            CancelRename();
        if (!PointInSelection(x, y))
        {
            var (line, col) = PositionFromPoint(x, y);
            _secondaryCarets.Clear();
            (_anchorLine, _anchorCol) = (line, col);
            (_caretLine, _caretCol) = (line, col);
            _hasSelection = false;
            _wordAnchorStart = _wordAnchorEnd = -1;
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
            Invalidate();
            RaiseStateChanged();
        }
        if (UseBuiltInContextMenu)
            ShowContextMenu();
    }

    /// <summary>Whether (line, col) from <paramref name="x"/>/<paramref name="y"/> falls within the current
    /// selection (edges inclusive) — pure, no caret/selection side effects.</summary>
    private bool PointInSelection(int x, int y)
    {
        if (!_hasSelection)
            return false;
        var (line, col) = PositionFromPoint(x, y);
        var (sL, sC, eL, eC) = OrderedSelection();
        if (line < sL || line > eL)
            return false;
        if (line == sL && col < sC)
            return false;
        if (line == eL && col > eC)
            return false;
        return true;
    }

    /// <summary>
    /// Build and show the default right-click menu. Built lazily HERE, on right-click, never during paint.
    /// A viewer (<see cref="ReadOnly"/>) offers only the commands that stay meaningful without editing
    /// (Copy, Select All, Find, Go to Line); the editor offers the full set, each item's <see cref="MenuItem.IsEnabled"/>
    /// mirroring the same guard <see cref="HandleKey"/> uses for its keyboard shortcut, plus the commands whose
    /// own no-op condition goes beyond a plain ReadOnly check (Paste needs clipboard text, Undo/Redo need
    /// history). Cut and Copy are the one deliberate exception: they require <see cref="HasSelection"/> here,
    /// stricter than their keyboard shortcuts (Ctrl+X/Ctrl+C), which still fall back to the whole line / whole
    /// document when nothing is selected — that fallback stays reachable from the keyboard, just not from this
    /// menu (see <see cref="Cut"/>/<see cref="Copy"/>). Guarded against showing (never against building —
    /// <see cref="DebugLastContextMenu"/> still captures it) when there is no real owning window, so headless
    /// tests never spawn a native popup.
    /// </summary>
    private void ShowContextMenu()
    {
        var menu = BuildContextMenu();
        DebugLastContextMenu = menu;
        if (menu.Items.Count == 0)
            return;
        if ((OwnerWindow ?? FindOwnerWindow())?.Handle is not { } host || host == IntPtr.Zero)
            return;
        NativeMethods.GetCursorPos(out var pt);
        menu.Show(host, pt.X, pt.Y, this);
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        bool editable = !ReadOnly;

        if (editable)
        {
            bool hasClipboardText = !string.IsNullOrEmpty(ClipboardGet());
            menu.Items.Add(ContextMenuCommand("Cut", HasSelection, Cut));
            menu.Items.Add(ContextMenuCommand("Copy", HasSelection, Copy));
            menu.Items.Add(ContextMenuCommand("Paste", hasClipboardText, Paste));
        }
        else
        {
            menu.Items.Add(ContextMenuCommand("Copy", HasSelection, Copy));
        }
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(ContextMenuCommand("Select All", true, SelectAll));

        if (editable)
        {
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(ContextMenuCommand("Undo", CanUndo, Undo));
            menu.Items.Add(ContextMenuCommand("Redo", CanRedo, Redo));
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(ContextMenuCommand("Toggle Line Comment", true, ToggleLineComment));

            var transformCase = new MenuItem { Text = "Transform Case" };
            transformCase.Children.Add(ContextMenuCommand("UPPERCASE", true, () => TransformCase(LetterCase.Upper)));
            transformCase.Children.Add(ContextMenuCommand("lowercase", true, () => TransformCase(LetterCase.Lower)));
            transformCase.Children.Add(ContextMenuCommand("Capitalize Each Word", true, () => TransformCase(LetterCase.Title)));
            menu.Items.Add(transformCase);

            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(ContextMenuCommand("Quick Fixes", true, ShowCodeActions));
            menu.Items.Add(ContextMenuCommand("Rename", true, BeginRename));
        }

        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(ContextMenuCommand("Find", true, RequestFind));
        menu.Items.Add(ContextMenuCommand("Go to Line", true, () => GoToLineRequested?.Invoke()));
        if (editable)
            menu.Items.Add(ContextMenuCommand("Go to Symbol", true, ShowGoToSymbol));

        return menu;
    }

    private static MenuItem ContextMenuCommand(string text, bool enabled, Action execute) =>
        new()
        {
            Text = text,
            IsEnabled = enabled,
            Command = new Darkraise.Mvvm.RelayCommand(execute),
        };

    /// <summary>Ctrl+F's action (also the menu's "Find" command): notify the host, then reveal the built-in bar
    /// unless it opted out.</summary>
    private void RequestFind()
    {
        FindRequested?.Invoke();
        if (UseBuiltInFindBar)
            ShowFindBar();
    }

    /// <summary>Test hook — the screen-local point <see cref="PositionFromPoint"/> maps back to (line, col),
    /// for driving mouse tests without hardcoded pixel guesses. Assumes no active scroll/fold/wrap.</summary>
    internal (int X, int Y) PointAtForTest(int line, int col)
    {
        EnsureInputLayout();
        int x = _textX + (int)Math.Round(VisualColumn(_document.GetLine(line), col) * _charWidth) - _scrollX;
        int y = _textTop + line * _lineHeight + _lineHeight / 2 - _scrollY;
        return (x, y);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        DismissHover();
        if (_copyHover || _copied || _copyPressed)
        {
            _copyHover = false;
            _copied = false;
            _copyPressed = false;
            Invalidate();
        }
        if (_hoverV || _hoverH)
        {
            _hoverV = false;
            _hoverH = false;
            Invalidate();
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        _caretBlinkOn = true;
        RestartBlink();
        Invalidate(); // show the caret
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        _coalesceBroken = true;
        StopBlink();
        DismissCompletion();
        DismissHover();
        DismissSignature();
        DismissSymbolPicker();
        Invalidate(); // hide the caret
    }

    // ── Caret blink ──

    // Show the caret solid and (re)start the blink interval. Called on focus and on any caret activity so
    // the caret never blinks mid-keystroke. No-op without focus or before the message loop exists (tests).
    private void RestartBlink()
    {
        _caretBlinkOn = true;
        if (!_caretBlink || !IsFocused || !MessageLoop.IsRunning)
            return;
        _blinkTimer ??= new System.Threading.Timer(
            _ => MessageLoop.BeginInvoke(BlinkTick),
            null,
            System.Threading.Timeout.Infinite,
            System.Threading.Timeout.Infinite
        );
        _blinkTimer.Change(CaretBlinkMs, CaretBlinkMs);
    }

    private void StopBlink()
    {
        _blinkTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        _caretBlinkOn = true; // steady (and visible) whenever blinking is paused
    }

    // Runs on the UI thread (posted from the timer thread). Flips the caret and repaints just this control.
    private void BlinkTick()
    {
        if (!_caretBlink || !IsFocused)
            return;
        _caretBlinkOn = !_caretBlinkOn;
        Invalidate();
    }

    /// <summary>Whether the caret is currently in its visible blink phase (test hook).</summary>
    internal bool DebugCaretOn => _caretBlinkOn;

    /// <summary>Flip the blink phase as the timer would, without needing focus or a running loop (test hook).</summary>
    internal void DebugBlinkTick() => _caretBlinkOn = !_caretBlinkOn;

    /// <summary>Invoke the real focus-gated blink tick (test hook — exercises the IsFocused/CaretBlink gate).</summary>
    internal void DebugRealBlinkTick() => BlinkTick();

    // Holds a high surrogate between the two WM_CHAR messages that make up one non-BMP character.
    private char? _pendingHighSurrogate;

    protected internal override void OnChar(char c)
    {
        // Printable text only; editing keys (backspace, delete, enter, tab) are handled in HandleKey.
        if (c < ' ' || c == (char)127)
            return;

        // WM_CHAR delivers one UTF-16 code unit at a time, so a non-BMP character arrives as
        // two messages. Hold the high surrogate back and edit once the pair is complete,
        // otherwise the document gains lone surrogates and undo reverses half a character.
        if (char.IsHighSurrogate(c))
        {
            _pendingHighSurrogate = c;
            return;
        }

        if (_pendingHighSurrogate is { } high)
        {
            _pendingHighSurrogate = null;
            if (char.IsLowSurrogate(c))
            {
                OnTextInput(new string([high, c]));
                return;
            }

            // Unpaired high surrogate: drop it rather than writing it to the document.
        }

        if (char.IsLowSurrogate(c))
            return; // orphaned low surrogate
        if (_symbolPickerActive)
        {
            _symbolPickerFilter += c; // type to filter the Go-to-Symbol list (not into the document)
            RefreshSymbolPicker();
            Invalidate();
            return;
        }
        if (_renameActive)
        {
            RenameTypeChar(c); // type into the rename box, not the document
            return;
        }
        if (ReadOnly)
            return;
        // Typing at an active snippet stop is mirrored across its linked placeholders; if the caret has left
        // the stop, end the session and type normally.
        if (_snippetActive && !HasMultipleCarets)
        {
            if (SnippetTypeChar(c))
                return;
            EndSnippetSession();
        }
        if (HasMultipleCarets)
            InsertAtAllCarets(c.ToString());
        else
            TypeChar(c);
        if (c is '(' or ',')
            UpdateSignatureHelp(trigger: true); // typing into a call shows / advances signature help
        else if (c is ')')
            UpdateSignatureHelp(trigger: false); // closing a call re-evaluates (dismiss or outer signature)
    }

    /// <summary>
    /// Inserts an already-complete piece of text (a recombined surrogate pair) as ONE edit, so
    /// it is a single undo step and never lands in the document half-written.
    /// </summary>
    private void OnTextInput(string text)
    {
        if (_symbolPickerActive)
        {
            _symbolPickerFilter += text;
            RefreshSymbolPicker();
            Invalidate();
            return;
        }
        if (_renameActive)
        {
            foreach (var unit in text)
                RenameTypeChar(unit);
            return;
        }
        if (ReadOnly)
            return;
        if (_snippetActive && !HasMultipleCarets)
            EndSnippetSession();

        if (HasMultipleCarets)
        {
            InsertAtAllCarets(text);
            return;
        }

        var (sL, sC, eL, eC) = _hasSelection ? OrderedSelection() : (_caretLine, _caretCol, _caretLine, _caretCol);
        ApplyEdit(sL, sC, eL, eC, text, EditKind.Typing);
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        DismissHover(); // any keystroke dismisses a hover tooltip
        DismissPeek();
        bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
        bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
        bool alt = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
        return HandleKey(keyCode, ctrl, shift, alt);
    }

    /// <summary>Key handling split from the Win32 modifier read so navigation and editing are unit-testable.
    /// Returns <c>true</c> if the key was consumed (stops <see cref="Core.InputRouter"/>'s ancestor bubble).</summary>
    internal bool HandleKey(int keyCode, bool ctrl, bool shift, bool alt = false)
    {
        EnsureInputLayout();
        int last = _document.LineCount - 1;

        // The inline rename box owns every key while it's open (printable chars arrive via OnChar).
        if (_renameActive)
        {
            HandleRenameKey(keyCode);
            return true;
        }

        // The Go-to-Symbol quick-pick owns navigation/accept/dismiss/filter keys while it's open.
        if (_symbolPickerActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveSymbolPicker(-1);
                    return true;
                case 0x28: // Down
                    MoveSymbolPicker(1);
                    return true;
                case 0x0D: // Enter
                    AcceptSymbolPicker();
                    return true;
                case 0x1B: // Esc
                    DismissSymbolPicker();
                    return true;
                case 0x08: // Backspace — trim the filter
                    if (_symbolPickerFilter.Length > 0)
                    {
                        _symbolPickerFilter = _symbolPickerFilter[..^1];
                        RefreshSymbolPicker();
                        Invalidate();
                    }
                    return true;
            }
            return true; // swallow other keys while the picker is open (printable chars arrive via OnChar)
        }

        // Autocomplete owns the arrow/accept/dismiss keys while its list is open. Other keys fall through
        // (typing extends the prefix and re-filters; navigating away dismisses via RefreshCompletion).
        if (_completionActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveCompletionSelection(-1);
                    return true;
                case 0x28: // Down
                    MoveCompletionSelection(1);
                    return true;
                case 0x09: // Tab
                case 0x0D: // Enter
                    AcceptCompletion();
                    return true;
                case 0x1B: // Esc
                    DismissCompletion();
                    return true;
            }
        }

        // The code-action menu owns navigation/accept/dismiss while it's open.
        if (_codeActionMenuActive)
        {
            switch (keyCode)
            {
                case 0x26: // Up
                    MoveCodeActionSelection(-1);
                    return true;
                case 0x28: // Down
                    MoveCodeActionSelection(1);
                    return true;
                case 0x0D: // Enter
                    AcceptCodeAction();
                    return true;
                case 0x1B: // Esc
                    DismissCodeActions();
                    return true;
            }
            return true; // swallow other keys while the menu is open
        }

        // A snippet session claims Tab / Shift+Tab (move between stops), Esc (end), and mirrors Backspace/Delete.
        // Caret navigation and ctrl/alt commands leave snippet mode, then run normally. Plain printable keydowns
        // fall through untouched — their character arrives via OnChar, which does the linked-edit mirroring.
        if (_snippetActive)
        {
            switch (keyCode)
            {
                case 0x09 when shift: // Shift+Tab — previous stop
                    SnippetPreviousStop();
                    return true;
                case 0x09: // Tab — next stop
                    SnippetNextStop();
                    return true;
                case 0x1B: // Esc — end session
                    EndSnippetSession();
                    return true;
                case 0x08 when !ReadOnly && !ctrl: // Backspace (mirrored within the stop)
                    if (SnippetDelete(forward: false))
                        return true;
                    EndSnippetSession();
                    break;
                case 0x2E when !ReadOnly && !ctrl: // Delete (mirrored within the stop)
                    if (SnippetDelete(forward: true))
                        return true;
                    EndSnippetSession();
                    break;
                case 0x0D // Enter
                or 0x21 // PageUp
                or 0x22 // PageDown
                or 0x23 // End
                or 0x24 // Home
                or 0x25 // Left
                or 0x26 // Up
                or 0x27 // Right
                or 0x28: // Down — any caret navigation leaves snippet mode
                    EndSnippetSession();
                    break;
                default:
                    if (ctrl || alt)
                        EndSnippetSession(); // any ctrl/alt command ends the session
                    break;
            }
        }

        // Multi-cursor: plain movement keys move every caret. The add-caret commands (Ctrl+Alt+Up/Down,
        // Ctrl+D, Ctrl+Shift+L) and Esc-collapse are handled in the switch below; this only claims pure nav.
        if (HasMultipleCarets && TryHandleMultiCaretNav(keyCode, ctrl, shift, alt))
            return true;

        switch (keyCode)
        {
            case 0x20 when ctrl && shift: // Ctrl+Shift+Space — trigger signature help
                ShowSignatureHelp();
                return true;
            case 0x4F when ctrl && shift: // Ctrl+Shift+O — Go to Symbol
                ShowGoToSymbol();
                return true;
            case 0x77 when shift: // Shift+F8 — previous diagnostic
                PreviousDiagnostic();
                return true;
            case 0x77: // F8 — next diagnostic
                NextDiagnostic();
                return true;
            case 0x74 when alt && shift: // Shift+Alt+F5 — previous change
                PreviousChange();
                return true;
            case 0x74 when alt: // Alt+F5 — next change
                NextChange();
                return true;
            case 0x20 when ctrl && !ReadOnly: // Ctrl+Space — trigger autocomplete
                TriggerCompletion();
                return true;
            case 0xBE when ctrl && !ReadOnly: // Ctrl+. — quick fixes / code actions
                ShowCodeActions();
                return true;
            // Bookmark navigation shares F2 with rename, so it moves to the modified chords (the
            // Notepad++ family's own scheme, with "next" displaced to Alt because plain F2 is rename
            // here). These are placed BEFORE the plain-F2 rename case below so a modified press is
            // claimed here first; an unmodified F2 still falls through to rename exactly as before.
            // Navigation, not an edit, so — unlike rename — none of the three are gated on ReadOnly:
            // this app opens files read-only whenever it cannot reproduce them, and bookmarks must
            // still work there.
            case 0x71 when ctrl && !shift && !alt: // Ctrl+F2 — toggle bookmark
                ToggleBookmark();
                return true;
            case 0x71 when alt && !ctrl && !shift: // Alt+F2 — next bookmark
                NextBookmark();
                return true;
            case 0x71 when shift && !ctrl && !alt: // Shift+F2 — previous bookmark
                PreviousBookmark();
                return true;
            case 0x71 when !ReadOnly: // F2 — rename the symbol under the caret
                BeginRename();
                return true;
            case 0x43 when ctrl: // Ctrl+C — copy
                CopySelectionOrAll();
                return true;
            case 0x58 when ctrl && !ReadOnly: // Ctrl+X — cut
                Cut();
                return true;
            case 0x56 when ctrl && !ReadOnly: // Ctrl+V — paste
                Paste();
                return true;
            case 0x5A when ctrl && !ReadOnly && !shift: // Ctrl+Z — undo
                Undo();
                return true;
            case 0x59 when ctrl && !ReadOnly: // Ctrl+Y — redo
            case 0x5A when ctrl && !ReadOnly && shift: // Ctrl+Shift+Z — redo
                Redo();
                return true;
            case 0x41 when ctrl: // Ctrl+A — select all
                SelectAll();
                return true;
            case 0xBB when ctrl: // Ctrl++ — zoom in
            case 0x6B when ctrl: // Ctrl+NumpadAdd
                ZoomIn();
                return true;
            case 0xBD when ctrl: // Ctrl+- — zoom out
            case 0x6D when ctrl: // Ctrl+NumpadSubtract
                ZoomOut();
                return true;
            case 0x30 when ctrl: // Ctrl+0 — reset zoom
                ResetZoom();
                return true;
            case 0x5A when alt: // Alt+Z — toggle word wrap
                WordWrap = !WordWrap;
                return true;
            case 0xBF when ctrl && !ReadOnly: // Ctrl+/ — toggle line comment
                ToggleLineComment();
                return true;
            case 0x41 when alt && shift && !ReadOnly: // Shift+Alt+A — toggle block comment
                ToggleBlockComment();
                return true;

            case 0x46 when ctrl: // Ctrl+F — request find (+ show the built-in bar unless opted out)
                RequestFind();
                return true;
            case 0x48 when ctrl && !ReadOnly: // Ctrl+H — request replace (+ expand the built-in bar's replace row)
                ReplaceRequested?.Invoke();
                if (UseBuiltInFindBar)
                    ShowReplaceBar();
                return true;
            case 0x47 when ctrl: // Ctrl+G — request go-to-line
                GoToLineRequested?.Invoke();
                return true;
            case 0x44 when ctrl && !ReadOnly: // Ctrl+D — select word / add caret at next occurrence
                AddNextOccurrence();
                return true;
            case 0x4C when ctrl && shift && !ReadOnly: // Ctrl+Shift+L — caret on every occurrence
                SelectAllOccurrences();
                return true;
            case 0x4C when ctrl && !shift: // Ctrl+L — select the current line
                SelectCurrentLine();
                return true;
            case 0x72 when _matches.Count > 0: // F3 — next / previous match
                if (shift)
                    FindPrevious();
                else
                    FindNext();
                return true;
            case 0x1B when _signatureActive: // Esc — dismiss signature help
                DismissSignature();
                return true;
            case 0x1B when HasMultipleCarets: // Esc — collapse multi-cursor to one caret
                CollapseCarets();
                return true;
            case 0x1B when IsFindBarVisible: // Esc — close the find bar, focus back, clear search
                CloseFindBar();
                return true;
            case 0x1B when _searchQuery.Length > 0: // Esc — clear active search (no bar / UseBuiltInFindBar=false)
                ClearSearch();
                return true;

            case 0xDD when ctrl: // Ctrl+] — jump to (Shift: select to) the matching bracket
                if (shift)
                    SelectToMatchingBracket();
                else
                    JumpToMatchingBracket();
                return true;

            case 0x09 when !ReadOnly: // Tab / Shift+Tab — indent / outdent
                if (shift)
                    Outdent();
                else
                    Indent();
                return true;

            case 0x08 when !ReadOnly: // Backspace (Ctrl: delete the previous word)
                if (ctrl)
                    DeleteWord(forward: false);
                else
                    DeleteSelectionOrChar(forward: false);
                return true;
            case 0x2E when !ReadOnly: // Delete (Ctrl: delete the next word)
                if (ctrl)
                    DeleteWord(forward: true);
                else
                    DeleteSelectionOrChar(forward: true);
                return true;
            case 0x0D when ctrl && shift && !ReadOnly: // Ctrl+Shift+Enter — open a line above
                InsertLineAbove();
                return true;
            case 0x0D when ctrl && !ReadOnly: // Ctrl+Enter — open a line below
                InsertLineBelow();
                return true;
            case 0x0D when !ReadOnly: // Enter
                InsertNewLine();
                return true;
            case 0x54 when ctrl && !ReadOnly: // Ctrl+T — transpose characters
                TransposeChars();
                return true;

            case 0x26 when ctrl && alt && !ReadOnly: // Ctrl+Alt+Up — add a caret above
                AddCaretAbove();
                return true;
            case 0x28 when ctrl && alt && !ReadOnly: // Ctrl+Alt+Down — add a caret below
                AddCaretBelow();
                return true;
            case 0x26 when alt && !ReadOnly: // Alt+Up — move line up / Shift+Alt+Up — duplicate up
                if (shift)
                    DuplicateLines(below: false);
                else
                    MoveLines(down: false);
                return true;
            case 0x28 when alt && !ReadOnly: // Alt+Down — move line down / Shift+Alt+Down — duplicate down
                if (shift)
                    DuplicateLines(below: true);
                else
                    MoveLines(down: true);
                return true;
            case 0x4B when ctrl && shift && !ReadOnly: // Ctrl+Shift+K — delete line(s)
                DeleteLines();
                return true;
            case 0x4A when ctrl && !ReadOnly: // Ctrl+J — join lines
                JoinLines();
                return true;

            case 0x27 when alt && shift: // Shift+Alt+Right — expand selection
                ExpandSelection();
                return true;
            case 0x25 when alt && shift: // Shift+Alt+Left — shrink selection
                ShrinkSelection();
                return true;

            case 0x25: // Left
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(PrevWord(_caretLine, _caretCol), shift);
                else if (!shift && _hasSelection)
                {
                    var (sL, sC, _, _) = OrderedSelection();
                    MoveCaret(sL, sC, false);
                }
                else
                    MoveCaret(StepLeft(_caretLine, _caretCol), shift);
                return true;

            case 0x27: // Right
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(NextWord(_caretLine, _caretCol), shift);
                else if (!shift && _hasSelection)
                {
                    var (_, _, eL, eC) = OrderedSelection();
                    MoveCaret(eL, eC, false);
                }
                else
                    MoveCaret(StepRight(_caretLine, _caretCol), shift);
                return true;

            case 0x26: // Up
                _coalesceBroken = true;
                MoveVertical(-1, shift);
                return true;
            case 0x28: // Down
                _coalesceBroken = true;
                MoveVertical(1, shift);
                return true;
            case 0x21: // PageUp
                _coalesceBroken = true;
                MoveVertical(-VisibleLineCount(), shift);
                return true;
            case 0x22: // PageDown
                _coalesceBroken = true;
                MoveVertical(VisibleLineCount(), shift);
                return true;

            case 0x24: // Home — smart: first non-whitespace, then column 0
                _coalesceBroken = true;
                MoveCaret(ctrl ? 0 : _caretLine, ctrl ? 0 : SmartHomeColumn(_caretLine), shift);
                return true;
            case 0x23: // End
                _coalesceBroken = true;
                if (ctrl)
                    MoveCaret(last, _document.GetLine(last).Length, shift);
                else
                    MoveCaret(_caretLine, _document.GetLine(_caretLine).Length, shift);
                return true;
        }

        // Nothing above claimed the key (e.g. a plain F1, or a Ctrl/Alt combo not mapped to a
        // command) — let it bubble to an ancestor (MS-2: Esc reaching an enclosing ModalDialog).
        return false;
    }

    // ── Scrolling ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        EnsureInputLayout();
        DismissHover();
        DismissPeek();
        if (horizontal)
        {
            if (_maxScrollX <= 0)
                return false;
            int amt = (int)Math.Round((double)delta / 120 * 3 * _charWidth);
            if (!_hScroller.ScrollByPixels(amt, _maxScrollX))
                return false;
        }
        else
        {
            if (_maxScrollY <= 0)
                return false;
            int amtY = (int)Math.Round((double)delta / 120 * 3 * _lineHeight);
            if (!_vScroller.ScrollByPixels(amtY, _maxScrollY))
                return false;
        }
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        return true;
    }

    private void AutoScrollForDrag(int x, int y)
    {
        bool outside = y < _textTop || y > _textTop + _viewTextH || x < _textX || x > _textX + _viewTextW;
        if (!outside)
            return;

        // Throttle so the scroll speed is bounded by wall-clock, not the mouse-message rate.
        long now = Environment.TickCount64;
        if (now - _lastAutoScrollTick < AutoScrollIntervalMs)
            return;
        _lastAutoScrollTick = now;

        int step = Math.Max(1, _lineHeight);
        if (y < _textTop)
            _vScroller.SnapTo(Math.Max(0, _scrollY - step));
        else if (y > _textTop + _viewTextH)
            _vScroller.SnapTo(Math.Min(_maxScrollY, _scrollY + step));
        if (x < _textX)
            _hScroller.SnapTo(Math.Max(0, _scrollX - (int)(_charWidth * 4)));
        else if (x > _textX + _viewTextW)
            _hScroller.SnapTo(Math.Min(_maxScrollX, _scrollX + (int)(_charWidth * 4)));
    }

    // ── Caret navigation ──

    /// <summary>Current caret line (0-based).</summary>
    public int CaretLine => _caretLine;

    /// <summary>Current caret column (0-based raw character index).</summary>
    public int CaretColumn => _caretCol;

    /// <summary>Whether a non-empty selection currently exists.</summary>
    public bool HasSelection => _hasSelection;

    /// <summary>The selected text, or empty when there is no selection.</summary>
    public string SelectedText => _hasSelection ? ExtractSelection() : string.Empty;

    /// <summary>Number of characters currently selected (0 when there is no selection).</summary>
    public int SelectionLength
    {
        get
        {
            if (!_hasSelection)
                return 0;
            // Count from the ordered coordinates without materializing the selected text.
            var (sL, sC, eL, eC) = OrderedSelection();
            if (sL == eL)
                return eC - sC;
            int len = _document.GetLine(sL).Length - sC + 1; // +1 for the line's trailing newline
            for (int i = sL + 1; i < eL; i++)
                len += _document.GetLine(i).Length + 1;
            return len + eC;
        }
    }

    private int VisibleLineCount() => Math.Max(1, _viewTextH / Math.Max(1, _lineHeight));

    private void MoveCaret((int Line, int Col) pos, bool extend) => MoveCaret(pos.Line, pos.Col, extend);

    private void MoveCaret(int line, int col, bool extend, bool updateDesired = true)
    {
        int lc = _document.LineCount;
        _caretLine = Math.Clamp(line, 0, lc - 1);
        _caretCol = Math.Clamp(col, 0, _document.GetLine(_caretLine).Length);
        if (!extend)
        {
            _anchorLine = _caretLine;
            _anchorCol = _caretCol;
        }
        _hasSelection = _anchorLine != _caretLine || _anchorCol != _caretCol;
        if (updateDesired)
            _desiredCol = VisualColumn(_document.GetLine(_caretLine), _caretCol);
        RestartBlink(); // any caret activity shows the caret solid, then resumes blinking after a pause
        DismissHover(); // a moving caret dismisses any hover tooltip
        if (_completionActive)
            RefreshCompletion(); // re-filter as the prefix grows/shrinks, or dismiss when the caret leaves
        if (_signatureActive)
            UpdateSignatureHelp(trigger: false); // re-count the active argument, or dismiss when the caret leaves the call
        EnsureCaretVisible();
        Invalidate();
        RaiseStateChanged();
    }

    private void MoveVertical(int deltaLines, bool extend)
    {
        // Move by VISUAL rows: skips folded regions and steps between wrap segments, preserving screen column.
        int curRow = LineColToRow(_caretLine, _caretCol);
        int screenCol = Math.Max(0, _desiredCol - RowSegBase(curRow)); // desired column relative to the row's start
        int targetRow = Math.Clamp(curRow + deltaLines, 0, Math.Max(0, VisibleRowCount() - 1));
        if (IsLensRow(targetRow))
        {
            // A code-lens annotation row holds no caret-addressable text. Step past it in the travel direction,
            // then reverse off a boundary (e.g. a lens on the first line when moving up) to a real text row.
            int dir = deltaLines < 0 ? -1 : 1;
            while (IsLensRow(targetRow) && targetRow + dir >= 0 && targetRow + dir < VisibleRowCount())
                targetRow += dir;
            while (IsLensRow(targetRow) && targetRow - dir >= 0 && targetRow - dir < VisibleRowCount())
                targetRow -= dir;
        }
        int target = RowToLine(targetRow);
        int col = RawIndexFromVisualColumn(_document.GetLine(target), RowSegBase(targetRow) + screenCol);
        col = Math.Clamp(col, RowStart(targetRow), RowEnd(targetRow));
        MoveCaret(target, col, extend, updateDesired: false);
    }

    private int SmartHomeColumn(int line)
    {
        string s = _document.GetLine(line);
        int firstNonWs = 0;
        while (firstNonWs < s.Length && (s[firstNonWs] == ' ' || s[firstNonWs] == '\t'))
            firstNonWs++;
        if (firstNonWs == s.Length)
            return 0; // blank/whitespace-only line
        return _caretCol == firstNonWs ? 0 : firstNonWs;
    }

    private (int Line, int Col) StepLeft(int line, int col)
    {
        if (col > 0)
        {
            // A non-BMP character occupies two UTF-16 code units; stepping one unit would
            // leave the caret between them and split it on the next delete.
            string s = _document.GetLine(line);
            int step = col >= 2 && char.IsLowSurrogate(s[col - 1]) && char.IsHighSurrogate(s[col - 2]) ? 2 : 1;
            return (line, col - step);
        }
        if (line > 0)
            return (line - 1, _document.GetLine(line - 1).Length);
        return (0, 0);
    }

    private (int Line, int Col) StepRight(int line, int col)
    {
        string s = _document.GetLine(line);
        int len = s.Length;
        if (col < len)
        {
            int step = col + 1 < len && char.IsHighSurrogate(s[col]) && char.IsLowSurrogate(s[col + 1]) ? 2 : 1;
            return (line, col + step);
        }
        if (line < _document.LineCount - 1)
            return (line + 1, 0);
        return (line, len);
    }

    private (int Line, int Col) PrevWord(int line, int col)
    {
        if (col == 0)
            return StepLeft(line, col);
        string s = _document.GetLine(line);
        int i = col;
        while (i > 0 && char.IsWhiteSpace(s[i - 1]))
            i--;
        while (i > 0 && IsWordChar(s[i - 1]))
            i--;
        return (line, i == col ? Math.Max(0, col - 1) : i);
    }

    private (int Line, int Col) NextWord(int line, int col)
    {
        string s = _document.GetLine(line);
        if (col >= s.Length)
            return StepRight(line, col);
        int i = col;
        while (i < s.Length && IsWordChar(s[i]))
            i++;
        while (i < s.Length && char.IsWhiteSpace(s[i]))
            i++;
        return (line, i == col ? Math.Min(s.Length, col + 1) : i);
    }

    private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private void EnsureCaretVisible()
    {
        // Skip until a real layout exists; the first paint computes the viewport and re-checks.
        if (_lineHeight <= 0 || _charWidth <= 0 || _viewTextW <= 0 || _viewTextH <= 0)
            return;

        int top = LineColToRow(_caretLine, _caretCol) * _lineHeight;
        if (top < _scrollY)
            _vScroller.SnapTo(top);
        else if (top + _lineHeight > _scrollY + _viewTextH)
            _vScroller.SnapTo(top + _lineHeight - _viewTextH);

        int cx = (int)(VisualColumn(_document.GetLine(_caretLine), _caretCol) * _charWidth);
        int margin = (int)(_charWidth * 2);
        if (cx - margin < _scrollX)
            _hScroller.SnapTo(cx - margin);
        else if (cx + margin > _scrollX + _viewTextW)
            _hScroller.SnapTo(cx + margin - _viewTextW);

        // Clamp against freshly-computed content extents (an edit may have changed line count / width).
        int maxY = Math.Max(0, VisibleRowCount() * _lineHeight - _viewTextH);
        int maxX = Math.Max(0, (int)Math.Ceiling(_maxLineCols * _charWidth) - _viewTextW);
        _hScroller.SnapTo(Math.Clamp(_scrollX, 0, maxX));
        _vScroller.SnapTo(Math.Clamp(_scrollY, 0, maxY));
    }
}
