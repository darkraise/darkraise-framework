using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Mvvm;
using Darkraise.Web;
using Darkraise.Win32UI.Core;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;

namespace Darkraise.Win32UI.Controls.Web;

// Pointer, wheel and keys mapped onto the page (UX-1 to UX-9): positions become CSS pixels of the viewport, keys DOM
// key names; the control keeps zoom, copy, Tab leaving the page and the select popup.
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

    private WebPointerButton _held;
    private int _clicks;
    private TimeSpan _lastPressTime;
    private (int X, int Y) _lastPressAt;
    private MouseButton _lastPressButton;
    private (float PointerY, float ScrollY, float Ratio)? _thumbDrag;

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
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, cssX, cssY, _held, Modifiers()));
        Pump();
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
        _held = ButtonOf(button);
        CaptureMouse();
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, cssX, cssY, _held, Modifiers(), _clicks));
        Pump();
    }

    /// <inheritdoc/>
    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (_thumbDrag is not null)
        {
            _thumbDrag = null;
            ReleaseMouseCapture();
            return;
        }
        // Before the page is looked at: a load may have failed since the press.
        _held = WebPointerButton.None;
        ReleaseMouseCapture();
        if (_page is null || _frame is null)
            return;
        (float cssX, float cssY) = ToCss(x, y);
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, cssX, cssY, ButtonOf(button), Modifiers()));
        Pump();
        // A navigation handler may have closed the page.
        if (button == MouseButton.Left && _page?.HitTest(cssX, cssY) is { } hit)
            OpenPopupIfSelect(hit);
    }

    /// <inheritdoc/>
    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        _thumbDrag = null;
    }

    /// <inheritdoc/>
    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (_page is null || _frame is null || e.Delta == 0)
            return false;
        (float localX, float localY) = CoordinateMapper.FromWindow(this, e.X, e.Y);
        (float cssX, float cssY) = ToCss((int)localX, (int)localY);
        if ((e.Modifiers & KeyModifiers.Ctrl) != 0)
        {
            double next = WebZoom.Step(_zoom, Math.Sign(e.Delta));
            if (next == _zoom)
                return true;
            SetZoom(next, cssX, cssY);
            return true;
        }
        // Positive is to the right for a horizontal wheel, and away from the user, so up or left, for any other.
        bool rightward = e.Horizontal && (e.Modifiers & KeyModifiers.Shift) == 0;
        float notches = (rightward ? e.Delta : -e.Delta) / (float)WheelNotch;
        var wheel = new WebPointerEvent(WebPointerAction.Wheel, cssX, cssY, Modifiers: Modifiers())
        {
            DeltaX = e.Horizontal ? notches * NotchPixels : 0,
            DeltaY = e.Horizontal ? 0 : notches * NotchPixels,
        };
        bool moved = _page.DispatchPointer(wheel);
        Pump();
        return moved;
    }

    /// <inheritdoc/>
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_page is null || _frame is null)
            return base.OnKeyDown(keyCode);
        WebModifiers modifiers = Modifiers();
        if ((modifiers & WebModifiers.Control) != 0 && ZoomKey(keyCode) is { } step)
        {
            SetZoom(step == 0 ? 1 : WebZoom.Step(_zoom, step), 0, 0);
            return true;
        }
        if ((modifiers & WebModifiers.Control) != 0 && keyCode == 'C')
        {
            Copy();
            return true;
        }
        return KeyName(keyCode, modifiers) is { } key ? PressKey(key, modifiers) : base.OnKeyDown(keyCode);
    }

    /// <inheritdoc/>
    protected internal override bool TakesTextInput =>
        _page?.FocusedField is { Kind: FormFieldKind.TextField or FormFieldKind.TextArea };

    /// <inheritdoc/>
    protected internal override void OnChar(char c)
    {
        base.OnChar(c);
        if (_page is null || char.IsControl(c) || !TakesTextInput)
            return;
        _page.DispatchTextInput(c.ToString());
        Pump();
    }

    /// <summary>
    /// Handles a key as the keyboard does: Tab moves the focus through the page and then out of this control, a
    /// focused select opens its list on Enter, Space or Alt+Down, and the page takes the rest (UX-2, UX-3, UX-9).
    /// </summary>
    /// <param name="key">The DOM key name: <c>Tab</c>, <c>Enter</c>, <c>" "</c>, <c>ArrowDown</c>, <c>PageUp</c>, a letter.</param>
    /// <param name="modifiers">The modifier keys held.</param>
    /// <returns>Whether the page or the control used the key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    public bool PressKey(string key, WebModifiers modifiers = WebModifiers.None)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_page is null || _frame is null)
            return false;
        bool shift = (modifiers & WebModifiers.Shift) != 0;
        if (key == "Tab")
        {
            bool leaves = !_page.DispatchKey(new WebKeyEvent(key, modifiers));
            // First, because it closes the live editor: while that is a child, the stop before it is this view.
            Pump();
            if (leaves)
                MoveFocusOut(shift);
            return true;
        }
        if (
            _page.FocusedField is { Kind: FormFieldKind.Select, IsDisabled: false } select
            && (key is "Enter" or " " || key == "ArrowDown" && (modifiers & WebModifiers.Alt) != 0)
        )
        {
            OpenPopup(select);
            return true;
        }
        bool used = _page.DispatchKey(new WebKeyEvent(key, modifiers));
        Pump();
        return used;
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
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, x, y, WebPointerButton.Primary));
        Pump();
        if (_page?.HitTest(x, y) is { } hit)
            OpenPopupIfSelect(hit);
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
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, endX, endY, WebPointerButton.Primary));
        _page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, endX, endY, WebPointerButton.Primary));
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
        _clicks = again ? Math.Min(_clicks + 1, 3) : 1;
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

    // Ctrl with = or + steps the zoom up, - down, and 0 resets it (UX-6).
    private static int? ZoomKey(int keyCode) =>
        keyCode switch
        {
            0xBB or 0x6B => 1,
            0xBD or 0x6D => -1,
            0x30 or 0x60 => 0,
            _ => null,
        };

    private static string? KeyName(int keyCode, WebModifiers modifiers) =>
        keyCode switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Escape",
            0x20 => " ",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "ArrowLeft",
            0x26 => "ArrowUp",
            0x27 => "ArrowRight",
            0x28 => "ArrowDown",
            0x2E => "Delete",
            >= 0x41 and <= 0x5A when (modifiers & WebModifiers.Control) != 0 => ((char)(keyCode + 32)).ToString(),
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

    private void OpenPopupIfSelect(Darkraise.Text.Html.Core.HtmlElement hit)
    {
        if (_page?.FocusedField is { Kind: FormFieldKind.Select, IsDisabled: false } select)
            for (var e = hit; e is not null; e = e.ParentElement)
                if (e == select.Element)
                {
                    OpenPopup(select);
                    return;
                }
    }

    private void OpenPopup(FormFieldState select)
    {
        if (_frame?.Items.OfType<FormFieldItem>().FirstOrDefault(item => item.Element == select.Element) is { } item)
            OpenSelectPopup(select, ToControl(item.Bounds));
    }

    // The select's options as a menu under its box (UX-3a): the menu moves with the arrows, Enter or a click chooses,
    // Escape closes it unchanged.
    private void ShowSelectPopup(FormFieldState select, Rectangle at)
    {
        var menu = new ContextMenu();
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
}
