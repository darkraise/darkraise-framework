using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Canvas;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Where Develop's compare puts things, in the canvas's physical pixels (spec §6.5). Single and Split leave the
/// engine viewport the whole canvas; SideBySide gives it the right pane, which is also the size the before frame is
/// captured at, and leaves the left pane to the before frame.
/// </summary>
internal readonly record struct CompareLayout(DevelopCompareView View, int ViewportOffset, SizeI Viewport, int Divider)
{
    /// <summary>How far either side of the split's divider a press still grabs it.</summary>
    public const double DividerGrabPhysicalPx = 4.0;

    public static CompareLayout For(SizeI control, DevelopCompareView view, double dividerFraction) =>
        view switch
        {
            DevelopCompareView.Split => new(
                view,
                0,
                control,
                (int)Math.Round(Math.Clamp(dividerFraction, 0.0, 1.0) * control.Width)
            ),
            DevelopCompareView.SideBySide => SideBySide(control),
            _ => new(DevelopCompareView.Single, 0, control, -1),
        };

    public bool NearDivider(double physicalX) =>
        View == DevelopCompareView.Split && Math.Abs(physicalX - Divider) <= DividerGrabPhysicalPx;

    public double FractionAt(double physicalX) => Viewport.Width > 0 ? Math.Clamp(physicalX / Viewport.Width, 0.0, 1.0) : 0.5;

    // The divider is the gutter's column, always the one just left of the after pane, so it covers no column of the
    // after picture at either parity; at an even width it hides the before frame's last column instead.
    private static CompareLayout SideBySide(SizeI control)
    {
        int pane = control.Width / 2;
        int offset = control.Width - pane;
        return new(DevelopCompareView.SideBySide, offset, new SizeI(pane, control.Height), offset - 1);
    }
}

/// <summary>
/// The compare chrome drawn over the picture: the split's divider and grip, the side-by-side gutter, and the
/// Before/After badges, all on the readout plate's contrast colours because they sit over an arbitrary photograph.
/// </summary>
internal static class ComparePainter
{
    internal const string BeforeText = "Before";
    internal const string AfterText = "After";

    /// <summary>Laid over a before frame captured for a view the canvas has since left.</summary>
    internal static readonly Color StaleDim = new(0x00, 0x00, 0x00, 0x80);

    private const string BadgeFont = EditorMetrics.PlateFont;
    private const float BadgeFontSize = EditorMetrics.BadgeFontSize;
    private const float BadgePadX = EditorMetrics.BadgePadX;
    private const float BadgePadY = EditorMetrics.BadgePadY;
    private const float BadgeMargin = EditorMetrics.BadgeMargin;
    private const float BadgeRadius = EditorMetrics.BadgeRadius;
    private const float GripRadius = 7f;

    /// <param name="showAfter">
    /// False while backslash shows Before over the whole canvas: no side is the edit then. The canvas's own Before
    /// caption labels the split's viewport, so the split draws no badge; side by side keeps its left pane's badge.
    /// </param>
    public static void PaintChrome(IDrawingContext ctx, Rectangle area, CompareLayout layout, float dpiScale, bool showAfter)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        float top = area.Y + BadgeMargin;
        float divider = area.X + (float)(layout.Divider / dpiScale);
        if (layout.View == DevelopCompareView.Split)
        {
            ctx.FillRectangle(divider - 1.5f, area.Y, 3f, area.Height, EditorMetrics.ReadoutPlate);
            ctx.FillRectangle(divider - 0.5f, area.Y, 1f, area.Height, EditorMetrics.ReadoutText);
            float middle = area.Y + (area.Height / 2f);
            ctx.FillEllipse(
                divider - GripRadius,
                middle - GripRadius,
                GripRadius * 2,
                GripRadius * 2,
                EditorMetrics.ReadoutPlate
            );
            ctx.DrawEllipse(
                divider - GripRadius,
                middle - GripRadius,
                GripRadius * 2,
                GripRadius * 2,
                EditorMetrics.ReadoutText,
                1f
            );
            if (showAfter)
            {
                PaintBadge(ctx, BeforeText, area.X + BadgeMargin, top, alignRight: false);
                PaintBadge(ctx, AfterText, area.Right - BadgeMargin, top, alignRight: true);
            }
            return;
        }
        if (layout.View != DevelopCompareView.SideBySide)
            return;
        float afterLeft = area.X + (float)(layout.ViewportOffset / dpiScale);
        ctx.FillRectangle(divider, area.Y, afterLeft - divider, area.Height, EditorMetrics.ReadoutPlate);
        PaintBadge(ctx, BeforeText, area.X + BadgeMargin, top, alignRight: false);
        if (showAfter)
            PaintBadge(ctx, AfterText, afterLeft + BadgeMargin, top, alignRight: false);
    }

    private static void PaintBadge(IDrawingContext ctx, string caption, float x, float y, bool alignRight)
    {
        var (textW, textH) = ctx.MeasureText(caption, BadgeFont, BadgeFontSize, 0);
        float w = textW + (BadgePadX * 2);
        float h = textH + (BadgePadY * 2);
        float left = alignRight ? x - w : x;
        ctx.FillRoundedRect(left, y, w, h, BadgeRadius, EditorMetrics.ReadoutPlate);
        ctx.DrawText(
            caption,
            BadgeFont,
            BadgeFontSize,
            0,
            EditorMetrics.ReadoutText,
            left + BadgePadX,
            y + BadgePadY,
            textW,
            textH
        );
    }
}
