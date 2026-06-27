namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class DockPaneDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "DockPane",
            IconKind.PanelRight,
            () => Page("DockPane", "An inline edge-docked panel that pushes content (not an overlay).", Build())
        );
    }

    private static Control Build()
    {
        var host = new Panel
        {
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(0),
            Layout = new DockLayout(),
            Width = 760,
            Height = 380,
        };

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

        var toggleBtn = new Button { Text = "Toggle panel", Width = 120 };
        toggleBtn.Click += () => pane.IsOpen = !pane.IsOpen;

        var content = new Panel { Surface = SurfaceLevel.Surface1, Padding = new Padding(16) };
        content.Add(
            new Label
            {
                Text = "Main content. Expand the accordion or drag the grip — this area shrinks; nothing is overlaid.",
                Wrap = true,
                Width = 440,
            }
        );
        content.Add(toggleBtn);

        var dock = (DockLayout)host.Layout!;
        dock.SetDockPosition(pane, DockPosition.Right);
        dock.SetDockPosition(content, DockPosition.Fill);
        host.Add(content);
        host.Add(pane);

        return Section("Right DockPane with an Accordion + resize grip", host);
    }
}
