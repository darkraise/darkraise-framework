using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class PopoverView : ViewBase<PopoverViewModel>
{
    protected override Control BuildView(PopoverViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Popover").FontSize(FontSize.Xl).Bold(),
                View.Label("Floating content anchored to a trigger control.").Muted(),

                View.Divider(),

                // Simple text popover
                View.Label("Simple Text Popover").FontSize(FontSize.Lg).Bold(),
                View.Label("Click the button to show a text popover.").FontSize(FontSize.Sm).Muted(),
                BuildSimpleTextPopover(),

                View.Divider(),

                // Rich content popover
                View.Label("Rich Content Popover").FontSize(FontSize.Lg).Bold(),
                View.Label("Popover with custom controls inside.").FontSize(FontSize.Sm).Muted(),
                BuildRichContentPopover(),

                View.Divider(),

                // Arrow variants
                View.Label("Arrow Variants").FontSize(FontSize.Lg).Bold(),
                View.Label("Popovers with directional arrows indicating the anchor side.").FontSize(FontSize.Sm).Muted(),
                BuildArrowVariants(),

                View.Divider(),

                // Placement grid
                View.Label("All Placements").FontSize(FontSize.Lg).Bold(),
                View.Label("All 12 placement positions: Top/Bottom/Left/Right with Start/End/Center variants.").FontSize(FontSize.Sm).Muted(),
                BuildPlacementGrid(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildSimpleTextPopover()
    {
        var trigger = View.Button("Show Popover").Build();
        View.Popover()
            .Target(trigger)
            .Text("This is a simple text popover.")
            .Placement(PopoverPlacement.Bottom)
            .Build();
        return trigger;
    }

    private static Control BuildRichContentPopover()
    {
        var trigger = View.Button("Open Rich Popover").Build();

        var content = View.Stack(Orientation.Vertical, 8,
            View.Label("Settings").FontSize(FontSize.Sm).Bold(),
            View.Label("Volume").FontSize(FontSize.Sm).Muted(),
            View.Slider().Range(0, 100).Value(60).Width(180),
            View.Label("Brightness").FontSize(FontSize.Sm).Muted(),
            View.Slider().Range(0, 100).Value(80).Width(180),
            View.ToggleSwitch().Label("Auto-save").IsOn(true)
        );

        View.Popover()
            .Target(trigger)
            .Content(content)
            .Placement(PopoverPlacement.Bottom)
            .Build();

        return trigger;
    }

    private static Control BuildArrowVariants()
    {
        var topTrigger = View.Button("Arrow Top").Build();
        View.Popover()
            .Target(topTrigger)
            .Text("Arrow points up (popover is below).")
            .Placement(PopoverPlacement.Bottom)
            .ShowArrow()
            .Build();

        var bottomTrigger = View.Button("Arrow Bottom").Build();
        View.Popover()
            .Target(bottomTrigger)
            .Text("Arrow points down (popover is above).")
            .Placement(PopoverPlacement.Top)
            .ShowArrow()
            .Build();

        var leftTrigger = View.Button("Arrow Left").Build();
        View.Popover()
            .Target(leftTrigger)
            .Text("Arrow points left (popover is to the right).")
            .Placement(PopoverPlacement.Right)
            .ShowArrow()
            .Build();

        var rightTrigger = View.Button("Arrow Right").Build();
        View.Popover()
            .Target(rightTrigger)
            .Text("Arrow points right (popover is to the left).")
            .Placement(PopoverPlacement.Left)
            .ShowArrow()
            .Build();

        return View.Stack(Orientation.Horizontal, 8,
            topTrigger, bottomTrigger, leftTrigger, rightTrigger);
    }

    private static Control BuildPlacementGrid()
    {
        static Control MakeTrigger(string label, PopoverPlacement placement)
        {
            var btn = View.Button(label).Width(120).Build();
            View.Popover()
                .Target(btn)
                .Text($"Placement: {label}")
                .Placement(placement)
                .Build();
            return btn;
        }

        return View.Stack(Orientation.Vertical, 8,
            View.Stack(Orientation.Horizontal, 8,
                MakeTrigger("Top", PopoverPlacement.Top),
                MakeTrigger("Top Start", PopoverPlacement.TopStart),
                MakeTrigger("Top End", PopoverPlacement.TopEnd)
            ),
            View.Stack(Orientation.Horizontal, 8,
                MakeTrigger("Bottom", PopoverPlacement.Bottom),
                MakeTrigger("Bottom Start", PopoverPlacement.BottomStart),
                MakeTrigger("Bottom End", PopoverPlacement.BottomEnd)
            ),
            View.Stack(Orientation.Horizontal, 8,
                MakeTrigger("Left", PopoverPlacement.Left),
                MakeTrigger("Left Start", PopoverPlacement.LeftStart),
                MakeTrigger("Left End", PopoverPlacement.LeftEnd)
            ),
            View.Stack(Orientation.Horizontal, 8,
                MakeTrigger("Right", PopoverPlacement.Right),
                MakeTrigger("Right Start", PopoverPlacement.RightStart),
                MakeTrigger("Right End", PopoverPlacement.RightEnd)
            )
        );
    }
}
