using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Mvvm;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Win32UI.Core;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;

namespace Darkraise.Win32UI.Controls.Web;

// Pointer, wheel and keys mapped onto the page (UX-1 to UX-9): positions become CSS pixels of the viewport, keys the names
// and codes of the DOM. The page hears every key first; what it leaves is the control's: zoom, copy, Tab out of the page.
public sealed partial class WebView
{
    // A wheel notch scrolls three 16-pixel lines (UX-1).
    private const float NotchPixels = 48;
    private const int WheelNotch = 120;

    // Windows' defaults for a double click: within 500 ms and 4 pixels of the last press.
    private static readonly TimeSpan DoubleClickTime = TimeSpan.FromMilliseconds(500);
    private const int DoubleClickDistance = 4;

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLeftWindows = 0x5B;
    private const int VkRightWindows = 0x5C;

    // Holds the first half of a character outside the basic plane, which WM_CHAR brings in two messages.
    private char _highSurrogate;

    // The buttons down, in the order they were pressed.
    private readonly List<WebPointerButton> _held = [];
    private int _clicks;
    private TimeSpan _lastPressTime;
    private (int X, int Y) _lastPressAt;
    private MouseButton _lastPressButton;
    private (float PointerY, float ScrollY, float Ratio)? _thumbDrag;

    // The part of a notch a touchpad or a fine wheel has zoomed by since the last step.
    private float _zoomNotches;

    // The live editor is handling a key the page heard before it opened the editor for it.
    private bool _repeatsKey;

    /// <inheritdoc/>
    protected internal override bool WantsTabKey => _frame is not null;

