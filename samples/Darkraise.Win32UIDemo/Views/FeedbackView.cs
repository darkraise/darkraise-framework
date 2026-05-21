using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class FeedbackView : ViewBase<FeedbackViewModel>
{
    protected override Control BuildView(FeedbackViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Feedback").FontSize(FontSize.Xl).Bold(),
                View.Label("Inline status banners, full-width row banners, placeholder for empty content slots, and hover-triggered floating panels.").Muted(),
                View.Divider(),

                View.Label("Alert").FontSize(FontSize.Lg).Bold(),
                View.Label("Five semantic variants. Title + Description slots.").Muted(),
                new Alert { Title = "Default", Description = "Standard informational message.", Variant = Alert.AlertVariant.Default },
                new Alert { Title = "Destructive", Description = "Something went wrong. Try again.", Variant = Alert.AlertVariant.Destructive },
                new Alert { Title = "Success", Description = "Saved successfully.", Variant = Alert.AlertVariant.Success },
                new Alert { Title = "Warning", Description = "Heads up — this affects production.", Variant = Alert.AlertVariant.Warning },
                new Alert { Title = "Info", Description = "Did you know? Press Ctrl+K to open the command palette.", Variant = Alert.AlertVariant.Info },

                View.Divider(),
                View.Label("Banner").FontSize(FontSize.Lg).Bold(),
                View.Label("Full-width tinted status row — flatter than Alert.").Muted(),
                new Banner { Text = "System maintenance scheduled for Saturday 02:00 UTC.", Variant = Banner.BannerVariant.Info },
                new Banner { Text = "Your trial ends in 3 days.", Variant = Banner.BannerVariant.Warning },
                new Banner { Text = "Backup completed.", Variant = Banner.BannerVariant.Success },

                View.Divider(),
                View.Label("EmptyState").FontSize(FontSize.Lg).Bold(),
                View.Label("Centered placeholder for content slots that have nothing to show.").Muted(),
                new EmptyState
                {
                    Title = "No customers yet",
                    Description = "Customers will appear here once they sign up.",
                    Width = 480,
                    Height = 160,
                },

                View.Divider(),
                View.Label("Tooltip").FontSize(FontSize.Lg).Bold(),
                View.Label("Hover the button below for ~500ms to see the tooltip. Move away to dismiss.").Muted(),
                BuildTooltipDemo(),

                View.Divider(),
                View.Label("HoverCard").FontSize(FontSize.Lg).Bold(),
                View.Label("Like Tooltip but with arbitrary rich content. Longer hover delay.").Muted(),
                BuildHoverCardDemo(),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildTooltipDemo()
    {
        var btn = new Button { Text = "Hover me", Variant = ButtonVariant.Outline };
        var tip = new Tooltip { Target = btn, Text = "I'm a tooltip. CJK works: 你好 こんにちは." };
        // Tooltip lives in the visual tree as a popup window; the trigger button
        // is the visible part. Wrap together so the demo holds a reference.
        return View.Stack(Orientation.Horizontal, 8, btn, View.Label("(hover for ~500ms)").Muted()).Build();
    }

    private static Control BuildHoverCardDemo()
    {
        var label = new Label { Text = "@octocat" };
        var card = new HoverCard
        {
            Target = label,
            Content = new Label { Text = "Octocat\nGitHub mascot\nFollowers: 1,234,567", Wrap = true, Width = 220 },
        };
        return View.Stack(Orientation.Horizontal, 8, label, View.Label("(hover for ~700ms)").Muted()).Build();
    }
}
