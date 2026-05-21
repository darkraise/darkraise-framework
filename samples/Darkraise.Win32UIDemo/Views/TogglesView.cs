using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class TogglesView : ViewBase<TogglesViewModel>
{
    protected override Control BuildView(TogglesViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Toggles").FontSize(FontSize.Xl).Bold(),
                View.Label("Bistable controls: Toggle (button), Switch (slider), Swap (visual flip), ToggleGroup (radio-like), RadioGroup (explicit radio buttons).").Muted(),
                View.Divider(),

                View.Label("Toggle").FontSize(FontSize.Lg).Bold(),
                View.Label("Button-shaped on/off (B / I / U style).").Muted(),
                View.Stack(Orientation.Horizontal, 6,
                    new Toggle { Text = "B" },
                    new Toggle { Text = "I" },
                    new Toggle { Text = "U", IsOn = true }
                ),

                View.Divider(),
                View.Label("ToggleGroup").FontSize(FontSize.Lg).Bold(),
                View.Label("Row of Toggles. SingleSelect=true makes it radio-like.").Muted(),
                BuildToggleGroup(),

                View.Divider(),
                View.Label("Switch").FontSize(FontSize.Lg).Bold(),
                View.Label("iOS-style slider — alias of ToggleSwitch.").Muted(),
                new Switch(),

                View.Divider(),
                View.Label("RadioGroup").FontSize(FontSize.Lg).Bold(),
                View.Label("Vertical group of mutually-exclusive radio buttons.").Muted(),
                BuildRadioGroup(),

                View.Divider(),
                View.Label("Swap").FontSize(FontSize.Lg).Bold(),
                View.Label("Click to swap between two pieces of content (sun ↔ moon).").Muted(),
                new Swap
                {
                    OnContent = new Label { Text = "☀ Light" },
                    OffContent = new Label { Text = "🌙 Dark" },
                    IsOn = false,
                    Width = 100,
                    Height = 32,
                },

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildToggleGroup()
    {
        var tg = new ToggleGroup { SingleSelect = true };
        tg.AddOption("Left");
        tg.AddOption("Center", true);
        tg.AddOption("Right");
        return tg;
    }

    private static Control BuildRadioGroup()
    {
        var rg = new RadioGroup();
        rg.AddOption("Comfortable", "comfortable");
        rg.AddOption("Compact", "compact");
        rg.AddOption("Default", "default");
        return rg;
    }
}
