namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Pagination : Control, IAutomationFragmentSource
{
    public Pagination()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<Cell> _cells = [];
    private int _totalPages;
    private int _currentPage = 1;
    private int _visiblePageCount = 5;
    private int _hoveredIndex = -1;

    internal void SetHoveredIndexForTest(int index) => _hoveredIndex = index;

    private PaginationVariant _variant = PaginationVariant.Default;
    private FontSize _sizeVariant = FontSize.Md;
    private bool _showFirstLast;

    public int TotalPages
    {
        get => _totalPages;
        set
        {
            if (_totalPages == value)
                return;
            _totalPages = Math.Max(value, 0);
            CoerceCurrentPage();
            RebuildCells();
        }
    }

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            int clamped = Math.Clamp(value, 1, Math.Max(_totalPages, 1));
            if (_currentPage == clamped)
                return;
            _currentPage = clamped;
            RebuildCells();
            PageChanged?.Invoke(_currentPage);
        }
    }

    public int VisiblePageCount
    {
        get => _visiblePageCount;
        set
        {
            if (_visiblePageCount == value)
                return;
            _visiblePageCount = Math.Clamp(value, 3, 9);
            RebuildCells();
        }
    }

    public PaginationVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public FontSize SizeVariant
    {
        get => _sizeVariant;
        set
        {
            if (_sizeVariant == value)
                return;
            _sizeVariant = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public bool ShowFirstLast
    {
        get => _showFirstLast;
        set
        {
            if (_showFirstLast == value)
                return;
            _showFirstLast = value;
            RebuildCells();
            RequestHostLayout();
        }
    }

    public event Action<int>? PageChanged;

    // ── Sizing helpers ──

    private int CellSize =>
        SizeVariant switch
        {
            FontSize.Sm => Tokens.ControlHeightSm,
            FontSize.Lg => Tokens.ControlHeightLg,
            _ => Tokens.ControlHeight,
        };

    private float GetFontSize() =>
        SizeVariant switch
        {
            FontSize.Sm => Tokens.FontSizeSm,
            FontSize.Lg => Tokens.FontSizeLg,
            _ => Tokens.FontSizeMd,
        };

    private int CellGap => Variant == PaginationVariant.Filled ? 0 : Tokens.SpacingXs;

    // ── Cell model ──

    private enum CellKind
    {
        First,
        Prev,
        Next,
        Last,
        Page,
        Ellipsis,
    }

    private record struct Cell(CellKind Kind, int Page);

    private void RebuildCells()
    {
        _cells.Clear();
        if (_totalPages <= 0)
        {
            Invalidate();
            return;
        }

        if (ShowFirstLast)
            _cells.Add(new Cell(CellKind.First, 0));
        _cells.Add(new Cell(CellKind.Prev, 0));

        var pages = ComputeVisiblePages();
        int prevPage = 0;
        foreach (int p in pages)
        {
            if (prevPage > 0 && p > prevPage + 1)
                _cells.Add(new Cell(CellKind.Ellipsis, 0));
            _cells.Add(new Cell(CellKind.Page, p));
            prevPage = p;
        }

        _cells.Add(new Cell(CellKind.Next, 0));
        if (ShowFirstLast)
            _cells.Add(new Cell(CellKind.Last, 0));
        Invalidate();
    }

    private List<int> ComputeVisiblePages()
    {
        if (_totalPages <= _visiblePageCount + 2)
            return Enumerable.Range(1, _totalPages).ToList();

        var pages = new List<int> { 1 };
        int half = _visiblePageCount / 2;
        int start = Math.Max(2, _currentPage - half);
        int end = Math.Min(_totalPages - 1, _currentPage + half);

        if (end - start + 1 < _visiblePageCount)
        {
            if (start == 2)
                end = Math.Min(_totalPages - 1, start + _visiblePageCount - 1);
            else
                start = Math.Max(2, end - _visiblePageCount + 1);
        }

        for (int i = start; i <= end; i++)
            pages.Add(i);

        pages.Add(_totalPages);
        return pages;
    }

    private void CoerceCurrentPage()
    {
        if (_totalPages > 0 && _currentPage > _totalPages)
            _currentPage = _totalPages;
        if (_currentPage < 1)
            _currentPage = 1;
    }

    // ── Rendering ──

    protected override BoxStyle ComputeBoxStyle() => new() { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (_cells.Count == 0)
            return;

        int size = CellSize;
        int gap = CellGap;
        float radius = Tokens.RadiusSm;
        float fontSize = GetFontSize();
        bool isFilled = Variant == PaginationVariant.Filled;
        bool isOutlined = Variant == PaginationVariant.Outlined;

        int totalW = _cells.Count * size + (_cells.Count - 1) * gap;
        float x = contentArea.X;
        float y = contentArea.Y + (contentArea.Height - size) / 2f;

        // Filled variant: draw background pill behind everything
        if (isFilled)
        {
            float pillRadius = size / 2f;
            ctx.FillRoundedRect(x, y, totalW, size, pillRadius, Tokens.Surface1);
        }

        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            bool isHovered = i == _hoveredIndex;
            bool isCurrentPage = cell.Kind == CellKind.Page && cell.Page == _currentPage;
            bool isNav = cell.Kind is CellKind.Prev or CellKind.Next or CellKind.First or CellKind.Last;
            bool isDisabled = cell.Kind switch
            {
                CellKind.Prev or CellKind.First => _currentPage <= 1,
                CellKind.Next or CellKind.Last => _currentPage >= _totalPages,
                _ => false,
            };

            // Cell background + border — outlined cells where a fill and border
            // coincide use the combined call so the border has a single AA edge.
            if (isCurrentPage)
            {
                // Filled is the sanctioned solid-Primary variant (design-system.md §2); Default and
                // Outlined use the SelectionFill/border-only nav-row recipe instead of a solid accent block.
                if (isFilled)
                    ctx.FillRoundedRect(x, y, size, size, radius, Tokens.Primary.Base);
                else if (isOutlined)
                    ctx.DrawRoundedRect(x, y, size, size, radius, Tokens.Primary.Base);
                else
                    ctx.FillRoundedRect(x, y, size, size, radius, Tokens.SelectionFill);
            }
            else if (isHovered && cell.Kind != CellKind.Ellipsis && !isDisabled)
            {
                // Host-relative state steps (§3.1/§6): cells rest transparent on the host, so
                // hover is one visible step above it and a held press one further — the old
                // Surface2/Surface3 pair was one host's recipe stamped everywhere.
                var cellFill = IsPressed ? Tokens.PressStepFor(HostSurface) : Tokens.HoverStepFor(HostSurface);
                if (isOutlined)
                    ctx.FillRoundedRectWithBorder(x, y, size, size, radius, cellFill, Tokens.Border);
                else
                    ctx.FillRoundedRect(x, y, size, size, radius, cellFill);
            }
            else if (isOutlined && cell.Kind != CellKind.Ellipsis)
            {
                ctx.DrawRoundedRect(x, y, size, size, radius, Tokens.Border);
            }
            else if (Variant == PaginationVariant.Default && isNav && !isDisabled && !isHovered)
            {
                ctx.DrawRoundedRect(x, y, size, size, radius, Tokens.Border);
            }

            // Cell content
            if (isNav)
            {
                var icon = cell.Kind switch
                {
                    CellKind.First => IconKind.ChevronsLeft,
                    CellKind.Prev => IconKind.ChevronLeft,
                    CellKind.Next => IconKind.ChevronRight,
                    _ => IconKind.ChevronsRight,
                };
                var color =
                    isDisabled ? Tokens.ForegroundSubtle
                    : isHovered ? Tokens.Foreground
                    : Tokens.ForegroundMuted;
                DrawIconCentered(ctx, icon, x, y, size, fontSize, color);
            }
            else if (cell.Kind == CellKind.Ellipsis)
            {
                ThemeRenderer.DrawText(ctx, "\u2026", Tokens.ForegroundMuted, x, y, size, size, fontSize, hAlign: 1, vAlign: 1);
            }
            else
            {
                Color textColor;
                if (isCurrentPage)
                    // Filled is on-color (it sits on a solid Primary fill); Outlined keeps its accent
                    // text (part of the border+text marker); Default reads plain Foreground like every
                    // other SelectionFill-marked control.
                    textColor =
                        isFilled ? Tokens.Primary.Foreground
                        : isOutlined ? Tokens.Primary.Base
                        : Tokens.Foreground;
                else
                    textColor = Tokens.Foreground;

                var weight = isCurrentPage ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
                ThemeRenderer.DrawText(
                    ctx,
                    cell.Page.ToString(CultureInfo.CurrentCulture),
                    textColor,
                    x,
                    y,
                    size,
                    size,
                    fontSize,
                    weight,
                    hAlign: 1,
                    vAlign: 1
                );
            }

            x += size + gap;
        }
    }

    private static void DrawIconCentered(
        IDrawingContext ctx,
        IconKind kind,
        float cellX,
        float cellY,
        int cellSize,
        float fontSize,
        Color color
    )
    {
        float iconSize = fontSize + 2;
        float ix = cellX + (cellSize - iconSize) / 2f;
        float iy = cellY + (cellSize - iconSize) / 2f;

        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        var scale = iconSize / 24f;
        var state = ctx.SaveState();
        ctx.Translate(ix, iy);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            IconPainter.DeviceStroke(IconPainter.DefaultStrokeWidth, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }

    // ── Interaction ──

    protected internal override void OnClick()
    {
        if (_hoveredIndex < 0 || _hoveredIndex >= _cells.Count)
            return;
        Activate(_cells[_hoveredIndex]);
    }

    private void Activate(Cell cell)
    {
        switch (cell.Kind)
        {
            case CellKind.First when _currentPage > 1:
                CurrentPage = 1;
                break;
            case CellKind.Prev when _currentPage > 1:
                CurrentPage--;
                break;
            case CellKind.Next when _currentPage < _totalPages:
                CurrentPage++;
                break;
            case CellKind.Last when _currentPage < _totalPages:
                CurrentPage = _totalPages;
                break;
            case CellKind.Page when cell.Page != _currentPage:
                CurrentPage = cell.Page;
                break;
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_cells.Count == 0)
            return;

        int size = CellSize;
        int gap = CellGap;
        int stride = size + gap;
        var box = LocalContentBox();
        // The cells paint as one row of size-tall squares centred in the content box (OnPaintContent), so a
        // pointer above or below that row, in the vertical Padding or a taller control, is over no cell.
        float rowTop = box.Y + (box.Height - size) / 2f;
        bool onRow = y >= rowTop && y < rowTop + size;
        // Integer division truncates toward zero, so a point in the left padding must be rejected before
        // dividing or it would map to cell 0.
        int localX = x - box.X;
        int index = onRow && stride > 0 && localX >= 0 ? localX / stride : -1;
        int newHover = index >= 0 && index < _cells.Count ? index : -1;

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            Invalidate();
        }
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

    // ── Automation ──

    /// <summary>
    /// One Button per cell but the ellipsis. A cell's key is its kind and page, so the Previous and Next buttons,
    /// and a page button that stays in view, keep their identity while the visible pages move.
    /// </summary>
    IReadOnlyList<AutomationFragment> IAutomationFragmentSource.GetAutomationFragments()
    {
        int size = CellSize;
        int stride = size + CellGap;
        var box = LocalContentBox();
        int rowTop = box.Y + (box.Height - size) / 2;
        var fragments = new List<AutomationFragment>(_cells.Count);
        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            if (cell.Kind == CellKind.Ellipsis)
                continue;
            string name = cell.Kind switch
            {
                CellKind.First => "First",
                CellKind.Prev => "Previous",
                CellKind.Next => "Next",
                CellKind.Last => "Last",
                _ => cell.Page.ToString(CultureInfo.CurrentCulture),
            };
            fragments.Add(
                new AutomationFragment(
                    ((int)cell.Kind << 24) | cell.Page,
                    UiaProviderIds.ButtonControlType,
                    name,
                    new Rectangle(box.X + i * stride, rowTop, size, size),
                    AutomationPatterns.Invoke,
                    Invoke: () => Activate(cell),
                    IsSelected: null,
                    Select: null
                )
            );
        }
        return fragments;
    }

    // ── Keyboard ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        switch (keyCode)
        {
            case 0x25 when _currentPage > 1: // VK_LEFT
                CurrentPage--;
                return true;
            case 0x27 when _currentPage < _totalPages: // VK_RIGHT
                CurrentPage++;
                return true;
            case 0x24: // VK_HOME
                CurrentPage = 1;
                return true;
            case 0x23: // VK_END
                CurrentPage = _totalPages;
                return true;
        }
        return false;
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

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    // ── Layout ──

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        int size = CellSize;
        int gap = CellGap;
        int totalW = _cells.Count > 0 ? _cells.Count * size + (_cells.Count - 1) * gap : size;
        var box = InflateByBoxInsets(new Size(totalW, size));

        return new Size(
            HasExplicitWidth ? AuthoredWidth : Math.Min(box.Width, available.Width),
            HasExplicitHeight ? AuthoredHeight : box.Height
        );
    }
}
