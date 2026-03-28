using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ScrollViewerDemoView : ViewBase<ScrollViewerDemoViewModel>
{
    protected override Control BuildView(ScrollViewerDemoViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,

                View.Label("ScrollViewer").FontSize(FontSize.Xl).Bold(),
                View.Label("Scrollable containers with overlay scrollbar, smooth animation, and configurable appearance.").Muted(),

                View.Divider(),

                // ── Vertical scroll (default) ──
                View.Label("Vertical Scroll (Default)").FontSize(FontSize.Lg).Bold(),
                View.Label("Default 8px scrollbar with 120fps smooth scroll animation.").Muted(),
                View.Card(
                    BuildVerticalScrollDemo(20, null, null)
                ).Height(200),

                View.Divider(),

                // ── Thin scrollbar ──
                View.Label("Thin Scrollbar (4px)").FontSize(FontSize.Lg).Bold(),
                View.Label("Minimal scrollbar for compact layouts.").Muted(),
                View.Card(
                    BuildVerticalScrollDemo(15, 4, 2)
                ).Height(180),

                View.Divider(),

                // ── Wide scrollbar ──
                View.Label("Wide Scrollbar (14px)").FontSize(FontSize.Lg).Bold(),
                View.Label("Larger scrollbar for touch-friendly interfaces.").Muted(),
                View.Card(
                    BuildVerticalScrollDemo(15, 14, 4)
                ).Height(180),

                View.Divider(),

                // ── Scrollbar with colored content ──
                View.Label("Scroll with Cards").FontSize(FontSize.Lg).Bold(),
                View.Label("ScrollViewer containing Card controls with varied surface levels.").Muted(),
                View.Card(
                    BuildCardScrollDemo()
                ).Height(250),

                View.Divider(),

                // ── Horizontal scroll ──
                View.Label("Horizontal Scroll").FontSize(FontSize.Lg).Bold(),
                View.Label("Shift+MouseWheel or touchpad horizontal gesture to scroll. Content wider than viewport.").Muted(),
                View.Card(
                    BuildHorizontalScrollDemo()
                ).Height(120),

                View.Divider(),

                // ── Long content ──
                View.Label("Long Content (100 items)").FontSize(FontSize.Lg).Bold(),
                View.Label("Stress test with many items. Scrollbar thumb shrinks proportionally.").Muted(),
                View.Card(
                    BuildVerticalScrollDemo(100, null, null)
                ).Height(200),

                View.Divider(),

                // ── Scroll with mixed controls ──
                View.Label("Mixed Controls").FontSize(FontSize.Lg).Bold(),
                View.Label("ScrollViewer containing various interactive controls.").Muted(),
                View.Card(
                    BuildMixedControlsDemo()
                ).Height(250),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control BuildVerticalScrollDemo(int itemCount, int? scrollbarWidth, int? scrollbarMargin)
    {
        var items = new Control[itemCount];
        for (int i = 0; i < itemCount; i++)
        {
            items[i] = View.Stack(Orientation.Horizontal, 8,
                View.Icon(IconKind.ChevronRight).Size(14).Color(ThemeColor.Muted),
                View.Label($"Scrollable item {i + 1}").Muted()
            ).Height(24);
        }

        var builder = View.ScrollViewer(
            View.Stack(Orientation.Vertical, 4, items)
        );

        if (scrollbarWidth.HasValue)
            builder.ScrollbarSize(scrollbarWidth.Value, scrollbarMargin ?? 3);

        return builder;
    }

    private static Control BuildHorizontalScrollDemo()
    {
        var items = new Control[20];
        for (int i = 0; i < 20; i++)
        {
            items[i] = View.Panel(
                View.Stack(Orientation.Vertical, 4,
                    View.Icon(IconKind.Star).Size(20).Color(ThemeColor.Primary),
                    View.Label($"Item {i + 1}").FontSize(FontSize.Sm)
                ).Padding(8)
            ).Surface(SurfaceLevel.Surface2).ShowBorder().CornerRadius(6).Width(80).Height(70);
        }

        return View.ScrollViewer(
            View.Stack(Orientation.Horizontal, 8, items).Height(70)
        ).Horizontal();
    }

    private static Control BuildCardScrollDemo()
    {
        var cards = new Control[8];
        var surfaces = new[] { SurfaceLevel.Surface1, SurfaceLevel.Surface2, SurfaceLevel.Surface3, SurfaceLevel.Surface1 };
        var colors = new[] { ThemeColor.Primary, ThemeColor.Success, ThemeColor.Warning, ThemeColor.Destructive };

        for (int i = 0; i < 8; i++)
        {
            var surface = surfaces[i % surfaces.Length];
            var color = colors[i % colors.Length];
            cards[i] = View.Panel(
                View.Stack(Orientation.Horizontal, 8,
                    View.Icon(IconKind.Star).Size(20).Color(color),
                    View.Stack(Orientation.Vertical, 2,
                        View.Label($"Card Item {i + 1}").Bold(),
                        View.Label($"Surface level: {surface}").Muted().FontSize(FontSize.Sm)
                    )
                ).Padding(12)
            ).Surface(surface).ShowBorder().CornerRadius(6);
        }

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 8, cards)
        );
    }

    private static Control BuildMixedControlsDemo()
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 12,
                View.Label("Form inside ScrollViewer").Bold(),
                View.Divider(),

                View.Label("Name").FontSize(FontSize.Sm).Muted(),
                View.TextBox().Placeholder("Enter your name...").Width(280),

                View.Label("Email").FontSize(FontSize.Sm).Muted(),
                View.TextBox().Placeholder("user@example.com").Width(280),

                View.Label("Role").FontSize(FontSize.Sm).Muted(),
                View.ComboBox().Items("Developer", "Designer", "Manager", "QA").Width(280),

                View.CheckBox("Subscribe to newsletter"),
                View.CheckBox("Accept terms and conditions"),

                View.Divider(),

                View.Label("Notification level").FontSize(FontSize.Sm).Muted(),
                View.Slider().Range(0, 10).Step(1).Value(5).Width(280),

                View.ToggleSwitch().Label("Enable dark mode"),
                View.ToggleSwitch().Label("Auto-save"),

                View.Divider(),

                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Submit").Variant(ButtonVariant.Primary),
                    View.Button("Cancel").Variant(ButtonVariant.Outline)
                ),

                View.Spacer(8)
            ).Padding(16)
        );
    }
}