    /// <inheritdoc/>
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_page is null || _frame is null)
            return;
        (float cssX, float cssY) = ToCss(x, y);
        if (_thumbDrag is { } drag)
        {
            float target = drag.ScrollY + (cssY - drag.PointerY) * drag.Ratio;
            _page.ScrollBy(0, target - _frame.ScrollY);
            Pump();
            return;
        }
        bool overBar = OverlayScrollbar.Strip(PagePort, vertical: true, (float)_zoom).Contains(cssX, cssY);
        if (overBar != _bars.IsHovered(null))
        {
            _bars.PointerOver(null, overBar);
            Invalidate();
        }
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, cssX, cssY, Held, Modifiers()));
        Pump();
    }

    private WebPointerButton Held => _held.Count > 0 ? _held[0] : WebPointerButton.None;

    // The live editor lies over its field as a child of this view, and the pointer over it is over the page: scripts and
    // :hover follow it, and a press in it clicks the field. The secondary button opens the editor's own menu. The answer to a
    // press is whether the editor acts on it too.
    internal bool EditorPointer(HostPointerInput input)
    {
        if (_page is null || _frame is null || _editor is not { } editor)
            return false;
        (float cssX, float cssY) = ToCss(editor.X + input.X, editor.Y + input.Y);
        switch (input.Kind)
        {
            case HostPointerKind.Leave:
                if (!ReferenceEquals(HoverTarget, this))
                    _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Leave, 0, 0));
                break;
            case HostPointerKind.Move:
                _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, cssX, cssY, Held, Modifiers()));
                break;
            case HostPointerKind.Down when input.Button != MouseButton.Right:
                CountClick(input.Button, editor.X + input.X, editor.Y + input.Y);
                Hold(input.Button);
                // Before the page hears of the press: a message box of its script then takes the mouse from this view, which
                // is told, and the release of a press the editor does not act on comes here.
                SettleMouse();
                _page.DispatchPointer(
                    new WebPointerEvent(WebPointerAction.Down, cssX, cssY, ButtonOf(input.Button), Modifiers(), _clicks)
                );
                Pump();
                return input.Button != MouseButton.Left || PressesEditor;
            case HostPointerKind.Up:
                bool held = _held.Remove(ButtonOf(input.Button));
                SettleMouse();
                if (!held)
                    return true;
                _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, cssX, cssY, ButtonOf(input.Button), Modifiers()));
                break;
            case HostPointerKind.Cancel:
                CancelPress();
                return false;
            default:
                return true;
        }
        Pump();
        return true;
    }

    // Whether the primary button is down for the field the live editor lies over: not when a script cancelled the press, or
    // its message box took the mouse.
    private bool PressesEditor =>
        _held.Contains(WebPointerButton.Primary)
        && _page?.PressedField is { } pressed
        && ReferenceEquals(pressed.Element, _edited);

    // This view or its live editor has the mouse for as long as one of the buttons is down.
    private void SettleMouse()
    {
        if (_held.Count == 0 && _thumbDrag is null)
        {
            if (HasMouseCapture)
                ReleaseMouseCapture();
        }
        else if (!HasMouseCapture && _editor is not { HasMouseCapture: true })
            CaptureMouse();
    }

    // Where the pointer goes as it leaves a control, while that control is told.
    private Control? HoverTarget => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.IncomingHoverTarget;

    private void Hold(MouseButton button)
    {
        WebPointerButton held = ButtonOf(button);
        if (!_held.Contains(held))
            _held.Add(held);
    }

    /// <inheritdoc/>
    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_page is null)
            return;
        if (_bars.IsHovered(null))
        {
            _bars.PointerOver(null, false);
            Invalidate();
        }
        // Onto the live editor the pointer stays in the page, which hears of its move there.
        if (_editor is { } editor && ReferenceEquals(HoverTarget, editor))
            return;
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Leave, 0, 0));
        Pump();
    }

    /// <inheritdoc/>
    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (_page is null || _frame is null)
            return;
        CountClick(button, x, y);
        (float cssX, float cssY) = ToCss(x, y);
        if (button == MouseButton.Left && StartThumbDrag(cssX, cssY))
            return;
        Hold(button);
        CaptureMouse();
        Control? open = IsEditorHidden ? null : _editor;
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, cssX, cssY, ButtonOf(button), Modifiers(), _clicks));
        Pump();
        if (button != MouseButton.Left || _editor is not TextBox box || !PressesEditor)
            return;
        // The press that opened the live editor goes on in it: the page has placed the caret, which the pointer selects from.
        if (!ReferenceEquals(box, open))
        {
            box.TakePress(x - box.X, y - box.Y);
            return;
        }
        // On its field's padding, beside the open editor, a press is the editor's as well, and so is the focus, which the
        // router would otherwise give this view.
        box.Focus();
        box.PressAt(x - box.X, y - box.Y);
    }

    /// <inheritdoc/>
    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
        {
            if (_thumbDrag is not null)
            {
                _thumbDrag = null;
                SettleMouse();
                return;
            }
            // A popover brings the release to where the button went down, not to the editor that took the press over.
            (_editor as TextBox)?.EndPress();
        }
        // Before the page is looked at: a load may have failed since the press.
        _held.Remove(ButtonOf(button));
        SettleMouse();
        if (_page is null || _frame is null)
            return;
        (float cssX, float cssY) = ToCss(x, y);
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, cssX, cssY, ButtonOf(button), Modifiers()));
        Pump();
    }

    /// <inheritdoc/>
    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _thumbDrag = null;
        CancelPress();
    }

    // The release never comes: the press ends without a click, also when a message box of the page took the capture.
    private void CancelPress()
    {
        _held.Clear();
        SettleMouse();
        if (_page is null)
            return;
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Cancel, 0, 0));
        Pump();
    }

    /// <inheritdoc/>
    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (_page is null || _frame is null || e.Delta == 0)
            return false;
        (float localX, float localY) = CoordinateMapper.FromWindow(this, e.X, e.Y);
        (float cssX, float cssY) = ToCss((int)localX, (int)localY);
        // Positive is to the right for a horizontal wheel, and away from the user, so up or left, for any other.
        bool rightward = e.Horizontal && (e.Modifiers & KeyModifiers.Shift) == 0;
        float notches = (rightward ? e.Delta : -e.Delta) / (float)WheelNotch;
        var wheel = new WebPointerEvent(WebPointerAction.Wheel, cssX, cssY, Modifiers: Modifiers())
        {
            DeltaX = e.Horizontal ? notches * NotchPixels : 0,
            DeltaY = e.Horizontal ? 0 : notches * NotchPixels,
        };
        bool zooms = (e.Modifiers & KeyModifiers.Ctrl) != 0;
        if (zooms)
            wheel = wheel with { Modifiers = wheel.Modifiers | WebModifiers.Control };
        bool used = _page.DispatchPointer(wheel);
        Pump();
        if (!zooms || used)
            return used;
        // As in Chrome: one step for each message that brings the sum to a notch, rounded.
        _zoomNotches += e.Delta / (float)WheelNotch;
        float whole = MathF.Round(_zoomNotches, MidpointRounding.AwayFromZero);
        _zoomNotches -= whole;
        if (whole != 0)
            SetZoom(WebZoom.Step(_zoom, Math.Sign(whole)), cssX, cssY);
        return true;
    }

    /// <inheritdoc/>
    protected internal override bool OnKeyDown(int keyCode)
    {
        // What the live editor does not use comes up to its parent, after the page heard it (EditorKeyDown).
        if (
            _page is not { } page
            || _frame is null
            || _editor is { IsFocused: true }
            || KeyOf(keyCode, isDown: true) is not { } key
        )
            return base.OnKeyDown(keyCode);
        Window? window = OwnerWindow ?? FindOwnerWindow();
        bool used = Press(key);
        // A key used as a command types nothing, least of all into the field it moved the focus to.
        if (used)
            window?.DropQueuedChar();
        // The page opened the live editor again for the key, which edits its text.
        else if (_editor is TextBox { IsFocused: true } box)
        {
            RepeatKeyIn(box, window);
            return true;
        }
        return used || TypesInto(_page, key) || base.OnKeyDown(keyCode);
    }

    private void RepeatKeyIn(TextBox box, Window? window)
    {
        if (window is null)
            return;
        (int virtualKey, IntPtr flags) = window.LastKeyMessage;
        _repeatsKey = true;
        try
        {
            SendKeyToEditor(box, virtualKey, flags);
        }
        finally
        {
            _repeatsKey = false;
        }
    }

    /// <inheritdoc/>
    protected internal override void OnKeyUp(int keyCode)
    {
        base.OnKeyUp(keyCode);
        ReleaseKey(keyCode);
    }

    /// <inheritdoc/>
    protected internal override bool TakesTextInput =>
        _page?.FocusedField is { Kind: FormFieldKind.TextField or FormFieldKind.TextArea };

    /// <inheritdoc/>
    protected internal override void OnChar(char c)
    {
        base.OnChar(c);
        char high = _highSurrogate;
        _highSurrogate = char.IsHighSurrogate(c) ? c : '\0';
        if (_page is null || char.IsControl(c) || char.IsHighSurrogate(c) || !TakesTextInput)
            return;
        if (!char.IsLowSurrogate(c))
            _page.DispatchTextInput(c.ToString());
        else if (high != '\0')
            _page.DispatchTextInput(new string([high, c]));
        Pump();
    }

    // The key an input method took, of which the page hears nothing (VK_PROCESSKEY).
    private const int ProcessKey = 0xE5;

    // A key pressed in the live editor, before the editor acts on it. True keeps it from the editor.
    internal bool EditorKeyDown(int keyCode)
    {
        if (keyCode == ProcessKey)
        {
            _page?.ShowEditedField();
            Pump();
            return false;
        }
        if (_repeatsKey || _page is null || KeyOf(keyCode, isDown: true) is not { } key)
            return false;
        Window? window = OwnerWindow ?? FindOwnerWindow();
        if (!Press(key, inEditor: true))
            return false;
        window?.DropQueuedChar();
        // Without a focused element the focus has left the control, to where MoveFocusOut put it.
        if (key.Key == "Tab" && _page is { FocusedElement: not null } page && TextFieldOf(page) is null)
            window?.InputRouter?.SetFocus(this, focusVisible: true);
        return true;
    }

    // A key released here or in the live editor.
    internal void ReleaseKey(int keyCode)
    {
        if (_page is null || _frame is null || KeyOf(keyCode, isDown: false) is not { } key)
            return;
        _page.DispatchKeyUp(key);
        Pump();
    }

    /// <summary>
    /// Presses and releases a key as the keyboard does, typing its character into the focused text field when it has one:
    /// the page's scripts hear it, Tab moves the focus through the page and then out of this control, and what the page
    /// leaves zooms, finds or copies (UX-2, UX-3, UX-6, UX-9). A key that edits text (an arrow, Backspace) does nothing while a
    /// live editor is open, which takes such keys from the keyboard itself.
    /// </summary>
    /// <param name="key">The DOM key name: <c>Tab</c>, <c>Enter</c>, <c>" "</c>, <c>ArrowDown</c>, <c>PageUp</c>, a character.</param>
    /// <param name="modifiers">The modifier keys held.</param>
    /// <returns>Whether the page or the control used the key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    public bool PressKey(string key, WebModifiers modifiers = WebModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_page is not { } page || _frame is null)
            return false;
        var press = new WebKeyEvent(key, modifiers);
        bool used = Press(press);
        if (!used && TypesInto(_page, press))
            used = _page!.DispatchTextInput(key);
        if (ReferenceEquals(page, _page))
            page.DispatchKeyUp(press);
        Pump();
        return used;
    }

    // Gives a key to the page, whose scripts may refuse it, and does what the control does with one the page leaves. Copying
    // is the live editor's own while it is open.
    private bool Press(WebKeyEvent key, bool inEditor = false)
    {
        if (_page is not { } page)
            return false;
        bool used = page.DispatchKey(key);
        // First, because it closes the live editor: while that is a child, the stop before it is this view.
        Pump();
        if (used || !ReferenceEquals(page, _page))
            return used;
        WebModifiers held = key.Modifiers & ~WebModifiers.Shift;
        if (key.Key == "Tab" && held == WebModifiers.None)
        {
            MoveFocusOut((key.Modifiers & WebModifiers.Shift) != 0);
            return true;
        }
        if (FindsBy(key))
            return true;
        if (key.Key == "Escape" && !page.IsComplete)
        {
            StopLoading();
            return true;
        }
        if (held != WebModifiers.Control)
            return false;
        if (ZoomStep(key) is { } step)
        {
            SetZoom(step == 0 ? 1 : WebZoom.Step(_zoom, step), 0, 0);
            return true;
        }
        if (inEditor || _editor is { IsFocused: true } || !Copies(key))
            return false;
        Copy();
        return true;
    }

    // Ctrl+C, by the key's place on any layout, and Ctrl+Insert.
    private static bool Copies(WebKeyEvent key) =>
        key.KeyCode == 'C' || key is { KeyCode: null, Key: "c" } or { Key: "Insert", Modifiers: WebModifiers.Control };

    private static HtmlElement? TextFieldOf(WebPage page) =>
        page.FocusedField is { Kind: FormFieldKind.TextField or FormFieldKind.TextArea } field ? field.Element : null;

    // What is selected in the page's focused text field, as far as it may be copied; null where nothing is.
    private string? SelectedInField()
    {
        if (_page is not { FocusedField: { } field } page || TextFieldOf(page) is not { } element)
            return null;
        if (field.SelectionStart >= field.SelectionEnd)
            return null;
        bool isPassword = string.Equals(element.GetAttributeValue("type"), "password", StringComparison.OrdinalIgnoreCase);
        return isPassword ? "" : field.Value[field.SelectionStart..field.SelectionEnd];
    }

    // Whether a key types its character into the page's focused text field.
    private static bool TypesInto(WebPage? page, WebKeyEvent key) =>
        (key.Key.Length == 1 || key.Key.Length == 2 && char.IsSurrogatePair(key.Key, 0))
        && (key.Modifiers & ~WebModifiers.Shift) == 0
        && page is not null
        && TextFieldOf(page) is not null;

    private WebKeyEvent? KeyOf(int keyCode, bool isDown)
    {
        WebModifiers modifiers = Modifiers();
        // The window sends Alt+Down under a code of its own.
        if (keyCode == VirtualKeys.AltDown)
            (keyCode, modifiers) = (VirtualKeys.Down, modifiers | WebModifiers.Alt);
        (int virtualKey, IntPtr flags) = (OwnerWindow ?? FindOwnerWindow())?.LastKeyMessage ?? default;
        return WebKeys.Describe(keyCode, virtualKey == keyCode ? flags : 0, isDown, modifiers, CharacterOf);
    }

    /// <summary>Moves the pointer over the centre of the first element matching a selector, as hovering it does.</summary>
    /// <param name="selectors">A CSS selector list.</param>
    /// <returns>Whether an element with a box matched.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public bool HoverElement(string selectors)
    {
        if (_page?.BoxOf(selectors) is not { } box)
            return false;
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, Centre(box).X, Centre(box).Y));
        Pump();
        return true;
    }

    /// <summary>Clicks the centre of the first element matching a selector with the primary button.</summary>
    /// <param name="selectors">A CSS selector list.</param>
    /// <returns>Whether an element with a box matched.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public bool ClickElement(string selectors)
    {
        if (_page?.BoxOf(selectors) is not { } box)
            return false;
        (float x, float y) = Centre(box);
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, x, y, WebPointerButton.Primary));
        // A host that hears of a navigation from the press may have unloaded the page.
        _page?.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, x, y, WebPointerButton.Primary));
        Pump();
        return true;
    }

    /// <summary>Moves the focus to the first element matching a selector as Tab does, showing its focus ring.</summary>
    /// <param name="selectors">A CSS selector list.</param>
    /// <returns>Whether the element took the focus.</returns>
    /// <exception cref="FormatException"><paramref name="selectors"/> is not a valid selector list.</exception>
    public bool FocusElement(string selectors)
    {
        if (_page is null || !_page.FocusElement(selectors))
            return false;
        // The host asks for the focus: the field's editor takes it from whatever else in the window has it.
        if (!HoldsFocus)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this);
        Pump();
        return true;
    }

    /// <summary>
    /// Selects the text from the start of the first element matching one selector to the end of the first matching
    /// another, as dragging across them does.
    /// </summary>
    /// <param name="fromSelectors">Where the selection starts.</param>
    /// <param name="toSelectors">Where it ends.</param>
    /// <returns>Whether both elements have a box.</returns>
    /// <exception cref="FormatException">A selector list is not valid.</exception>
    public bool SelectElements(string fromSelectors, string toSelectors)
    {
        if (_page?.BoxOf(fromSelectors) is not { } from || _page.BoxOf(toSelectors) is not { } to)
            return false;
        (float startX, float startY) = (from.X + 1, from.Y + Math.Min(from.Height / 2, 8));
        (float endX, float endY) = (to.Right - 1, to.Bottom - Math.Min(to.Height / 2, 4));
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, startX, startY, WebPointerButton.Primary));
        _page?.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, endX, endY, WebPointerButton.Primary));
        _page?.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, endX, endY, WebPointerButton.Primary));
        Pump();
        return true;
    }

    private static (float X, float Y) Centre(DisplayRect box) => (box.X + box.Width / 2, box.Y + box.Height / 2);

    private (float X, float Y) ToCss(int x, int y)
    {
        Rectangle content = LocalContentBox();
        float zoom = (float)_zoom;
        return ((x - content.X) / zoom, (y - content.Y) / zoom);
    }

    private DisplayRect PagePort => _frame is { } frame ? new DisplayRect(0, 0, frame.Width, frame.Height) : default;

    // A press on the page's vertical thumb drags it: the page moves by the pointer's travel scaled from the track.
    private bool StartThumbDrag(float x, float y)
    {
        if (_frame is not { } frame || !_bars.IsVisible(null, Host.Now))
            return false;
        float zoom = (float)_zoom;
        bool scrollsX = frame.ScrollWidth > frame.Width + 0.5f;
        if (
            OverlayScrollbar.Thumb(PagePort, frame.ScrollY, frame.ScrollHeight, true, scrollsX, zoom, hovered: true)
                is not { } thumb
            || !OverlayScrollbar.Strip(PagePort, vertical: true, zoom).Contains(x, y)
            || y < thumb.Y
            || y > thumb.Bottom
        )
            return false;
        float travel = frame.Height - thumb.Height;
        float ratio = travel > 0 ? (frame.ScrollHeight - frame.Height) / travel : 0;
        _thumbDrag = (y, frame.ScrollY, ratio);
        CaptureMouse();
        return true;
    }

    private void CountClick(MouseButton button, int x, int y)
    {
        TimeSpan now = Host.Now;
        bool again =
            button == _lastPressButton
            && _clicks > 0
            && now - _lastPressTime <= DoubleClickTime
            && Math.Abs(x - _lastPressAt.X) <= DoubleClickDistance
            && Math.Abs(y - _lastPressAt.Y) <= DoubleClickDistance;
        _clicks = again ? _clicks + 1 : 1;
        _lastPressTime = now;
        _lastPressAt = (x, y);
        _lastPressButton = button;
    }

    private static WebPointerButton ButtonOf(MouseButton button) =>
        button switch
        {
            MouseButton.Left => WebPointerButton.Primary,
            MouseButton.Middle => WebPointerButton.Middle,
            _ => WebPointerButton.Secondary,
        };

    // Ctrl with = or + steps the zoom up, - down, and 0 resets it (UX-6), by the key's place on any layout.
    private static int? ZoomStep(WebKeyEvent key) =>
        (key.KeyCode, key.Key) switch
        {
            (0xBB or 0x6B, _) or (null, "=" or "+") => 1,
            (0xBD or 0x6D, _) or (null, "-") => -1,
            (0x30 or 0x60, _) or (null, "0") => 0,
            _ => null,
        };

    private static WebModifiers ReadModifiers()
    {
        var modifiers = WebModifiers.None;
        if (InputState.IsKeyDown(VkShift))
            modifiers |= WebModifiers.Shift;
        if (InputState.IsKeyDown(VkControl))
            modifiers |= WebModifiers.Control;
        if (InputState.IsKeyDown(VkMenu))
            modifiers |= WebModifiers.Alt;
        if (InputState.IsKeyDown(VkLeftWindows) || InputState.IsKeyDown(VkRightWindows))
            modifiers |= WebModifiers.Meta;
        return modifiers;
    }

    private void SyncCursor()
    {
        CursorType cursor = (_page?.Cursor ?? "default") switch
        {
            "pointer" => CursorType.Hand,
            "text" or "vertical-text" => CursorType.IBeam,
            "crosshair" => CursorType.Cross,
            "move" or "all-scroll" or "grab" or "grabbing" => CursorType.SizeAll,
            "wait" or "progress" => CursorType.Wait,
            "not-allowed" or "no-drop" => CursorType.No,
            "help" => CursorType.Help,
            "ew-resize" or "col-resize" or "e-resize" or "w-resize" => CursorType.SizeWE,
            "ns-resize" or "row-resize" or "n-resize" or "s-resize" => CursorType.SizeNS,
            "nwse-resize" or "nw-resize" or "se-resize" => CursorType.SizeNWSE,
            "nesw-resize" or "ne-resize" or "sw-resize" => CursorType.SizeNESW,
            "none" => CursorType.None,
            _ => CursorType.Arrow,
        };
        if (cursor == CurrentCursor)
            return;
        CurrentCursor = cursor;
        Cursor = cursor;
        ApplyCursorNow();
    }

    // The select's options as a menu under its box (UX-3a): the menu moves with the arrows, Enter or a click chooses,
    // Escape closes it unchanged.
    private void ShowSelectPopup(FormFieldState select, Rectangle at)
    {
        ContextMenu menu = OptionsMenu(select);
        menu.Closed += menu.Dispose;
        (IntPtr host, float hostX, float hostY, float scaleX, float scaleY) = CoordinateMapper.ToHwndClient(this);
        if (host == IntPtr.Zero)
            return;
        float dpi = DpiUtil.ScaleFor(host);
        var point = new Core.POINT
        {
            X = DpiUtil.ToPhysical((int)(hostX + at.X * scaleX), dpi),
            Y = DpiUtil.ToPhysical((int)(hostY + at.Bottom * scaleY), dpi),
        };
        NativeMethods.ClientToScreen(host, ref point);
        menu.Show(host, point.X, point.Y, this);
    }

    internal ContextMenu OptionsMenu(FormFieldState select)
    {
        var menu = new ContextMenu { OpensOn = select.SelectedIndex };
        IReadOnlyList<Darkraise.Text.Html.Core.HtmlElement> options = select.Element.QuerySelectorAll("option");
        for (int i = 0; i < select.Options.Count; i++)
        {
            int index = i;
            menu.Items.Add(
                new MenuItem
                {
                    Text = select.Options[i],
                    IsChecked = i == select.SelectedIndex,
                    IsEnabled = options.Count != select.Options.Count || !options[i].Matches(":disabled"),
                    Command = new RelayCommand(() => ChooseOption(select, index)),
                }
            );
        }
        return menu;
    }
}
