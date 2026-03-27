using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class MiscView : ViewBase<MiscViewModel>
{
    protected override Control BuildView(MiscViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Misc").FontSize(FontSize.Xl).Bold(),
                View.Label("Progress indicators, layout helpers, and other utility controls.").Muted(),

                View.Divider(),

                // ProgressBar
                View.Label("ProgressBar").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Determinate (25%)").FontSize(FontSize.Sm).Muted(),
                    View.ProgressBar().Value(25).Width(400).Height(8),

                    View.Label("Determinate (50%)").FontSize(FontSize.Sm).Muted(),
                    View.ProgressBar().Value(50).Width(400).Height(8),

                    View.Label("Determinate (75%)").FontSize(FontSize.Sm).Muted(),
                    View.ProgressBar().Value(75).Width(400).Height(8),

                    View.Label("Determinate (100%)").FontSize(FontSize.Sm).Muted(),
                    View.ProgressBar().Value(100).Width(400).Height(8),

                    View.Label("Indeterminate").FontSize(FontSize.Sm).Muted(),
                    View.ProgressBar().Indeterminate().Width(400).Height(8)
                ),

                View.Divider(),

                // Divider
                View.Label("Divider").FontSize(FontSize.Lg).Bold(),
                View.Label("Horizontal and vertical separators for visual grouping.").Muted(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Horizontal divider:").FontSize(FontSize.Sm).Muted(),
                    View.Divider(),
                    View.Label("Content between dividers"),
                    View.Divider(),

                    View.Label("Vertical dividers in a row:").FontSize(FontSize.Sm).Muted(),
                    View.Stack(Orientation.Horizontal, 8,
                        View.Label("Section A"),
                        View.Divider(Orientation.Vertical),
                        View.Label("Section B"),
                        View.Divider(Orientation.Vertical),
                        View.Label("Section C")
                    ).Height(24)
                ),

                View.Divider(),

                // Spacer
                View.Label("Spacer").FontSize(FontSize.Lg).Bold(),
                View.Label("Invisible spacing control for fine-tuning layout.").Muted(),
                View.Stack(Orientation.Horizontal, 0,
                    View.Button("Left").Variant(ButtonVariant.Outline),
                    View.Spacer(40),
                    View.Button("40px gap").Variant(ButtonVariant.Outline),
                    View.Spacer(80),
                    View.Button("80px gap").Variant(ButtonVariant.Outline)
                ),

                View.Divider(),

                // ScrollViewer
                View.Label("ScrollViewer").FontSize(FontSize.Lg).Bold(),
                View.Label("Scrollable container for content larger than its bounds.").Muted(),
                View.ScrollViewer(
                    View.Stack(Orientation.Vertical, 4,
                        LabelRange(1, 20)
                    ).Build()
                ).Height(150),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static Control[] LabelRange(int from, int to)
    {
        var labels = new Control[to - from + 1];
        for (int i = from; i <= to; i++)
            labels[i - from] = View.Label($"Scrollable item {i}").Muted();
        return labels;
    }
}
