namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class DockPaneShowcases
{
    public static DockPane BuildInspectorPane()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Title = "Inspector",
            Icon = IconKind.SlidersHorizontal,
            Extent = 300,
            MinExtent = 240,
            MaxExtent = 400,
            ShowResizeGrip = true,
            CollapsedExtent = 36,
            ContentOverflow = ScrollOverflow.Vertical,
        };
        pane.Content = BuildInspectorContent();
        return pane;
    }

    public static DockPane BuildOutputPane()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Bottom,
            Title = "Output",
            Icon = IconKind.SquareTerminal,
            Extent = 180,
            MinExtent = 120,
            MaxExtent = 320,
            ShowResizeGrip = true,
            CollapsedExtent = 34,
            ContentOverflow = ScrollOverflow.Both,
        };
        pane.Content = BuildOutputContent();
        return pane;
    }

    private static Control Header(string title)
    {
        var bar = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(12, 8),
            Layout = new StackLayout(Orientation.Vertical, 0),
        };
        bar.Add(new Label { Text = title, FontWeight = 700 });
        return bar;
    }

    private static Control BuildInspectorContent()
    {
        var inspector = new Panel
        {
            Surface = SurfaceLevel.Sidebar,
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Vertical, 8),
        };
        inspector.Add(Header("Inspector"));
        var body = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(16, 0, 16, 16),
            Layout = new StackLayout(Orientation.Vertical, 8),
        };
        body.Add(GroupLabel("Position"));
        body.Add(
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
        body.Add(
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
        body.Add(GroupLabel("Appearance"));
        body.Add(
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
        body.Add(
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
        body.Add(GroupLabel("Blend mode"));
        var blend = new SegmentedControl { Width = 220 };
        blend.Items.Add("Normal");
        blend.Items.Add("Multiply");
        blend.Items.Add("Screen");
        blend.SelectedIndex = 0;
        body.Add(blend);
        inspector.Add(body);
        return inspector;
    }

    private static Control BuildOutputContent()
    {
        var panel = new Panel
        {
            Surface = SurfaceLevel.Sidebar,
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Vertical, 0),
        };
        panel.Add(Header("Output"));
        var tabs = new SegmentedControl { Width = 300 };
        tabs.Items.Add("Problems");
        tabs.Items.Add("Output");
        tabs.Items.Add("Terminal");
        tabs.SelectedIndex = 1;
        var tabsRow = new LPC.Inline { Gap = LPC.StackGap.Sm };
        tabsRow.Add(tabs);
        panel.Add(tabsRow);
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
