namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class NavigationDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Sidebar",
            IconKind.PanelLeft,
            () => Page("Sidebar", "Collapsible vertical navigation rail with labelled sections.", BuildSidebar())
        );
        yield return new Entry("TabControl", IconKind.Layers, () => Page("TabControl", "Tabbed page navigation.", BuildTabs()));
        yield return new Entry("ToolBar", IconKind.Wrench, () => Page("ToolBar", "Horizontal action toolbar.", BuildToolBar()));
        yield return new Entry(
            "Pagination",
            IconKind.ChartBar,
            () => Page("Pagination", "Page-number control.", BuildPagination())
        );
    }

    private static Control BuildSidebar()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Expanded with two sections and an active item",
                """
                var sidebar = new Sidebar
                {
                    ExpandedWidth = 240,
                    Height = 360,
                };

                var main = sidebar.AddSection("Main");
                main.AddItem(IconKind.LayoutDashboard, "Dashboard").IsActive = true;
                main.AddItem(IconKind.FileText, "Documents");

                var account = sidebar.AddSection("Account");
                account.AddItem(IconKind.User, "Profile");
                account.AddItem(IconKind.Settings, "Settings");

                sidebar.Footer = new Button
                {
                    Text = "Sign out",
                    Variant = ButtonVariant.Ghost,
                };
                """,
                MakeSidebar(collapsed: false, withFooter: true)
            )
        );
        stack.Add(
            Section(
                "Collapsed (icons only)",
                """
                var sidebar = new Sidebar
                {
                    ExpandedWidth = 240,
                    Height = 360,
                };
                var main = sidebar.AddSection("Main");
                main.AddItem(IconKind.LayoutDashboard, "Dashboard").IsActive = true;
                main.AddItem(IconKind.FileText, "Documents");
                sidebar.IsCollapsed = true;
                """,
                MakeSidebar(collapsed: true, withFooter: false)
            )
        );
        stack.Add(
            Section(
                "Custom header content (left of the toggle)",
                """
                // Any control sits in the header, to the left of the collapse toggle.
                var brand = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
                brand.Add(new Icon { Kind = IconKind.Sparkles, Color = ThemeColor.Primary });
                brand.Add(new Label { Text = "Acme Inc", FontWeight = 700 });
                sidebar.Header = brand;
                """,
                MakeSidebar(collapsed: false, withFooter: false, withHeader: true)
            )
        );
        stack.Add(
            Section(
                "Header hides when collapsed (toggle only)",
                """
                sidebar.Header = brand;
                sidebar.IsCollapsed = true; // header content hidden; the toggle centers
                """,
                MakeSidebar(collapsed: true, withFooter: false, withHeader: true)
            )
        );
        stack.Add(
            Section(
                "Without the built-in collapse toggle",
                """
                var sidebar = new Sidebar
                {
                    ExpandedWidth = 240,
                    Height = 360,
                    ShowCollapseToggle = false,
                };
                var main = sidebar.AddSection("Main");
                main.AddItem(IconKind.LayoutDashboard, "Dashboard").IsActive = true;
                """,
                MakeSidebar(collapsed: false, withFooter: false, showToggle: false)
            )
        );

        return stack;
    }

    private static Control MakeSidebar(bool collapsed, bool withFooter, bool showToggle = true, bool withHeader = false)
    {
        var sidebar = new Sidebar
        {
            ExpandedWidth = 240,
            Height = 360,
            ShowCollapseToggle = showToggle,
        };

        if (withHeader)
            sidebar.Header = BrandHeader();

        var main = sidebar.AddSection("Main");
        main.AddItem(IconKind.LayoutDashboard, "Dashboard").IsActive = true;
        main.AddItem(IconKind.FileText, "Documents");
        main.AddItem(IconKind.Folder, "Projects");
        main.AddItem(IconKind.Bell, "Notifications");

        var account = sidebar.AddSection("Account");
        account.AddItem(IconKind.User, "Profile");
        account.AddItem(IconKind.Settings, "Settings");

        if (withFooter)
            sidebar.Footer = new Button { Text = "Sign out", Variant = ButtonVariant.Ghost };

        sidebar.IsCollapsed = collapsed;
        return sidebar;
    }

    // A brand row (logo + name) for the sidebar header — sits to the left of the collapse toggle.
    private static Control BrandHeader()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        row.Add(
            new Icon
            {
                Kind = IconKind.Sparkles,
                IconSize = 20,
                Color = ThemeColor.Primary,
            }
        );
        row.Add(new Label { Text = "Acme Inc", FontWeight = 700 });
        return row;
    }

    private static Control BuildTabs()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Variant: Elevated (default)",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Elevated,
                };
                tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
                tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
                tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
                """,
                MakeVariantTabs(TabVariant.Elevated)
            )
        );
        stack.Add(
            Section(
                "Variant: Underline",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Underline,
                };
                tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
                tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
                tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
                """,
                MakeVariantTabs(TabVariant.Underline)
            )
        );
        stack.Add(
            Section(
                "Variant: Segmented",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Segmented,
                };
                tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
                tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
                tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
                """,
                MakeVariantTabs(TabVariant.Segmented)
            )
        );
        stack.Add(
            Section(
                "Position: Left (vertical strip)",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 220,
                    Position = TabPosition.Left,
                    Variant = TabVariant.Underline,
                };
                tabs.AddTab(new TabItem("General", new Label { Text = "General settings" }));
                tabs.AddTab(new TabItem("Security", new Label { Text = "Security settings" }));
                tabs.AddTab(new TabItem("Billing", new Label { Text = "Billing settings" }));
                """,
                MakeLeftTabs()
            )
        );

        stack.Add(
            Section(
                "Custom tab height (clamped so text never clips)",
                """
                var tall = new TabControl { Width = 520, Height = 200, TabHeight = 56 };
                // A tiny TabHeight is floored to fit the label automatically.
                var clamped = new TabControl { Width = 520, Height = 200, TabHeight = 12 };
                """,
                MakeTabHeightTabs()
            )
        );

        stack.Add(
            Section(
                "With icons and badges",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Underline,
                };
                tabs.AddTab(new TabItem
                {
                    Header = "Home",
                    Icon = IconKind.Home,
                    Content = new Label { Text = "Home content" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "Inbox",
                    Icon = IconKind.Bell,
                    Badge = "12",
                    Content = new Label { Text = "Inbox content" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "Search",
                    Icon = IconKind.Search,
                    Content = new Label { Text = "Search content" },
                });
                """,
                MakeIconBadgeTabs()
            )
        );

        stack.Add(
            Section(
                "Closable tabs",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Elevated,
                };
                tabs.AddTab(new TabItem
                {
                    Header = "main.cs",
                    IsClosable = true,
                    Content = new Label { Text = "Editing main.cs" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "utils.cs",
                    IsClosable = true,
                    Content = new Label { Text = "Editing utils.cs" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "readme.md",
                    IsClosable = true,
                    Content = new Label { Text = "Editing readme.md" },
                });
                """,
                MakeClosableTabs()
            )
        );

        stack.Add(
            Section(
                "A disabled tab",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Segmented,
                };
                tabs.AddTab(new TabItem
                {
                    Header = "Enabled",
                    Content = new Label { Text = "This tab is enabled" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "Disabled",
                    IsEnabled = false,
                    Content = new Label { Text = "Cannot select" },
                });
                tabs.AddTab(new TabItem
                {
                    Header = "Also enabled",
                    Content = new Label { Text = "This tab is enabled" },
                });
                """,
                MakeDisabledTabs()
            )
        );

        stack.Add(
            Section(
                "Many tabs (scroll overflow)",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Underline,
                    OverflowMode = TabOverflowMode.Scroll,
                    Sizing = TabSizing.Auto,
                };
                for (int i = 1; i <= 12; i++)
                    tabs.AddTab(
                        new TabItem(
                            $"Section {i}",
                            new Label { Text = $"Content for section {i}" }
                        )
                    );
                """,
                MakeOverflowTabs(TabOverflowMode.Scroll)
            )
        );
        stack.Add(
            Section(
                "Many tabs (menu overflow)",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Variant = TabVariant.Underline,
                    OverflowMode = TabOverflowMode.Menu,
                    Sizing = TabSizing.Auto,
                };
                for (int i = 1; i <= 12; i++)
                    tabs.AddTab(
                        new TabItem(
                            $"Section {i}",
                            new Label { Text = $"Content for section {i}" }
                        )
                    );
                """,
                MakeOverflowTabs(TabOverflowMode.Menu)
            )
        );

        return stack;
    }

    private static TabControl MakeVariantTabs(TabVariant variant)
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Variant = variant,
        };
        tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
        tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
        tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
        return tabs;
    }

    private static TabControl MakeLeftTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 220,
            Position = TabPosition.Left,
            Variant = TabVariant.Underline,
        };
        tabs.AddTab(new TabItem("General", new Label { Text = "General settings" }));
        tabs.AddTab(new TabItem("Security", new Label { Text = "Security settings" }));
        tabs.AddTab(new TabItem("Billing", new Label { Text = "Billing settings" }));
        return tabs;
    }

    private static Control MakeTabHeightTabs()
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Md };
        col.Add(new Label { Text = "TabHeight = 56 (taller rows)", TextColor = ThemeColor.Muted });
        col.Add(MakeHeightTabs(56));
        col.Add(new Label { Text = "TabHeight = 12 (clamped up so the label still fits)", TextColor = ThemeColor.Muted });
        col.Add(MakeHeightTabs(12));
        return col;
    }

    private static TabControl MakeHeightTabs(int height)
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 170,
            Variant = TabVariant.Elevated,
            TabHeight = height,
        };
        tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
        tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
        tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
        return tabs;
    }

    private static TabControl MakeIconBadgeTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Variant = TabVariant.Underline,
        };
        tabs.AddTab(
            new TabItem
            {
                Header = "Home",
                Icon = IconKind.Home,
                Content = new Label { Text = "Home content" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Inbox",
                Icon = IconKind.Bell,
                Badge = "12",
                Content = new Label { Text = "Inbox content" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Search",
                Icon = IconKind.Search,
                Content = new Label { Text = "Search content" },
            }
        );
        return tabs;
    }

    private static TabControl MakeClosableTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Variant = TabVariant.Elevated,
        };
        tabs.AddTab(
            new TabItem
            {
                Header = "main.cs",
                IsClosable = true,
                Content = new Label { Text = "Editing main.cs" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "utils.cs",
                IsClosable = true,
                Content = new Label { Text = "Editing utils.cs" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "readme.md",
                IsClosable = true,
                Content = new Label { Text = "Editing readme.md" },
            }
        );
        return tabs;
    }

    private static TabControl MakeDisabledTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Variant = TabVariant.Segmented,
        };
        tabs.AddTab(
            new TabItem
            {
                Header = "Enabled",
                Content = new Label { Text = "This tab is enabled" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Disabled",
                IsEnabled = false,
                Content = new Label { Text = "Cannot select" },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Also enabled",
                Content = new Label { Text = "This tab is enabled" },
            }
        );
        return tabs;
    }

    private static TabControl MakeOverflowTabs(TabOverflowMode mode)
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Variant = TabVariant.Underline,
            OverflowMode = mode,
            Sizing = TabSizing.Auto,
        };
        for (int i = 1; i <= 12; i++)
            tabs.AddTab(new TabItem($"Section {i}", new Label { Text = $"Content for section {i}" }));
        return tabs;
    }

    private static Control BuildToolBar()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Text actions",
                """
                var tb = new ToolBar { Width = 520 };
                tb.Add(new Button { Text = "New", Variant = ButtonVariant.Outline });
                tb.Add(new Button { Text = "Open", Variant = ButtonVariant.Outline });
                tb.Add(new Button { Text = "Save", Variant = ButtonVariant.Outline });
                """,
                MakeTextToolBar()
            )
        );
        stack.Add(
            Section(
                "Icon buttons",
                """
                var tb = new ToolBar { Width = 520 };
                tb.Add(IconGhostButton(IconKind.Bold));
                tb.Add(IconGhostButton(IconKind.Italic));
                tb.Add(IconGhostButton(IconKind.Underline));
                tb.Add(IconGhostButton(IconKind.Copy));
                tb.Add(IconGhostButton(IconKind.Scissors));
                """,
                MakeIconToolBar()
            )
        );
        stack.Add(
            Section(
                "Grouped with separators",
                """
                var tb = new ToolBar { Width = 520 };
                tb.Add(IconGhostButton(IconKind.Plus));
                tb.Add(IconGhostButton(IconKind.Pencil));
                tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
                tb.Add(IconGhostButton(IconKind.Save));
                tb.Add(IconGhostButton(IconKind.Copy));
                tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
                tb.Add(IconGhostButton(IconKind.Trash));
                """,
                MakeSeparatorToolBar()
            )
        );
        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 520 };

                var tb = new ToolBar();
                tb.Add(new Button { Text = "Bold", Variant = ButtonVariant.Ghost });
                tb.Add(new Button { Text = "Italic", Variant = ButtonVariant.Ghost });
                tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
                tb.Add(new Button { Text = "Link", Variant = ButtonVariant.Ghost });
                card.Add(tb);
                card.Add(new Label
                {
                    Text = "Document body goes here.",
                    TextColor = ThemeColor.Muted,
                });
                """,
                MakeToolBarInContext()
            )
        );

        return stack;
    }

    private static ToolBar MakeTextToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.Add(new Button { Text = "New", Variant = ButtonVariant.Outline });
        tb.Add(new Button { Text = "Open", Variant = ButtonVariant.Outline });
        tb.Add(new Button { Text = "Save", Variant = ButtonVariant.Outline });
        return tb;
    }

    private static ToolBar MakeIconToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.Add(IconGhostButton(IconKind.Bold));
        tb.Add(IconGhostButton(IconKind.Italic));
        tb.Add(IconGhostButton(IconKind.Underline));
        tb.Add(IconGhostButton(IconKind.Copy));
        tb.Add(IconGhostButton(IconKind.Scissors));
        return tb;
    }

    private static ToolBar MakeSeparatorToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.Add(IconGhostButton(IconKind.Plus));
        tb.Add(IconGhostButton(IconKind.Pencil));
        tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
        tb.Add(IconGhostButton(IconKind.Save));
        tb.Add(IconGhostButton(IconKind.Copy));
        tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
        tb.Add(IconGhostButton(IconKind.Trash));
        return tb;
    }

    private static Control MakeToolBarInContext()
    {
        var card = new Card { Width = 520 };

        var tb = new ToolBar();
        tb.Add(new Button { Text = "Bold", Variant = ButtonVariant.Ghost });
        tb.Add(new Button { Text = "Italic", Variant = ButtonVariant.Ghost });
        tb.Add(new Divider { Orientation = Orientation.Vertical, Height = 24 });
        tb.Add(new Button { Text = "Link", Variant = ButtonVariant.Ghost });
        card.Add(tb);
        card.Add(new Label { Text = "Document body goes here.", TextColor = ThemeColor.Muted });

        return card;
    }

    private static Panel IconGhostButton(IconKind kind)
    {
        var host = new Panel
        {
            Width = 36,
            Height = 36,
            Surface = SurfaceLevel.None,
        };
        host.Add(new Icon { Kind = kind, IconSize = 16f });
        return host;
    }

    private static Control BuildPagination()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Variants",
                """
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Default,
                }
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Outlined,
                }
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Filled,
                }
                """,
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Default,
                },
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Outlined,
                },
                new Pagination
                {
                    TotalPages = 8,
                    CurrentPage = 3,
                    Variant = PaginationVariant.Filled,
                }
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new Pagination { TotalPages = 6, CurrentPage = 2, SizeVariant = FontSize.Sm }
                new Pagination { TotalPages = 6, CurrentPage = 2, SizeVariant = FontSize.Md }
                new Pagination { TotalPages = 6, CurrentPage = 2, SizeVariant = FontSize.Lg }
                """,
                new Pagination
                {
                    TotalPages = 6,
                    CurrentPage = 2,
                    SizeVariant = FontSize.Sm,
                },
                new Pagination
                {
                    TotalPages = 6,
                    CurrentPage = 2,
                    SizeVariant = FontSize.Md,
                },
                new Pagination
                {
                    TotalPages = 6,
                    CurrentPage = 2,
                    SizeVariant = FontSize.Lg,
                }
            )
        );

        stack.Add(
            Section(
                "Page positions",
                """
                new Pagination { TotalPages = 12, CurrentPage = 1 }
                new Pagination { TotalPages = 12, CurrentPage = 6 }
                new Pagination { TotalPages = 12, CurrentPage = 12 }
                """,
                new Pagination { TotalPages = 12, CurrentPage = 1 },
                new Pagination { TotalPages = 12, CurrentPage = 6 },
                new Pagination { TotalPages = 12, CurrentPage = 12 }
            )
        );

        stack.Add(
            Section(
                "With first / last jump buttons",
                """
                new Pagination { TotalPages = 20, CurrentPage = 10, ShowFirstLast = true }
                """,
                new Pagination
                {
                    TotalPages = 20,
                    CurrentPage = 10,
                    ShowFirstLast = true,
                }
            )
        );

        stack.Add(
            Section(
                "Visible page count",
                """
                new Pagination { TotalPages = 30, CurrentPage = 15, VisiblePageCount = 3 }
                new Pagination { TotalPages = 30, CurrentPage = 15, VisiblePageCount = 7 }
                """,
                new Pagination
                {
                    TotalPages = 30,
                    CurrentPage = 15,
                    VisiblePageCount = 3,
                },
                new Pagination
                {
                    TotalPages = 30,
                    CurrentPage = 15,
                    VisiblePageCount = 7,
                }
            )
        );

        stack.Add(
            Section(
                "Few pages (no ellipsis)",
                """
                new Pagination { TotalPages = 3, CurrentPage = 2 }
                """,
                new Pagination { TotalPages = 3, CurrentPage = 2 }
            )
        );

        return stack;
    }
}
