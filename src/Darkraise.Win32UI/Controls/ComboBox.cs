namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ComboBox : Control
{
    public ComboBox() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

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

    protected internal override void OnClick()
    {
        base.OnClick();
        if (IsOpen)
            ClosePopup();
        else
            OpenPopup();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor = IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Chevron arrow
        var chevronSize = 10;
        var chevronRight = contentArea.X + w - padding - 4;
        var chevronLeft = chevronRight - chevronSize;
        var chevronMidX = (chevronLeft + chevronRight) / 2f;
        var chevronTopY = contentArea.Y + h / 2f - 3;
        var chevronBotY = contentArea.Y + h / 2f + 3;
        var chevronColor = Tokens.ForegroundMuted;

        ctx.DrawLine(chevronLeft, chevronTopY, chevronMidX, chevronBotY, chevronColor, 1.5f);
        ctx.DrawLine(chevronMidX, chevronBotY, chevronRight, chevronTopY, chevronColor, 1.5f);

        // Text
        var textRight = chevronLeft - padding;
        var textX = contentArea.X + padding + 2;
        var textW = textRight - textX;

        if (SelectedItem is { } text)
        {
            Renderer.DrawText(ctx, text, Tokens.Foreground,
                textX, contentArea.Y, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
        else if (!string.IsNullOrEmpty(Placeholder))
        {
            Renderer.DrawText(ctx, Placeholder, Tokens.ForegroundSubtle,
                textX, contentArea.Y, textW, h,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: replicate box chrome manually.
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, style.Radius.Uniform, style.BorderColor.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));

        if (style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                style.Radius.Uniform + ring.Offset, ring.Color, ring.Width);
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
    protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnKeyDown(int keyCode)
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

    protected internal override void OnThemeChanged()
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

        InvalidateBoxStyle();
    }

    internal void ClosePopup()
    {
        if (!IsOpen) return;

        IsOpen = false;
        _popup?.Close();
        _popup = null;
        InvalidateBoxStyle();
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
            UsesBoxModel = true;
        }

        protected override string GetWindowClassName() => "DarkraiseComboBoxPopup";

        protected override uint GetWindowStyle() =>
            NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

        protected override uint GetWindowExStyle() =>
            NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

        protected override uint GetExtraClassStyle() => NativeConstants.CS_DROPSHADOW;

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

        protected override BoxStyle ComputeBoxStyle() => new BoxStyle
        {
            Background = _owner.Tokens.Surface1,
            BorderColor = _owner.Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(_owner.Tokens.RadiusMd),
            Shadows = BoxShadow.ShadowMd,
        };

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var tokens = _owner.Tokens;
            var w = contentArea.Width;

            // Items (clip to rounded interior so row highlights don't bleed past corners)
            var radius = tokens.RadiusMd;
            var clipState = ctx.SaveState();
            using var clipPath = ctx.CreatePath();
            clipPath.AddRoundedRect(contentArea.X + 1, contentArea.Y + 1,
                w - 2, contentArea.Height - 2, Math.Max(radius - 1, 0));
            ctx.SetClipPath(clipPath);

            var itemHeight = tokens.ControlHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;

            for (int i = 0; i < items.Count && i < 8; i++)
            {
                var itemY = contentArea.Y + 1 + i * itemHeight; // +1 for border offset
                var isSelected = i == _owner._selectedIndex;
                var isHighlighted = i == _highlightedIndex;

                if (isSelected)
                    ctx.FillRectangle(contentArea.X + 1, itemY, w - 2, itemHeight, tokens.Primary.Base);
                else if (isHighlighted)
                    ctx.FillRectangle(contentArea.X + 1, itemY, w - 2, itemHeight, tokens.Surface2);

                var textColor = isSelected ? tokens.Primary.Foreground : tokens.Foreground;

                ThemeRenderer.Instance.DrawText(ctx, items[i], textColor,
                    contentArea.X + padding, itemY, w - padding * 2, itemHeight,
                    tokens.FontSizeMd, tokens.FontWeightNormal,
                    hAlign: 0, vAlign: 1);
            }

            ctx.RestoreState(clipState);
        }

        protected internal override void OnPaint(PaintEventArgs e)
        {
            // HWND fallback: box chrome + items.
            var tokens = _owner.Tokens;
            var w = e.ClipBounds.Width;
            var h = e.ClipBounds.Height;
            var radius = tokens.RadiusMd;

            e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius,
                tokens.Surface1, tokens.Border, 1f);

            OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
        }

        protected internal override void OnMouseMove(int x, int y)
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

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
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
