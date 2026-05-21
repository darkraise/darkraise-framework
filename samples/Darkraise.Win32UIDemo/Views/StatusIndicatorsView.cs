using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class StatusIndicatorsView : ViewBase<StatusIndicatorsViewModel>
{
    protected override Control BuildView(StatusIndicatorsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Status & Indicators").FontSize(FontSize.Xl).Bold(),
                View.Label("Compact controls for surfacing state — pill labels, keys, loading affordances, KPI displays, user representation.").Muted(),
                View.Divider(),

                View.Label("Badge").FontSize(FontSize.Lg).Bold(),
                View.Label("Semantic variants + 17 fixed-accent variants. Three sizes.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    new Badge { Text = "Default", Variant = Badge.BadgeVariant.Default },
                    new Badge { Text = "Secondary", Variant = Badge.BadgeVariant.Secondary },
                    new Badge { Text = "Destructive", Variant = Badge.BadgeVariant.Destructive },
                    new Badge { Text = "Outline", Variant = Badge.BadgeVariant.Outline }
                ),
                View.Stack(Orientation.Horizontal, 8,
                    new Badge { Text = "red", Variant = Badge.BadgeVariant.Red },
                    new Badge { Text = "amber", Variant = Badge.BadgeVariant.Amber },
                    new Badge { Text = "emerald", Variant = Badge.BadgeVariant.Emerald },
                    new Badge { Text = "sky", Variant = Badge.BadgeVariant.Sky },
                    new Badge { Text = "violet", Variant = Badge.BadgeVariant.Violet },
                    new Badge { Text = "rose", Variant = Badge.BadgeVariant.Rose }
                ),
                View.Stack(Orientation.Horizontal, 8,
                    new Badge { Text = "Sm", Variant = Badge.BadgeVariant.Default, Size = Badge.BadgeSize.Sm },
                    new Badge { Text = "Md", Variant = Badge.BadgeVariant.Default, Size = Badge.BadgeSize.Md },
                    new Badge { Text = "Lg", Variant = Badge.BadgeVariant.Default, Size = Badge.BadgeSize.Lg }
                ),

                View.Divider(),
                View.Label("Kbd").FontSize(FontSize.Lg).Bold(),
                View.Label("Keycap-styled keyboard shortcut labels in monospace.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "Shift", Size = Kbd.KbdSize.Md },
                    new Kbd { Text = "Enter", Size = Kbd.KbdSize.Lg }
                ),

                View.Divider(),
                View.Label("Spinner").FontSize(FontSize.Lg).Bold(),
                View.Label("Continuously rotating arc — three sizes, three variants.").Muted(),
                View.Stack(Orientation.Horizontal, 16,
                    new Spinner { Size = Spinner.SpinnerSize.Sm },
                    new Spinner { Size = Spinner.SpinnerSize.Md },
                    new Spinner { Size = Spinner.SpinnerSize.Lg },
                    new Spinner { Variant = Spinner.SpinnerVariant.Primary },
                    new Spinner { Variant = Spinner.SpinnerVariant.Muted }
                ),

                View.Divider(),
                View.Label("Skeleton").FontSize(FontSize.Lg).Bold(),
                View.Label("Pulsing placeholders for loading states. Size them to mirror the content they stand in for.").Muted(),
                View.Stack(Orientation.Vertical, 8,
                    new Skeleton { Width = 200, Height = 20 },
                    new Skeleton { Width = 320, Height = 14 },
                    new Skeleton { Width = 260, Height = 14 }
                ),

                View.Divider(),
                View.Label("Stat").FontSize(FontSize.Lg).Bold(),
                View.Label("KPI display: label + value + optional trend delta.").Muted(),
                View.Stack(Orientation.Horizontal, 32,
                    new Stat { Label = "Revenue", Value = "$48,290", Trend = "+12.5%", TrendIsPositive = true },
                    new Stat { Label = "Sessions", Value = "12,431", Trend = "-3.1%", TrendIsPositive = false },
                    new Stat { Label = "Bounce", Value = "23%" }
                ),

                View.Divider(),
                View.Label("Avatar").FontSize(FontSize.Lg).Bold(),
                View.Label("Circular initials over the active primary accent. Three sizes.").Muted(),
                View.Stack(Orientation.Horizontal, 12,
                    new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Sm },
                    new Avatar { Initials = "CD", Size = Avatar.AvatarSize.Md },
                    new Avatar { Initials = "EF", Size = Avatar.AvatarSize.Lg }
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
