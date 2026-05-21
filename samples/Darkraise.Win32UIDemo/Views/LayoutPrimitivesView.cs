using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class LayoutPrimitivesView : ViewBase<LayoutPrimitivesViewModel>
{
    protected override Control BuildView(LayoutPrimitivesViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Layout Primitives").FontSize(FontSize.Xl).Bold(),
                View.Label("Composable layout building blocks: Box, Stack, Inline, Center, Container, Section, Grid, AspectRatio. Mirror the web template's <Stack gap=\"md\">-style API.").Muted(),
                View.Divider(),

                View.Label("Box").FontSize(FontSize.Lg).Bold(),
                View.Label("Padded surface with discrete spacing/radius variants.").Muted(),
                BuildBox(),

                View.Divider(),
                View.Label("Stack (vertical)").FontSize(FontSize.Lg).Bold(),
                BuildStack(),

                View.Divider(),
                View.Label("Inline (horizontal)").FontSize(FontSize.Lg).Bold(),
                BuildInline(),

                View.Divider(),
                View.Label("Center").FontSize(FontSize.Lg).Bold(),
                View.Label("Centers a single child on both axes.").Muted(),
                BuildCenter(),

                View.Divider(),
                View.Label("Container").FontSize(FontSize.Lg).Bold(),
                View.Label("Max-width centered container. Sm/Md/Lg/Xl/XXl/Prose/Full.").Muted(),
                BuildContainer(),

                View.Divider(),
                View.Label("Section").FontSize(FontSize.Lg).Bold(),
                View.Label("Vertical section wrapper with optional border.").Muted(),
                BuildSection(),

                View.Divider(),
                View.Label("Grid").FontSize(FontSize.Lg).Bold(),
                View.Label("Equal-column grid (1/2/3/4/6/12 columns).").Muted(),
                BuildGrid(),

                View.Divider(),
                View.Label("AspectRatio").FontSize(FontSize.Lg).Bold(),
                View.Label("Constrains the child to a fixed aspect ratio (16:9 below).").Muted(),
                BuildAspectRatio(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildBox()
    {
        var box = new Box { Spacing = Box.BoxPadding.Md, Variant = Box.BoxSurfaceVariant.Card, Rounded = Box.BoxRounded.Md, Bordered = true, Width = 320 };
        box.Add(new Label { Text = "Padded surface with rounded corners and a border." });
        return box;
    }

    private static Control BuildStack()
    {
        var s = new Stack { Gap = StackGap.Md, Width = 320 };
        s.Add(new Button { Text = "Item 1", Variant = ButtonVariant.Outline });
        s.Add(new Button { Text = "Item 2", Variant = ButtonVariant.Outline });
        s.Add(new Button { Text = "Item 3", Variant = ButtonVariant.Outline });
        return s;
    }

    private static Control BuildInline()
    {
        var i = new Inline { Gap = StackGap.Sm };
        i.Add(new Badge { Text = "tag-1", Variant = Badge.BadgeVariant.Secondary });
        i.Add(new Badge { Text = "tag-2", Variant = Badge.BadgeVariant.Secondary });
        i.Add(new Badge { Text = "tag-3", Variant = Badge.BadgeVariant.Secondary });
        return i;
    }

    private static Control BuildCenter()
    {
        var host = new Panel { Surface = SurfaceLevel.Surface1, Width = 320, Height = 120 };
        var c = new Center { Width = 320, Height = 120 };
        c.Add(new Button { Text = "Centered" });
        host.Add(c);
        return host;
    }

    private static Control BuildContainer()
    {
        var c = new Container { Size = Container.ContainerSize.Md, Width = 800 };
        c.Add(new Box { Spacing = Box.BoxPadding.Md, Bordered = true, Variant = Box.BoxSurfaceVariant.Muted });
        return c;
    }

    private static Control BuildSection()
    {
        var s = new Section { Spacing = Section.SectionSpacing.Md, Width = 320 };
        s.Add(new Label { Text = "First block" });
        s.Add(new Label { Text = "Second block" });
        s.Add(new Label { Text = "Third block" });
        return s;
    }

    private static Control BuildGrid()
    {
        var g = new Grid { Cols = Grid.GridCols.Cols3, Gap = Grid.GridGap.Md, Width = 480 };
        for (int i = 0; i < 6; i++)
            g.Add(new Box { Spacing = Box.BoxPadding.Sm, Variant = Box.BoxSurfaceVariant.Muted, Height = 60 });
        return g;
    }

    private static Control BuildAspectRatio()
    {
        var ar = new AspectRatio { Ratio = 16f / 9f, Width = 320 };
        ar.Add(new Panel { Surface = SurfaceLevel.Surface2 });
        return ar;
    }
}
