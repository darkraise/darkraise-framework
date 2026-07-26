namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Cell recipes for <see cref="StatusBar"/> (shared doc §2.3; window-shell.md §StatusBar). The bar
/// itself — <c>CellSm</c> height, <c>SurfaceHeader</c> fill, <c>BorderSubtle</c> top hairline, flexible
/// leading zone, right-aligned trailing cells — now lives in the framework; this holds only the showcase
/// cell vocabulary the control deliberately does not ship.
/// </summary>
public static class StatusBarPanel
{
    private static ThemeTokens Tokens => ThemeManager.Current;

    public static Panel Build(Control? leading = null, params Control[] trailing)
    {
        var bar = new StatusBar();
        if (leading is not null)
            bar.Leading = leading;
        foreach (var cell in trailing)
            bar.AddCell(cell);
        return bar;
    }

    /// <summary>Plain text cell: Small/12 in <c>ForegroundMuted</c>.</summary>
    public static Label TextCell(string text) => StatusBar.TextCell(text);

    /// <summary>Numeric cell in the mono face so widths do not jitter (window-shell.md §StatusBar anatomy).</summary>
    public static Label MonoCell(string text) => StatusBar.MonoCell(text);

    /// <summary>8px semantic disc + text (dashboard "Connected", data-manager dot idiom).</summary>
    public static Control DotCell(string text, ThemeColor dotColor)
    {
        var dot = new StatusDot { DotColor = dotColor };
        return View.HStack(dot, TextCell(text)).Gap(StackGap.Xs).Align(StackAlign.Center).Build();
    }

    /// <summary>Interactive cell: a flat button that reads like an inert cell at rest.</summary>
    public static Button InteractiveCell(string text, Action onClick) =>
        View.Button(text).Variant(ButtonVariant.Ghost).OnClick(onClick).Height(Tokens.CellSm - 4).Build();

    /// <summary>Inline determinate progress: fixed 120px cell — 4px track plus a Small label.</summary>
    public static Control ProgressCell(string label, double value)
    {
        var bar = View.ProgressBar().Width(56).Height(4).Build();
        bar.Value = value;
        var cell = View.HStack(bar, TextCell(label)).Gap(StackGap.Xs).Align(StackAlign.Center).Build();
        cell.Width = 120;
        return cell;
    }

    /// <summary>1px cell divider, inset <c>SpacingXs</c> from the bar's top and bottom.</summary>
    public static Control Divider() => ToolbarSeparator.Build(Tokens.CellSm - 2 * Tokens.SpacingXs);

    private sealed class StatusDot : Control
    {
        public StatusDot() => IsHitTestVisible = false;

        public ThemeColor DotColor { get; set; } = ThemeColor.Success;

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        public override Size MeasureOverride(Size available) => new(8, 8);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.FillEllipse(0, 0, Width, Height, ResolveColor(DotColor));
        }
    }
}
