namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Container queries, shown without ever resizing the window. Each example lives in a width-controlled
/// host that is its own query subject, so the reflow is driven from inside the page — which is the only
/// honest way to demonstrate that rules follow the CONTAINER rather than the viewport.
/// </summary>
internal static class ResponsiveDemos
{
    private static readonly (string Label, int Width)[] Presets =
    [
        ("Xs", 480),
        ("Sm", 640),
        ("Md", 768),
        ("Lg", 1024),
        ("Xl", 1280),
    ];

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Responsive",
            IconKind.MonitorSmartphone,
            () =>
                Page(
                    "Responsive",
                    "Container queries: layout follows the width of the box that contains it, not the window.",
                    BuildSections()
                )
        );
    }

    // ── Harness ──

    /// <summary>
    /// A width-controlled host that is its own container-query subject. The preset buttons snap to each
    /// threshold so boundaries can be hit exactly rather than hunted for, and the badge reports the
    /// resolved bucket — which is how an off-by-one at a threshold becomes visible immediately.
    /// </summary>
    private static Control Harness(Control content, int contentHeight, int initialWidth = 1024)
    {
        var host = new Panel
        {
            IsExplicitQueryContainer = true,
            Width = initialWidth,
            Layout = new StackLayout(Orientation.Vertical, 8),
        };
        host.Add(content);

        var readout = new Label { Text = Describe(initialWidth) };

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        foreach (var (text, width) in Presets)
        {
            int target = width;
            controls.Add(
                View.Button(text)
                    .Variant(ButtonVariant.Outline)
                    .Size(ButtonSize.Sm)
                    .OnClick(() =>
                    {
                        host.Width = target;
                        readout.Text = Describe(target);
                        host.PerformLayout();
                        host.Invalidate();
                    })
                    .Build()
            );
        }
        controls.Add(readout);

        // The wider presets (Lg 1024, Xl 1280) exceed the demo's content column, so the host lives in
        // a horizontal scroller. Without it the right-hand columns are silently clipped and the very
        // behaviour this page exists to show is invisible.
        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(controls);
        stack.Add(HorizontalViewport(host, contentHeight));
        return stack;
    }

    /// <summary>
    /// Wraps a fixed-width host so it can exceed the demo's content column without being clipped.
    /// </summary>
    /// <remarks>
    /// The height must be explicit: a ScrollViewer with vertical scrolling disabled measures to zero
    /// height, which silently swallows the whole section. Each caller passes the tallest layout its
    /// content reaches — that is the narrowest preset, where a grid stacks into one column.
    /// </remarks>
    private static Control HorizontalViewport(Control content, int height)
    {
        var viewport = new ScrollViewer
        {
            HorizontalScrollEnabled = true,
            VerticalScrollEnabled = false,
            Height = height,
        };
        viewport.Add(content);
        return viewport;
    }

    private static string Describe(int width)
    {
        string bucket =
            width >= 1280 ? "Xl"
            : width >= 1024 ? "Lg"
            : width >= 768 ? "Md"
            : width >= 640 ? "Sm"
            : width >= 480 ? "Xs"
            : "Base";
        return $"container {width} logical px — bucket {bucket}";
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Xl };

        stack.Add(
            Section(
                "Grid columns",
                "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Md, Cols2).ColsAt(Bp.Xl, Cols4)",
                Harness(BuildGridColumns(), contentHeight: 280)
            )
        );

        stack.Add(
            Section(
                "Hide and show",
                "sidePane.HideBelow(Bp.Md)   // the freed space reflows to the sibling",
                Harness(BuildHideShow(), contentHeight: 120)
            )
        );

        stack.Add(
            Section(
                "Orientation flip",
                "panel.LayoutAt(Bp.Lg, new StackLayout(Orientation.Horizontal, 8))",
                Harness(BuildOrientationFlip(), contentHeight: 160)
            )
        );

        stack.Add(
            Section(
                "Size and spacing",
                "box.Width(120).WidthAt(Bp.Lg, 320).PaddingAt(Bp.Md, new Padding(20))",
                Harness(BuildSizeAndSpacing(), contentHeight: 100)
            )
        );

        stack.Add(
            Section(
                "Escape hatch",
                "View.Button(\"Save\")\n    .At(Bp.Base, b => b.Text(\"Save\"))\n    .At(Bp.Lg, b => b.Text(\"Save changes\"))",
                Harness(BuildEscapeHatch(), contentHeight: 70)
            )
        );

        stack.Add(Section("Container queries, not window queries", ContainerQueryCode, BuildContainerQueryProof()));

        stack.Add(Section("Query containers", QueryContainerCode, Harness(BuildQueryContainers(), contentHeight: 130)));

        stack.Add(Section("Containment", ContainmentCode, BuildContainment()));

        return stack;
    }

    private static Control BuildGridColumns()
    {
        var grid = View.Grid()
            .Cols(LPC.Grid.GridCols.Cols1)
            .ColsAt(Breakpoint.Md, LPC.Grid.GridCols.Cols2)
            .ColsAt(Breakpoint.Xl, LPC.Grid.GridCols.Cols4)
            .Build();

        // Four cells: at the narrowest preset this stacks to one column, which sets the section height.
        for (int i = 0; i < 4; i++)
            grid.Add(Swatch());

        return grid;
    }

    private static Control BuildHideShow()
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) };
        row.Add(View.Panel(new Label { Text = "side pane" }).HideBelow(Breakpoint.Md).Width(160).Build());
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
        View.Panel(new Label { Text = "width and padding" })
            .Width(120)
            .WidthAt(Breakpoint.Lg, 320)
            .PaddingAt(Breakpoint.Md, new Padding(20))
            .Build();

    private static Control BuildEscapeHatch() =>
        View.Button("Save").At(Breakpoint.Base, b => b.Text("Save")).At(Breakpoint.Lg, b => b.Text("Save changes")).Build();

    // ── The section that justifies the architecture ──

    private const string ContainerQueryCode =
        "// identical declarations, different containers, same instant, same window\n"
        + "View.Grid(cards).Cols(Cols1).ColsAt(Bp.Md, Cols2).ColsAt(Bp.Xl, Cols4)";

    /// <summary>
    /// Two structurally identical grids resolving to different column counts at the same instant.
    /// A viewport media-query layer cannot produce this; it is the whole reason the engine resolves
    /// against the container.
    /// </summary>
    private static Control BuildContainerQueryProof()
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 16) };
        row.Add(LabelledBox("320 px container → 1 column", 320));
        row.Add(LabelledBox("1300 px container → 4 columns", 1300));
        // Together these exceed any realistic content column; scroll rather than clip.
        return HorizontalViewport(row, height: 320);

        static Control LabelledBox(string caption, int width)
        {
            var box = new Panel
            {
                IsExplicitQueryContainer = true,
                Width = width,
                Layout = new StackLayout(Orientation.Vertical, 4),
            };
            box.Add(new Label { Text = caption });
            box.Add(BuildGridColumns());
            return box;
        }
    }

    private const string QueryContainerCode =
        "// a Grid CELL is not a query container (CSS: a grid item establishes no containment)\n"
        + "cellContent                      // resolves against the Grid's full content width\n"
        + "cellContent.AsQueryContainer()   // resolves against its own width";

    private static Control BuildQueryContainers()
    {
        var grid = View.Grid().Cols(LPC.Grid.GridCols.Cols2).Build();
        grid.Add(Cell("plain cell", queryContainer: false));
        grid.Add(Cell("AsQueryContainer cell", queryContainer: true));
        return grid;

        static Control Cell(string caption, bool queryContainer)
        {
            var builder = View.Panel();
            if (queryContainer)
                builder = builder.AsQueryContainer();

            var cell = builder.Build();
            cell.Layout = new StackLayout(Orientation.Vertical, 4);
            cell.Add(new Label { Text = caption });
            cell.Add(View.Panel(new Label { Text = "shown from Lg" }).HideBelow(Breakpoint.Lg).Height(32).Build());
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(
            new Label
            {
                Text =
                    "The row below hugs its content, so its width is decided by its children. Rules under "
                    + "it deliberately do NOT resolve — resolving them would flip-flop every layout pass — "
                    + "and a Debug diagnostic explains it. Give a container an imposed width to make it a "
                    + "query subject.",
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
