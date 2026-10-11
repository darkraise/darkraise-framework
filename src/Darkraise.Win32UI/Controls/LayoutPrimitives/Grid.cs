namespace Darkraise.Win32UI.Controls.LayoutPrimitives;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Equal-column grid primitive mirroring the web template's <c>&lt;Grid&gt;</c>.
/// Lays children out in N equal-width columns; rows wrap once <c>Cols</c>
/// cells fill. Inter-cell gaps follow the web's gap scale.
/// </summary>
/// <remarks>
/// Column count is responsive through the container-query layer: declare the cascade explicitly with
/// <c>GridBuilder.ColsAt</c>, which resolves against this grid's own content width. The web template's
/// implicit <c>responsive</c> flag was deliberately not carried over — an implicit column drop is less
/// predictable than a declared cascade, and the explicit form expresses the same intent.
/// </remarks>
public class Grid : Panel
{
    public enum GridCols
    {
        Cols1 = 1,
        Cols2 = 2,
        Cols3 = 3,
        Cols4 = 4,
        Cols6 = 6,
        Cols12 = 12,
    }

    public enum GridGap
    {
        None,
        Xs,
        Sm,
        Md,
        Lg,
        Xl,
        Density,
    }

    private GridCols _cols = GridCols.Cols1;
    private GridGap _gap = GridGap.Md;

    public Grid()
    {
        // Grid uses its own PerformLayout below; clear any inherited layout
        // manager so the base Panel doesn't double-arrange children.
        Layout = null;
    }

    public GridCols Cols
    {
        get => _cols;
        set
        {
            if (_cols == value)
                return;
            _cols = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public GridGap Gap
    {
        get => _gap;
        set
        {
            if (_gap == value)
                return;
            _gap = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private protected override object? ReadResponsiveValueCore(ResponsiveProperty property) =>
        property switch
        {
            ResponsiveProperty.GridCols => Cols,
            ResponsiveProperty.GridGap => Gap,
            _ => base.ReadResponsiveValueCore(property),
        };

    private protected override void WriteResponsiveValueCore(ResponsiveProperty property, object? value)
    {
        switch (property)
        {
            case ResponsiveProperty.GridCols:
                Cols = (GridCols)value!;
                break;
            case ResponsiveProperty.GridGap:
                Gap = (GridGap)value!;
                break;
            default:
                base.WriteResponsiveValueCore(property, value);
                break;
        }
    }

    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        var ep = Padding;
        int colCount = (int)_cols;
        int gap = ResolveGap(_gap);

        // Under an unbounded width (a hug-measuring ancestor) `available.Width` is ~int.MaxValue;
        // contentW/cellW must not see it either (it would hand every child an equally unbounded cellW).
        bool unboundedWidth = available.Width >= int.MaxValue / 2;
        int contentW = System.Math.Max(available.Width - ep.Horizontal, 0);
        int cellW = colCount > 0 ? (contentW - gap * (colCount - 1)) / colCount : contentW;
        if (cellW < 0)
            cellW = 0;

        // Walk children in row-major order; track each row's max cell height, and — only under an
        // unbounded width — each column's own natural (hug) width for the fallback below.
        var colW = unboundedWidth ? new int[colCount] : [];
        int rowH = 0,
            totalH = 0,
            idx = 0;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            var m = child.Margin;
            var desired = child.Measure(
                unboundedWidth
                    ? new Size(int.MaxValue, int.MaxValue)
                    : new Size(System.Math.Max(cellW - m.Horizontal, 0), int.MaxValue)
            );
            rowH = System.Math.Max(rowH, desired.Height + m.Vertical);
            if (unboundedWidth)
            {
                int col = idx % colCount;
                colW[col] = System.Math.Max(colW[col], desired.Width + m.Horizontal);
            }
            idx++;
            if (idx % colCount == 0)
            {
                totalH += rowH + (idx > colCount ? gap : 0);
                if (idx == colCount)
                    totalH = rowH; // first row, no leading gap
                rowH = 0;
            }
        }
        // Trailing partial row
        if (idx % colCount != 0)
            totalH += (idx > colCount ? gap : 0) + rowH;
        if (idx <= colCount)
            totalH = System.Math.Max(totalH, rowH);

        int naturalW = 0;
        if (unboundedWidth)
        {
            foreach (var w in colW)
                naturalW += w;
            naturalW += gap * System.Math.Max(colCount - 1, 0);
        }

        return new Size(
            HasExplicitWidth ? AuthoredWidth
                : unboundedWidth ? naturalW + ep.Horizontal
                : System.Math.Max(contentW, 0) + ep.Horizontal,
            HasExplicitHeight ? AuthoredHeight : totalH + ep.Vertical
        );
    }

    public override void PerformLayout()
    {
        Rectangle bounds;
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return;
            NativeMethods.GetClientRect(Handle, out var rect);
            // GetClientRect reports physical pixels; the arrange pass below runs in logical units.
            float scale = DpiUtil.ScaleFor(Handle);
            bounds = new Rectangle(0, 0, DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
        }

        var ep = Padding;

        // Grid re-implements PerformLayout and never calls base, so it resolves for itself.
        ResolveResponsive(bounds.Width - ep.Horizontal, widthIsImposed: MeasuredWidthWasImposed);

        int colCount = (int)_cols;
        int gap = ResolveGap(_gap);

        int contentW = System.Math.Max(bounds.Width - ep.Horizontal, 0);
        int cellW = colCount > 0 ? (contentW - gap * (colCount - 1)) / colCount : contentW;
        if (cellW < 0)
            cellW = 0;

        int row = 0,
            col = 0,
            rowTop = ep.Top,
            rowH = 0;
        foreach (var child in Children)
        {
            if (!child.Visible)
                continue;
            var m = child.Margin;
            int cellX = ep.Left + col * (cellW + gap);
            var desired = child.Measure(new Size(System.Math.Max(cellW - m.Horizontal, 0), int.MaxValue));
            // A child given an explicit width keeps it (pinned to the cell start); otherwise it fills the cell.
            int childW = child.HasExplicitWidth ? child.Width : System.Math.Max(cellW - m.Horizontal, 0);
            child.ArrangeOverride(new Rectangle(cellX + m.Left, rowTop + m.Top, childW, desired.Height));
            rowH = System.Math.Max(rowH, desired.Height + m.Vertical);

            col++;
            if (col >= colCount)
            {
                col = 0;
                rowTop += rowH + gap;
                rowH = 0;
                row++;
            }
        }
    }

    [ThemeExempt("GridGap.None's 0 IS the enum's meaning (no gap); every other arm resolves a Tokens.Spacing* value")]
    private static int ResolveGap(GridGap g) =>
        g switch
        {
            GridGap.None => 0,
            GridGap.Xs => Tokens.SpacingXs,
            GridGap.Sm => Tokens.SpacingSm,
            GridGap.Md => Tokens.SpacingMd,
            GridGap.Lg => Tokens.SpacingLg,
            GridGap.Xl => Tokens.SpacingXl,
            // Framework default gap — the fixed StackGap spacing token.
            GridGap.Density => Tokens.StackGap,
            _ => Tokens.SpacingMd,
        };

    /// <summary>
    /// Grid resolves its gap live on every Measure/PerformLayout pass (no cached layout to go
    /// stale), but nothing otherwise prompts a relayout on a live theme change — request one
    /// explicitly (Collapsible/AdornedInput idiom).
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        RequestHostLayout();
        Invalidate();
    }

    internal static int ResolveGapForTest(GridGap g) => ResolveGap(g);
}
