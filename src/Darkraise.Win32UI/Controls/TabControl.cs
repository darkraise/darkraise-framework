namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class TabControl : ContainerControl
{
    public TabControl() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private readonly List<TabItem> _tabs = [];
    private int _activeTabIndex;
    private int _hoveredTabIndex = -1;
    private Control? _activeContent;

    private const int TabStripHeight = 36;
    private const int ActiveIndicatorHeight = 2;

    public List<TabItem> Tabs => _tabs;

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (value < 0 || value >= _tabs.Count || value == _activeTabIndex) return;
            _activeTabIndex = value;
            SwitchContent();
            InvalidateBoxStyle();
            ActiveTabChanged?.Invoke(_activeTabIndex);
        }
    }

    public TabItem? ActiveTab => _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count
        ? _tabs[_activeTabIndex]
        : null;

    public TabPosition TabPosition { get; set; } = TabPosition.Top;

    public event Action<int>? ActiveTabChanged;

    protected override string GetWindowClassName() => "DarkraiseTabControl";

    // ── Box Model ──

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle
    {
        Background = Tokens.Surface1,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;

        switch (TabPosition)
        {
            case TabPosition.Top:
                PaintTopTabs(ctx, w, contentArea.X, contentArea.Y);
                break;
            case TabPosition.Bottom:
                PaintBottomTabs(ctx, w, h, contentArea.X, contentArea.Y);
                break;
            case TabPosition.Left:
                PaintLeftTabs(ctx, h, contentArea.X, contentArea.Y);
                break;
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: paint box chrome manually then tab strip
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        if (style.Background.HasValue)
            e.Context.FillRectangle(0, 0, w, h, style.Background.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    // ── Handle lifecycle ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        if (_tabs.Count > 0)
            SwitchContent();
    }

    // ── Content management ──

    private void SwitchContent()
    {
        if (Handle == IntPtr.Zero) return;

        // Remove current content
        if (_activeContent is not null)
        {
            Remove(_activeContent);
            _activeContent = null;
        }

        if (_activeTabIndex < 0 || _activeTabIndex >= _tabs.Count) return;

        var tab = _tabs[_activeTabIndex];
        var content = tab.GetOrCreateContent();
        if (content is null) return;

        _activeContent = content;

        // Position content in the content area
        LayoutContent();
        Add(_activeContent);
    }

    private void LayoutContent()
    {
        if (_activeContent is null || Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var contentBounds = GetContentBounds(rect.Width, rect.Height);

        _activeContent.ArrangeOverride(contentBounds);
    }

    private Rectangle GetContentBounds(int totalWidth, int totalHeight)
    {
        return TabPosition switch
        {
            TabPosition.Bottom => new Rectangle(0, 0, totalWidth, totalHeight - TabStripHeight),
            TabPosition.Left => new Rectangle(GetLeftTabStripWidth(), 0, totalWidth - GetLeftTabStripWidth(), totalHeight),
            _ => new Rectangle(0, TabStripHeight, totalWidth, totalHeight - TabStripHeight),
        };
    }

    private int GetLeftTabStripWidth()
    {
        // Fixed width for left-positioned tabs
        return 120;
    }

    // ── Tab strip painting ──

    private void PaintTopTabs(IDrawingContext ctx, int totalWidth, int originX, int originY)
    {
        // Tab strip background
        ctx.FillRectangle(originX, originY, totalWidth, TabStripHeight, Tokens.Surface1);

        // Separator line at bottom of tab strip
        ctx.DrawLine(originX, originY + TabStripHeight - 1, originX + totalWidth, originY + TabStripHeight - 1, Tokens.Border);

        var tabX = (float)originX;
        var padding = Tokens.SpacingMd;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (textWidth, _) = Renderer.MeasureText(ctx, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            // Tab background
            if (isActive)
                ctx.FillRectangle(tabX, originY, tabWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                ctx.FillRectangle(tabX, originY, tabWidth, TabStripHeight, Tokens.Surface2);

            // Text
            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, tab.Header, textColor,
                tabX, originY, tabWidth, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            // Active indicator
            if (isActive)
                ctx.FillRectangle(tabX, originY + TabStripHeight - ActiveIndicatorHeight, tabWidth, ActiveIndicatorHeight, Tokens.Primary.Base);

            tabX += tabWidth;
        }
    }

    private void PaintBottomTabs(IDrawingContext ctx, int totalWidth, int totalHeight, int originX, int originY)
    {
        var stripY = originY + totalHeight - TabStripHeight;

        // Tab strip background
        ctx.FillRectangle(originX, stripY, totalWidth, TabStripHeight, Tokens.Surface1);

        // Separator line at top of tab strip
        ctx.DrawLine(originX, stripY, originX + totalWidth, stripY, Tokens.Border);

        var tabX = (float)originX;
        var padding = Tokens.SpacingMd;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (textWidth, _) = Renderer.MeasureText(ctx, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
                ctx.FillRectangle(tabX, stripY, tabWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                ctx.FillRectangle(tabX, stripY, tabWidth, TabStripHeight, Tokens.Surface2);

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, tab.Header, textColor,
                tabX, stripY, tabWidth, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            if (isActive)
                ctx.FillRectangle(tabX, stripY, tabWidth, ActiveIndicatorHeight, Tokens.Primary.Base);

            tabX += tabWidth;
        }
    }

    private void PaintLeftTabs(IDrawingContext ctx, int totalHeight, int originX, int originY)
    {
        var stripWidth = GetLeftTabStripWidth();

        // Tab strip background
        ctx.FillRectangle(originX, originY, stripWidth, totalHeight, Tokens.Surface1);

        // Separator line at right of tab strip
        ctx.DrawLine(originX + stripWidth - 1, originY, originX + stripWidth - 1, originY + totalHeight, Tokens.Border);

        var tabY = (float)originY;
        var padding = Tokens.SpacingSm;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
                ctx.FillRectangle(originX, tabY, stripWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                ctx.FillRectangle(originX, tabY, stripWidth, TabStripHeight, Tokens.Surface2);

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, _tabs[i].Header, textColor,
                originX + padding, tabY, stripWidth - padding * 2, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 0, vAlign: 1);

            if (isActive)
                ctx.FillRectangle(originX + stripWidth - ActiveIndicatorHeight, tabY, ActiveIndicatorHeight, TabStripHeight, Tokens.Primary.Base);

            tabY += TabStripHeight;
        }
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var newHovered = HitTestTab(x, y);
        if (newHovered != _hoveredTabIndex)
        {
            _hoveredTabIndex = newHovered;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredTabIndex != -1)
        {
            _hoveredTabIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnClick()
    {
        base.OnClick();

        if (_hoveredTabIndex >= 0 && _hoveredTabIndex < _tabs.Count)
            ActiveTabIndex = _hoveredTabIndex;
    }

    private int HitTestTab(int x, int y)
    {
        return TabPosition switch
        {
            TabPosition.Top => HitTestHorizontalTabs(x, y, 0),
            TabPosition.Bottom => HitTestBottomTabs(x, y),
            TabPosition.Left => HitTestLeftTabs(x, y),
            _ => -1,
        };
    }

    private int HitTestHorizontalTabs(int x, int y, int stripY)
    {
        if (y < stripY || y >= stripY + TabStripHeight) return -1;
        if (Handle == IntPtr.Zero) return -1;

        var hdc = NativeMethods.GetDC(Handle);
        using var ctx = new GdiPlusDrawingContext(hdc);

        var tabX = 0f;
        var padding = Tokens.SpacingMd;
        int result = -1;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var (textWidth, _) = Renderer.MeasureText(ctx, _tabs[i].Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            if (x >= tabX && x < tabX + tabWidth)
            {
                result = i;
                break;
            }

            tabX += tabWidth;
        }

        NativeMethods.ReleaseDC(Handle, hdc);
        return result;
    }

    private int HitTestBottomTabs(int x, int y)
    {
        if (Handle == IntPtr.Zero) return -1;

        NativeMethods.GetClientRect(Handle, out var rect);
        var stripY = rect.Height - TabStripHeight;

        return HitTestHorizontalTabs(x, y, stripY);
    }

    private int HitTestLeftTabs(int x, int y)
    {
        if (x >= GetLeftTabStripWidth()) return -1;

        var index = y / TabStripHeight;
        return index >= 0 && index < _tabs.Count ? index : -1;
    }

    // ── Keyboard ──

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x27 when TabPosition != TabPosition.Left: // VK_RIGHT
            case 0x28 when TabPosition == TabPosition.Left: // VK_DOWN
                if (_activeTabIndex < _tabs.Count - 1)
                    ActiveTabIndex = _activeTabIndex + 1;
                break;

            case 0x25 when TabPosition != TabPosition.Left: // VK_LEFT
            case 0x26 when TabPosition == TabPosition.Left: // VK_UP
                if (_activeTabIndex > 0)
                    ActiveTabIndex = _activeTabIndex - 1;
                break;
        }
    }

    // ── Layout ──

    protected internal override void OnResize()
    {
        base.OnResize();
        LayoutContent();
    }

    public override Size MeasureOverride(Size available)
    {
        var w = Width > 0 ? Width : available.Width;
        var h = Height > 0 ? Height : available.Height;
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }
}
