namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class PanelLayoutDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "GridPanel",
            IconKind.LayoutGrid,
            () =>
                Page(
                    "GridPanel",
                    "WPF-style Grid: explicit row/column tracks with Auto / Star / Pixel sizing and cell spans. Use it for app shells and form layouts; use Grid for an equal-column gallery.",
                    BuildGridPanel()
                )
        );
        yield return new Entry(
            "DockPanel",
            IconKind.PanelLeft,
            () =>
                Page(
                    "DockPanel",
                    "Children dock to an edge (Top / Bottom / Left / Right) in declaration order; the last child fills the remainder when LastChildFill is on.",
                    BuildDockPanel()
                )
        );
        yield return new Entry(
            "WrapPanel",
            IconKind.AlignJustify,
            () =>
                Page(
                    "WrapPanel",
                    "Children flow along the main axis and wrap to a new line — or column, when vertical — once the current one is full.",
                    BuildWrapPanel()
                )
        );
        yield return new Entry(
            "UniformGrid",
            IconKind.Columns3,
            () =>
                Page(
                    "UniformGrid",
                    "Equal-sized cells, row-major. Columns and rows are fixed, or left at 0 to auto-derive a near-square grid.",
                    BuildUniformGrid()
                )
        );
    }

    // ─── GridPanel ──────────────────────────────────────────────────────────

    private static Control BuildGridPanel()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Sizing modes — Pixel / Star / Auto", BuildGridSizingModes()));
        stack.Add(Section("Star weights — 1 / 2 / 1 distribution", BuildGridStarWeights()));
        stack.Add(Section("Row / column spans", BuildGridSpans()));
        stack.Add(Section("In context — app shell layout", BuildGridAppShell()));

        return stack;
    }

    private static Control BuildGridSizingModes()
    {
        var g = new GridPanel { Width = 520, Height = 80 };
        g.AddRow(GridDefinition.Star());
        g.AddColumn(GridDefinition.Pixel(140));
        g.AddColumn(GridDefinition.Star());
        g.AddColumn(GridDefinition.Auto);

        var pixel = RegionPanel("Pixel — fixed 140px", SurfaceLevel.Surface2);
        var star = RegionPanel("Star — fills remaining", SurfaceLevel.Surface1);
        var auto = RegionPanel("Auto", SurfaceLevel.Surface2);

        g.Add(pixel);
        g.SetCell(pixel, 0, 0);
        g.Add(star);
        g.SetCell(star, 0, 1);
        g.Add(auto);
        g.SetCell(auto, 0, 2);
        return g;
    }

    private static Control BuildGridStarWeights()
    {
        var g = new GridPanel { Width = 520, Height = 80 };
        g.AddRow(GridDefinition.Star());
        g.AddColumn(GridDefinition.Star(1f));
        g.AddColumn(GridDefinition.Star(2f));
        g.AddColumn(GridDefinition.Star(1f));

        var a = RegionPanel("Star 1×", SurfaceLevel.Surface1);
        var b = RegionPanel("Star 2× — twice the width", SurfaceLevel.Surface2);
        var c = RegionPanel("Star 1×", SurfaceLevel.Surface1);

        g.Add(a);
        g.SetCell(a, 0, 0);
        g.Add(b);
        g.SetCell(b, 0, 1);
        g.Add(c);
        g.SetCell(c, 0, 2);
        return g;
    }

    private static Control BuildGridSpans()
    {
        var g = new GridPanel { Width = 520, Height = 140 };
        g.AddColumn(GridDefinition.Star());
        g.AddColumn(GridDefinition.Star());
        g.AddColumn(GridDefinition.Star());
        g.AddRow(GridDefinition.Star());
        g.AddRow(GridDefinition.Star());

        var wide = RegionPanel("Column span 3", SurfaceLevel.Surface3);
        var tall = RegionPanel("Row span 1", SurfaceLevel.Surface2);
        var span2 = RegionPanel("Column span 2", SurfaceLevel.Surface1);

        g.Add(wide);
        g.SetCell(wide, 0, 0, 1, 3);
        g.Add(tall);
        g.SetCell(tall, 1, 0);
        g.Add(span2);
        g.SetCell(span2, 1, 1, 1, 2);
        return g;
    }

    private static Control BuildGridAppShell()
    {
        var g = new GridPanel { Width = 520, Height = 240 };
        g.AddColumn(GridDefinition.Pixel(140));
        g.AddColumn(GridDefinition.Star());
        g.AddRow(GridDefinition.Pixel(40));
        g.AddRow(GridDefinition.Star());
        g.AddRow(GridDefinition.Pixel(32));

        var header = RegionPanel("Header — column span 2", SurfaceLevel.Surface3);
        var sidebar = RegionPanel("Sidebar — 140px, row span 2", SurfaceLevel.Surface2);
        var content = RegionPanel("Content — star × star", SurfaceLevel.Surface1);
        var footer = RegionPanel("Footer — column span 2", SurfaceLevel.Surface2);

        g.Add(header);
        g.SetCell(header, 0, 0, 1, 2);
        g.Add(sidebar);
        g.SetCell(sidebar, 1, 0, 2, 1);
        g.Add(content);
        g.SetCell(content, 1, 1);
        g.Add(footer);
        g.SetCell(footer, 2, 1);
        return g;
    }

    // ─── DockPanel ──────────────────────────────────────────────────────────

    private static Control BuildDockPanel()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "All four edges — last child fills",
                """
                var dp = new DockPanel { Width = 520, Height = 220 }; // LastChildFill on by default
                dp.Add(top);    dp.SetDock(top, DockPosition.Top);
                dp.Add(bottom); dp.SetDock(bottom, DockPosition.Bottom);
                dp.Add(left);   dp.SetDock(left, DockPosition.Left);
                dp.Add(right);  dp.SetDock(right, DockPosition.Right);
                dp.Add(fill);   // the last child fills the remaining centre
                """,
                BuildDockAllEdges()
            )
        );
        stack.Add(
            Section(
                "LastChildFill off — final child keeps its own size",
                """
                var dp = new DockPanel { Width = 520, Height = 120, LastChildFill = false };
                dp.Add(left); dp.SetDock(left, DockPosition.Left);  // 120px wide
                dp.Add(last); dp.SetDock(last, DockPosition.Left);  // keeps its 160px — not stretched
                """,
                BuildDockNoFill()
            )
        );
        stack.Add(
            Section(
                "Stacked top bars — declaration order consumes space",
                """
                var dp = new DockPanel { Width = 520, Height = 160 };
                dp.Add(menuBar); dp.SetDock(menuBar, DockPosition.Top);
                dp.Add(toolbar); dp.SetDock(toolbar, DockPosition.Top);    // stacks beneath the menu bar
                dp.Add(status);  dp.SetDock(status, DockPosition.Bottom);
                dp.Add(body);    // fills what's left between the bars
                """,
                BuildDockStackedTop()
            )
        );
        stack.Add(
            Section(
                "In context — toolbar over content",
                """
                var dp = new DockPanel { Width = 520, Height = 180 };
                var toolbar = new Panel { Surface = SurfaceLevel.Surface2, ShowBorder = true, Padding = new Padding(8) };
                toolbar.Add(buttonsRow); // New / Open / Save
                dp.Add(toolbar);  dp.SetDock(toolbar, DockPosition.Top);
                dp.Add(content);  // document fills the remaining space
                """,
                BuildDockToolbar()
            )
        );

        return stack;
    }

    // A thin docked bar (menu/status/edge strip): a left-aligned label vertically centred with
    // horizontal-only padding, so a short fixed height never clips the label the way RegionPanel's
    // uniform 12px padding does (border + 24px padding leaves a too-short content box for the text).
    private static Panel DockBar(string label, SurfaceLevel surface, int height)
    {
        var bar = new Panel
        {
            Surface = surface,
            ShowBorder = true,
            Height = height,
            Padding = new Padding(12, 0),
            Layout = new StackLayout(Orientation.Vertical) { Justify = StackJustify.Center, Align = StackAlign.Start },
        };
        bar.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return bar;
    }

    private static Control BuildDockAllEdges()
    {
        var dp = new DockPanel { Width = 520, Height = 220 };

        // Thin edge bars use DockBar (centred label, no vertical padding) so the label fits their
        // small fixed height; the wider Left/Right/Fill regions stay RegionPanel.
        var top = DockBar("Top", SurfaceLevel.Surface3, 36);
        var bottom = DockBar("Bottom", SurfaceLevel.Surface3, 32);
        var left = RegionPanel("Left", SurfaceLevel.Surface2);
        left.Width = 110;
        var right = RegionPanel("Right", SurfaceLevel.Surface2);
        right.Width = 110;
        var fill = RegionPanel("Fill (last child)", SurfaceLevel.Surface1);

        dp.Add(top);
        dp.SetDock(top, DockPosition.Top);
        dp.Add(bottom);
        dp.SetDock(bottom, DockPosition.Bottom);
        dp.Add(left);
        dp.SetDock(left, DockPosition.Left);
        dp.Add(right);
        dp.SetDock(right, DockPosition.Right);
        dp.Add(fill);
        return dp;
    }

    private static Control BuildDockNoFill()
    {
        var dp = new DockPanel
        {
            Width = 520,
            Height = 120,
            LastChildFill = false,
        };

        var left = RegionPanel("Left — 120px", SurfaceLevel.Surface2);
        left.Width = 120;
        var last = RegionPanel("Last — 160px", SurfaceLevel.Surface1);
        last.Width = 160;

        dp.Add(left);
        dp.SetDock(left, DockPosition.Left);
        dp.Add(last);
        dp.SetDock(last, DockPosition.Left);
        return dp;
    }

    private static Control BuildDockStackedTop()
    {
        var dp = new DockPanel { Width = 520, Height = 160 };

        var bar1 = DockBar("Menu bar", SurfaceLevel.Surface3, 32);
        var bar2 = DockBar("Toolbar", SurfaceLevel.Surface2, 32);
        var status = DockBar("Status bar", SurfaceLevel.Surface3, 28);
        var body = RegionPanel("Body fills the rest", SurfaceLevel.Surface1);

        dp.Add(bar1);
        dp.SetDock(bar1, DockPosition.Top);
        dp.Add(bar2);
        dp.SetDock(bar2, DockPosition.Top);
        dp.Add(status);
        dp.SetDock(status, DockPosition.Bottom);
        dp.Add(body);
        return dp;
    }

    private static Control BuildDockToolbar()
    {
        var dp = new DockPanel { Width = 520, Height = 180 };

        // No explicit Height: the bar sizes to its buttons + padding so they aren't clipped
        // (a fixed 44px left only ~26px of content height for the 32px buttons).
        var toolbar = new Panel
        {
            Surface = SurfaceLevel.Surface2,
            ShowBorder = true,
            Padding = new Padding(8),
        };
        var tools = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        tools.Add(new Button { Text = "New", Variant = ButtonVariant.Primary });
        tools.Add(new Button { Text = "Open", Variant = ButtonVariant.Secondary });
        tools.Add(new Button { Text = "Save", Variant = ButtonVariant.Secondary });
        toolbar.Add(tools);

        var content = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(12),
        };
        content.Add(new Label { Text = "Document content fills the remaining space.", TextColor = ThemeColor.Muted });

        dp.Add(toolbar);
        dp.SetDock(toolbar, DockPosition.Top);
        dp.Add(content);
        return dp;
    }

    // ─── WrapPanel ──────────────────────────────────────────────────────────

    private static Control BuildWrapPanel()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };

        stack.Add(Section("Horizontal — wraps to the next row", BuildWrapHorizontal(8, 8)));
        stack.Add(Section("Vertical — wraps to the next column", BuildWrapVertical()));
        stack.Add(Section("Tight spacing — HSpacing / VSpacing 2px", BuildWrapHorizontal(2, 2)));
        stack.Add(Section("Loose spacing — HSpacing / VSpacing 16px", BuildWrapHorizontal(16, 16)));
        stack.Add(Section("In context — filter tag cloud", BuildWrapTagCloud()));

        return stack;
    }

    private static Control BuildWrapHorizontal(int hSpacing, int vSpacing)
    {
        var panel = new WrapPanel
        {
            Width = 360,
            Height = 110,
            HSpacing = hSpacing,
            VSpacing = vSpacing,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
        };
        for (int i = 1; i <= 12; i++)
            panel.Add(new Badge { Text = $"item {i}" });
        return panel;
    }

    private static Control BuildWrapVertical()
    {
        var panel = new WrapPanel
        {
            Orientation = Orientation.Vertical,
            Width = 360,
            Height = 110,
            HSpacing = 8,
            VSpacing = 8,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
        };
        for (int i = 1; i <= 12; i++)
            panel.Add(new Badge { Text = $"tag {i}", Variant = Badge.BadgeVariant.Secondary });
        return panel;
    }

    private static Control BuildWrapTagCloud()
    {
        var panel = new WrapPanel
        {
            Width = 360,
            HSpacing = 6,
            VSpacing = 6,
            Surface = SurfaceLevel.Surface2,
            ShowBorder = true,
            Padding = new Padding(10),
        };
        string[] tags =
        [
            "design",
            "win32",
            "direct2d",
            "layout",
            "theming",
            "mvvm",
            "binding",
            "controls",
            "panels",
            "framework",
        ];
        var palette = new[] { Badge.BadgeVariant.Default, Badge.BadgeVariant.Secondary, Badge.BadgeVariant.Outline };
        for (int i = 0; i < tags.Length; i++)
            panel.Add(new Badge { Text = tags[i], Variant = palette[i % palette.Length] });
        return panel;
    }

    // ─── UniformGrid ────────────────────────────────────────────────────────

    private static Control BuildUniformGrid()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };

        stack.Add(Section("Fixed 3 columns — rows derived from count", BuildUniformFixedColumns()));
        stack.Add(Section("Fixed 2 rows — columns derived from count", BuildUniformFixedRows()));
        stack.Add(Section("Auto-derived near-square grid (Rows / Columns at 0)", BuildUniformAuto()));
        stack.Add(Section("FirstColumn 1 — leading cell left empty", BuildUniformFirstColumn()));
        stack.Add(Section("In context — keypad", BuildUniformKeypad()));

        return stack;
    }

    private static Control BuildUniformFixedColumns()
    {
        var ug = new UniformGrid
        {
            Columns = 3,
            HSpacing = 8,
            VSpacing = 8,
            Width = 360,
            Height = 180,
        };
        for (int i = 1; i <= 8; i++)
            ug.Add(RegionPanel($"Cell {i}", i % 2 == 0 ? SurfaceLevel.Surface2 : SurfaceLevel.Surface1));
        return ug;
    }

    private static Control BuildUniformFixedRows()
    {
        var ug = new UniformGrid
        {
            Rows = 2,
            HSpacing = 8,
            VSpacing = 8,
            Width = 360,
            Height = 140,
        };
        for (int i = 1; i <= 6; i++)
            ug.Add(RegionPanel($"Cell {i}", i % 2 == 0 ? SurfaceLevel.Surface1 : SurfaceLevel.Surface2));
        return ug;
    }

    private static Control BuildUniformAuto()
    {
        var ug = new UniformGrid
        {
            HSpacing = 8,
            VSpacing = 8,
            Width = 360,
            Height = 180,
        };
        for (int i = 1; i <= 9; i++)
            ug.Add(RegionPanel($"Cell {i}", i % 2 == 0 ? SurfaceLevel.Surface2 : SurfaceLevel.Surface1));
        return ug;
    }

    private static Control BuildUniformFirstColumn()
    {
        var ug = new UniformGrid
        {
            Columns = 3,
            FirstColumn = 1,
            HSpacing = 8,
            VSpacing = 8,
            Width = 360,
            Height = 140,
        };
        for (int i = 1; i <= 5; i++)
            ug.Add(RegionPanel($"Cell {i}", i % 2 == 0 ? SurfaceLevel.Surface1 : SurfaceLevel.Surface2));
        return ug;
    }

    private static Control BuildUniformKeypad()
    {
        var ug = new UniformGrid
        {
            Columns = 3,
            HSpacing = 6,
            VSpacing = 6,
            Width = 220,
            Height = 220,
        };
        string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#"];
        foreach (var key in keys)
            ug.Add(new Button { Text = key, Variant = ButtonVariant.Secondary });
        return ug;
    }
}
