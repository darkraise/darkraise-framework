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

    private const int TabStripHeight = 40;
    private const int TabInsetTop = 4;
    private const int TabGap = 2;

    public List<TabItem> Tabs => _tabs;

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (value < 0 || value >= _tabs.Count || value == _activeTabIndex) return;
            _activeTabIndex = value;
            SwitchContent();
            Invalidate();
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
        Background = Tokens.Background,
    };

    public override Color GetPaintedBackground() => Tokens.Background;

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
        var (w, h) = GetClientSize();
        if (w <= 0 || h <= 0) return;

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
        if (_activeContent is null) return;

        var (w, h) = GetClientSize();
        if (w <= 0 || h <= 0) return;

        var contentBounds = GetContentBounds(w, h);
        _activeContent.ArrangeOverride(contentBounds);
    }

    private (int W, int H) GetClientSize()
    {
        if (IsVisualNode)
            return (Width, Height);

        if (Handle != IntPtr.Zero)
        {
            NativeMethods.GetClientRect(Handle, out var rect);
            return (rect.Width, rect.Height);
        }

        return (0, 0);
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
        float radius = Tokens.RadiusMd;
        var padding = Tokens.SpacingMd;
        float sepY = originY + TabStripHeight;
        var tabCorners = new Graphics.CornerRadius(radius, radius, 0, 0);

        // Measure tabs and find active bounds for separator gap
        float activeX = 0, activeW = 0;
        var tabX = (float)originX + TabGap;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var (tw, _) = Renderer.MeasureText(ctx, _tabs[i].Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabW = tw + padding * 2;
            if (i == _activeTabIndex) { activeX = tabX; activeW = tabW; }
            tabX += tabW + TabGap;
        }

        // Separator line — skip under the active tab
        if (activeW > 0)
        {
            if (activeX > originX)
                ctx.DrawLine(originX, sepY, activeX, sepY, Tokens.Border);
            if (activeX + activeW < originX + totalWidth)
                ctx.DrawLine(activeX + activeW, sepY, originX + totalWidth, sepY, Tokens.Border);
        }
        else
        {
            ctx.DrawLine(originX, sepY, originX + totalWidth, sepY, Tokens.Border);
        }

        // Draw tabs
        tabX = originX + TabGap;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (tw, _) = Renderer.MeasureText(ctx, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabW = tw + padding * 2;
            float tabY = originY + TabInsetTop;
            float tabH = TabStripHeight - TabInsetTop + 1;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
            {
                // Active tab: Surface1 fill that extends past separator to merge with content
                ctx.FillRoundedRect(tabX, tabY, tabW, tabH, tabCorners, Tokens.Surface1);
                // Fill content area below the active tab to match
                ctx.FillRectangle(tabX, sepY, tabW, 1, Tokens.Surface1);
            }
            else
            {
                ctx.FillRoundedRect(tabX, tabY, tabW, tabH - 1, tabCorners, Tokens.Surface2);
                if (isHovered)
                    ctx.FillRoundedRect(tabX, tabY, tabW, tabH - 1, tabCorners, Tokens.Surface3);
            }

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightMedium : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, tab.Header, textColor,
                tabX, tabY, tabW, tabH - 1,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            tabX += tabW + TabGap;
        }
    }

    private void PaintBottomTabs(IDrawingContext ctx, int totalWidth, int totalHeight, int originX, int originY)
    {
        float radius = Tokens.RadiusMd;
        var padding = Tokens.SpacingMd;
        float stripY = originY + totalHeight - TabStripHeight;
        float sepY = stripY;
        var tabCorners = new Graphics.CornerRadius(0, 0, radius, radius);

        // Measure tabs and find active bounds
        float activeX = 0, activeW = 0;
        var tabX = (float)originX + TabGap;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var (tw, _) = Renderer.MeasureText(ctx, _tabs[i].Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabW = tw + padding * 2;
            if (i == _activeTabIndex) { activeX = tabX; activeW = tabW; }
            tabX += tabW + TabGap;
        }

        // Separator line — skip under active tab
        if (activeW > 0)
        {
            if (activeX > originX)
                ctx.DrawLine(originX, sepY, activeX, sepY, Tokens.Border);
            if (activeX + activeW < originX + totalWidth)
                ctx.DrawLine(activeX + activeW, sepY, originX + totalWidth, sepY, Tokens.Border);
        }
        else
        {
            ctx.DrawLine(originX, sepY, originX + totalWidth, sepY, Tokens.Border);
        }

        // Draw tabs
        tabX = originX + TabGap;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (tw, _) = Renderer.MeasureText(ctx, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabW = tw + padding * 2;
            float tabTop = sepY;
            float tabH = TabStripHeight - TabInsetTop;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
            {
                ctx.FillRectangle(tabX, sepY, tabW, 1, Tokens.Surface1);
                ctx.FillRoundedRect(tabX, tabTop, tabW, tabH, tabCorners, Tokens.Surface1);
            }
            else
            {
                ctx.FillRoundedRect(tabX, tabTop + 1, tabW, tabH - 1, tabCorners, Tokens.Surface2);
                if (isHovered)
                    ctx.FillRoundedRect(tabX, tabTop + 1, tabW, tabH - 1, tabCorners, Tokens.Surface3);
            }

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightMedium : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, tab.Header, textColor,
                tabX, tabTop, tabW, tabH,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            tabX += tabW + TabGap;
        }
    }

    private void PaintLeftTabs(IDrawingContext ctx, int totalHeight, int originX, int originY)
    {
        float radius = Tokens.RadiusMd;
        var stripWidth = GetLeftTabStripWidth();
        var padding = Tokens.SpacingSm;
        float sepX = originX + stripWidth;
        var tabCorners = new Graphics.CornerRadius(radius, 0, 0, radius);

        // Measure active tab bounds for separator gap
        float activeY = 0, activeH = 0;
        if (_activeTabIndex >= 0 && _activeTabIndex < _tabs.Count)
        {
            activeY = originY + _activeTabIndex * TabStripHeight;
            activeH = TabStripHeight;
        }

        // Separator line — skip next to active tab
        if (activeH > 0)
        {
            if (activeY > originY)
                ctx.DrawLine(sepX, originY, sepX, activeY, Tokens.Border);
            if (activeY + activeH < originY + totalHeight)
                ctx.DrawLine(sepX, activeY + activeH, sepX, originY + totalHeight, Tokens.Border);
        }
        else
        {
            ctx.DrawLine(sepX, originY, sepX, originY + totalHeight, Tokens.Border);
        }

        // Draw tabs
        for (int i = 0; i < _tabs.Count; i++)
        {
            float tabY = originY + i * TabStripHeight;
            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
            {
                ctx.FillRoundedRect(originX + TabGap, tabY, stripWidth - TabGap + 1, TabStripHeight, tabCorners, Tokens.Surface1);
            }
            else
            {
                ctx.FillRoundedRect(originX + TabGap, tabY, stripWidth - TabGap - 1, TabStripHeight, tabCorners, Tokens.Surface2);
                if (isHovered)
                    ctx.FillRoundedRect(originX + TabGap, tabY, stripWidth - TabGap - 1, TabStripHeight, tabCorners, Tokens.Surface3);
            }

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightMedium : Tokens.FontWeightNormal;
            Renderer.DrawText(ctx, _tabs[i].Header, textColor,
                originX + padding + TabGap, tabY, stripWidth - padding * 2 - TabGap, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 0, vAlign: 1);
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

        var tabX = (float)TabGap;
        var padding = Tokens.SpacingMd;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var measurer = new Graphics.Direct2D.DWriteTextMeasurer();
            var (textWidth, _) = measurer.MeasureText(_tabs[i].Header, Tokens.FontFamily, Tokens.FontSizeMd, 0);
            var tabWidth = textWidth + padding * 2;

            if (x >= tabX && x < tabX + tabWidth)
                return i;

            tabX += tabWidth + TabGap;
        }

        return -1;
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

    public override void PerformLayout()
    {
        if (_activeContent is null && _tabs.Count > 0)
            SwitchContent();
        else
            LayoutContent();
    }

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
