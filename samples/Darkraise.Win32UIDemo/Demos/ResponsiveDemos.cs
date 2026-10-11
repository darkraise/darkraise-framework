namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Container queries, driven by the real window. Every example fills the page's content column, so
/// resizing or maximizing the window reflows it live — no simulated widths, no preset buttons.
/// </summary>
/// <remarks>
/// Two sections deliberately keep controlled widths, because a controlled width is their whole point:
/// the side-by-side proof needs two DIFFERENT container widths visible at the same instant, and the
/// query-container section needs a cell narrower than the grid holding it.
/// </remarks>
internal static class ResponsiveDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Responsive",
            IconKind.MonitorSmartphone,
            () =>
                Page(
                    "Responsive",
                    "Container queries: layout follows the width of the box that contains it. Resize or maximize "
                        + "the window and every section below reflows live.",
                    BuildSections()
                )
        );
    }

    // ── Live width readout ──

    /// <summary>
    /// Reports its own arranged width and resolved bucket on every layout pass, so the current
    /// container width stays visible while the window edge is dragged.
    /// </summary>
    /// <remarks>
    /// It PAINTS the text rather than hosting a Label whose Text it updates. Writing to a child during
    /// layout calls <c>RequestHostLayout</c>, which re-enters the very pass doing the writing — and an
    /// equality guard is not enough to bound it, because the new text changes the label's desired size,
    /// which changes this control's width, which produces different text. That feedback loop overflows
    /// the stack. Painting reads the width and writes nothing, so no layout is ever triggered.
    /// </remarks>
    private sealed class WidthReadout : Control
    {
        private const int LineHeight = 20;

        public override Size MeasureOverride(Size available) =>
            new(available.Width < int.MaxValue / 2 ? available.Width : 0, LineHeight);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.DrawText(
                Describe(Width),
                ThemeManager.Current.FontFamily,
                ThemeManager.Current.FontSizeSm,
                0,
                ThemeManager.Current.ForegroundMuted,
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                vAlign: 1
            );
        }
    }

    private static string Describe(int width)
    {
        if (width <= 0)
            return "measuring…";

        string bucket =
            width >= 1536 ? "Xxl"
            : width >= 1280 ? "Xl"
            : width >= 1024 ? "Lg"
            : width >= 768 ? "Md"
            : width >= 640 ? "Sm"
            : width >= 480 ? "Xs"
            : "Base";

        return $"container {width} logical px — bucket {bucket}";
    }

    /// <summary>An example that fills the content column, captioned with its live width.</summary>
    private static Control Live(Control content)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(new WidthReadout());
        stack.Add(content);
        return stack;
    }

    private static Panel Swatch(int height = 56) =>
        new()
        {
            Height = height,
            Surface = SurfaceLevel.Surface2,
            CornerRadius = 6,
        };

    // ── Sections ──

    private static Control BuildSections()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xl };

        stack.Add(
            Section(
                "Grid columns",
                "View.Grid(cards)\n    .Cols(Cols1)\n    .ColsAt(Bp.Sm, Cols2)\n    .ColsAt(Bp.Lg, Cols3)\n    .ColsAt(Bp.Xl, Cols4)",
                Live(BuildGridColumns())
            )
        );

        stack.Add(
            Section(
                "Hide and show",
                "sidePane.HideBelow(Bp.Md)   // the freed space reflows to the sibling",
                Live(BuildHideShow())
            )
        );

        stack.Add(
            Section(
                "Orientation flip",
                "panel.LayoutAt(Bp.Lg, new StackLayout(Orientation.Horizontal, 8))",
                Live(BuildOrientationFlip())
            )
        );

        stack.Add(
            Section(
                "Size and spacing",
                "box.Width(200).WidthAt(Bp.Lg, 380).PaddingAt(Bp.Md, new Padding(20))",
                Live(BuildSizeAndSpacing())
            )
        );

        stack.Add(
            Section(
                "Escape hatch",
                "View.Button(\"Save\")\n    .At(Bp.Base, b => b.Text(\"Save\"))\n    .At(Bp.Lg, b => b.Text(\"Save changes\"))",
                Live(BuildEscapeHatch())
            )
        );

        stack.Add(Section("Container queries, not window queries", ContainerQueryCode, BuildContainerQueryProof()));

        stack.Add(Section("Query containers", QueryContainerCode, BuildQueryContainers()));

        stack.Add(Section("Containment", ContainmentCode, BuildContainment()));

        return stack;
    }

    private static Control BuildGridColumns()
    {
        var grid = View.Grid()
            .Cols(LPC.Grid.GridCols.Cols1)
            .ColsAt(Breakpoint.Sm, LPC.Grid.GridCols.Cols2)
            .ColsAt(Breakpoint.Lg, LPC.Grid.GridCols.Cols3)
            .ColsAt(Breakpoint.Xl, LPC.Grid.GridCols.Cols4)
            .Build();

        for (int i = 0; i < 6; i++)
            grid.Add(Swatch());

        return grid;
    }

    private static Control BuildHideShow()
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) };
        row.Add(View.Panel(new Label { Text = "side pane (Md and up)" }).HideBelow(Breakpoint.Md).Width(180).Build());
        row.Add(Swatch(96));
        return row;
    }

    private static Control BuildOrientationFlip()
    {
        var panel = View.Panel().LayoutAt(Breakpoint.Lg, new StackLayout(Orientation.Horizontal, 8)).Build();
        panel.Layout = new StackLayout(Orientation.Vertical, 8);
        for (int i = 0; i < 3; i++)
            panel.Add(Swatch(40));
        return panel;
    }

    private static Control BuildSizeAndSpacing() =>
        View.Panel(new Label { Text = "width and padding follow the container" })
            .Width(200)
            .WidthAt(Breakpoint.Lg, 380)
            .PaddingAt(Breakpoint.Md, new Padding(20))
            .Build();

    private static Control BuildEscapeHatch() =>
        View.Button("Save").At(Breakpoint.Base, b => b.Text("Save")).At(Breakpoint.Lg, b => b.Text("Save changes")).Build();

    // ── The section that justifies the architecture ──

    private const string ContainerQueryCode =
        "// identical declarations, two containers, one window, same instant\n"
        + "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Sm, Cols2).ColsAt(Bp.Lg, Cols3)";

    /// <summary>
    /// Two structurally identical grids in a draggable split. Drag the handle and they resolve in
    /// OPPOSITE directions at the same instant — one gains a column exactly as the other loses one.
    /// A viewport media-query layer cannot produce this; it is the whole reason the engine resolves
    /// against the container. A Resizable pane qualifies because its width comes from the drag, not
    /// from the page.
    /// </summary>
    private static Control BuildContainerQueryProof()
    {
        var split = new Resizable { Orientation = Orientation.Horizontal, Height = 300 };
        split.AddPanel(ProofPane("left pane"), 35);
        split.AddPanel(ProofPane("right pane"), 65);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(new Label { Text = "Drag the divider — the two grids reflow independently.", Wrap = true });
        stack.Add(split);
        return stack;

        static Control ProofPane(string caption)
        {
            var pane = new Panel { Layout = new StackLayout(Orientation.Vertical, 4), Padding = new Padding(4) };
            pane.Add(new Label { Text = caption });
            pane.Add(new WidthReadout());
            pane.Add(BuildGridColumns());
            return pane;
        }
    }

    private const string QueryContainerCode =
        "// a Grid CELL is not a query container (CSS: a grid item establishes no containment)\n"
        + "cellContent                      // resolves against the Grid's full content width\n"
        + "cellContent.AsQueryContainer()   // resolves against its own, much narrower, cell width";

    private static Control BuildQueryContainers()
    {
        var grid = View.Grid().Cols(LPC.Grid.GridCols.Cols2).Build();
        grid.Add(Cell("plain cell — follows the GRID's width", queryContainer: false));
        grid.Add(Cell("AsQueryContainer — follows its OWN width", queryContainer: true));
        return grid;

        static Control Cell(string caption, bool queryContainer)
        {
            var builder = View.Panel();
            if (queryContainer)
                builder = builder.AsQueryContainer();

            var cell = builder.Build();
            cell.Layout = new StackLayout(Orientation.Vertical, 4);
            cell.Add(new Label { Text = caption, Wrap = true });
            cell.Add(View.Panel(new Label { Text = "shown from Md up" }).HideBelow(Breakpoint.Md).Height(32).Build());
            return cell;
        }
    }

    private const string ContainmentCode =
        "// a hug-width container is NOT a width-query subject (CSS size containment)\n"
        + "// its width comes from its children, so a width rule there would oscillate";

    /// <summary>
    /// A limitation shown on screen is a limitation; the same limitation found at runtime is a bug
    /// report. This section deliberately does not resolve, and says why.
    /// </summary>
    private static Control BuildContainment()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(
            new Label
            {
                Text =
                    "The row below hugs its content, so its width is decided by its children. Rules under it "
                    + "deliberately do NOT resolve — resolving them would flip-flop every layout pass — and a "
                    + "Debug diagnostic explains it. Give a container an imposed width to make it a query subject.",
                Wrap = true,
            }
        );

        var hug = new LPC.Inline { Gap = LPC.StackGap.Sm };
        hug.Add(View.Panel(new Label { Text = "never appears" }).HideBelow(Breakpoint.Sm).Width(120).Height(32).Build());
        hug.Add(Swatch(32));
        stack.Add(hug);
        return stack;
    }
}
