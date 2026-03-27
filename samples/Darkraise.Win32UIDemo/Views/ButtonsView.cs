using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ButtonsView : ViewBase<ButtonsViewModel>
{
    protected override Control BuildView(ButtonsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Buttons").FontSize(FontSize.Xl).Bold(),
                View.Label("All five button variants in normal and disabled states.").Muted(),

                View.Divider(),

                // Primary
                View.Label("Primary").FontSize(FontSize.Lg).Bold(),
                View.Label("The main call-to-action button.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Primary").Variant(ButtonVariant.Primary).OnClick(() => Toast.Show("Primary clicked", ToastType.Info)),
                    View.Button("Disabled").Variant(ButtonVariant.Primary).Enabled(false)
                ),

                View.Divider(),

                // Secondary
                View.Label("Secondary").FontSize(FontSize.Lg).Bold(),
                View.Label("For secondary actions alongside a primary button.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Secondary").Variant(ButtonVariant.Secondary).OnClick(() => Toast.Show("Secondary clicked", ToastType.Info)),
                    View.Button("Disabled").Variant(ButtonVariant.Secondary).Enabled(false)
                ),

                View.Divider(),

                // Destructive
                View.Label("Destructive").FontSize(FontSize.Lg).Bold(),
                View.Label("For dangerous or irreversible actions.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Delete").Variant(ButtonVariant.Destructive).OnClick(() => Toast.Show("Destructive clicked", ToastType.Warning)),
                    View.Button("Disabled").Variant(ButtonVariant.Destructive).Enabled(false)
                ),

                View.Divider(),

                // Ghost
                View.Label("Ghost").FontSize(FontSize.Lg).Bold(),
                View.Label("Transparent background, only shows on hover.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Ghost").Variant(ButtonVariant.Ghost).OnClick(() => Toast.Show("Ghost clicked", ToastType.Info)),
                    View.Button("Disabled").Variant(ButtonVariant.Ghost).Enabled(false)
                ),

                View.Divider(),

                // Outline
                View.Label("Outline").FontSize(FontSize.Lg).Bold(),
                View.Label("Border-only button for less prominent actions.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Outline").Variant(ButtonVariant.Outline).OnClick(() => Toast.Show("Outline clicked", ToastType.Info)),
                    View.Button("Disabled").Variant(ButtonVariant.Outline).Enabled(false)
                ),

                View.Divider(),

                // All Variants Side by Side
                View.Label("All Variants").FontSize(FontSize.Lg).Bold(),
                View.Label("Direct comparison of every variant at a glance.").Muted(),
                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Primary").Variant(ButtonVariant.Primary),
                    View.Button("Secondary").Variant(ButtonVariant.Secondary),
                    View.Button("Destructive").Variant(ButtonVariant.Destructive),
                    View.Button("Ghost").Variant(ButtonVariant.Ghost),
                    View.Button("Outline").Variant(ButtonVariant.Outline)
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
