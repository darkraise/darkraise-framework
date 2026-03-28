using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class CardsView : ViewBase<CardsViewModel>
{
    protected override Control BuildView(CardsViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,

                View.Label("Cards").FontSize(FontSize.Xl).Bold(),
                View.Label("Card is a themed container with surface background, border, and rounded corners.").Muted(),

                View.Divider(),

                // ── Card with scrollable content ──
                View.Label("Card with ScrollViewer").FontSize(FontSize.Lg).Bold(),
                View.Label("A fixed-height card containing a scrollable form.").Muted(),

                View.Card(
                    View.ScrollViewer(
                        View.Stack(Orientation.Vertical, 10,
                            View.Label("User Profile").Bold(),
                            View.Divider(),

                            View.Label("First Name").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("John").Width(260),

                            View.Label("Last Name").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("Doe").Width(260),

                            View.Label("Email").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("john@example.com").Width(260),

                            View.Label("Phone").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("+1 555 0123").Width(260),

                            View.Label("Address").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("123 Main St").Width(260),

                            View.Label("City").FontSize(FontSize.Sm).Muted(),
                            View.TextBox().Placeholder("Springfield").Width(260),

                            View.Label("Country").FontSize(FontSize.Sm).Muted(),
                            View.ComboBox().Items("United States", "Canada", "United Kingdom", "Australia", "Germany", "France", "Japan").Width(260),

                            View.Divider(),
                            View.CheckBox("Subscribe to newsletter"),
                            View.CheckBox("Accept terms and conditions"),
                            View.ToggleSwitch().Label("Enable two-factor auth"),

                            View.Spacer(8),
                            View.Stack(Orientation.Horizontal, 8,
                                View.Button("Save").Variant(ButtonVariant.Primary),
                                View.Button("Cancel").Variant(ButtonVariant.Outline)
                            )
                        ).Padding(4)
                    )
                ).Height(350),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
