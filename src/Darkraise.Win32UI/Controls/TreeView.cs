namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public record struct TreeViewItemContext
{
    public TreeNode Node { get; init; }
    public Layout.Rectangle Bounds { get; init; }
    public bool IsSelected { get; init; }
    public bool IsHovered { get; init; }
    public ThemeTokens Tokens { get; init; }

    public void DrawIcon(IDrawingContext ctx, IconKind kind, float x, float y, float size, float strokeWidth = 2f)
    {
        var color = IsSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
        DrawIcon(ctx, kind, x, y, size, color, strokeWidth);
    }

    public void DrawIcon(IDrawingContext ctx, IconKind kind, float x, float y, float size, Color color, float strokeWidth = 2f)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        var scale = size / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, strokeWidth, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }
}

public class TreeView : Control, IFrameTickable
{
    public TreeView()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<TreeNode> _flatNodes = [];
    private TreeNode? _selectedNode;
    private int _hoveredIndex = -1;
    private int _scrollY;
    private int _contentHeight;

    // Disclosure-chevron rotation for the node currently expanding/collapsing
    // (0° = collapsed/right, 90° = expanded/down). One node animates at a time.
    private TreeNode? _animNode;
    private readonly AngleTween _arrow = new();

    private const int WheelLinesPerDetent = 3;
    private const int LineScrollAmount = 20;
    private const int ArrowAreaSize = 16;

    public List<TreeNode> Nodes { get; } = [];

