using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class TabsView : ViewBase<TabsViewModel>
{
    private int _docCounter = 1;

    protected override Control BuildView(TabsViewModel vm)
    {
        // Pre-build the dynamic TabControl so the Add/Close buttons can capture it.
        var dynamicTabs = BuildDynamicTabControl();

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 20,
                View.Label("Tabs").FontSize(FontSize.Xl).Bold(),
                View.Label("Every feature of the rebuilt TabControl, one section at a time.").Muted(),

                View.Divider(),

                // ── 1. Variants ──────────────────────────────────────────
                View.Label("Variants").FontSize(FontSize.Lg).Bold(),
                View.Label("Four header visual styles: Elevated (raised cards), Underline (text + rail), Segmented (compact pill group), and Pills (rounded chips).").Muted(),

                View.Label("Elevated (default)").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .Tab("Overview", View.Stack(Orientation.Vertical, 8,
                        View.Label("Overview").Bold(),
                        View.Label("General summary panel with elevated tab headers.").Wrap()
                    ).Padding(12).Build())
                    .Tab("Details", View.Stack(Orientation.Vertical, 8,
                        View.Label("Details").Bold(),
                        View.CheckBox("Show hidden items"),
                        View.CheckBox("Auto-refresh")
                    ).Padding(12).Build())
                    .Tab("Settings", View.Card(
                        View.Stack(Orientation.Vertical, 8,
                            View.Label("Preferences").Bold(),
                            View.Label("Settings content inside a Card.").Muted()
                        ).Build()
                    ).Padding(12).Build())
                    .Height(200),

                View.Label("Underline").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Underline)
                    .Tab("Profile", View.Label("Profile information").Padding(12).Build())
                    .Tab("Security", View.Label("Security settings").Padding(12).Build())
                    .Tab("Billing", View.Label("Billing details").Padding(12).Build())
                    .Height(200),

                View.Label("Segmented").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Segmented)
                    .Tab("Day", View.Label("Day view").Padding(12).Build())
                    .Tab("Week", View.Label("Week view").Padding(12).Build())
                    .Tab("Month", View.Label("Month view").Padding(12).Build())
                    .Height(160),

                View.Label("Pills").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Pills)
                    .Tab("All", View.Label("All items").Padding(12).Build())
                    .Tab("Active", View.Label("Active items").Padding(12).Build())
                    .Tab("Archived", View.Label("Archived items").Padding(12).Build())
                    .Height(160),

                View.Divider(),

                // ── 2. Position ──────────────────────────────────────────
                View.Label("Position").FontSize(FontSize.Lg).Bold(),
                View.Label("Tabs can run along the top (default) or the left edge. Decorations like icons and badges render on both axes.").Muted(),

                View.Label("Left position (Elevated)").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Position(TabPosition.Left)
                    .Variant(TabVariant.Elevated)
                    .Tab("Inbox", t => t.Icon(IconKind.Inbox).Badge("12").Content(
                        View.Label("Inbox messages").Padding(12).Build()))
                    .Tab("Sent", t => t.Icon(IconKind.Send).Content(
                        View.Label("Sent mail").Padding(12).Build()))
                    .Tab("Drafts", t => t.Icon(IconKind.FileText).Content(
                        View.Label("Drafts").Padding(12).Build()))
                    .Height(240),

                View.Divider(),

                // ── 3. Icons, badges, closable, disabled ─────────────────
                View.Label("Icons, badges, closable, disabled").FontSize(FontSize.Lg).Bold(),
                View.Label("Each tab can carry an icon, a badge, a close affordance, and can be disabled.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .Tab("Inbox", t => t.Icon(IconKind.Inbox).Badge("12").Closable().Content(
                        View.Label("Inbox — closable with badge").Padding(12).Build()))
                    .Tab("Drafts", t => t.Icon(IconKind.FileText).Closable().Content(
                        View.Label("Drafts — closable").Padding(12).Build()))
                    .Tab("Sent", t => t.Icon(IconKind.Send).Content(
                        View.Label("Sent — not closable").Padding(12).Build()))
                    .Tab("Spam", t => t.Icon(IconKind.AlertCircle).Enabled(false).Content(
                        View.Label("Spam — disabled").Padding(12).Build()))
                    .Height(200),

                View.Divider(),

                // ── 4. HeaderTemplate ────────────────────────────────────
                View.Label("HeaderTemplate").FontSize(FontSize.Lg).Bold(),
                View.Label("Custom header layout — consumers can replace the default text+icon layout.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .Tab(t => t.Header("Starred").HeaderTemplate(_ =>
                        View.Stack(Orientation.Horizontal, 6,
                            View.Icon(IconKind.Star).Size(16),
                            View.Label("Starred").Bold()
                        ).Padding(8, 0).Build()).Content(
                        View.Label("Custom header with icon + bold label").Padding(12).Build()))
                    .Tab("Regular", View.Label("Regular tab header").Padding(12).Build())
                    .Height(180),

                View.Divider(),

                // ── 5. Dynamic add / remove ──────────────────────────────
                View.Label("Dynamic tabs").FontSize(FontSize.Lg).Bold(),
                View.Label("Tabs can be added and removed at runtime. Middle-click a tab to close it.").Muted(),

                View.Stack(Orientation.Horizontal, 8,
                    View.Button("Add tab").OnClick(() =>
                    {
                        var header = $"Doc {_docCounter++}";
                        dynamicTabs.AddTab(new TabItem
                        {
                            Header = header,
                            IsClosable = true,
                            Content = View.Label($"Content for {header}").Padding(12).Build(),
                        });
                    }),
                    View.Button("Close active tab").OnClick(() =>
                    {
                        int active = dynamicTabs.ActiveTabIndex;
                        if (active >= 0)
                            dynamicTabs.RequestCloseTab(active);
                    })
                ),

                dynamicTabs,

                View.Divider(),

                // ── 6. Overflow: Scroll ──────────────────────────────────
                View.Label("Overflow — Scroll").FontSize(FontSize.Lg).Bold(),
                View.Label("Many tabs, narrow strip. Chevrons appear at the ends; the mouse wheel pans the strip.").Muted(),

                BuildOverflowTabs(TabOverflowMode.Scroll, 10).Width(520).Height(200),

                View.Divider(),

                // ── 7. Overflow: Menu ────────────────────────────────────
                View.Label("Overflow — Menu").FontSize(FontSize.Lg).Bold(),
                View.Label("A trailing chevron opens a popup menu listing the hidden tabs.").Muted(),

                BuildOverflowTabs(TabOverflowMode.Menu, 10).Width(520).Height(200),

                View.Divider(),

                // ── 8. Segmented wrap ────────────────────────────────────
                View.Label("Segmented multi-row wrap").FontSize(FontSize.Lg).Bold(),
                View.Label("Segmented variant forces Fill sizing — when the pills do not fit, the group wraps onto multiple rows and the strip grows.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Segmented)
                    .Tab("Overview", View.Label("Overview").Padding(12).Build())
                    .Tab("Analytics", View.Label("Analytics").Padding(12).Build())
                    .Tab("Reports", View.Label("Reports").Padding(12).Build())
                    .Tab("Alerts", View.Label("Alerts").Padding(12).Build())
                    .Tab("Settings", View.Label("Settings").Padding(12).Build())
                    .Tab("About", View.Label("About").Padding(12).Build())
                    .Width(360).Height(220),

                View.Divider(),

                // ── 9. Keyboard activation modes ─────────────────────────
                View.Label("Keyboard activation modes").FontSize(FontSize.Lg).Bold(),
                View.Label("Click a tab to focus the control, then use arrow keys. Automatic switches on arrow press; Manual moves the focus ring and commits on Enter or Space.").Muted(),

                View.Label("Automatic (default)").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Underline)
                    .ActivationMode(TabActivationMode.Automatic)
                    .Tab("Alpha", View.Label("Alpha").Padding(12).Build())
                    .Tab("Beta", View.Label("Beta").Padding(12).Build())
                    .Tab("Gamma", View.Label("Gamma").Padding(12).Build())
                    .Height(180),

                View.Label("Manual").FontSize(FontSize.Sm).Muted(),
                View.TabControl()
                    .Variant(TabVariant.Underline)
                    .ActivationMode(TabActivationMode.Manual)
                    .Tab("Alpha", View.Label("Alpha").Padding(12).Build())
                    .Tab("Beta", View.Label("Beta").Padding(12).Build())
                    .Tab("Gamma", View.Label("Gamma").Padding(12).Build())
                    .Height(180),

                View.Divider(),

                // ── 10. Drag reorder enabled ─────────────────────────────
                View.Label("Drag to reorder").FontSize(FontSize.Lg).Bold(),
                View.Label("Drag any tab to a new slot; the rest slide out of the way.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .CanReorderTabs(true)
                    .Tab("One", View.Label("One").Padding(12).Build())
                    .Tab("Two", View.Label("Two").Padding(12).Build())
                    .Tab("Three", View.Label("Three").Padding(12).Build())
                    .Tab("Four", View.Label("Four").Padding(12).Build())
                    .Height(180),

                View.Divider(),

                // ── 11. Drag reorder disabled ────────────────────────────
                View.Label("Reordering disabled").FontSize(FontSize.Lg).Bold(),
                View.Label("CanReorderTabs = false — dragging a tab does nothing.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Elevated)
                    .CanReorderTabs(false)
                    .Tab("One", View.Label("One").Padding(12).Build())
                    .Tab("Two", View.Label("Two").Padding(12).Build())
                    .Tab("Three", View.Label("Three").Padding(12).Build())
                    .Tab("Four", View.Label("Four").Padding(12).Build())
                    .Height(180),

                View.Divider(),

                // ── 12. Content animation ────────────────────────────────
                View.Label("Content animation").FontSize(FontSize.Lg).Bold(),
                View.Label("When the active tab changes, the old panel fades out while the new one fades in. None disables the cross-dissolve entirely.").Muted(),

                View.Label("None").FontSize(FontSize.Sm).Muted(),
                BuildColoredTabs()
                    .ContentAnimation(TabContentAnimation.None)
                    .Height(180),

                View.Label("Fade (300 ms)").FontSize(FontSize.Sm).Muted(),
                BuildColoredTabs()
                    .ContentAnimation(TabContentAnimation.Fade, TimeSpan.FromMilliseconds(300))
                    .Height(180),

                View.Label("Slow fade (800 ms)").FontSize(FontSize.Sm).Muted(),
                BuildColoredTabs()
                    .ContentAnimation(TabContentAnimation.Fade, TimeSpan.FromMilliseconds(800))
                    .Height(180),

                View.Label("Slide (300 ms)").FontSize(FontSize.Sm).Muted(),
                BuildColoredTabs()
                    .ContentAnimation(TabContentAnimation.SlideHorizontal, TimeSpan.FromMilliseconds(300))
                    .Height(180),

                View.Divider(),

                // ── 13. Locked tabs ──────────────────────────────────────
                View.Label("Locked tabs").FontSize(FontSize.Lg).Bold(),
                View.Label("All mutation capabilities disabled: no add, no remove, no reorder.").Muted(),

                View.TabControl()
                    .Variant(TabVariant.Pills)
                    .CanAddTabs(false)
                    .CanRemoveTabs(false)
                    .CanReorderTabs(false)
                    .Tab("Read", View.Label("Read-only").Padding(12).Build())
                    .Tab("Only", View.Label("No changes allowed").Padding(12).Build())
                    .Tab("Tabs", View.Label("Fully locked").Padding(12).Build())
                    .Height(160),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private TabControl BuildDynamicTabControl()
    {
        var tc = new TabControl
        {
            Variant = TabVariant.Elevated,
            CloseOnMiddleClick = true,
            Height = 220,
        };

        for (int i = 1; i <= 2; i++)
        {
            int captured = i;
            tc.AddTab(new TabItem
            {
                Header = $"Doc {_docCounter++}",
                IsClosable = true,
                Content = View.Label($"Initial document {captured}").Padding(12).Build(),
            });
        }

        return tc;
    }

    private static TabControlBuilder BuildOverflowTabs(TabOverflowMode mode, int count)
    {
        var b = View.TabControl()
            .Variant(TabVariant.Elevated)
            .OverflowMode(mode);

        for (int i = 1; i <= count; i++)
        {
            int captured = i;
            b = b.Tab($"Section {captured}",
                View.Label($"Content for section {captured}").Padding(12).Build());
        }

        return b;
    }

    private static TabControlBuilder BuildColoredTabs()
    {
        return View.TabControl()
            .Variant(TabVariant.Underline)
            .Tab("Red", View.Panel().Background(Color.FromArgb(220, 70, 70)).Build())
            .Tab("Green", View.Panel().Background(Color.FromArgb(70, 180, 90)).Build())
            .Tab("Blue", View.Panel().Background(Color.FromArgb(70, 110, 220)).Build());
    }
}
