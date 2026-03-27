using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class TypographyView : ViewBase<TypographyViewModel>
{
    protected override Control BuildView(TypographyViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Typography").FontSize(FontSize.Xl).Bold(),
                View.Label("Font sizes, weights, and text colors available in the design system.").Muted(),

                View.Divider(),

                // Font Sizes
                View.Label("Font Sizes").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Small (FontSize.Sm) - Caption and helper text").FontSize(FontSize.Sm),
                    View.Label("Medium (FontSize.Md) - Body text, default size").FontSize(FontSize.Md),
                    View.Label("Large (FontSize.Lg) - Section headers").FontSize(FontSize.Lg),
                    View.Label("Extra Large (FontSize.Xl) - Page titles").FontSize(FontSize.Xl)
                ),

                View.Divider(),

                // Font Weights
                View.Label("Font Weights").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Normal weight (400) - Regular body text"),
                    View.Label("Medium weight (500) - Subtle emphasis").Medium(),
                    View.Label("Bold weight (600) - Strong emphasis").Bold()
                ),

                View.Divider(),

                // Text Colors
                View.Label("Text Colors").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default - Standard foreground color"),
                    View.Label("Primary - Accent-colored text").Color(ThemeColor.Primary),
                    View.Label("Destructive - Error or danger text").Color(ThemeColor.Destructive),
                    View.Label("Success - Positive or confirmation text").Color(ThemeColor.Success),
                    View.Label("Warning - Caution text").Color(ThemeColor.Warning),
                    View.Label("Muted - Secondary information").Muted(),
                    View.Label("Subtle - Tertiary / placeholder text").Color(ThemeColor.Subtle)
                ),

                View.Divider(),

                // Text Wrapping
                View.Label("Text Wrapping").FontSize(FontSize.Lg).Bold(),
                View.Label(
                    "This is a long paragraph that demonstrates text wrapping behavior. " +
                    "When Wrap is enabled, text flows to the next line instead of being " +
                    "clipped at the control boundary. This is useful for descriptions, " +
                    "help text, and any multi-line content that should adapt to the " +
                    "available width."
                ).Wrap(),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