    public TreeNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode == value)
                return;
            if (_selectedNode is not null)
                _selectedNode.IsSelected = false;
            _selectedNode = value;
            if (_selectedNode is not null)
                _selectedNode.IsSelected = true;
            Invalidate();
            if (value is not null)
                SelectionChanged?.Invoke(value);
        }
    }

    public int IndentSize { get; set; } = 20;
    public int NodeHeight { get; set; }

    public Action<IDrawingContext, TreeViewItemContext>? ItemTemplate { get; set; }

    public event Action<TreeNode>? SelectionChanged;
    public event Action<TreeNode>? NodeExpanded;
    public event Action<TreeNode>? NodeCollapsed;

    protected override string GetWindowClassName() => "DarkraiseTreeView";

    protected override uint GetWindowStyle() => base.GetWindowStyle() | NativeConstants.WS_VSCROLL;

    // ── Box Model ──

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Background = Tokens.SurfaceBase,
            BorderColor = IsFocused ? Tokens.BorderFocus : Tokens.Border,
            BorderWidth = 1f,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (_flatNodes.Count == 0 && Nodes.Count > 0)
            RebuildFlatList();

        if (_flatNodes.Count == 0)
            return;

        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;

        // Clip to content area
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, w, h);

        int firstVisible = _scrollY / itemHeight;
        int lastVisible = (_scrollY + h) / itemHeight;

        for (int i = firstVisible; i <= lastVisible && i < _flatNodes.Count; i++)
        {
            var node = _flatNodes[i];
            int nodeY = contentArea.Y + i * itemHeight - _scrollY;
            int indent = node.Level * IndentSize;
            bool isSelected = node == _selectedNode;
            bool isHovered = i == _hoveredIndex && !isSelected;

            // Row background
            if (isSelected)
                ctx.FillRectangle(contentArea.X, nodeY, w, itemHeight, Enabled ? Tokens.Primary.Base : Tokens.Surface3);
            else if (isHovered && Enabled)
                ctx.FillRectangle(contentArea.X, nodeY, w, itemHeight, Tokens.Surface2);

            // Expand/collapse arrow
            if (node.HasChildren)
                DrawArrow(ctx, contentArea.X + indent, nodeY, itemHeight, node);

            // Node content
            int contentX = contentArea.X + indent + ArrowAreaSize + 4;
            int contentW = contentArea.X + w - contentX - 4;

            if (ItemTemplate is not null)
            {
                var itemContext = new TreeViewItemContext
                {
                    Node = node,
                    Bounds = new Layout.Rectangle(contentX, nodeY, contentW, itemHeight),
                    IsSelected = isSelected,
                    IsHovered = isHovered,
                    Tokens = Tokens,
                };
                ItemTemplate(ctx, itemContext);
            }
            else
            {
                var textColor =
                    !Enabled ? Tokens.ForegroundSubtle
                    : isSelected ? Tokens.Primary.Foreground
                    : Tokens.Foreground;
                Renderer.DrawText(
                    ctx,
                    node.Text,
                    textColor,
                    contentX,
                    nodeY,
                    contentW,
                    itemHeight,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }
        }

        ctx.RestoreState(state);
    }

    private void DrawArrow(IDrawingContext ctx, int indent, int nodeY, int itemHeight, TreeNode node)
    {
        const float iconSize = 14f;
        float cx = indent + ArrowAreaSize / 2f;
        float cy = nodeY + itemHeight / 2f;
        // ChevronRight rotated 0° (collapsed) → 90° (expanded). The toggling node
        // eases via _arrow; all others sit at their static angle.
        float angle = ReferenceEquals(node, _animNode) ? _arrow.Current : (node.IsExpanded ? 90f : 0f);
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            cx - iconSize / 2f,
            cy - iconSize / 2f,
            iconSize,
            Tokens.ForegroundMuted,
            rotationDeg: angle
        );
    }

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

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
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

        Cursor = newHovered != -1 ? CursorType.Hand : CursorType.Arrow;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        NativeMethods.SetFocus(Handle);

        if (button != MouseButton.Left)
            return;

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int index = (y + _scrollY) / itemHeight;
        if (index < 0 || index >= _flatNodes.Count)
            return;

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
        if (index < 0 || index >= _flatNodes.Count)
            return IntPtr.Zero;

        var node = _flatNodes[index];
        if (node.HasChildren)
            ToggleExpand(node);

        return IntPtr.Zero;
    }

    private void ToggleExpand(TreeNode node)
    {
        bool nowExpanded = !node.IsExpanded;
        node.IsExpanded = nowExpanded;

        // Spin this node's disclosure chevron from its prior angle to the new one.
        _animNode = node;
        _arrow.Snap(nowExpanded ? 0f : 90f);
        _arrow.To(nowExpanded ? 90f : 0f);
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);

        RebuildFlatList();

        if (nowExpanded)
            NodeExpanded?.Invoke(node);
        else
            NodeCollapsed?.Invoke(node);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_arrow.Tick(deltaMs))
        {
            _animNode = null;
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        }
    }

    // ── Keyboard interaction ──

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (_flatNodes.Count == 0)
            return;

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
            if (result is not null)
                return result;
        }
        return null;
    }

    private static TreeNode? FindParentIn(TreeNode current, TreeNode target)
    {
        foreach (var child in current.Children)
        {
            if (child == target)
                return current;
            var result = FindParentIn(child, target);
            if (result is not null)
                return result;
        }
        return null;
    }

    private void EnsureVisible(TreeNode? node)
    {
        if (node is null || Handle == IntPtr.Zero)
            return;

        int index = _flatNodes.IndexOf(node);
        if (index < 0)
            return;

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
        if (Handle == IntPtr.Zero)
            return IntPtr.Zero;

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
        if (Handle == IntPtr.Zero)
            return IntPtr.Zero;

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
        var si = new SCROLLINFO { cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(), fMask = NativeConstants.SIF_TRACKPOS };
        NativeMethods.GetScrollInfo(Handle, NativeConstants.SB_VERT, ref si);
        return si.nTrackPos;
    }

    private void ScrollToY(int newY)
    {
        if (newY == _scrollY)
            return;
        _scrollY = newY;
        UpdateScrollBarPosition();
        Invalidate();
    }

    private void UpdateScrollInfo()
    {
        if (Handle == IntPtr.Zero)
            return;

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
        if (Handle == IntPtr.Zero)
            return;

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_POS,
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);
    }

    // ── Focus ──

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

    // ── Layout ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        RebuildFlatList();
    }

    protected internal override void OnResize()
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

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        _contentHeight = _flatNodes.Count * itemHeight;
        UpdateScrollInfo();
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
