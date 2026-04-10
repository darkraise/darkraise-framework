using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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

                View.Spacer(4),
                View.Label("Vertical (Filled)").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl()
                    .Items("Top", "Middle", "Bottom")
                    .Filled().Vertical().SelectedIndex(0),

                View.Spacer(4),
                View.Label("Vertical (Outlined)").FontSize(FontSize.Sm).Muted(),
                View.SegmentedControl()
                    .Items("Top", "Middle", "Bottom")
                    .Outlined().Vertical().SelectedIndex(1),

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

                // MultiSelect
                View.Label("MultiSelect").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Label("Default").FontSize(FontSize.Sm).Muted(),
                    View.MultiSelect()
                        .Items("React", "Vue", "Angular", "Svelte", "Solid")
                        .Placeholder("Select frameworks...")
                        .Width(200),

                    View.Label("With preselection").FontSize(FontSize.Sm).Muted(),
                    View.MultiSelect()
                        .Items("Red", "Green", "Blue", "Yellow", "Purple")
                        .Selected(0, 2)
                        .Width(200)
                ),

                View.Divider(),

                // ListBox
                View.Label("ListBox").FontSize(FontSize.Lg).Bold(),
                View.Label("Single selection, scrollable, and custom templates.").Muted(),

                View.Label("Single selection").FontSize(FontSize.Sm).Muted(),
                View.ListBox()
                    .Items("Apple", "Banana", "Cherry", "Date", "Elderberry", "Fig", "Grape")
                    .SelectionMode(ListSelectionMode.Single)
                    .SelectedIndex(0)
                    .Width(240),

                View.Spacer(4),
                View.Label("Multiple selection").FontSize(FontSize.Sm).Muted(),
                View.ListBox()
                    .Items("React", "Vue", "Angular", "Svelte", "Solid")
                    .SelectionMode(ListSelectionMode.Multiple)
                    .Width(240),

                View.Spacer(4),
                View.Label("With scrolling (explicit height)").FontSize(FontSize.Sm).Muted(),
                View.ListBox()
                    .Items("January", "February", "March", "April", "May", "June",
                        "July", "August", "September", "October", "November", "December")
                    .SelectedIndex(0)
                    .Width(240)
                    .Height(160),

                View.Spacer(4),
                View.Label("Custom template (icon + text)").FontSize(FontSize.Sm).Muted(),
                View.ListBox()
                    .Items("Inbox", "Sent", "Drafts", "Archive", "Trash")
                    .ItemHeight(40)
                    .ItemTemplate((ctx, item) =>
                    {
                        var b = item.Bounds;
                        var icons = new[] { IconKind.Mail, IconKind.Send, IconKind.FileText, IconKind.Archive, IconKind.Trash2 };
                        var icon = item.Index < icons.Length ? icons[item.Index] : IconKind.File;

                        item.DrawIcon(ctx, icon, b.X + 10, b.Y + (b.Height - 18) / 2f, 18);

                        var fg = item.IsSelected ? item.Tokens.Primary.Foreground : item.Tokens.Foreground;
                        ThemeRenderer.Instance.DrawText(ctx, item.Text, fg,
                            b.X + 36, b.Y, b.Width - 44, b.Height,
                            item.Tokens.FontSizeMd, item.Tokens.FontWeightMedium,
                            hAlign: 0, vAlign: 1);
                    })
                    .SelectedIndex(0)
                    .Width(240),

                View.Spacer(4),
                View.Label("Custom template (two-line + action buttons)").FontSize(FontSize.Sm).Muted(),
                View.ListBox()
                    .Items("Alice Johnson", "Bob Smith", "Charlie Brown", "Diana Prince", "Eve Davis")
                    .ItemHeight(52)
                    .ItemTemplate((ctx, item) =>
                    {
                        var b = item.Bounds;
                        var fg = item.IsSelected ? item.Tokens.Primary.Foreground : item.Tokens.Foreground;
                        var muted = item.IsSelected ? item.Tokens.Primary.Foreground : item.Tokens.ForegroundMuted;

                        item.DrawIcon(ctx, IconKind.UserRound, b.X + 10, b.Y + (b.Height - 20) / 2f, 20);

                        ThemeRenderer.Instance.DrawText(ctx, item.Text, fg,
                            b.X + 40, b.Y + 4, b.Width - 110, 24,
                            item.Tokens.FontSizeMd, item.Tokens.FontWeightMedium,
                            hAlign: 0, vAlign: 1);

                        ThemeRenderer.Instance.DrawText(ctx, $"user{item.Index + 1}@example.com", muted,
                            b.X + 40, b.Y + 26, b.Width - 110, 20,
                            item.Tokens.FontSizeSm, item.Tokens.FontWeightNormal,
                            hAlign: 0, vAlign: 1);

                        float btnY = b.Y + (b.Height - 16) / 2f;
                        item.DrawIcon(ctx, IconKind.Pencil, b.X + b.Width - 56, btnY, 16, muted);
                        item.AddAction("edit", b.X + b.Width - 64, btnY - 8, 32, 32);

                        item.DrawIcon(ctx, IconKind.Trash2, b.X + b.Width - 28, btnY, 16, muted);
                        item.AddAction("delete", b.X + b.Width - 36, btnY - 8, 32, 32);
                    })
                    .SelectedIndex(0)
                    .Width(320),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
