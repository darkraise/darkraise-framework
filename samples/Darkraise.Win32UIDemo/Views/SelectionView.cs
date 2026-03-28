using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class SelectionView : ViewBase<SelectionViewModel>
{
    protected override Control BuildView(SelectionViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Selection").FontSize(FontSize.Xl).Bold(),
                View.Label("Controls for selecting from a set of options.").Muted(),

                View.Divider(),

                // CheckBox
                View.Label("CheckBox").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.CheckBox("Enable notifications"),
                    View.CheckBox("Dark mode"),
                    View.CheckBox("Auto-save on exit")
                ),

                View.Divider(),

                // RadioButton
                View.Label("RadioButton").FontSize(FontSize.Lg).Bold(),
                View.Label("Select a priority level:").FontSize(FontSize.Sm).Muted(),
                View.Stack(Orientation.Vertical, 8,
                    View.RadioButton("Low").GroupName("priority"),
                    View.RadioButton("Medium").GroupName("priority").Selected(),
                    View.RadioButton("High").GroupName("priority"),
                    View.RadioButton("Critical").GroupName("priority")
                ),

                View.Divider(),

                // SegmentedControl
                View.Label("SegmentedControl").FontSize(FontSize.Lg).Bold(),
                View.Label("Mutually exclusive button group with selection, variants, and sizes.").Muted(),

                View.Label("Filled (default)").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl()
                    .Items("Light", "Dark", "System")
                    .Filled().SelectedIndex(1).Width(300),

                View.Spacer(4),
                View.Label("Outlined").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl()
                    .Items("Light", "Dark", "System")
                    .Outlined().SelectedIndex(1).Width(300),

                View.Spacer(4),
                View.Label("With icons (Filled)").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl()
                    .Item("Left", IconKind.AlignLeft)
                    .Item("Center", IconKind.AlignCenter)
                    .Item("Right", IconKind.AlignRight)
                    .Item("Justify", IconKind.AlignJustify)
                    .Filled().SelectedIndex(0).Width(400),

                View.Spacer(4),
                View.Label("Size: Small").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl().Items("Sm", "Md", "Lg").Size(FontSize.Sm).SelectedIndex(0).Width(200),
                View.Spacer(2),
                View.Label("Size: Medium").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl().Items("Sm", "Md", "Lg").Size(FontSize.Md).SelectedIndex(1).Width(200),
                View.Spacer(2),
                View.Label("Size: Large").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl().Items("Sm", "Md", "Lg").Size(FontSize.Lg).SelectedIndex(2).Width(200),

                View.Divider(),

                // ComboBox
                View.Label("ComboBox").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default").FontSize(FontSize.Sm).Muted(),
                    View.ComboBox()
                        .Items("Option A", "Option B", "Option C", "Option D")
                        .SelectedIndex(0)
                        .Width(200),

                    View.Label("With placeholder").FontSize(FontSize.Sm).Muted(),
                    View.ComboBox()
                        .Items("Red", "Green", "Blue", "Yellow", "Purple")
                        .Placeholder("Choose a color...")
                        .Width(200)
                ),

                View.Divider(),

                // ListBox
                View.Label("ListBox").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Single selection").FontSize(FontSize.Sm).Muted(),
                    View.ListBox()
                        .Items("Apple", "Banana", "Cherry", "Date", "Elderberry", "Fig", "Grape")
                        .SelectionMode(ListSelectionMode.Single)
                        .SelectedIndex(0)
                        .Width(200)
                        .Height(150)
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
