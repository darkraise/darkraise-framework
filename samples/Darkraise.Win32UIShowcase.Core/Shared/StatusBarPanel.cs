namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Status-bar composition helper (shared doc §2.3; window-shell.md §StatusBar): the one
/// doc-canonical 24px (<c>CellSm</c>) bar — <c>SurfaceHeader</c> fill, 1px <c>BorderSubtle</c>
/// top hairline, leading zone flexible and end-truncated, trailing zone right-aligned
/// intrinsic-width cells.
/// </summary>
public static class StatusBarPanel
{
    private static ThemeTokens Tokens => ThemeManager.Current;

    public static Panel Build(Control? leading = null, params Control[] trailing)
    {
        var dockBuilder = View.DockPanel();
        if (trailing.Length > 0)
        {
            var cells = View.HStack(trailing).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
            cells.Margin = new Margin(Tokens.SpacingLg, 0, 0, 0);
            dockBuilder.Dock(cells, DockPosition.Right);
        }
        var dock = dockBuilder.Fill(View.HStack(leading ?? TextCell("Ready")).Align(StackAlign.Center).Build()).Build();

        var bar = new StatusBar
        {
            Height = Tokens.CellSm,
            Surface = SurfaceLevel.Header,
            Padding = new Padding(Tokens.SpacingSm, 0),
            BorderThickness = new BorderThickness(0, 1, 0, 0),
        };
        bar.Add(dock);
        return bar;
    }

    // A plain Panel bakes an explicit BorderColor at construction (Control stores the concrete value and
    // re-applies it each ComputeBoxStyle), so the top hairline would not re-resolve on a live theme flip —
    // and every showcase app flips the theme live from its View menu. Reading the token here keeps it in sync.
    private sealed class StatusBar : Panel
    {
        protected override BoxStyle ComputeBoxStyle() => base.ComputeBoxStyle() with { BorderColor = Tokens.BorderSubtle };
    }

    /// <summary>Plain text cell: Small/12 in <c>ForegroundMuted</c>.</summary>
    public static Label TextCell(string text) =>
        new()
        {
            Text = text,
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
        };

    /// <summary>Numeric cell in the mono face so widths do not jitter (window-shell.md §StatusBar anatomy).</summary>
    public static Label MonoCell(string text) =>
        new()
        {
            Text = text,
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
            Mono = true,
        };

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
