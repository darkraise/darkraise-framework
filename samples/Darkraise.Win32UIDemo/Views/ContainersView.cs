using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ContainersView : ViewBase<ContainersViewModel>
{
    protected override Control BuildView(ContainersViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Containers").FontSize(FontSize.Xl).Bold(),
                View.Label("Collapsible groups, step indicators, framed regions, draggable panels, resizable splits, and slideshow carousels.").Muted(),
                View.Divider(),

                View.Label("Collapsible").FontSize(FontSize.Lg).Bold(),
                View.Label("Click the header to expand/collapse the content.").Muted(),
                new Collapsible
                {
                    Title = "Click to expand",
                    Content = new Label { Text = "Hidden content here. The header chevron flips when toggled.", Wrap = true, Width = 480 },
                    Width = 520,
                    Height = 80,
                    IsOpen = true,
                },

                View.Divider(),
                View.Label("Accordion").FontSize(FontSize.Lg).Bold(),
                View.Label("Multiple Collapsibles. SingleExpansion auto-closes siblings.").Muted(),
                BuildAccordion(),

                View.Divider(),
                View.Label("Steps").FontSize(FontSize.Lg).Bold(),
                View.Label("Numbered progress indicator with active + completed states.").Muted(),
                new Steps { Labels = ["Account", "Profile", "Plan", "Done"], CurrentStep = 1, Width = 540, Height = 60 },

                View.Divider(),
                View.Label("Frame").FontSize(FontSize.Lg).Bold(),
                View.Label("Sunken-surface bordered region (desktop equivalent of an iframe placeholder).").Muted(),
                BuildFrame(),

                View.Divider(),
                View.Label("Resizable").FontSize(FontSize.Lg).Bold(),
                View.Label("Drag the centre handle to adjust the split.").Muted(),
                new Resizable
                {
                    Left = new Panel { Surface = SurfaceLevel.Surface1 },
                    Right = new Panel { Surface = SurfaceLevel.Surface2 },
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.4f,
                },

                View.Divider(),
                View.Label("FloatingPanel").FontSize(FontSize.Lg).Bold(),
                View.Label("Drag the header strip to move it within its parent.").Muted(),
                BuildFloating(),

                View.Divider(),
                View.Label("Carousel").FontSize(FontSize.Lg).Bold(),
                View.Label("Single-slide show. Children swap visibility based on ActiveIndex.").Muted(),
                BuildCarousel(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildAccordion()
    {
        var a = new Accordion { SingleExpansion = true };
        a.AddPane("General", new Label { Text = "App-wide preferences and account settings.", Wrap = true, Width = 480 }, startOpen: true);
        a.AddPane("Notifications", new Label { Text = "Email, push, and in-app notification toggles.", Wrap = true, Width = 480 });
        a.AddPane("Security", new Label { Text = "Two-factor auth, sessions, recovery codes.", Wrap = true, Width = 480 });
        a.Width = 540;
        a.Height = 240;
        return a;
    }

    private static Control BuildFrame()
    {
        var f = new Frame { Width = 480, Height = 120 };
        f.Add(new Label { Text = "Inside a Frame", HAlign = 1 });
        return f;
    }

    private static Control BuildFloating()
    {
        var host = new Panel { Surface = SurfaceLevel.Surface1, Width = 520, Height = 200 };
        host.Add(new FloatingPanel
        {
            Title = "Drag me",
            X = 40,
            Y = 30,
            Width = 220,
            Height = 120,
        });
        return host;
    }

    private static Control BuildCarousel()
    {
        var c = new Carousel { Width = 520, Height = 180 };
        c.Add(new Panel { Surface = SurfaceLevel.Surface2 });
        c.Add(new Panel { Surface = SurfaceLevel.Surface1 });
        c.Add(new Panel { Surface = SurfaceLevel.Surface3 });
        c.ActiveIndex = 0;

        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();

        return View.Stack(Orientation.Vertical, 8,
            c,
            View.Stack(Orientation.Horizontal, 6, prev, next)
        ).Build();
    }
}
