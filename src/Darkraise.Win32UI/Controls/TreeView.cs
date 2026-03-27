namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class TreeView : Control
{
    private readonly List<TreeNode> _flatNodes = [];
    private TreeNode? _selectedNode;
    private int _hoveredIndex = -1;
    private int _scrollY;
    private int _contentHeight;

    private const int WheelLinesPerDetent = 3;
    private const int LineScrollAmount = 20;
    private const int ArrowAreaSize = 16;

    public List<TreeNode> Nodes { get; } = [];

    public TreeNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode == value) return;
            if (_selectedNode is not null) _selectedNode.IsSelected = false;
            _selectedNode = value;
            if (_selectedNode is not null) _selectedNode.IsSelected = true;
            Invalidate();
            if (value is not null) SelectionChanged?.Invoke(value);
        }
    }

    public int IndentSize { get; set; } = 20;
    public int NodeHeight { get; set; }

    public event Action<TreeNode>? SelectionChanged;
    public event Action<TreeNode>? NodeExpanded;
    public event Action<TreeNode>? NodeCollapsed;

    protected override string GetWindowClassName() => "DarkraiseTreeView";

    protected override uint GetWindowStyle() =>
        base.GetWindowStyle() | NativeConstants.WS_VSCROLL;

    // ── Flattening ──

    private void RebuildFlatList()
    {
        _flatNodes.Clear();
        foreach (var node in Nodes)
            FlattenNode(node, 0);

        var effectiveHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        _contentHeight = _flatNodes.Count * effectiveHeight;
        UpdateScrollInfo();
        Invalidate();
    }

    private void FlattenNode(TreeNode node, int level)
    {
        node.Level = level;
        _flatNodes.Add(node);

        if (node.IsExpanded)
        {
            foreach (var child in node.Children)
                FlattenNode(child, level + 1);
        }
    }

    /// <summary>
    /// Call after modifying Nodes to refresh the visible list and repaint.
    /// </summary>
    public void RefreshNodes() => RebuildFlatList();

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeConstants.WM_VSCROLL => HandleVScroll(wParam),
            NativeConstants.WM_MOUSEWHEEL => HandleMouseWheel(wParam),
            NativeConstants.WM_LBUTTONDBLCLK => HandleDoubleClick(lParam),
            _ => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Painting ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Background);

        if (_flatNodes.Count == 0)
        {
            GdiPlusRenderer.DrawRectangle(e.Graphics, 0, 0, w - 1, h - 1, Tokens.Border);
            return;
        }

        // Clip to interior
        var state = GdiPlusRenderer.SaveState(e.Graphics);
        GdiPlusRenderer.SetClip(e.Graphics, 0, 0, w, h);

        int firstVisible = _scrollY / itemHeight;
        int lastVisible = (_scrollY + h) / itemHeight;

        for (int i = firstVisible; i <= lastVisible && i < _flatNodes.Count; i++)
        {
            var node = _flatNodes[i];
            int nodeY = i * itemHeight - _scrollY;
            int indent = node.Level * IndentSize;
            bool isSelected = node == _selectedNode;
            bool isHovered = i == _hoveredIndex && !isSelected;

            // Row background
            if (isSelected)
                GdiPlusRenderer.FillRectangle(e.Graphics, 0, nodeY, w, itemHeight, Tokens.Primary.Hover);
            else if (isHovered)
                GdiPlusRenderer.FillRectangle(e.Graphics, 0, nodeY, w, itemHeight, Tokens.Surface2);

            // Expand/collapse arrow
            if (node.HasChildren)
                DrawArrow(e.Graphics, indent, nodeY, itemHeight, node.IsExpanded);

            // Node text
            int textX = indent + ArrowAreaSize + 4;
            var textColor = isSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
            Renderer.DrawText(e.Graphics, node.Text, textColor,
                textX, nodeY, w - textX - 4, itemHeight,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }

        GdiPlusRenderer.RestoreState(e.Graphics, state);

        // Outer border
        GdiPlusRenderer.DrawRectangle(e.Graphics, 0, 0, w - 1, h - 1, Tokens.Border);
    }

    private void DrawArrow(IntPtr graphics, int indent, int nodeY, int itemHeight, bool expanded)
    {
        float cx = indent + ArrowAreaSize / 2f;
        float cy = nodeY + itemHeight / 2f;
        float size = 4f;
        var color = Tokens.ForegroundMuted;

        if (expanded)
        {
            // Down chevron
            GdiPlusRenderer.DrawLine(graphics, cx - size, cy - size / 2, cx, cy + size / 2, color, 1.5f);
            GdiPlusRenderer.DrawLine(graphics, cx, cy + size / 2, cx + size, cy - size / 2, color, 1.5f);
        }
        else
        {
            // Right chevron
            GdiPlusRenderer.DrawLine(graphics, cx - size / 2, cy - size, cx + size / 2, cy, color, 1.5f);
            GdiPlusRenderer.DrawLine(graphics, cx + size / 2, cy, cx - size / 2, cy + size, color, 1.5f);
        }
    }

    // ── Mouse interaction ──

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int index = (y + _scrollY) / itemHeight;
        int newHovered = index >= 0 && index < _flatNodes.Count ? index : -1;

        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            Invalidate();
        }
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        NativeMethods.SetFocus(Handle);

        if (button != MouseButton.Left) return;

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int index = (y + _scrollY) / itemHeight;
        if (index < 0 || index >= _flatNodes.Count) return;

        var node = _flatNodes[index];
        int indent = node.Level * IndentSize;

        // Click in arrow area
        if (x >= indent && x < indent + ArrowAreaSize && node.HasChildren)
        {
            ToggleExpand(node);
        }
        else
        {
            SelectedNode = node;
        }
    }

    private IntPtr HandleDoubleClick(IntPtr lParam)
    {
        int x = LowWord(lParam);
        int y = HighWord(lParam);

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int index = (y + _scrollY) / itemHeight;
        if (index < 0 || index >= _flatNodes.Count) return IntPtr.Zero;

        var node = _flatNodes[index];
        if (node.HasChildren)
            ToggleExpand(node);

        return IntPtr.Zero;
    }

    private void ToggleExpand(TreeNode node)
    {
        node.IsExpanded = !node.IsExpanded;
        RebuildFlatList();

        if (node.IsExpanded)
            NodeExpanded?.Invoke(node);
        else
            NodeCollapsed?.Invoke(node);
    }

    // ── Keyboard interaction ──

    protected override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (_flatNodes.Count == 0) return;

        int currentIndex = _selectedNode is not null ? _flatNodes.IndexOf(_selectedNode) : -1;

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (currentIndex < _flatNodes.Count - 1)
                    SelectedNode = _flatNodes[currentIndex + 1];
                else if (currentIndex < 0 && _flatNodes.Count > 0)
                    SelectedNode = _flatNodes[0];
                EnsureVisible(SelectedNode);
                break;

            case 0x26: // VK_UP
                if (currentIndex > 0)
                    SelectedNode = _flatNodes[currentIndex - 1];
                EnsureVisible(SelectedNode);
                break;

            case 0x25: // VK_LEFT
                if (_selectedNode is not null)
                {
                    if (_selectedNode.IsExpanded && _selectedNode.HasChildren)
                    {
                        ToggleExpand(_selectedNode);
                    }
                    else
                    {
                        // Go to parent
                        var parent = FindParent(_selectedNode);
                        if (parent is not null)
                            SelectedNode = parent;
                    }
                    EnsureVisible(SelectedNode);
                }
                break;

            case 0x27: // VK_RIGHT
                if (_selectedNode is not null)
                {
                    if (_selectedNode.HasChildren)
                    {
                        if (!_selectedNode.IsExpanded)
                            ToggleExpand(_selectedNode);
                        else if (_selectedNode.Children.Count > 0)
                            SelectedNode = _selectedNode.Children[0];
                    }
                    EnsureVisible(SelectedNode);
                }
                break;

            case 0x0D: // VK_RETURN
                if (_selectedNode is not null && _selectedNode.HasChildren)
                    ToggleExpand(_selectedNode);
                break;

            case 0x24: // VK_HOME
                if (_flatNodes.Count > 0)
                    SelectedNode = _flatNodes[0];
                EnsureVisible(SelectedNode);
                break;

            case 0x23: // VK_END
                if (_flatNodes.Count > 0)
                    SelectedNode = _flatNodes[^1];
                EnsureVisible(SelectedNode);
                break;
        }
    }

    private TreeNode? FindParent(TreeNode target)
    {
        foreach (var root in Nodes)
        {
            var result = FindParentIn(root, target);
            if (result is not null) return result;
        }
        return null;
    }

    private static TreeNode? FindParentIn(TreeNode current, TreeNode target)
    {
        foreach (var child in current.Children)
        {
            if (child == target) return current;
            var result = FindParentIn(child, target);
            if (result is not null) return result;
        }
        return null;
    }

    private void EnsureVisible(TreeNode? node)
    {
        if (node is null || Handle == IntPtr.Zero) return;

        int index = _flatNodes.IndexOf(node);
        if (index < 0) return;

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int viewHeight = clientRect.Height;

        int itemTop = index * itemHeight;
        int itemBottom = itemTop + itemHeight;
        int maxScroll = Math.Max(0, _contentHeight - viewHeight);

        if (itemTop < _scrollY)
            ScrollToY(Math.Clamp(itemTop, 0, maxScroll));
        else if (itemBottom > _scrollY + viewHeight)
            ScrollToY(Math.Clamp(itemBottom - viewHeight, 0, maxScroll));
    }

    // ── Scroll handling ──

    private IntPtr HandleVScroll(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero) return IntPtr.Zero;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int pageHeight = clientRect.Height;
        int maxScroll = Math.Max(0, _contentHeight - pageHeight);

        int request = LowWord(wParam);
        int newY = request switch
        {
            NativeConstants.SB_LINEUP => _scrollY - LineScrollAmount,
            NativeConstants.SB_LINEDOWN => _scrollY + LineScrollAmount,
            NativeConstants.SB_PAGEUP => _scrollY - pageHeight,
            NativeConstants.SB_PAGEDOWN => _scrollY + pageHeight,
            NativeConstants.SB_TOP => 0,
            NativeConstants.SB_BOTTOM => maxScroll,
            NativeConstants.SB_THUMBTRACK => GetThumbTrackPos(),
            NativeConstants.SB_THUMBPOSITION => GetThumbTrackPos(),
            _ => _scrollY,
        };

        ScrollToY(Math.Clamp(newY, 0, maxScroll));
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero) return IntPtr.Zero;

        int delta = HighWord(wParam);
        int lines = (delta / NativeConstants.WHEEL_DELTA) * WheelLinesPerDetent;
        int scrollAmount = lines * LineScrollAmount;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);
        ScrollToY(Math.Clamp(_scrollY - scrollAmount, 0, maxScroll));
        return IntPtr.Zero;
    }

    private int GetThumbTrackPos()
    {
        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_TRACKPOS,
        };
        NativeMethods.GetScrollInfo(Handle, NativeConstants.SB_VERT, ref si);
        return si.nTrackPos;
    }

    private void ScrollToY(int newY)
    {
        if (newY == _scrollY) return;
        _scrollY = newY;
        UpdateScrollBarPosition();
        Invalidate();
    }

    private void UpdateScrollInfo()
    {
        if (Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var clientRect);

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_RANGE | NativeConstants.SIF_PAGE | NativeConstants.SIF_POS,
            nMin = 0,
            nMax = Math.Max(_contentHeight - 1, 0),
            nPage = (uint)Math.Max(clientRect.Height, 0),
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);

        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);
        if (_scrollY > maxScroll)
        {
            _scrollY = maxScroll;
            UpdateScrollBarPosition();
        }
    }

    private void UpdateScrollBarPosition()
    {
        if (Handle == IntPtr.Zero) return;

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_POS,
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);
    }

    // ── Focus ──

    protected override void OnGotFocus() { base.OnGotFocus(); Invalidate(); }
    protected override void OnLostFocus() { base.OnLostFocus(); Invalidate(); }

    // ── Layout ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        RebuildFlatList();
    }

    protected override void OnResize()
    {
        base.OnResize();
        UpdateScrollInfo();
    }

    public override Size MeasureOverride(Size available)
    {
        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        var defaultVisibleItems = Math.Min(Math.Max(_flatNodes.Count, 1), 8);
        var h = Height > 0 ? Height : Math.Max(defaultVisibleItems * itemHeight, itemHeight * 3);
        var w = Width > 0 ? Width : Math.Min(250, available.Width);
        return new Size(w, h);
    }

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        _contentHeight = _flatNodes.Count * itemHeight;
        UpdateScrollInfo();
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
