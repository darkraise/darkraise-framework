using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class NavigationView : ViewBase<NavigationViewModel>
{
    protected override Control BuildView(NavigationViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Navigation").FontSize(FontSize.Xl).Bold(),
                View.Label("Controls for organizing content and providing navigation.").Muted(),

                View.Divider(),

                // TabControl
                View.Label("TabControl").FontSize(FontSize.Lg).Bold(),
                View.Label("Organize content into switchable panels.").Muted(),

                View.Label("Default (Elevated)").Muted(),
                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .Tab("Overview", View.Stack(Orientation.Vertical, 8,
                        View.Label("Overview Tab Content").Bold(),
                        View.Label("This is the overview panel showing general information.").Wrap()
                    ).Padding(12).Build())
                    .Tab("Details", View.Stack(Orientation.Vertical, 8,
                        View.Label("Details Tab Content").Bold(),
                        View.Label("Detailed information goes here with more specific data.").Wrap()
                    ).Padding(12).Build())
                    .Tab("Settings", View.Stack(Orientation.Vertical, 8,
                        View.Label("Settings Tab Content").Bold(),
                        View.CheckBox("Enable feature A"),
                        View.CheckBox("Enable feature B")
                    ).Padding(12).Build())
                    .Height(200),

                View.Label("Underline").Muted(),
                View.TabControl()
                    .Variant(TabVariant.Underline)
                    .Tab("Overview", View.Label("Overview").Padding(12).Build())
                    .Tab("Details", View.Label("Details").Padding(12).Build())
                    .Tab("Settings", View.Label("Settings").Padding(12).Build())
                    .Height(200),

                View.Label("Segmented").Muted(),
                View.TabControl()
                    .Variant(TabVariant.Segmented)
                    .Tab("Day", View.Label("Day view").Padding(12).Build())
                    .Tab("Week", View.Label("Week view").Padding(12).Build())
                    .Tab("Month", View.Label("Month view").Padding(12).Build())
                    .Height(150),

                View.Label("Pills").Muted(),
                View.TabControl()
                    .Variant(TabVariant.Pills)
                    .Tab("All", View.Label("All items").Padding(12).Build())
                    .Tab("Active", View.Label("Active items").Padding(12).Build())
                    .Tab("Archived", View.Label("Archived items").Padding(12).Build())
                    .Height(150),

                View.Label("Left position with closable tabs").Muted(),
                View.TabControl()
                    .Position(TabPosition.Left)
                    .Variant(TabVariant.Elevated)
                    .Tab("Inbox", t => t.Icon(IconKind.Inbox).Badge("12").Closable().Content(
                        View.Label("Inbox messages").Padding(12).Build()))
                    .Tab("Drafts", t => t.Icon(IconKind.File).Closable().Content(
                        View.Label("Drafts").Padding(12).Build()))
                    .Tab("Spam", t => t.Icon(IconKind.AlertCircle).Enabled(false).Content(
                        View.Label("Spam (disabled)").Padding(12).Build()))
                    .Height(250),

                View.Divider(),

                // Menu
                View.Label("Menu").FontSize(FontSize.Lg).Bold(),
                View.Label("Application menu bar with nested items.").Muted(),
                View.Menu(
                    new MenuItem
                    {
                        Text = "File",
                        Icon = IconKind.File,
                        Children =
                        {
                            new MenuItem { Text = "New", Icon = IconKind.FilePlus, ShortcutText = "Ctrl+N" },
                            new MenuItem { Text = "Open", Icon = IconKind.FolderOpen, ShortcutText = "Ctrl+O" },
                            new MenuItem { Text = "Save", Icon = IconKind.Save, ShortcutText = "Ctrl+S" },
                            MenuItem.Separator(),
                            new MenuItem { Text = "Exit", Icon = IconKind.LogOut },
                        },
                    },
                    new MenuItem
                    {
                        Text = "Edit",
                        Icon = IconKind.Pencil,
                        Children =
                        {
                            new MenuItem { Text = "Undo", Icon = IconKind.Undo, ShortcutText = "Ctrl+Z" },
                            new MenuItem { Text = "Redo", Icon = IconKind.Redo, ShortcutText = "Ctrl+Y" },
                            MenuItem.Separator(),
                            new MenuItem { Text = "Cut", Icon = IconKind.Scissors, ShortcutText = "Ctrl+X" },
                            new MenuItem { Text = "Copy", Icon = IconKind.Copy, ShortcutText = "Ctrl+C" },
                            new MenuItem { Text = "Paste", Icon = IconKind.ClipboardPaste, ShortcutText = "Ctrl+V" },
                        },
                    },
                    new MenuItem
                    {
                        Text = "View",
                        Icon = IconKind.Eye,
                        Children =
                        {
                            new MenuItem { Text = "Zoom In", Icon = IconKind.ZoomIn, ShortcutText = "Ctrl++" },
                            new MenuItem { Text = "Zoom Out", Icon = IconKind.ZoomOut, ShortcutText = "Ctrl+-" },
                            MenuItem.Separator(),
                            new MenuItem { Text = "Full Screen", Icon = IconKind.Maximize, ShortcutText = "F11" },
                        },
                    }
                ),

                View.Divider(),

                // ToolBar
                View.Label("ToolBar").FontSize(FontSize.Lg).Bold(),
                View.Label("Quick-access button strip for common actions.").Muted(),
                View.ToolBar(
                    View.Icon(IconKind.FilePlus).Size(16),
                    View.Icon(IconKind.FolderOpen).Size(16),
                    View.Icon(IconKind.Save).Size(16),
                    View.Divider(Orientation.Vertical),
                    View.Icon(IconKind.Scissors).Size(16),
                    View.Icon(IconKind.Copy).Size(16),
                    View.Icon(IconKind.ClipboardPaste).Size(16),
                    View.Divider(Orientation.Vertical),
                    View.Icon(IconKind.Undo).Size(16),
                    View.Icon(IconKind.Redo).Size(16)
                ),

                View.Divider(),

                // StatusBar
                View.Label("StatusBar").FontSize(FontSize.Lg).Bold(),
                View.Label("Application status strip at the bottom of a window.").Muted(),
                View.StatusBar(
                    View.Label("Ready").FontSize(FontSize.Sm),
                    View.Divider(Orientation.Vertical),
                    View.Label("Line 42, Col 18").FontSize(FontSize.Sm).Muted(),
                    View.Divider(Orientation.Vertical),
                    View.Label("UTF-8").FontSize(FontSize.Sm).Muted(),
                    View.Divider(Orientation.Vertical),
                    View.ProgressBar().Value(72).Width(100).Height(12)
                ),

                View.Divider(),

                // Pagination
                View.Label("Pagination").FontSize(FontSize.Lg).Bold(),
                View.Label("Navigate through pages of data.").Muted(),

                View.Label("Default").FontSize(FontSize.Sm).Bold(),
                View.Pagination()
                    .TotalPages(20)
                    .CurrentPage(1),

                View.Label("Outlined").FontSize(FontSize.Sm).Bold(),
                View.Pagination()
                    .TotalPages(20)
                    .CurrentPage(5)
                    .Outlined(),

                View.Label("Filled").FontSize(FontSize.Sm).Bold(),
                View.Pagination()
                    .TotalPages(20)
                    .CurrentPage(10)
                    .Filled(),

                View.Label("With first/last buttons").FontSize(FontSize.Sm).Bold(),
                View.Pagination()
                    .TotalPages(20)
                    .CurrentPage(8)
                    .Outlined()
                    .FirstLast(),

                View.Label("Size variants").FontSize(FontSize.Sm).Bold(),
                View.Stack(Orientation.Vertical, 8,
                    View.Pagination().TotalPages(10).CurrentPage(3).Size(FontSize.Sm).Filled(),
                    View.Pagination().TotalPages(10).CurrentPage(3).Filled(),
                    View.Pagination().TotalPages(10).CurrentPage(3).Size(FontSize.Lg).Filled()
                ),

                View.Label("Fewer pages (no ellipsis)").FontSize(FontSize.Sm).Bold(),
                View.Pagination()
                    .TotalPages(5)
                    .CurrentPage(3)
                    .Outlined(),

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
