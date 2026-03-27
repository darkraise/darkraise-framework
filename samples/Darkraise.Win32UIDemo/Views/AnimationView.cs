using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class AnimationView : ViewBase<AnimationViewModel>
{
    protected override Control BuildView(AnimationViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Animation").FontSize(FontSize.Xl).Bold(),
                View.Label("Built-in animation types for loading, attention, and status indicators.").Muted(),

                View.Divider(),

                // Spin
                View.Label("Spin").FontSize(FontSize.Lg).Bold(),
                View.Label("Continuous rotation. Ideal for loading spinners.").Muted(),
                View.Stack(Orientation.Horizontal, 16,
                    View.Animate(AnimationType.Spin,
                        View.Icon(IconKind.LoaderCircle).Size(24)),
                    View.Animate(AnimationType.Spin,
                        View.Icon(IconKind.RefreshCw).Size(24)),
                    View.Animate(AnimationType.Spin,
                        View.Icon(IconKind.Settings).Size(24))
                ),

                View.Divider(),

                // Bounce
                View.Label("Bounce").FontSize(FontSize.Lg).Bold(),
                View.Label("Vertical bouncing motion. Draws attention to an element.").Muted(),
                View.Stack(Orientation.Horizontal, 16,
                    View.Animate(AnimationType.Bounce,
                        View.Icon(IconKind.ArrowDown).Size(24)),
                    View.Animate(AnimationType.Bounce,
                        View.Icon(IconKind.ChevronDown).Size(24)),
                    View.Animate(AnimationType.Bounce,
                        View.Icon(IconKind.Bell).Size(24))
                ),

                View.Divider(),

                // Pulse
                View.Label("Pulse").FontSize(FontSize.Lg).Bold(),
                View.Label("Opacity pulsing. Useful for skeleton loading placeholders.").Muted(),
                View.Stack(Orientation.Vertical, 8,
                    View.Animate(AnimationType.Pulse,
                        View.Label("Loading content...").Muted())
                            .Duration(TimeSpan.FromSeconds(2)),
                    View.Animate(AnimationType.Pulse,
                        View.ProgressBar().Indeterminate().Width(300).Height(8))
                            .Duration(TimeSpan.FromSeconds(3))
                ),

                View.Divider(),

                // Ping
                View.Label("Ping").FontSize(FontSize.Lg).Bold(),
                View.Label("Expanding ring effect. Perfect for notification badges.").Muted(),
                View.Stack(Orientation.Horizontal, 24,
                    View.Animate(AnimationType.Ping,
                        View.Icon(IconKind.Circle).Size(12).Color(ThemeColor.Destructive)),
                    View.Animate(AnimationType.Ping,
                        View.Icon(IconKind.Circle).Size(12).Color(ThemeColor.Success)),
                    View.Animate(AnimationType.Ping,
                        View.Icon(IconKind.Circle).Size(12).Color(ThemeColor.Warning))
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
