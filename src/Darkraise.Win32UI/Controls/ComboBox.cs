namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ComboBox : Control, IFrameTickable
{
    public ComboBox()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private int _selectedIndex = -1;
    private Popover? _popover;
    private ComboBoxList? _list;

    // Dropdown chevron rotation: 0° points down (closed), 180° points up (open).
    private readonly AngleTween _chevron = new();

    public List<string> Items => _items;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = value < 0 || value >= _items.Count ? -1 : value;
            if (_selectedIndex == clamped)
                return;
            _selectedIndex = clamped;
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    public string Placeholder { get; set; } = "";
    public bool IsOpen => _popover?.IsOpen ?? false;

    public event Action<int>? SelectionChanged;

    protected override string GetWindowClassName() => "DarkraiseComboBox";

    protected internal override void OnClick()
    {
        EnsurePopover();
        if (!IsOpen)
            SyncListState();
        base.OnClick();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor =
            IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Dropdown chevron — rotates from down (closed) to up (open).
        float iconSize = 16f;
        float iconX = contentArea.X + w - padding - 2 - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronDown,
            iconX,
            iconY,
            iconSize,
            Tokens.ForegroundMuted,
            rotationDeg: _chevron.Current
        );

        // Text
        var textRight = iconX - padding;
        var textX = contentArea.X + padding + 2;
        var textW = textRight - textX;

        if (SelectedItem is { } text)
        {
            Renderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
        else if (!string.IsNullOrEmpty(Placeholder))
        {
            Renderer.DrawText(
                ctx,
                Placeholder,
                Tokens.ForegroundSubtle,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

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
                    _list?.MoveHighlight(1);
                else if (_selectedIndex < _items.Count - 1)
                    SelectedIndex = _selectedIndex + 1;
                break;
            case 0x26: // VK_UP
                if (IsOpen)
                    _list?.MoveHighlight(-1);
                else if (_selectedIndex > 0)
                    SelectedIndex = _selectedIndex - 1;
                break;
            case 0x0D: // VK_RETURN
                if (IsOpen)
                    _list?.CommitHighlight();
                else
                {
                    EnsurePopover();
                    SyncListState();
                    _popover!.IsOpen = true;
                }
                break;
            case 0x1B: // VK_ESCAPE
                if (IsOpen)
                    _popover!.IsOpen = false;
                break;
            case 0x20: // VK_SPACE
                if (!IsOpen)
                {
                    EnsurePopover();
                    SyncListState();
                    _popover!.IsOpen = true;
                }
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
        _list?.Invalidate();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _list = new ComboBoxList(this);

        _popover = new Popover
        {
            Target = this,
            Content = _list,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 0,
            DismissOnTriggerClick = false,
        };
        _popover.Opened += () =>
        {
            RotateChevron(180f);
            InvalidateBoxStyle();
            Invalidate();
        };
        _popover.Closed += () =>
        {
            RotateChevron(0f);
            InvalidateBoxStyle();
            Invalidate();
        };
    }

    private void RotateChevron(float targetDeg)
    {
        _chevron.To(targetDeg);
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_chevron.Tick(deltaMs))
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    private void SyncListState()
    {
        if (_list is null)
            return;
        _list.HighlightedIndex = _selectedIndex;
    }

    private void OnItemSelected(int index)
    {
        _popover!.IsOpen = false;
        SelectedIndex = index;
    }

    // ── Dropdown list content ──

    internal class ComboBoxList : Control
    {
        private readonly ComboBox _owner;
        private int _highlightedIndex;

        public ComboBoxList(ComboBox owner)
        {
            _owner = owner;
            _highlightedIndex = owner._selectedIndex;
            Cursor = CursorType.Hand;
        }

        public int HighlightedIndex
        {
            get => _highlightedIndex;
            set
            {
                _highlightedIndex = value;
                Invalidate();
            }
        }

        public void MoveHighlight(int delta)
        {
            var count = _owner._items.Count;
            if (count == 0)
                return;

            _highlightedIndex = Math.Clamp(_highlightedIndex + delta, 0, count - 1);
            Invalidate();
        }

        public void CommitHighlight()
        {
            if (_highlightedIndex >= 0 && _highlightedIndex < _owner._items.Count)
                _owner.OnItemSelected(_highlightedIndex);
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var tokens = _owner.Tokens;
            var w = contentArea.Width;
            var itemHeight = tokens.ControlHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;

            for (int i = 0; i < items.Count && i < 8; i++)
            {
                var itemY = contentArea.Y + i * itemHeight;
                var isSelected = i == _owner._selectedIndex;
                var isHighlighted = i == _highlightedIndex;

                if (isSelected)
                    ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, tokens.Primary.Base);
                else if (isHighlighted)
                    ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, tokens.Surface2);

                var textColor = isSelected ? tokens.Primary.Foreground : tokens.Foreground;

                ThemeRenderer.Instance.DrawText(
                    ctx,
                    items[i],
                    textColor,
                    contentArea.X + padding,
                    itemY,
                    w - padding * 2,
                    itemHeight,
                    tokens.FontSizeMd,
                    tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }
        }

        protected internal override void OnMouseMove(int x, int y)
        {
            base.OnMouseMove(x, y);

            var itemHeight = _owner.Tokens.ControlHeight;
            if (itemHeight <= 0)
                return;
            var index = Math.Clamp(y / itemHeight, 0, _owner._items.Count - 1);

            if (index != _highlightedIndex)
            {
                _highlightedIndex = index;
                Invalidate();
            }
        }

        protected internal override void OnClick()
        {
            base.OnClick();
            if (_highlightedIndex >= 0 && _highlightedIndex < _owner._items.Count)
                _owner.OnItemSelected(_highlightedIndex);
        }

        public override Size MeasureOverride(Size available)
        {
            var itemHeight = _owner.Tokens.ControlHeight;
            var maxVisible = Math.Min(_owner._items.Count, 8);
            // _owner.Width is 0 until the ComboBox is arranged; the dropdown is measured
            // during Popover.Open (before arrange), so fall back to the offered width.
            return new Size(_owner.Width > 0 ? _owner.Width : available.Width, maxVisible * itemHeight);
        }
    }
}
