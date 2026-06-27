namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class DockPaneDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "DockPane",
            IconKind.PanelRight,
            () =>
                Page(
                    "DockPane",
                    "An inline edge-docked panel that pushes content instead of overlaying it. Resize with the grip, "
                        + "toggle to slide it in/out — the page content reflows, nothing floats on top.",
                    BuildBasic(),
                    BuildInspectorShowcase(),
                    BuildOutputShowcase()
                )
        );
    }

    private static Panel NewHost() =>
        new()
        {
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(0),
            Layout = new DockLayout(),
            Width = 760,
            Height = 400,
        };

    // ── Intro: a right pane with a downloads accordion (content-sized push) ──
    private static Control BuildBasic()
    {
        var host = NewHost();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 240,
            ShowResizeGrip = true,
            MinExtent = 160,
            MaxExtent = 360,
        };
        var accordion = new Accordion { SingleExpansion = true };
        accordion.AddPane(
            "Downloads",
            new Label
            {
                Text = "report.pdf — 75%\nimage.png — 12%",
                Wrap = true,
                Width = 200,
            },
            startOpen: true
        );
        accordion.AddPane(
            "History",
            new Label
            {
                Text = "12 completed today",
                Wrap = true,
                Width = 200,
            }
        );
        pane.Content = accordion;

        var toggle = new Button
        {
            Text = "Toggle panel",
            Width = 120,
            Variant = ButtonVariant.Secondary,
        };
        toggle.Click += () => pane.IsOpen = !pane.IsOpen;

        var content = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 12),
        };
        content.Add(
            new Label
            {
                Text = "Main content. Expand the accordion or drag the grip — this area shrinks; nothing is overlaid.",
                Wrap = true,
                Width = 440,
            }
        );
        content.Add(toggle);

        var dock = (DockLayout)host.Layout!;
        dock.SetDockPosition(pane, DockPosition.Right);
        dock.SetDockPosition(content, DockPosition.Fill);
        host.Add(content);
        host.Add(pane);

        return Section("Right pane — downloads accordion (content-sized) + resize grip", host);
    }

    // ── Showcase 1: a design editor with a right Inspector panel (Figma/VS-style) ──
    private static Control BuildInspectorShowcase()
    {
        var host = NewHost();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 300,
            ShowResizeGrip = true,
            MinExtent = 240,
            MaxExtent = 380,
        };
        pane.Content = BuildInspector();

        var canvas = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            Padding = new Padding(24),
            Layout = new StackLayout(Orientation.Vertical, 14),
        };
        canvas.Add(new Label { Text = "Design canvas", FontWeight = 600 });
        canvas.Add(
            new Panel
            {
                Surface = SurfaceLevel.Surface3,
                ShowBorder = true,
                CornerRadius = 6,
                Width = 220,
                Height = 120,
            }
        );
        canvas.Add(
            new Label
            {
                Text =
                    "A rectangle is selected — tweak its properties in the Inspector. Drag the grip to widen the "
                    + "panel; the canvas reflows to fit, it is never covered.",
                Wrap = true,
                Width = 360,
                TextColor = ThemeColor.Muted,
            }
        );
        var toggle = new Button
        {
            Text = "Hide inspector",
            Width = 130,
            Variant = ButtonVariant.Secondary,
        };
        toggle.Click += () =>
        {
            pane.IsOpen = !pane.IsOpen;
            toggle.Text = pane.IsOpen ? "Hide inspector" : "Show inspector";
        };
        canvas.Add(toggle);

        var dock = (DockLayout)host.Layout!;
        dock.SetDockPosition(pane, DockPosition.Right);
        dock.SetDockPosition(canvas, DockPosition.Fill);
        host.Add(canvas);
        host.Add(pane);

        return Section("Design editor — right inspector panel", host);
    }

    private static Control BuildInspector()
    {
        var inspector = new Panel
        {
            Surface = SurfaceLevel.Sidebar,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 8),
        };
        inspector.Add(new Label { Text = "Inspector", FontWeight = 700 });
        inspector.Add(
            new Label
            {
                Text = "Rectangle",
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Sm,
            }
        );
        inspector.Add(new Divider());
        inspector.Add(GroupLabel("Position"));
        inspector.Add(
            PropRow(
                "X",
                new Slider
                {
                    Min = 0,
                    Max = 500,
                    Value = 120,
                    Width = 140,
                }
            )
        );
        inspector.Add(
            PropRow(
                "Y",
                new Slider
                {
                    Min = 0,
                    Max = 500,
                    Value = 64,
                    Width = 140,
                }
            )
        );
        inspector.Add(GroupLabel("Appearance"));
        inspector.Add(
            PropRow(
                "Opacity",
                new Slider
                {
                    Min = 0,
                    Max = 100,
                    Value = 80,
                    Width = 140,
                }
            )
        );
        inspector.Add(
            PropRow(
                "Radius",
                new Slider
                {
                    Min = 0,
                    Max = 40,
                    Value = 6,
                    Width = 140,
                }
            )
        );
        inspector.Add(GroupLabel("Blend mode"));
        var blend = new SegmentedControl { Width = 220 };
        blend.Items.Add("Normal");
        blend.Items.Add("Multiply");
        blend.Items.Add("Screen");
        blend.SelectedIndex = 0;
        inspector.Add(blend);
        return inspector;
    }

    // ── Showcase 2: a code editor with a bottom Output/Terminal panel (IDE-style) ──
    private static Control BuildOutputShowcase()
    {
        var host = NewHost();
        var pane = new DockPane
        {
            Edge = DockEdge.Bottom,
            Extent = 150,
            ShowResizeGrip = true,
            MinExtent = 90,
            MaxExtent = 280,
        };
        pane.Content = BuildOutput();

        var editor = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 6),
        };
        editor.Add(
            new Label
            {
                Text = "Program.cs",
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        editor.Add(
            new Label
            {
                Text = "static int Fib(int n) => n < 2 ? n : Fib(n - 1) + Fib(n - 2);",
                Wrap = true,
                Width = 600,
            }
        );
        editor.Add(
            new Label
            {
                Text = "Console.WriteLine(Fib(10));",
                Wrap = true,
                Width = 600,
            }
        );
        var toggle = new Button
        {
            Text = "Toggle terminal",
            Width = 140,
            Variant = ButtonVariant.Secondary,
        };
        toggle.Click += () => pane.IsOpen = !pane.IsOpen;
        editor.Add(toggle);

        var dock = (DockLayout)host.Layout!;
        dock.SetDockPosition(pane, DockPosition.Bottom);
        dock.SetDockPosition(editor, DockPosition.Fill);
        host.Add(editor);
        host.Add(pane);

        return Section("Code editor — bottom output panel", host);
    }

    private static Control BuildOutput()
    {
        var panel = new Panel
        {
            Surface = SurfaceLevel.Sidebar,
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Vertical, 0),
        };

        var tabsRow = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(10, 6),
            Layout = new StackLayout(Orientation.Horizontal, 8),
        };
        var tabs = new SegmentedControl { Width = 300 };
        tabs.Items.Add("Problems");
        tabs.Items.Add("Output");
        tabs.Items.Add("Terminal");
        tabs.SelectedIndex = 1;
        tabsRow.Add(tabs);
        panel.Add(tabsRow);
        panel.Add(new Divider());

        var log = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(12, 8),
            Layout = new StackLayout(Orientation.Vertical, 2),
        };
        log.Add(new Label { Text = "> dotnet run", TextColor = ThemeColor.Muted });
        log.Add(new Label { Text = "Build succeeded in 1.2s" });
        log.Add(new Label { Text = "55", TextColor = ThemeColor.Success });
        log.Add(new Label { Text = "Process exited with code 0", TextColor = ThemeColor.Muted });
        panel.Add(log);
        return panel;
    }

    private static Label GroupLabel(string text) =>
        new()
        {
            Text = text,
            FontWeight = 600,
            TextColor = ThemeColor.Muted,
            FontSizeKind = FontSize.Sm,
        };

    private static Control PropRow(string label, Control control)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        row.Add(
            new Label
            {
                Text = label,
                Width = 56,
                TextColor = ThemeColor.Muted,
            }
        );
        row.Add(control);
        return row;
    }
}
