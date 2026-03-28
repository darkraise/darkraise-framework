namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class TabControl : ContainerControl
{
    public TabControl() { Cursor = CursorType.Hand; }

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

    // ── Painting ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Background);

        switch (TabPosition)
        {
            case TabPosition.Top:
                PaintTopTabs(e.Graphics, w);
                break;
            case TabPosition.Bottom:
                PaintBottomTabs(e.Graphics, w, h);
                break;
            case TabPosition.Left:
                PaintLeftTabs(e.Graphics, h);
                break;
        }
    }

    private void PaintTopTabs(IntPtr graphics, int totalWidth)
    {
        // Tab strip background
        GdiPlusRenderer.FillRectangle(graphics, 0, 0, totalWidth, TabStripHeight, Tokens.Surface1);

        // Separator line at bottom of tab strip
        GdiPlusRenderer.DrawLine(graphics, 0, TabStripHeight - 1, totalWidth, TabStripHeight - 1, Tokens.Border);

        var tabX = 0f;
        var padding = Tokens.SpacingMd;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (textWidth, _) = Renderer.MeasureText(graphics, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            // Tab background
            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, tabX, 0, tabWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                GdiPlusRenderer.FillRectangle(graphics, tabX, 0, tabWidth, TabStripHeight, Tokens.Surface2);

            // Text
            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(graphics, tab.Header, textColor,
                tabX, 0, tabWidth, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            // Active indicator
            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, tabX, TabStripHeight - ActiveIndicatorHeight, tabWidth, ActiveIndicatorHeight, Tokens.Primary.Base);

            tabX += tabWidth;
        }
    }

    private void PaintBottomTabs(IntPtr graphics, int totalWidth, int totalHeight)
    {
        var stripY = totalHeight - TabStripHeight;

        // Tab strip background
        GdiPlusRenderer.FillRectangle(graphics, 0, stripY, totalWidth, TabStripHeight, Tokens.Surface1);

        // Separator line at top of tab strip
        GdiPlusRenderer.DrawLine(graphics, 0, stripY, totalWidth, stripY, Tokens.Border);

        var tabX = 0f;
        var padding = Tokens.SpacingMd;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            var (textWidth, _) = Renderer.MeasureText(graphics, tab.Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, tabX, stripY, tabWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                GdiPlusRenderer.FillRectangle(graphics, tabX, stripY, tabWidth, TabStripHeight, Tokens.Surface2);

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(graphics, tab.Header, textColor,
                tabX, stripY, tabWidth, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 1, vAlign: 1);

            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, tabX, stripY, tabWidth, ActiveIndicatorHeight, Tokens.Primary.Base);

            tabX += tabWidth;
        }
    }

    private void PaintLeftTabs(IntPtr graphics, int totalHeight)
    {
        var stripWidth = GetLeftTabStripWidth();

        // Tab strip background
        GdiPlusRenderer.FillRectangle(graphics, 0, 0, stripWidth, totalHeight, Tokens.Surface1);

        // Separator line at right of tab strip
        GdiPlusRenderer.DrawLine(graphics, stripWidth - 1, 0, stripWidth - 1, totalHeight, Tokens.Border);

        var tabY = 0f;
        var padding = Tokens.SpacingSm;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var isActive = i == _activeTabIndex;
            var isHovered = i == _hoveredTabIndex && !isActive;

            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, 0, tabY, stripWidth, TabStripHeight, Tokens.Background);
            else if (isHovered)
                GdiPlusRenderer.FillRectangle(graphics, 0, tabY, stripWidth, TabStripHeight, Tokens.Surface2);

            var textColor = isActive ? Tokens.Foreground : Tokens.ForegroundMuted;
            var fontWeight = isActive ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            Renderer.DrawText(graphics, _tabs[i].Header, textColor,
                padding, tabY, stripWidth - padding * 2, TabStripHeight,
                Tokens.FontSizeMd, fontWeight,
                hAlign: 0, vAlign: 1);

            if (isActive)
                GdiPlusRenderer.FillRectangle(graphics, stripWidth - ActiveIndicatorHeight, tabY, ActiveIndicatorHeight, TabStripHeight, Tokens.Primary.Base);

            tabY += TabStripHeight;
        }
    }

    // ── Mouse interaction ──

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var newHovered = HitTestTab(x, y);
        if (newHovered != _hoveredTabIndex)
        {
            _hoveredTabIndex = newHovered;
            Invalidate();
        }
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredTabIndex != -1)
        {
            _hoveredTabIndex = -1;
            Invalidate();
        }
    }

    protected override void OnClick()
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

        // Need to measure tab widths to find which tab was hit
        // Use a temporary graphics from the handle DC
        var hdc = NativeMethods.GetDC(Handle);
        var graphics = GdiPlusRenderer.CreateGraphicsFromHdc(hdc);

        var tabX = 0f;
        var padding = Tokens.SpacingMd;
        int result = -1;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var (textWidth, _) = Renderer.MeasureText(graphics, _tabs[i].Header, Tokens.FontSizeMd, Tokens.FontWeightNormal);
            var tabWidth = textWidth + padding * 2;

            if (x >= tabX && x < tabX + tabWidth)
            {
                result = i;
                break;
            }

            tabX += tabWidth;
        }

        GdiPlusRenderer.DeleteGraphics(graphics);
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

    protected override void OnKeyDown(int keyCode)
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

    protected override void OnResize()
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

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
    }
}
