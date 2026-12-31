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
            "AppBar",
            IconKind.PanelTop,
            () =>
                Page(
                    "AppBar",
                    "In-content header bar: leading slot, title/subtitle, optional center, and trailing slot.",
                    BuildAppBar()
                )
        );
        yield return new Entry(
            "Pagination",
            IconKind.ChartBar,
            () => Page("Pagination", "Page-number control.", BuildPagination())
        );
        yield return new Entry(
            "Breadcrumb",
            IconKind.ChevronRight,
            () =>
                Page(
                    "Breadcrumb",
                    "A trail of clickable ancestors; the middle collapses into a menu when space runs out.",
                    BuildBreadcrumb()
                )
        );
    }

    private static Control BuildSidebar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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

    private static TabControl MakeBusyTabs()
    {
        // Two by two pixels, premultiplied blue, green, red and alpha.
        byte[] pixels = [235, 99, 37, 255, 36, 191, 251, 255, 74, 163, 22, 255, 235, 99, 37, 255];
        var tabs = new TabControl { Width = 520, Height = 120 };
        tabs.AddTab(new TabItem { Header = "Loading", IsBusy = true });
        tabs.AddTab(new TabItem { Header = "Site", CustomIcon = MenuImage.FromPixels(pixels, 2, 2) });
        return tabs;
    }

    private static Control BuildTabs()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Trimmed titles and a dot badge",
                """
                var tabs = new TabControl { Width = 520, Height = 120, MaxTabWidth = 200 };
                tabs.AddTab(new TabItem { Header = "a-very-long-document-name-from-a-camera-export.dfp" });
                tabs.AddTab(new TabItem { Header = "Unsaved", Badge = "●", BadgeStyle = TabBadgeStyle.Dot });
                tabs.AddTab(new TabItem { Header = "Inbox", Badge = "3" });
                """,
                MakeTrimAndDotTabs()
            )
        );

        stack.Add(
            Section(
                "Flat strip: fill with a minimum, overflow menu, close glyph on the active or hovered tab",
                """
                var tabs = new TabControl
                {
                    Variant = TabVariant.Flat,
                    Sizing = TabSizing.Fill,
                    OverflowMode = TabOverflowMode.Menu,
                    FillStopsAtMinimum = true,
                    MinTabWidth = 120,
                    CompactHeader = true,
                    TabHeight = ThemeManager.Current.Cell,
                    CloseGlyph = CloseGlyphVisibility.ActiveOrHovered,
                };
                """,
                MakeFlatTabs()
            )
        );

        stack.Add(
            Section(
                "Busy tab and a picture of its own",
                """
                var tabs = new TabControl { Width = 520, Height = 120 };
                tabs.AddTab(new TabItem { Header = "Loading", IsBusy = true });
                tabs.AddTab(new TabItem { Header = "Site", CustomIcon = MenuImage.FromPixels(pixels, 2, 2) });
                // Later: tab.IsBusy = false; tabs.RefreshTab(tab);
                """,
                MakeBusyTabs()
            )
        );

        var contextTabs = MakePosVar(TabPosition.Top, TabVariant.Elevated);
        contextTabs.TabContextMenu = tab =>
        {
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Text = tab.Header, IsEnabled = false });
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Select",
                    Command = new Darkraise.Mvvm.RelayCommand(() =>
                        contextTabs.ActiveTabIndex = contextTabs.Tabs.ToList().IndexOf(tab)
                    ),
                }
            );
            return menu;
        };
        stack.Add(
            Section(
                "Tab context menu",
                """
                tabs.TabContextMenu = tab =>
                {
                    var menu = new ContextMenu();
                    menu.Items.Add(new MenuItem { Text = tab.Header });
                    return menu;
                };
                """,
                contextTabs
            )
        );

        // Every position x variant combination.
        foreach (var position in new[] { TabPosition.Top, TabPosition.Left })
        {
            foreach (var variant in new[] { TabVariant.Elevated, TabVariant.Underline, TabVariant.Segmented })
            {
                stack.Add(
                    Section(
                        $"{position} position - {variant} variant",
                        PosVarSnippet(position, variant),
                        MakePosVar(position, variant)
                    )
                );
            }
        }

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
                "Closable tabs (Left position)",
                """
                var tabs = new TabControl
                {
                    Width = 520,
                    Height = 200,
                    Position = TabPosition.Left,
                    Variant = TabVariant.Elevated,
                };
                tabs.AddTab(new TabItem
                {
                    Header = "main.cs",
                    IsClosable = true,
                    Content = new Label { Text = "Editing main.cs" },
                });
                // ... more closable tabs
                """,
                MakeClosableTabs(TabPosition.Left)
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

    private static TabControl MakePosVar(TabPosition position, TabVariant variant)
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Position = position,
            Variant = variant,
        };
        tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
        tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
        tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
        return tabs;
    }

    private static string PosVarSnippet(TabPosition position, TabVariant variant) =>
        "var tabs = new TabControl\n"
        + "{\n"
        + "    Width = 520,\n"
        + "    Height = 200,\n"
        + $"    Position = TabPosition.{position},\n"
        + $"    Variant = TabVariant.{variant},\n"
        + "};\n"
        + "tabs.AddTab(new TabItem(\"Overview\", new Label { Text = \"Overview content\" }));\n"
        + "tabs.AddTab(new TabItem(\"Details\",  new Label { Text = \"Details content\" }));\n"
        + "tabs.AddTab(new TabItem(\"Activity\", new Label { Text = \"Activity content\" }));";

    private static Control MakeTabHeightTabs()
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Md };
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

    private static TabControl MakeFlatTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 120,
            Variant = TabVariant.Flat,
            Sizing = TabSizing.Fill,
            OverflowMode = TabOverflowMode.Menu,
            FillStopsAtMinimum = true,
            MinTabWidth = 120,
            CompactHeader = true,
            TabHeight = ThemeManager.Current.Cell,
            CloseGlyph = CloseGlyphVisibility.ActiveOrHovered,
        };
        string[] names =
        [
            "darkraise",
            "sourced",
            "letta",
            "n8n",
            "notes",
            "dotfiles",
            "website",
            "infra",
            "mobile",
            "tools",
            "docs",
            "sandbox",
        ];
        foreach (var name in names)
        {
            tabs.AddTab(
                new TabItem
                {
                    Header = name,
                    IsClosable = true,
                    Content = new Label { Text = $"The {name} repository." },
                }
            );
        }
        return tabs;
    }

    private static TabControl MakeTrimAndDotTabs()
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 120,
            MaxTabWidth = 200,
        };
        tabs.AddTab(
            new TabItem
            {
                Header = "a-very-long-document-name-from-a-camera-export.dfp",
                Content = new Label { Text = "The title ends in an ellipsis." },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Unsaved",
                Badge = "●",
                BadgeStyle = TabBadgeStyle.Dot,
                Content = new Label { Text = "A dot badge marks unsaved work." },
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = "Inbox",
                Badge = "3",
                Content = new Label { Text = "A pill badge is unchanged." },
            }
        );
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

    private static TabControl MakeClosableTabs(TabPosition position = TabPosition.Top)
    {
        var tabs = new TabControl
        {
            Width = 520,
            Height = 200,
            Position = position,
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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Buttons",
                """
                var tb = new ToolBar { Width = 520 };
                tb.AddButton("New");
                tb.AddButton("Open");
                tb.AddButton("Save", IconKind.Save, onClick: SaveDoc);
                """,
                MakeButtonToolBar()
            )
        );
        stack.Add(
            Section(
                "Icon buttons",
                """
                // Real clickable Ghost icon buttons (AddIconButton returns the Button to wire events).
                tb.AddIconButton(IconKind.Bold);
                tb.AddIconButton(IconKind.Italic);
                tb.AddIconButton(IconKind.Underline);
                """,
                MakeIconToolBar()
            )
        );
        stack.Add(
            Section(
                "Grouped with separators",
                """
                // First-class separators (no hand-built vertical Dividers):
                tb.AddIconButton(IconKind.Plus);
                tb.AddIconButton(IconKind.Pencil);
                tb.AddSeparator();
                tb.AddIconButton(IconKind.Save);
                tb.AddSeparator();
                tb.AddIconButton(IconKind.Trash);
                """,
                MakeSeparatorToolBar()
            )
        );
        stack.Add(
            Section(
                "Toggles + toggle group",
                """
                tb.AddToggle(IconKind.Bold);
                tb.AddToggle(IconKind.Italic, isOn: true);
                tb.AddToggle(IconKind.Underline);
                tb.AddSeparator();
                tb.AddToggleGroup("Left", "Center", "Right").SelectedIndex = 0;
                """,
                MakeToggleToolBar()
            )
        );
        stack.Add(
            Section(
                "Spacer (push to the end)",
                """
                tb.AddButton("File");
                tb.AddButton("Edit");
                tb.AddSpacer();                       // flexible — pushes the rest to the far end
                tb.AddIconButton(IconKind.Settings);
                """,
                MakeSpacerToolBar()
            )
        );
        stack.Add(
            Section(
                "Vertical",
                """
                var tb = new ToolBar { Orientation = Orientation.Vertical, Height = 200 };
                tb.AddIconButton(IconKind.Bold);
                tb.AddSeparator();   // horizontal separator in a vertical bar
                tb.AddIconButton(IconKind.Italic);
                """,
                MakeVerticalToolBar()
            )
        );
        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 520 };
                var tb = new ToolBar();
                tb.AddButton("Bold");
                tb.AddButton("Italic");
                tb.AddSeparator();
                tb.AddButton("Link");
                card.Add(tb);
                """,
                MakeToolBarInContext()
            )
        );
        stack.Add(
            Section(
                "Variants: Default, Flat, Elevated",
                """
                var flat = new ToolBar { Width = 520, Variant = ToolBarVariant.Flat };
                var elevated = new ToolBar { Width = 520, Variant = ToolBarVariant.Elevated };
                """,
                MakeVariantShowcase()
            )
        );
        stack.Add(
            Section(
                "Ide variant — a Visual Studio-style toolbar",
                """
                var tb = new ToolBar { Width = 520, Variant = ToolBarVariant.Ide };
                tb.AddIconButton(IconKind.FilePlus);
                tb.AddIconButton(IconKind.Save);
                tb.AddSeparator();
                tb.AddIconButton(IconKind.Undo2);
                tb.AddIconButton(IconKind.Redo2);
                tb.AddSeparator();
                tb.AddToggleGroup("Debug", "Release").SelectedIndex = 0;
                """,
                MakeIdeToolBar()
            )
        );

        return stack;
    }

    private static ToolBar MakeButtonToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.AddButton("New");
        tb.AddButton("Open");
        tb.AddButton("Save", IconKind.Save);
        return tb;
    }

    private static ToolBar MakeIconToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.AddIconButton(IconKind.Bold);
        tb.AddIconButton(IconKind.Italic);
        tb.AddIconButton(IconKind.Underline);
        tb.AddIconButton(IconKind.Copy);
        tb.AddIconButton(IconKind.Scissors);
        return tb;
    }

    private static ToolBar MakeSeparatorToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.AddIconButton(IconKind.Plus);
        tb.AddIconButton(IconKind.Pencil);
        tb.AddSeparator();
        tb.AddIconButton(IconKind.Save);
        tb.AddIconButton(IconKind.Copy);
        tb.AddSeparator();
        tb.AddIconButton(IconKind.Trash);
        return tb;
    }

    private static ToolBar MakeToggleToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.AddToggle(IconKind.Bold);
        tb.AddToggle(IconKind.Italic, isOn: true);
        tb.AddToggle(IconKind.Underline);
        tb.AddSeparator();
        tb.AddToggleGroup("Left", "Center", "Right").SelectedIndex = 0;
        return tb;
    }

    private static ToolBar MakeSpacerToolBar()
    {
        var tb = new ToolBar { Width = 520 };
        tb.AddButton("File");
        tb.AddButton("Edit");
        tb.AddButton("View");
        tb.AddSpacer();
        tb.AddIconButton(IconKind.Settings);
        return tb;
    }

    private static ToolBar MakeVerticalToolBar()
    {
        var tb = new ToolBar { Orientation = Orientation.Vertical, Height = 200 };
        tb.AddIconButton(IconKind.Bold);
        tb.AddIconButton(IconKind.Italic);
        tb.AddSeparator();
        tb.AddIconButton(IconKind.Save);
        tb.AddIconButton(IconKind.Trash);
        return tb;
    }

    private static Control MakeToolBarInContext()
    {
        var card = new Card { Width = 520 };
        var tb = new ToolBar();
        tb.AddButton("Bold");
        tb.AddButton("Italic");
        tb.AddSeparator();
        tb.AddButton("Link");
        card.Add(tb);
        card.Add(new Label { Text = "Document body goes here.", TextColor = ThemeColor.Muted });
        return card;
    }

    private static Control MakeVariantShowcase()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };

        var flat = new ToolBar { Width = 520, Variant = ToolBarVariant.Flat };
        flat.AddIconButton(IconKind.Bold);
        flat.AddIconButton(IconKind.Italic);
        flat.AddIconButton(IconKind.Underline);
        stack.Add(flat);

        var elevated = new ToolBar { Width = 520, Variant = ToolBarVariant.Elevated };
        elevated.AddIconButton(IconKind.Bold);
        elevated.AddIconButton(IconKind.Italic);
        elevated.AddIconButton(IconKind.Underline);
        stack.Add(elevated);

        return stack;
    }

    private static ToolBar MakeIdeToolBar()
    {
        var tb = new ToolBar { Width = 520, Variant = ToolBarVariant.Ide };
        tb.AddIconButton(IconKind.FilePlus);
        tb.AddIconButton(IconKind.Save);
        tb.AddSeparator();
        tb.AddIconButton(IconKind.Undo2);
        tb.AddIconButton(IconKind.Redo2);
        tb.AddSeparator();
        tb.AddToggleGroup("Debug", "Release").SelectedIndex = 0;
        return tb;
    }

    private static Control BuildAppBar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Leading icon, title + subtitle, trailing actions",
                """
                var bar = new AppBar
                {
                    Width = 520,
                    Title = "Dashboard",
                    Subtitle = "Acme workspace",
                };
                bar.Leading = new Icon { Kind = IconKind.LayoutDashboard, Color = ThemeColor.Primary };

                var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
                actions.Add(new Button { Variant = ButtonVariant.Ghost, Icon = IconKind.Bell });
                actions.Add(new Button { Variant = ButtonVariant.Ghost, Icon = IconKind.Settings });
                bar.Trailing = actions;
                """,
                MakeAppBar()
            )
        );

        return stack;
    }

    private static AppBar MakeAppBar()
    {
        var bar = new AppBar
        {
            Width = 520,
            Title = "Dashboard",
            Subtitle = "Acme workspace",
        };
        bar.Leading = new Icon { Kind = IconKind.LayoutDashboard, Color = ThemeColor.Primary };

        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        actions.Add(new Button { Variant = ButtonVariant.Ghost, Icon = IconKind.Bell });
        actions.Add(new Button { Variant = ButtonVariant.Ghost, Icon = IconKind.Settings });
        bar.Trailing = actions;
        return bar;
    }

    private static Control BuildPagination()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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

    private static Control BuildBreadcrumb()
    {
        var clicked = new Label { Text = "Click a segment", TextColor = ThemeColor.Muted };
        var trail = new Breadcrumb
        {
            Items =
            [
                new BreadcrumbItem("Home", IconKind.House),
                new BreadcrumbItem("Projects"),
                new BreadcrumbItem("Darkraise"),
                new BreadcrumbItem("Controls"),
            ],
        };
        trail.ItemClicked += item => clicked.Text = $"Clicked: {item.Label}";
        var basic = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        basic.Add(trail);
        basic.Add(clicked);

        var overflowChosen = new Label { Text = "Choose a level from the … menu", TextColor = ThemeColor.Muted };
        var overflow = new Breadcrumb
        {
            Width = 280,
            Items = [.. Enumerable.Range(1, 8).Select(i => new BreadcrumbItem($"Level {i}"))],
        };
        overflow.ItemClicked += item => overflowChosen.Text = $"Clicked: {item.Label}";

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Trail with a root icon",
                """
                var trail = new Breadcrumb { Items = [new("Home", IconKind.House), new("Projects"), new("Darkraise"), new("Controls")] };
                trail.ItemClicked += item => Navigate(item);
                """,
                basic
            )
        );
        stack.Add(
            Section(
                "Collapsed into a menu when narrow",
                """
                var trail = new Breadcrumb { Items = eightLevels, Width = 280 };
                trail.ItemClicked += item => Navigate(item);
                """,
                overflow,
                overflowChosen
            )
        );
        stack.Add(
            Section(
                "Long labels are middle-truncated",
                """
                new Breadcrumb { Items = [new("Reports"), new("Quarterly revenue summary for the northern region"), new("Q3")] }
                """,
                new Breadcrumb
                {
                    Items =
                    [
                        new BreadcrumbItem("Reports"),
                        new BreadcrumbItem("Quarterly revenue summary for the northern region"),
                        new BreadcrumbItem("Q3"),
                    ],
                }
            )
        );
        stack.Add(
            Section(
                "Small",
                """
                new Breadcrumb { Size = BreadcrumbSize.Sm, Items = … }
                """,
                new Breadcrumb { Size = BreadcrumbSize.Sm, Items = [new BreadcrumbItem("Jobs"), new BreadcrumbItem("Overview")] }
            )
        );
        return stack;
    }
}
