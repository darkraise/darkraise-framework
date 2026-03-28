namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ComboBox : Control
{
    public ComboBox() { Cursor = CursorType.Hand; }

    private readonly List<string> _items = [];
    private int _selectedIndex = -1;
    private ComboBoxPopup? _popup;

    public List<string> Items => _items;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = value < 0 || value >= _items.Count ? -1 : value;
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count
        ? _items[_selectedIndex]
        : null;

    public string Placeholder { get; set; } = "";
    public bool IsOpen { get; private set; }

    public event Action<int>? SelectionChanged;

    protected override string GetWindowClassName() => "DarkraiseComboBox";

    protected override void OnClick()
    {
        base.OnClick();
        if (IsOpen)
            ClosePopup();
        else
            OpenPopup();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var radius = Tokens.RadiusMd;
        var padding = Tokens.SpacingSm;

        // Background
        GdiPlusRenderer.FillRoundedRect(e.Graphics, 0, 0, w, h, radius, Tokens.Surface1);

        // Border
        var borderColor = IsOpen ? Tokens.Primary.Base
            : IsFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        GdiPlusRenderer.DrawRoundedRect(e.Graphics, 0, 0, w, h, radius, borderColor);

        // Chevron arrow area
        var chevronSize = 10;
        var chevronRight = w - padding - 4;
        var chevronLeft = chevronRight - chevronSize;
        var chevronMidX = (chevronLeft + chevronRight) / 2f;
        var chevronTopY = h / 2f - 3;
        var chevronBotY = h / 2f + 3;
        var chevronColor = Tokens.ForegroundMuted;

        GdiPlusRenderer.DrawLine(e.Graphics, chevronLeft, chevronTopY, chevronMidX, chevronBotY, chevronColor, 1.5f);
        GdiPlusRenderer.DrawLine(e.Graphics, chevronMidX, chevronBotY, chevronRight, chevronTopY, chevronColor, 1.5f);

        // Text
        var textRight = chevronLeft - padding;
        var textX = padding + 2;
        var textW = textRight - textX;

        if (SelectedItem is { } text)
        {
            Renderer.DrawText(e.Graphics, text, Tokens.Foreground,
                textX, 0, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
        else if (!string.IsNullOrEmpty(Placeholder))
        {
            Renderer.DrawText(e.Graphics, Placeholder, Tokens.ForegroundSubtle,
                textX, 0, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    protected override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }
    protected override void OnMouseLeave() { base.OnMouseLeave(); Invalidate(); }

    protected override void OnGotFocus()
    {
        base.OnGotFocus();
        Invalidate();
    }

    protected override void OnLostFocus()
    {
        base.OnLostFocus();
        Invalidate();
    }

    protected override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (IsOpen)
                    _popup?.MoveHighlight(1);
                else if (_selectedIndex < _items.Count - 1)
                    SelectedIndex = _selectedIndex + 1;
                break;
            case 0x26: // VK_UP
                if (IsOpen)
                    _popup?.MoveHighlight(-1);
                else if (_selectedIndex > 0)
                    SelectedIndex = _selectedIndex - 1;
                break;
            case 0x0D: // VK_RETURN
                if (IsOpen)
                    _popup?.CommitHighlight();
                else
                    OpenPopup();
                break;
            case 0x1B: // VK_ESCAPE
                if (IsOpen)
                    ClosePopup();
                break;
            case 0x20: // VK_SPACE
                if (!IsOpen)
                    OpenPopup();
                break;
        }
    }

    public override Size MeasureOverride(Size available)
    {
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w = Width > 0 ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _popup?.Invalidate();
    }

    private void OpenPopup()
    {
        if (IsOpen || _items.Count == 0) return;

        IsOpen = true;

        var pt = new POINT { X = 0, Y = Height };
        NativeMethods.ClientToScreen(Handle, ref pt);

        _popup = new ComboBoxPopup(this);
        _popup.Show(pt.X, pt.Y, Width);

        Invalidate();
    }

    internal void ClosePopup()
    {
        if (!IsOpen) return;

        IsOpen = false;
        _popup?.Close();
        _popup = null;
        Invalidate();
    }

    internal void OnItemSelected(int index)
    {
        ClosePopup();
        SelectedIndex = index;
        NativeMethods.SetFocus(Handle);
    }

    // ── Popup window ──

    internal class ComboBoxPopup : Control
    {
        private readonly ComboBox _owner;
        private int _highlightedIndex;

        public ComboBoxPopup(ComboBox owner)
        {
            _owner = owner;
            _highlightedIndex = owner._selectedIndex;
        }

        protected override string GetWindowClassName() => "DarkraiseComboBoxPopup";

        protected override uint GetWindowStyle() =>
            NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

        protected override uint GetWindowExStyle() =>
            NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

        public void Show(int screenX, int screenY, int width)
        {
            var itemHeight = _owner.Tokens.ControlHeight;
            var maxVisibleItems = Math.Min(_owner._items.Count, 8);
            var popupHeight = maxVisibleItems * itemHeight + 2; // +2 for border

            CreateHandleCore(IntPtr.Zero, screenX, screenY, width, popupHeight);
            NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        }

        public void Close()
        {
            DestroyHandle();
        }

        public void MoveHighlight(int delta)
        {
            var count = _owner._items.Count;
            if (count == 0) return;

            _highlightedIndex = Math.Clamp(_highlightedIndex + delta, 0, count - 1);
            Invalidate();
        }

        public void CommitHighlight()
        {
            if (_highlightedIndex >= 0 && _highlightedIndex < _owner._items.Count)
                _owner.OnItemSelected(_highlightedIndex);
        }

        internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case NativeConstants.WM_MOUSEWHEEL:
                {
                    var delta = unchecked((short)((long)wParam >> 16));
                    MoveHighlight(delta > 0 ? -1 : 1);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_ACTIVATE:
                {
                    var activateState = unchecked((short)(long)wParam);
                    if (activateState == NativeConstants.WA_INACTIVE)
                        _owner.ClosePopup();
                    return IntPtr.Zero;
                }
            }

            return base.HandleMessage(msg, wParam, lParam);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var tokens = _owner.Tokens;
            var w = e.ClipBounds.Width;
            var h = e.ClipBounds.Height;

            // Background
            GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, tokens.Surface1);

            // Border
            GdiPlusRenderer.DrawRectangle(e.Graphics, 0, 0, w, h, tokens.Border);

            // Items
            var itemHeight = tokens.ControlHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;

            for (int i = 0; i < items.Count && i < 8; i++)
            {
                var itemY = 1 + i * itemHeight; // +1 for border offset
                var isSelected = i == _owner._selectedIndex;
                var isHighlighted = i == _highlightedIndex;

                // Row background
                if (isSelected)
                {
                    GdiPlusRenderer.FillRectangle(e.Graphics, 1, itemY, w - 2, itemHeight, tokens.Primary.Base);
                }
                else if (isHighlighted)
                {
                    GdiPlusRenderer.FillRectangle(e.Graphics, 1, itemY, w - 2, itemHeight, tokens.Surface2);
                }

                // Text
                var textColor = isSelected ? tokens.Primary.Foreground
                    : tokens.Foreground;

                ThemeRenderer.Instance.DrawText(e.Graphics, items[i], textColor,
                    padding, itemY, w - padding * 2, itemHeight,
                    tokens.FontSizeMd, tokens.FontWeightNormal,
                    hAlign: 0, vAlign: 1);
            }
        }

        protected override void OnMouseMove(int x, int y)
        {
            base.OnMouseMove(x, y);

            var itemHeight = _owner.Tokens.ControlHeight;
            var index = (y - 1) / itemHeight; // -1 for border offset
            index = Math.Clamp(index, 0, _owner._items.Count - 1);

            if (index != _highlightedIndex)
            {
                _highlightedIndex = index;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);

            if (button != MouseButton.Left) return;

            var itemHeight = _owner.Tokens.ControlHeight;
            var index = (y - 1) / itemHeight;

            if (index >= 0 && index < _owner._items.Count)
                _owner.OnItemSelected(index);
        }
    }
}
