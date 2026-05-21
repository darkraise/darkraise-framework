using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class PickersView : ViewBase<PickersViewModel>
{
    protected override Control BuildView(PickersViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Pickers").FontSize(FontSize.Xl).Bold(),
                View.Label("Colour swatches, angular sliders, star ratings, and multi-level cascading selectors.").Muted(),
                View.Divider(),

                View.Label("ColorPicker").FontSize(FontSize.Lg).Bold(),
                View.Label("17-swatch accent grid. Click any swatch to fire ColorPicked.").Muted(),
                new ColorPicker { Width = 480 },

                View.Divider(),
                View.Label("AngleSlider").FontSize(FontSize.Lg).Bold(),
                View.Label("Drag the thumb around the circle to set an angle in degrees.").Muted(),
                new AngleSlider { Width = 100, Height = 100, ValueDegrees = 45 },

                View.Divider(),
                View.Label("RatingGroup").FontSize(FontSize.Lg).Bold(),
                View.Label("Five-star rating selector with hover preview.").Muted(),
                new RatingGroup { Max = 5, Value = 3 },

                View.Divider(),
                View.Label("CascadeSelect").FontSize(FontSize.Lg).Bold(),
                View.Label("Multi-level dependent dropdowns. Pick country → state.").Muted(),
                BuildCascade(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildCascade()
    {
        var cs = new CascadeSelect();
        cs.SetLevels(
            _ => new[] { "United States", "Canada", "Mexico" },
            path => path.Length == 0 ? System.Array.Empty<string>() : path[0] switch
            {
                "United States" => new[] { "California", "Texas", "New York" },
                "Canada" => new[] { "Ontario", "Quebec", "British Columbia" },
                "Mexico" => new[] { "Mexico City", "Jalisco", "Nuevo León" },
                _ => System.Array.Empty<string>(),
            });
        return cs;
    }
}
