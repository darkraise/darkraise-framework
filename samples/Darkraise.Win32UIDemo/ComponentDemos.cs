namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Per-component demo registry. Each entry maps a component name to its
/// sidebar icon + content factory. Keeping demos as lambdas inside a
/// single list avoids the method-shadows-type name collision that would
/// arise from one method per component.
/// </summary>
internal static class ComponentDemos
{
    public sealed record Entry(string Name, IconKind Icon, System.Func<Control> Build);

    private static Control Page(string title, string description, params Control[] body)
    {
        // Stack + Box + Inline use the framework default spacing tokens
        // (Tokens.StackGap / ContainerPadding) for consistent page padding and gap.
        var content = new LPC.Stack { Gap = LPC.StackGap.Density };
        content.Add(
            new Label
            {
                Text = title,
                FontSizeKind = FontSize.Xl,
                FontWeight = 700,
            }
        );
        content.Add(
            new Label
            {
                Text = description,
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        content.Add(new Divider());
        var bodyStack = new LPC.Stack { Gap = LPC.StackGap.Density };
        foreach (var c in body)
            bodyStack.Add(c);
        content.Add(bodyStack);

        var page = new LPC.Box { Spacing = LPC.Box.BoxPadding.Density };
        page.Add(content);

        var sv = new ScrollViewer();
        sv.Add(page);
        return sv;
    }

    private static Control Row(params Control[] items)
    {
        var r = new LPC.Inline { Gap = LPC.StackGap.Density };
        foreach (var c in items)
            r.Add(c);
        return r;
    }

    // A labelled, bordered region panel for the page-layout showcase demos.
    // The border plus a distinct numeric surface tier per slot keeps the
    // structure legible; role surfaces like Base/Sidebar/Header collapse to
    // the page background in dark mode and would otherwise render invisible.
    private static Panel RegionPanel(string label, SurfaceLevel surface, int width = 0)
    {
        var panel = new Panel
        {
            Surface = surface,
            ShowBorder = true,
            Padding = new Padding(12),
        };
        if (width > 0)
            panel.Width = width;
        panel.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return panel;
    }

    public static readonly List<Entry> All = new()
    {
        new(
            "Theme",
            IconKind.Palette,
            () =>
                Page(
                    "Theme",
                    "Live theme axis controls (Mode, Preset, Background, Accent, Radius).",
                    new ThemeSettings { Width = 420 }
                )
        ),
        new(
            "Button",
            IconKind.MousePointer,
            () =>
                Page(
                    "Button",
                    "Primary action control with five variants.",
                    Row(
                        new Button { Text = "Primary", Variant = ButtonVariant.Primary },
                        new Button { Text = "Secondary", Variant = ButtonVariant.Secondary },
                        new Button { Text = "Destructive", Variant = ButtonVariant.Destructive },
                        new Button { Text = "Ghost", Variant = ButtonVariant.Ghost },
                        new Button { Text = "Outline", Variant = ButtonVariant.Outline }
                    )
                )
        ),
        new("ButtonGroup", IconKind.AlignJustify, () => Page("ButtonGroup", "Joined row of buttons.", BuildButtonGroup())),
        new(
            "Toggle",
            IconKind.ToggleLeft,
            () =>
                Page(
                    "Toggle",
                    "Button-shaped on/off.",
                    Row(new Toggle { Text = "B" }, new Toggle { Text = "I" }, new Toggle { Text = "U", IsOn = true })
                )
        ),
        new("ToggleGroup", IconKind.ListChecks, () => Page("ToggleGroup", "Row of Toggles.", BuildToggleGroup())),
        new("Switch", IconKind.ToggleRight, () => Page("Switch", "Alias of ToggleSwitch.", new Switch())),
        new("ToggleSwitch", IconKind.ToggleRight, () => Page("ToggleSwitch", "Sliding on/off switch.", new ToggleSwitch())),
        new(
            "RadioButton",
            IconKind.CircleDot,
            () =>
                Page(
                    "RadioButton",
                    "Single radio choice.",
                    new RadioButton { Text = "Option A", IsSelected = true },
                    new RadioButton { Text = "Option B" }
                )
        ),
        new("RadioGroup", IconKind.CircleDot, () => Page("RadioGroup", "Mutually-exclusive options.", BuildRadioGroup())),
        new(
            "Swap",
            IconKind.ArrowLeftRight,
            () =>
                Page(
                    "Swap",
                    "Click to swap content.",
                    new Swap
                    {
                        OnContent = new Label { Text = "Light" },
                        OffContent = new Label { Text = "Dark" },
                        Width = 100,
                        Height = 32,
                    }
                )
        ),
        new(
            "TextBox",
            IconKind.FormInput,
            () => Page("TextBox", "Single-line text input.", new TextBox { Width = 320, Placeholder = "Enter text…" })
        ),
        new(
            "Textarea",
            IconKind.AlignLeft,
            () =>
                Page(
                    "Textarea",
                    "Multi-line text input.",
                    new Textarea
                    {
                        Width = 480,
                        Height = 96,
                        Placeholder = "Type here…",
                    }
                )
        ),
        new(
            "NumberInput",
            IconKind.Hash,
            () =>
                Page(
                    "NumberInput",
                    "Numeric input with step buttons.",
                    new NumberInput
                    {
                        Width = 160,
                        Value = 10,
                        Step1 = 1,
                        Min = 0,
                        Max = 100,
                    }
                )
        ),
        new(
            "PasswordInput",
            IconKind.KeyRound,
            () => Page("PasswordInput", "Masked text input.", new PasswordInput { Width = 280, Placeholder = "••••••••" })
        ),
        new(
            "DateInput",
            IconKind.CalendarDays,
            () => Page("DateInput", "yyyy-MM-dd placeholder.", new DateInput { Width = 160 })
        ),
        new("TimePicker", IconKind.Clock, () => Page("TimePicker", "HH:mm placeholder.", new TimePicker { Width = 100 })),
        new("TagsInput", IconKind.Tag, () => Page("TagsInput", "Comma to add a tag.", new TagsInput { Width = 480 })),
        new(
            "Editable",
            IconKind.Pencil,
            () => Page("Editable", "Click the value to edit.", new Editable { Value = "Click to edit" })
        ),
        new(
            "InputOTP",
            IconKind.KeyboardMusic,
            () => Page("InputOTP", "Six separated character boxes.", new InputOTP { Length = 6 })
        ),
        new(
            "FileUpload",
            IconKind.Upload,
            () => Page("FileUpload", "Dashed drop zone.", new FileUpload { Width = 480, Height = 96 })
        ),
        new(
            "Field",
            IconKind.FormInput,
            () =>
                Page(
                    "Field",
                    "Label + Input + Hint/Error.",
                    new Field
                    {
                        Label = "Email",
                        Hint = "We'll never share it.",
                        Required = true,
                        Input = new TextBox { Placeholder = "you@example.com", Width = 320 },
                    },
                    new Field
                    {
                        Label = "Password",
                        Error = "Must be at least 8 characters.",
                        Input = new PasswordInput { Width = 320 },
                    }
                )
        ),
        new("Fieldset", IconKind.Square, () => Page("Fieldset", "Grouped border with a Legend.", BuildFieldset())),
        new(
            "CheckBox",
            IconKind.CheckSquare,
            () =>
                Page(
                    "CheckBox",
                    "Toggleable checkbox.",
                    new CheckBox { Text = "Accept terms", IsChecked = true },
                    new CheckBox { Text = "Subscribe to newsletter" }
                )
        ),
        new("ComboBox", IconKind.ChevronDown, () => Page("ComboBox", "Single-select dropdown.", BuildComboBox())),
        new("Combobox", IconKind.ChevronDown, () => Page("Combobox", "Alias of ComboBox.", BuildComboBox())),
        new("Select", IconKind.ChevronDown, () => Page("Select", "Alias of ComboBox.", BuildComboBox())),
        new("MultiSelect", IconKind.ListChecks, () => Page("MultiSelect", "Multi-option dropdown.", BuildMultiSelect())),
        new("ListBox", IconKind.List, () => Page("ListBox", "Vertical scrollable list.", BuildListBox())),
        new(
            "Slider",
            IconKind.SlidersHorizontal,
            () =>
                Page(
                    "Slider",
                    "Continuous range input.",
                    new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = 35,
                        Width = 320,
                    }
                )
        ),
        new(
            "SegmentedControl",
            IconKind.Columns3,
            () => Page("SegmentedControl", "Connected pill of options.", BuildSegmented())
        ),
        new("SegmentGroup", IconKind.Columns3, () => Page("SegmentGroup", "Alias for SegmentedControl.", BuildSegmented())),
        new("ColorPicker", IconKind.Palette, () => Page("ColorPicker", "Accent swatch grid.", new ColorPicker { Width = 480 })),
        new(
            "AngleSlider",
            IconKind.Compass,
            () =>
                Page(
                    "AngleSlider",
                    "360-degree angle selector.",
                    new AngleSlider
                    {
                        Width = 100,
                        Height = 100,
                        ValueDegrees = 45,
                    }
                )
        ),
        new("RatingGroup", IconKind.Star, () => Page("RatingGroup", "Five-star rating.", new RatingGroup { Max = 5, Value = 4 })),
        new("CascadeSelect", IconKind.ChevronsRight, () => Page("CascadeSelect", "Multi-level dropdowns.", BuildCascade())),
        new(
            "Badge",
            IconKind.BadgeCheck,
            () =>
                Page(
                    "Badge",
                    "Pill-shaped status indicator.",
                    Row(
                        new Badge { Text = "Default" },
                        new Badge { Text = "Secondary", Variant = Badge.BadgeVariant.Secondary },
                        new Badge { Text = "Destructive", Variant = Badge.BadgeVariant.Destructive },
                        new Badge { Text = "Outline", Variant = Badge.BadgeVariant.Outline }
                    ),
                    Row(
                        new Badge { Text = "red", Variant = Badge.BadgeVariant.Red },
                        new Badge { Text = "amber", Variant = Badge.BadgeVariant.Amber },
                        new Badge { Text = "emerald", Variant = Badge.BadgeVariant.Emerald },
                        new Badge { Text = "sky", Variant = Badge.BadgeVariant.Sky },
                        new Badge { Text = "violet", Variant = Badge.BadgeVariant.Violet }
                    )
                )
        ),
        new(
            "Kbd",
            IconKind.Keyboard,
            () =>
                Page(
                    "Kbd",
                    "Inline keycap label.",
                    Row(
                        new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                        new Kbd { Text = "Shift" },
                        new Kbd { Text = "Enter", Size = Kbd.KbdSize.Lg }
                    )
                )
        ),
        new(
            "Spinner",
            IconKind.LoaderCircle,
            () =>
                Page(
                    "Spinner",
                    "Continuously rotating loading indicator.",
                    Row(
                        new Spinner { Size = Spinner.SpinnerSize.Sm },
                        new Spinner(),
                        new Spinner { Size = Spinner.SpinnerSize.Lg },
                        new Spinner { Variant = Spinner.SpinnerVariant.Primary }
                    )
                )
        ),
        new(
            "Skeleton",
            IconKind.Square,
            () =>
                Page(
                    "Skeleton",
                    "Pulsing placeholder.",
                    new Skeleton { Width = 240, Height = 20 },
                    new Skeleton { Width = 320, Height = 14 },
                    new Skeleton { Width = 280, Height = 14 }
                )
        ),
        new(
            "Stat",
            IconKind.BarChart3,
            () =>
                Page(
                    "Stat",
                    "KPI display.",
                    Row(
                        new Stat
                        {
                            Label = "Revenue",
                            Value = "$48,290",
                            Trend = "+12.5%",
                            TrendIsPositive = true,
                        },
                        new Stat
                        {
                            Label = "Sessions",
                            Value = "12,431",
                            Trend = "-3.1%",
                            TrendIsPositive = false,
                        }
                    )
                )
        ),
        new(
            "Avatar",
            IconKind.User,
            () =>
                Page(
                    "Avatar",
                    "Circular initials.",
                    Row(
                        new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Sm },
                        new Avatar { Initials = "CD" },
                        new Avatar { Initials = "EF", Size = Avatar.AvatarSize.Lg }
                    )
                )
        ),
        new(
            "ProgressBar",
            IconKind.Loader,
            () => Page("ProgressBar", "Determinate progress.", new ProgressBar { Value = 60, Width = 320 })
        ),
        new(
            "Alert",
            IconKind.AlertCircle,
            () =>
                Page(
                    "Alert",
                    "Bordered status box.",
                    new Alert
                    {
                        Title = "Default",
                        Description = "Standard.",
                        Variant = Alert.AlertVariant.Default,
                    },
                    new Alert
                    {
                        Title = "Destructive",
                        Description = "Failed.",
                        Variant = Alert.AlertVariant.Destructive,
                    },
                    new Alert
                    {
                        Title = "Success",
                        Description = "Saved.",
                        Variant = Alert.AlertVariant.Success,
                    },
                    new Alert
                    {
                        Title = "Warning",
                        Description = "Heads up.",
                        Variant = Alert.AlertVariant.Warning,
                    },
                    new Alert
                    {
                        Title = "Info",
                        Description = "FYI.",
                        Variant = Alert.AlertVariant.Info,
                    }
                )
        ),
        new(
            "Banner",
            IconKind.Megaphone,
            () =>
                Page(
                    "Banner",
                    "Full-width tinted row.",
                    new Banner { Text = "System maintenance scheduled.", Variant = Banner.BannerVariant.Info }
                )
        ),
        new(
            "EmptyState",
            IconKind.Inbox,
            () =>
                Page(
                    "EmptyState",
                    "Centered placeholder.",
                    new EmptyState
                    {
                        Title = "No customers yet",
                        Description = "They'll appear here.",
                        Width = 480,
                        Height = 160,
                    }
                )
        ),
        new("Tooltip", IconKind.MessageSquare, () => Page("Tooltip", "Hover the button.", BuildTooltipDemo())),
        new("HoverCard", IconKind.MessageSquare, () => Page("HoverCard", "Hover for rich content.", BuildHoverCardDemo())),
        new("Toast", IconKind.Bell, () => Page("Toast", "Transient status message.", BuildToastDemo())),
        new("Sonner", IconKind.Bell, () => Page("Sonner", "Toast queue manager.", new Sonner { Width = 320, Height = 160 })),
        new("Card", IconKind.Square, () => Page("Card", "Surface container.", BuildCard())),
        new(
            "Collapsible",
            IconKind.ChevronDown,
            () =>
                Page(
                    "Collapsible",
                    "Header click to expand.",
                    new Collapsible
                    {
                        Title = "Click to expand",
                        Content = new Label
                        {
                            Text = "Hidden content.",
                            Wrap = true,
                            Width = 480,
                        },
                        Width = 520,
                        Height = 80,
                        IsOpen = true,
                    }
                )
        ),
        new(
            "Accordion",
            IconKind.ChevronsDownUp,
            () =>
                Page(
                    "Accordion",
                    "Multiple Collapsibles — standalone and nested in a Card.",
                    BuildAccordion(),
                    BuildCardAccordion()
                )
        ),
        new(
            "Steps",
            IconKind.ListOrdered,
            () =>
                Page(
                    "Steps",
                    "Numbered progress.",
                    new Steps
                    {
                        Labels = ["Account", "Profile", "Plan", "Done"],
                        CurrentStep = 1,
                        Width = 540,
                        Height = 60,
                    }
                )
        ),
        new("Frame", IconKind.Frame, () => Page("Frame", "Bordered sunken region.", BuildFrame())),
        new(
            "Resizable",
            IconKind.MoveHorizontal,
            () =>
                Page(
                    "Resizable",
                    "Drag the handle.",
                    new Resizable
                    {
                        Left = new Panel { Surface = SurfaceLevel.Surface1 },
                        Right = new Panel { Surface = SurfaceLevel.Surface2 },
                        Width = 520,
                        Height = 120,
                        LeftFraction = 0.4f,
                    }
                )
        ),
        new("FloatingPanel", IconKind.AppWindow, () => Page("FloatingPanel", "Draggable header.", BuildFloating())),
        new("Carousel", IconKind.Images, () => Page("Carousel", "Single-slide show.", BuildCarousel())),
        new(
            "Divider",
            IconKind.Minus,
            () => Page("Divider", "Separator.", new Label { Text = "Above" }, new Divider(), new Label { Text = "Below" })
        ),
        new(
            "Dialog",
            IconKind.MessageCircle,
            () =>
                Page(
                    "Dialog",
                    "Modal overlay.",
                    BuildModalDemo(
                        "Open Dialog",
                        () =>
                            new Dialog
                            {
                                Title = "Confirm action",
                                Content = new Label
                                {
                                    Text = "Are you sure?",
                                    Wrap = true,
                                    Width = 360,
                                },
                            }
                    )
                )
        ),
        new(
            "AlertDialog",
            IconKind.AlertOctagon,
            () =>
                Page(
                    "AlertDialog",
                    "Destructive-confirmation.",
                    BuildModalDemo(
                        "Open AlertDialog",
                        () =>
                            new AlertDialog
                            {
                                Title = "Delete this item?",
                                Content = new Label
                                {
                                    Text = "Cannot be undone.",
                                    Wrap = true,
                                    Width = 360,
                                },
                            }
                    )
                )
        ),
        new(
            "Drawer",
            IconKind.PanelRightOpen,
            () =>
                Page(
                    "Drawer",
                    "Side-anchored panel.",
                    BuildModalDemo(
                        "Open Drawer",
                        () =>
                            new Drawer
                            {
                                Side = Drawer.DrawerSide.Right,
                                Extent = 320,
                                Content = new Label
                                {
                                    Text = "Drawer content.",
                                    Wrap = true,
                                    Width = 280,
                                },
                            }
                    )
                )
        ),
        new(
            "Sheet",
            IconKind.PanelBottomOpen,
            () =>
                Page(
                    "Sheet",
                    "Bottom-anchored sheet.",
                    BuildModalDemo(
                        "Open Sheet",
                        () =>
                            new Sheet
                            {
                                Content = new Label
                                {
                                    Text = "Bottom sheet.",
                                    Wrap = true,
                                    Width = 480,
                                },
                            }
                    )
                )
        ),
        new("Popover", IconKind.MessageSquare, () => Page("Popover", "Anchored popup.", BuildPopoverDemo())),
        new("DropdownMenu", IconKind.ChevronDown, () => Page("DropdownMenu", "Click-anchored menu.", BuildDropdownDemo())),
        new(
            "ContextMenu",
            IconKind.MoreVertical,
            () => Page("ContextMenu", "Right-click menu.", new Label { Text = "Right-click anywhere." })
        ),
        new("Menu", IconKind.Menu, () => Page("Menu", "Horizontal menubar.", BuildMenu())),
        new("Menubar", IconKind.Menu, () => Page("Menubar", "Alias of Menu.", BuildMenubar())),
        new(
            "NavigationMenu",
            IconKind.Navigation,
            () => Page("NavigationMenu", "Horizontal site-nav scaffold.", BuildNavigationMenu())
        ),
        new(
            "Command",
            IconKind.SearchCheck,
            () =>
                Page(
                    "Command",
                    "Cmd-K palette.",
                    BuildModalDemo(
                        "Open Command palette",
                        () => new Command { Items = ["Go to Dashboard", "New Document", "Search Files"] }
                    )
                )
        ),
        new(
            "Tour",
            IconKind.Compass,
            () =>
                Page(
                    "Tour",
                    "Guided product overlay.",
                    BuildModalDemo("Open Tour", () => new Tour().AddStep("Welcome", "Let's start."))
                )
        ),
        new(
            "VirtualizedDropdownMenu",
            IconKind.ChevronDown,
            () => Page("VirtualizedDropdownMenu", "Same as DropdownMenu.", BuildDropdownDemo())
        ),
        new(
            "PageHeader",
            IconKind.Layout,
            () =>
                Page(
                    "PageHeader",
                    "Breadcrumb + title + description + actions.",
                    new PageHeader
                    {
                        Breadcrumbs = ["Dashboard", "Orders"],
                        Title = "Recent Orders",
                        Description = "Last 30 days.",
                        Width = 720,
                        Height = 100,
                    }
                )
        ),
        new(
            "BrandLogo",
            IconKind.Sparkles,
            () =>
                Page(
                    "BrandLogo",
                    "App logo + name.",
                    new BrandLogo
                    {
                        Name = "Darkraise",
                        Initial = "D",
                        Width = 200,
                    }
                )
        ),
        new(
            "Breadcrumb",
            IconKind.ChevronsRight,
            () => Page("Breadcrumb", "Navigation trail.", new Breadcrumb { Items = ["Home", "Products", "Categories", "Audio"] })
        ),
        new("LayoutHeader", IconKind.PanelTop, () => Page("LayoutHeader", "Header building block.", BuildLayoutHeader())),
        new("LayoutSwitcher", IconKind.LayoutTemplate, () => Page("LayoutSwitcher", "Live layout picker.", new LayoutSwitcher())),
        new(
            "SidebarLayout",
            IconKind.PanelLeft,
            () =>
                Page(
                    "SidebarLayout",
                    "Sidebar + content.",
                    new SidebarLayout
                    {
                        Sidebar = RegionPanel("Sidebar", SurfaceLevel.Surface2, width: 240),
                        Content = RegionPanel("Content", SurfaceLevel.Surface1),
                        Width = 600,
                        Height = 200,
                    }
                )
        ),
        new(
            "TopNavLayout",
            IconKind.PanelTop,
            () =>
                Page(
                    "TopNavLayout",
                    "Header + main composite.",
                    new TopNavLayout
                    {
                        Header = RegionPanel("Header", SurfaceLevel.Surface2),
                        Content = RegionPanel("Content", SurfaceLevel.Surface1),
                        Width = 600,
                        Height = 240,
                    }
                )
        ),
        new(
            "StackedLayout",
            IconKind.Rows3,
            () =>
                Page(
                    "StackedLayout",
                    "Header + sub-header + content.",
                    new StackedLayout
                    {
                        Header = RegionPanel("Header", SurfaceLevel.Surface3),
                        SubHeader = RegionPanel("Sub-header", SurfaceLevel.Surface2),
                        Content = RegionPanel("Content", SurfaceLevel.Surface1),
                        Width = 600,
                        Height = 240,
                    }
                )
        ),
        new(
            "SplitPanelLayout",
            IconKind.Columns2,
            () =>
                Page(
                    "SplitPanelLayout",
                    "Resizable two-pane split.",
                    new SplitPanelLayout
                    {
                        Left = new Panel { Surface = SurfaceLevel.Surface1 },
                        Right = new Panel { Surface = SurfaceLevel.Surface2 },
                        Width = 600,
                        Height = 200,
                    }
                )
        ),
        new(
            "MobileDrawer",
            IconKind.Smartphone,
            () =>
                Page(
                    "MobileDrawer",
                    "Left-anchored Drawer.",
                    BuildModalDemo(
                        "Open MobileDrawer",
                        () => new MobileDrawer { Content = new Label { Text = "Drawer content." } }
                    )
                )
        ),
        new(
            "NotificationBell",
            IconKind.Bell,
            () =>
                Page(
                    "NotificationBell",
                    "Header bell with badge.",
                    Row(
                        new NotificationBell { UnreadCount = 0 },
                        new NotificationBell { UnreadCount = 3 },
                        new NotificationBell { UnreadCount = 128 }
                    )
                )
        ),
        new("UserMenu", IconKind.User, () => Page("UserMenu", "Avatar + DropdownMenu.", BuildUserMenu())),
        new("SearchCommand", IconKind.Search, () => Page("SearchCommand", "Header search button.", new SearchCommand())),
        new(
            "ThemeSettings",
            IconKind.Palette,
            () =>
                Page(
                    "ThemeSettings",
                    "Reusable theme-axis form. Drop into a Popover, Dialog, or settings page without re-implementing the axis wiring. Mirrors the web template's ThemeSwitcher panel body.",
                    new ThemeSettings { Width = 320 }
                )
        ),
        new(
            "ThemeSwitcher",
            IconKind.Palette,
            () =>
                Page(
                    "ThemeSwitcher",
                    "Icon button that opens a popover hosting a ThemeSettings panel. Click the palette glyph below to open. The demo's titlebar uses the same control.",
                    new ThemeSwitcher()
                )
        ),
        new(
            "ErrorLayout",
            IconKind.AlertOctagon,
            () =>
                Page(
                    "ErrorLayout",
                    "404 / 403 / 500 status pages.",
                    new ErrorLayout
                    {
                        StatusCode = "404",
                        Title = "Page not found",
                        Description = "We couldn't find that.",
                        Width = 720,
                        Height = 320,
                    }
                )
        ),
        new("DataGrid", IconKind.Table, () => Page("DataGrid", "Tabular data.", BuildDataGrid())),
        new("DataTable", IconKind.Table, () => Page("DataTable", "Alias on DataGrid.", BuildDataGrid())),
        new("TreeView", IconKind.ListTree, () => Page("TreeView", "Hierarchical tree.", BuildTreeView())),
        new(
            "Pagination",
            IconKind.ChevronsRight,
            () => Page("Pagination", "Page-number control.", new Pagination { TotalPages = 12, CurrentPage = 3 })
        ),
        new(
            "Chart",
            IconKind.BarChart3,
            () =>
                Page(
                    "Chart",
                    "Line / Area / Bar plot.",
                    new Chart
                    {
                        Kind = Chart.ChartKind.Line,
                        Series = [12, 18, 14, 22, 28, 24, 32, 38, 30, 42, 48, 44],
                        Width = 520,
                        Height = 180,
                    }
                )
        ),
        new(
            "JsonTreeView",
            IconKind.Braces,
            () =>
                Page(
                    "JsonTreeView",
                    "Monospace JSON dump.",
                    new JsonTreeView
                    {
                        Json = "{\n  \"name\": \"Darkraise\"\n}",
                        Width = 480,
                        Height = 120,
                    }
                )
        ),
        new(
            "QrCode",
            IconKind.QrCode,
            () =>
                Page(
                    "QrCode",
                    "Hash-pattern placeholder.",
                    new QrCode
                    {
                        Text = "https://darkraise.dev",
                        Width = 160,
                        Height = 160,
                    }
                )
        ),
        new(
            "SignaturePad",
            IconKind.PenLine,
            () => Page("SignaturePad", "Click + drag to draw.", new SignaturePad { Width = 480, Height = 160 })
        ),
        new(
            "ImageCropper",
            IconKind.Crop,
            () =>
                Page(
                    "ImageCropper",
                    "Frame + corner handles.",
                    new ImageCropper
                    {
                        AspectRatio = 16f / 9f,
                        Width = 320,
                        Height = 240,
                    }
                )
        ),
        new(
            "ImageEditor",
            IconKind.Image,
            () => Page("ImageEditor", "Editor surface placeholder.", new ImageEditor { Width = 480, Height = 320 })
        ),
        new(
            "Calendar",
            IconKind.CalendarDays,
            () => Page("Calendar", "Month-grid calendar.", new Calendar { Width = 320, Height = 280 })
        ),
        new(
            "DatePicker",
            IconKind.CalendarDays,
            () => Page("DatePicker", "Text input with Calendar popup.", new DatePicker { Width = 200 })
        ),
        new(
            "Clipboard",
            IconKind.Clipboard,
            () => Page("Clipboard", "Read-only text + copy.", new Clipboard { Text = "https://darkraise.dev/share/abc123" })
        ),
        new("Timer", IconKind.Timer, () => Page("Timer", "Countdown display.", BuildTimer())),
        new(
            "Marquee",
            IconKind.ChevronsRight,
            () =>
                Page(
                    "Marquee",
                    "Scrolling text ticker.",
                    new Marquee
                    {
                        Text = "Breaking — Win32UI ships 122+ controls.    ",
                        PixelsPerSecond = 40,
                        Width = 520,
                        Height = 24,
                    }
                )
        ),
        new(
            "Highlight",
            IconKind.Highlighter,
            () =>
                Page(
                    "Highlight",
                    "Text with matched substring highlighted.",
                    new Highlight
                    {
                        Text = "The quick brown fox jumps over the lazy dog",
                        Query = "brown",
                        Width = 520,
                    }
                )
        ),
        new(
            "DownloadTrigger",
            IconKind.Download,
            () =>
                Page(
                    "DownloadTrigger",
                    "Button that emits DownloadRequested.",
                    new DownloadTrigger
                    {
                        Text = "Download notes.txt",
                        FileName = "notes.txt",
                        Data = System.Text.Encoding.UTF8.GetBytes("Hello."),
                    }
                )
        ),
        new(
            "Animate",
            IconKind.Zap,
            () =>
                Page(
                    "Animate",
                    "CSS-style animation wrapper.",
                    new Animate
                    {
                        Type = AnimationType.Spin,
                        Duration = System.TimeSpan.FromSeconds(2),
                        Child = new Icon { Kind = IconKind.LoaderCircle, IconSize = 24 },
                    }
                )
        ),
        new(
            "Icon",
            IconKind.Sparkles,
            () =>
                Page(
                    "Icon",
                    "Lucide-style icon glyphs.",
                    Row(
                        new Icon { Kind = IconKind.Heart, IconSize = 24 },
                        new Icon { Kind = IconKind.Star, IconSize = 24 },
                        new Icon { Kind = IconKind.Bell, IconSize = 24 },
                        new Icon { Kind = IconKind.Settings, IconSize = 24 },
                        new Icon { Kind = IconKind.Search, IconSize = 24 }
                    )
                )
        ),
        new("StatusBar", IconKind.PanelBottom, () => Page("StatusBar", "Bottom status strip.", BuildStatusBar())),
        new("ToolBar", IconKind.Wrench, () => Page("ToolBar", "Horizontal action toolbar.", BuildToolBar())),
        new("TabControl", IconKind.Layers, () => Page("TabControl", "Tabbed page navigation.", BuildTabs())),
        new("ScrollViewer", IconKind.ScrollText, () => Page("ScrollViewer", "Scrollable content host.", BuildScroll())),
        new("Box", IconKind.Box, () => Page("Box", "Padded surface.", BuildLpcBox())),
        new("Stack", IconKind.Layers, () => Page("Stack", "Vertical layout primitive.", BuildLpcStack())),
        new(
            "Inline",
            IconKind.AlignHorizontalDistributeCenter,
            () => Page("Inline", "Horizontal counterpart of Stack.", BuildLpcInline())
        ),
        new("Center", IconKind.AlignCenter, () => Page("Center", "Centres a single child.", BuildLpcCenter())),
        new("Container", IconKind.Container, () => Page("Container", "Max-width centred container.", BuildLpcContainer())),
        new("Section", IconKind.Bookmark, () => Page("Section", "Vertical section wrapper.", BuildLpcSection())),
        new("Grid", IconKind.LayoutGrid, () => Page("Grid", "Equal-column grid.", BuildLpcGrid())),
        new("AspectRatio", IconKind.Maximize, () => Page("AspectRatio", "Fixed aspect ratio constraint.", BuildAspectRatio())),
        // ─── WPF layout panels ───
        new(
            "GridPanel",
            IconKind.LayoutGrid,
            () =>
                Page(
                    "GridPanel",
                    "WPF-style Grid: explicit row/column tracks with Auto / Star / Pixel sizing and cell spans. Use it for app shells and form layouts; use Grid for an equal-column gallery.",
                    BuildGridPanel()
                )
        ),
        new(
            "DockPanel",
            IconKind.PanelLeft,
            () =>
                Page(
                    "DockPanel",
                    "Children dock to an edge (Top / Bottom / Left / Right) in declaration order; the last child fills the remainder when LastChildFill is on.",
                    BuildDockPanel()
                )
        ),
        new(
            "WrapPanel",
            IconKind.AlignJustify,
            () =>
                Page(
                    "WrapPanel",
                    "Children flow along the main axis and wrap to a new line — or column, when vertical — once the current one is full.",
                    BuildWrapPanel()
                )
        ),
        new(
            "UniformGrid",
            IconKind.Columns3,
            () =>
                Page(
                    "UniformGrid",
                    "Equal-sized cells, row-major. Columns and rows are fixed here, or left at 0 to auto-derive a near-square grid.",
                    BuildUniformGrid()
                )
        ),
        new(
            "Canvas",
            IconKind.Frame,
            () =>
                Page(
                    "Canvas",
                    "Absolute positioning. Anchor children from the top-left via Left/Top, or from the opposite edge via Right/Bottom.",
                    BuildCanvas()
                )
        ),
        new(
            "Viewbox",
            IconKind.Maximize,
            () =>
                Page(
                    "Viewbox",
                    "Scales a single child to fit the box. The child is laid out at its natural size; the scale is applied at paint time and inverted for hit-testing.",
                    BuildViewbox()
                )
        ),
        // ─── Primitives ───
        new(
            "Label",
            IconKind.Type,
            () =>
                Page(
                    "Label",
                    "Static text. Supports font-size kind, weight, theme colour, wrap.",
                    new Label { Text = "Default label" },
                    new Label
                    {
                        Text = "Large + bold",
                        FontSizeKind = FontSize.Lg,
                        FontWeight = 700,
                    },
                    new Label { Text = "Muted footnote", TextColor = ThemeColor.Muted },
                    new Label
                    {
                        Text = "Primary accent",
                        TextColor = ThemeColor.Primary,
                        FontWeight = 600,
                    },
                    new Label
                    {
                        Text = "Wrapped paragraph. " + new string('a', 80) + " continues across lines.",
                        Wrap = true,
                        Width = 480,
                    }
                )
        ),
        new(
            "Panel",
            IconKind.Box,
            () =>
                Page(
                    "Panel",
                    "Generic container — the canonical UsesBoxModel ContainerControl. Surfaces, borders, padding, and a Layout slot.",
                    BuildPanelDemo()
                )
        ),
        new(
            "Spacer",
            IconKind.Minus,
            () =>
                Page(
                    "Spacer",
                    "Fixed-size blank gap inserted into a Stack or Inline. Useful for splitting groups.",
                    BuildSpacerDemo()
                )
        ),
    };

    // ─── Helpers ───────────────────────────────────────────────────────────

    private static Control BuildButtonGroup()
    {
        var g = new ButtonGroup();
        g.Add(new Button { Text = "Bold", Variant = ButtonVariant.Outline });
        g.Add(new Button { Text = "Italic", Variant = ButtonVariant.Outline });
        g.Add(new Button { Text = "Underline", Variant = ButtonVariant.Outline });
        return g;
    }

    private static Control BuildToggleGroup()
    {
        var tg = new ToggleGroup { SingleSelect = true };
        tg.AddOption("Left");
        tg.AddOption("Center", true);
        tg.AddOption("Right");
        return tg;
    }

    private static Control BuildRadioGroup()
    {
        var rg = new RadioGroup();
        rg.AddOption("Comfortable", "comfortable");
        rg.AddOption("Compact", "compact");
        rg.AddOption("Default", "default");
        return rg;
    }

    private static Control BuildComboBox()
    {
        var cb = new ComboBox { Width = 220, Placeholder = "Select…" };
        cb.Items.Add("Apples");
        cb.Items.Add("Bananas");
        cb.Items.Add("Cherries");
        cb.Items.Add("Dates");
        return cb;
    }

    private static Control BuildMultiSelect()
    {
        var ms = new MultiSelect { Width = 280 };
        ms.Items.Add("Red");
        ms.Items.Add("Green");
        ms.Items.Add("Blue");
        ms.Items.Add("Yellow");
        return ms;
    }

    private static Control BuildListBox()
    {
        var lb = new ListBox { Width = 240, Height = 160 };
        lb.Items.Add("Apples");
        lb.Items.Add("Bananas");
        lb.Items.Add("Cherries");
        lb.Items.Add("Dates");
        lb.Items.Add("Elderberries");
        return lb;
    }

    private static Control BuildSegmented()
    {
        var s = new SegmentedControl { Width = 320 };
        s.Items.Add("Day");
        s.Items.Add("Week");
        s.Items.Add("Month");
        s.Items.Add("Year");
        return s;
    }

    private static Control BuildCascade()
    {
        var cs = new CascadeSelect();
        cs.SetLevels(
            _ => new[] { "United States", "Canada", "Mexico" },
            path =>
                path.Length == 0
                    ? System.Array.Empty<string>()
                    : path[0] switch
                    {
                        "United States" => new[] { "California", "Texas", "New York" },
                        "Canada" => new[] { "Ontario", "Quebec", "British Columbia" },
                        _ => System.Array.Empty<string>(),
                    }
        );
        return cs;
    }

    private static Control BuildFieldset()
    {
        var fs = new Fieldset { Legend = "Notification preferences", Width = 480 };
        fs.Add(new CheckBox { Text = "Product updates" });
        fs.Add(new CheckBox { Text = "Security alerts" });
        fs.Add(new CheckBox { Text = "Marketing email" });
        return fs;
    }

    private static Control BuildCard()
    {
        var card = new Card { Width = 320 };
        card.Add(
            new Label
            {
                Text = "Card Title",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(new Label { Text = "Padded surface with border + shadow.", Wrap = true });
        card.Add(new Button { Text = "Action" });
        return card;
    }

    private static Control BuildAccordion()
    {
        var a = new Accordion { SingleExpansion = true };
        a.AddPane(
            "General",
            new Label
            {
                Text = "App-wide preferences.",
                Wrap = true,
                Width = 480,
            },
            startOpen: true
        );
        a.AddPane(
            "Notifications",
            new Label
            {
                Text = "Email and push toggles.",
                Wrap = true,
                Width = 480,
            }
        );
        a.AddPane(
            "Security",
            new Label
            {
                Text = "Two-factor auth.",
                Wrap = true,
                Width = 480,
            }
        );
        a.Width = 540;
        return a;
    }

    // Accordion nested inside a Card — a titled surface (e.g. an FAQ panel).
    private static Control BuildCardAccordion()
    {
        var card = new Card { Width = 540 };
        card.Add(
            new Label
            {
                Text = "Frequently asked",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );

        var a = new Accordion { SingleExpansion = true };
        a.AddPane(
            "What is Darkraise.Win32UI?",
            new Label
            {
                Text = "A pure Win32/Direct2D UI framework with zero third-party dependencies.",
                Wrap = true,
                Width = 460,
            },
            startOpen: true
        );
        a.AddPane(
            "Is it NativeAOT compatible?",
            new Label
            {
                Text = "Yes — the framework is trim- and AOT-friendly out of the box.",
                Wrap = true,
                Width = 460,
            }
        );
        a.AddPane(
            "Can I theme it?",
            new Label
            {
                Text = "Light and dark modes plus accent, radius, and background-style axes.",
                Wrap = true,
                Width = 460,
            }
        );
        card.Add(a);
        return card;
    }

    private static Control BuildFrame()
    {
        var f = new Frame { Width = 480, Height = 120 };
        f.Add(new Label { Text = "Inside a Frame", HAlign = 1 });
        return f;
    }

    private static Control BuildFloating()
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            Width = 520,
            Height = 200,
        };
        host.Add(
            new FloatingPanel
            {
                Title = "Drag me",
                X = 40,
                Y = 30,
                Width = 220,
                Height = 120,
            }
        );
        return host;
    }

    private static Control BuildCarousel()
    {
        var c = new Carousel { Width = 520, Height = 180 };
        c.Add(CarouselSlide("Slide 1", SurfaceLevel.Surface2));
        c.Add(CarouselSlide("Slide 2", SurfaceLevel.Surface1));
        c.Add(CarouselSlide("Slide 3", SurfaceLevel.Surface3));
        c.ActiveIndex = 0;
        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();
        var stack = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Vertical, 8) };
        stack.Add(c);
        var ctrlRow = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Horizontal, 6) };
        ctrlRow.Add(prev);
        ctrlRow.Add(next);
        stack.Add(ctrlRow);
        return stack;
    }

    private static Panel CarouselSlide(string text, SurfaceLevel surface)
    {
        var p = new Panel
        {
            Surface = surface,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 0),
        };
        p.Add(new Label { Text = text });
        return p;
    }

    private static Control BuildModalDemo(string buttonText, System.Func<Control> create)
    {
        Control? modal = null;
        bool attached = false;
        var btn = new Button { Text = buttonText, Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            modal ??= create();
            if (!attached)
            {
                // Walk the parent chain to find the host Window so the modal
                // overlays everything when opened. FindOwnerWindow is internal,
                // so we walk Parent manually — equivalent at one extra hop.
                Control? cursor = btn;
                Window? w = null;
                while (cursor is not null)
                {
                    if (cursor is Window win)
                    {
                        w = win;
                        break;
                    }
                    cursor = cursor.Parent;
                }
                if (w is not null)
                {
                    w.Add(modal);
                    attached = true;
                }
            }
            switch (modal)
            {
                case Dialog d:
                    d.IsOpen = true;
                    break;
                case Drawer dw:
                    dw.IsOpen = true;
                    break;
            }
        };
        return btn;
    }

    private static Control BuildMenu()
    {
        var m = new Menu();
        m.Items.Add(new MenuItem { Text = "File" });
        m.Items.Add(new MenuItem { Text = "Edit" });
        m.Items.Add(new MenuItem { Text = "View" });
        return m;
    }

    private static Control BuildStatusBar()
    {
        var sb = new StatusBar
        {
            Width = 520,
            Height = 28,
            Padding = new Padding(10, 5, 10, 5),
        };
        sb.Add(new Label { Text = "Ready" });
        sb.Add(new Label { Text = "Ln 12, Col 4", TextColor = ThemeColor.Muted });
        sb.Add(new Label { Text = "UTF-8", TextColor = ThemeColor.Muted });
        return sb;
    }

    private static Control BuildToastDemo()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Density };
        (string Label, ToastType Type)[] kinds =
        [
            ("Info", ToastType.Info),
            ("Success", ToastType.Success),
            ("Warning", ToastType.Warning),
            ("Error", ToastType.Error),
        ];
        foreach (var (label, type) in kinds)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = type;
            btn.Click += () => Toast.Show($"{label} notification.", captured);
            row.Add(btn);
        }
        return row;
    }

    private static Control BuildNavigationMenu()
    {
        var nav = new NavigationMenu();
        foreach (var label in new[] { "Home", "Products", "Solutions", "Pricing", "About" })
            nav.Add(new Button { Text = label, Variant = ButtonVariant.Ghost });
        return nav;
    }

    private static Control BuildMenubar()
    {
        var m = new Menubar();
        m.Items.Add(new MenuItem { Text = "File" });
        m.Items.Add(new MenuItem { Text = "Edit" });
        m.Items.Add(new MenuItem { Text = "View" });
        m.Items.Add(new MenuItem { Text = "Help" });
        return m;
    }

    private static Control BuildPopoverDemo()
    {
        var trigger = new Button { Text = "Open popover", Variant = ButtonVariant.Outline };
        _ = new Popover { Target = trigger, Text = "Anchored popover content." };
        return trigger;
    }

    private static Control BuildDropdownDemo()
    {
        var btn = new Button { Text = "Open menu ▾", Variant = ButtonVariant.Secondary };
        var dm = new DropdownMenu { Target = btn };
        dm.AddItem("Profile", () => { });
        dm.AddItem("Settings", () => { });
        dm.AddSeparator();
        dm.AddItem("Sign out", () => { });
        return btn;
    }

    private static Control BuildTooltipDemo()
    {
        var btn = new Button { Text = "Hover me", Variant = ButtonVariant.Outline };
        _ = new Tooltip { Target = btn, Text = "I'm a tooltip." };
        return btn;
    }

    private static Control BuildHoverCardDemo()
    {
        var label = new Label { Text = "@octocat" };
        _ = new HoverCard
        {
            Target = label,
            Content = new Label
            {
                Text = "Octocat\nGitHub mascot",
                Wrap = true,
                Width = 220,
            },
        };
        return label;
    }

    private static Control BuildUserMenu()
    {
        var um = new UserMenu();
        um.Initials = "JD";
        um.AddItem("Profile", () => { });
        um.AddItem("Account", () => { });
        um.AddSeparator();
        um.AddItem("Sign out", () => { });
        return um;
    }

    private static Control BuildLayoutHeader()
    {
        var lh = new LayoutHeader();
        lh.Add(new BrandLogo { Width = 160 });
        return lh;
    }

    private sealed record DemoUser(string Name, string Email, string Role);

    private static Control BuildDataGrid()
    {
        var dg = new DataGrid { Width = 520, Height = 200 };
        dg.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Width = 160,
                ValueGetter = o => ((DemoUser)o).Name,
            }
        );
        dg.Columns.Add(
            new DataGridColumn
            {
                Header = "Email",
                Width = 220,
                ValueGetter = o => ((DemoUser)o).Email,
            }
        );
        dg.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Width = 120,
                ValueGetter = o => ((DemoUser)o).Role,
            }
        );
        dg.ItemsSource = new List<DemoUser>
        {
            new("Ada Lovelace", "ada@darkraise.dev", "Admin"),
            new("Alan Turing", "alan@darkraise.dev", "Owner"),
            new("Grace Hopper", "grace@darkraise.dev", "Editor"),
            new("Linus Torvalds", "linus@darkraise.dev", "Viewer"),
            new("Margaret Hamilton", "maggie@darkraise.dev", "Editor"),
        };
        return dg;
    }

    private static Control BuildTreeView()
    {
        var tv = new TreeView { Width = 280, Height = 240 };
        var docs = new TreeNode { Text = "Documents" };
        docs.Children.Add(new TreeNode { Text = "Resume.pdf" });
        docs.Children.Add(new TreeNode { Text = "Notes.txt" });
        var pics = new TreeNode { Text = "Pictures" };
        pics.Children.Add(new TreeNode { Text = "Vacation" });
        pics.Children.Add(new TreeNode { Text = "Family" });
        tv.Nodes.Add(docs);
        tv.Nodes.Add(pics);
        return tv;
    }

    private static Control BuildTimer()
    {
        var t = new Darkraise.Win32UI.Controls.Timer { Initial = System.TimeSpan.FromMinutes(2), CountingDown = true };
        t.Start();
        return t;
    }

    private static Control BuildPanelDemo()
    {
        var raised = new Panel
        {
            Surface = SurfaceLevel.Raised,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 8),
            Width = 320,
        };
        raised.Add(new Label { Text = "Raised surface", FontWeight = 600 });
        raised.Add(new Label { Text = "ShowBorder=true, CornerRadius=8, Padding=16.", Wrap = true });

        var sunken = new Panel
        {
            Surface = SurfaceLevel.Sunken,
            Padding = new Padding(12),
            Layout = new StackLayout(Orientation.Vertical, 6),
            Width = 320,
        };
        sunken.Add(new Label { Text = "Sunken surface", FontWeight = 600 });
        sunken.Add(new Label { Text = "Surface=Sunken, no border.", Wrap = true });

        var host = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Vertical, 12) };
        host.Add(raised);
        host.Add(sunken);
        return host;
    }

    private static Control BuildSpacerDemo()
    {
        // A horizontal stack with three buttons; a Spacer pushes the third
        // button to the right by absorbing the free space.
        var row = new Panel
        {
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Horizontal, 6),
            Width = 480,
        };
        row.Add(new Button { Text = "Left", Variant = ButtonVariant.Outline });
        row.Add(new Button { Text = "Middle", Variant = ButtonVariant.Outline });
        row.Add(new SpacerControl(120));
        row.Add(new Button { Text = "Right", Variant = ButtonVariant.Outline });
        return row;
    }

    private static Control BuildToolBar()
    {
        var tb = new ToolBar();
        tb.Add(new Button { Text = "New", Variant = ButtonVariant.Outline });
        tb.Add(new Button { Text = "Open", Variant = ButtonVariant.Outline });
        tb.Add(new Button { Text = "Save", Variant = ButtonVariant.Outline });
        return tb;
    }

    private static Control BuildTabs()
    {
        var tabs = new TabControl { Width = 520, Height = 240 };
        tabs.AddTab(new TabItem("Overview", new Label { Text = "Overview content" }));
        tabs.AddTab(new TabItem("Details", new Label { Text = "Details content" }));
        tabs.AddTab(new TabItem("Activity", new Label { Text = "Activity content" }));
        return tabs;
    }

    private static Control BuildScroll()
    {
        var inner = new Panel
        {
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Vertical, 8),
            Width = 480,
        };
        for (int i = 0; i < 30; i++)
            inner.Add(new Label { Text = $"Line {i + 1}" });
        var sv = new ScrollViewer { Width = 520, Height = 200 };
        sv.Add(inner);
        return sv;
    }

    private static Control BuildLpcBox()
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 320,
        };
        box.Add(new Label { Text = "Padded surface with border." });
        return box;
    }

    private static Control BuildLpcStack()
    {
        var s = new LPC.Stack { Gap = StackGap.Md, Width = 320 };
        s.Add(new Button { Text = "Item 1", Variant = ButtonVariant.Outline });
        s.Add(new Button { Text = "Item 2", Variant = ButtonVariant.Outline });
        s.Add(new Button { Text = "Item 3", Variant = ButtonVariant.Outline });
        return s;
    }

    private static Control BuildLpcInline()
    {
        var i = new LPC.Inline { Gap = StackGap.Sm };
        i.Add(new Badge { Text = "tag-1", Variant = Badge.BadgeVariant.Secondary });
        i.Add(new Badge { Text = "tag-2", Variant = Badge.BadgeVariant.Secondary });
        i.Add(new Badge { Text = "tag-3", Variant = Badge.BadgeVariant.Secondary });
        return i;
    }

    private static Control BuildLpcCenter()
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            Width = 320,
            Height = 120,
        };
        var c = new LPC.Center { Width = 320, Height = 120 };
        c.Add(new Button { Text = "Centered" });
        host.Add(c);
        return host;
    }

    private static Control BuildLpcContainer()
    {
        var c = new LPC.Container { Size = LPC.Container.ContainerSize.Md, Width = 800 };
        c.Add(
            new LPC.Box
            {
                Spacing = LPC.Box.BoxPadding.Md,
                Bordered = true,
                Variant = LPC.Box.BoxSurfaceVariant.Muted,
            }
        );
        return c;
    }

    private static Control BuildLpcSection()
    {
        var s = new LPC.Section { Spacing = LPC.Section.SectionSpacing.Md, Width = 320 };
        s.Add(new Label { Text = "First block" });
        s.Add(new Label { Text = "Second block" });
        s.Add(new Label { Text = "Third block" });
        return s;
    }

    private static Control BuildLpcGrid()
    {
        var g = new LPC.Grid
        {
            Cols = LPC.Grid.GridCols.Cols3,
            Gap = LPC.Grid.GridGap.Md,
            Width = 480,
        };
        for (int i = 0; i < 6; i++)
            g.Add(
                new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Sm,
                    Variant = LPC.Box.BoxSurfaceVariant.Muted,
                    Height = 60,
                }
            );
        return g;
    }

    private static Control BuildAspectRatio()
    {
        var ar = new AspectRatio { Ratio = 16f / 9f, Width = 320 };
        ar.Add(new Panel { Surface = SurfaceLevel.Surface2 });
        return ar;
    }

    // ─── WPF layout panels ──────────────────────────────────────────────────

    // A fixed-size labelled tile for the Canvas / Viewbox showcases.
    private static Panel Tile(string label, SurfaceLevel surface, int width = 120, int height = 48)
    {
        var p = new Panel
        {
            Surface = surface,
            ShowBorder = true,
            CornerRadius = 6,
            Padding = new Padding(10),
            Width = width,
            Height = height,
        };
        p.Add(new Label { Text = label });
        return p;
    }

    private static Control BuildGridPanel()
    {
        var g = new GridPanel { Width = 520, Height = 240 };
        g.AddColumn(GridDefinition.Pixel(140));
        g.AddColumn(GridDefinition.Star());
        g.AddRow(GridDefinition.Pixel(40));
        g.AddRow(GridDefinition.Star());
        g.AddRow(GridDefinition.Pixel(32));

        var header = RegionPanel("Header — column span 2", SurfaceLevel.Surface3);
        var sidebar = RegionPanel("Sidebar — 140px, row span 2", SurfaceLevel.Surface2);
        var content = RegionPanel("Content — star × star", SurfaceLevel.Surface1);
        var footer = RegionPanel("Footer — column span 2", SurfaceLevel.Surface2);

        g.Add(header);
        g.SetCell(header, 0, 0, 1, 2);
        g.Add(sidebar);
        g.SetCell(sidebar, 1, 0, 2, 1);
        g.Add(content);
        g.SetCell(content, 1, 1);
        g.Add(footer);
        g.SetCell(footer, 2, 1);
        return g;
    }

    private static Control BuildDockPanel()
    {
        var dp = new DockPanel { Width = 520, Height = 240 };

        var top = RegionPanel("Top", SurfaceLevel.Surface3);
        top.Height = 36;
        var bottom = RegionPanel("Bottom", SurfaceLevel.Surface3);
        bottom.Height = 32;
        var left = RegionPanel("Left", SurfaceLevel.Surface2);
        left.Width = 110;
        var right = RegionPanel("Right", SurfaceLevel.Surface2);
        right.Width = 110;
        var fill = RegionPanel("Fill (last child)", SurfaceLevel.Surface1);

        dp.Add(top);
        dp.SetDock(top, DockPosition.Top);
        dp.Add(bottom);
        dp.SetDock(bottom, DockPosition.Bottom);
        dp.Add(left);
        dp.SetDock(left, DockPosition.Left);
        dp.Add(right);
        dp.SetDock(right, DockPosition.Right);
        dp.Add(fill);
        return dp;
    }

    private static Control BuildWrapPanel()
    {
        var horizontal = new WrapPanel
        {
            Width = 360,
            Height = 110,
            HSpacing = 8,
            VSpacing = 8,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
        };
        for (int i = 1; i <= 12; i++)
            horizontal.Add(new Badge { Text = $"item {i}" });

        var vertical = new WrapPanel
        {
            Orientation = Orientation.Vertical,
            Width = 360,
            Height = 110,
            HSpacing = 8,
            VSpacing = 8,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
        };
        for (int i = 1; i <= 12; i++)
            vertical.Add(new Badge { Text = $"tag {i}", Variant = Badge.BadgeVariant.Secondary });

        // Start alignment so the panels keep their explicit 360px width instead of
        // being stretched to the page — otherwise the horizontal panel is too wide
        // to wrap and the demo wouldn't show wrapping at all.
        var host = new LPC.Stack { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        host.Add(new Label { Text = "Horizontal — wraps to the next row:", TextColor = ThemeColor.Muted });
        host.Add(horizontal);
        host.Add(new Label { Text = "Vertical — wraps to the next column:", TextColor = ThemeColor.Muted });
        host.Add(vertical);
        return host;
    }

    private static Control BuildUniformGrid()
    {
        var ug = new UniformGrid
        {
            Columns = 3,
            HSpacing = 8,
            VSpacing = 8,
            Width = 360,
            Height = 240,
        };
        for (int i = 1; i <= 8; i++)
            ug.Add(RegionPanel($"Cell {i}", i % 2 == 0 ? SurfaceLevel.Surface2 : SurfaceLevel.Surface1));
        return ug;
    }

    private static Control BuildCanvas()
    {
        var c = new Canvas
        {
            Width = 460,
            Height = 220,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        c.Place(Tile("Left 20, Top 20", SurfaceLevel.Surface2, 140), 20, 20);
        c.Place(Tile("Left 180, Top 90", SurfaceLevel.Surface3, 140), 180, 90);

        var anchored = Tile("Right 16, Bottom 16", SurfaceLevel.Surface2, 150);
        c.Add(anchored);
        c.SetPosition(anchored, right: 16, bottom: 16);
        return c;
    }

    private static Control BuildViewbox()
    {
        static Control NaturalTile()
        {
            var p = new Panel
            {
                Surface = SurfaceLevel.Surface2,
                ShowBorder = true,
                CornerRadius = 8,
                Padding = new Padding(8),
                Layout = new StackLayout(Orientation.Vertical, 4),
                Width = 120,
                Height = 60,
            };
            p.Add(new Label { Text = "120 × 60", FontWeight = 700 });
            p.Add(new Label { Text = "natural size", TextColor = ThemeColor.Muted });
            return p;
        }

        var up = new Viewbox
        {
            Width = 280,
            Height = 150,
            ShowBorder = true,
            Stretch = ViewboxStretch.Uniform,
        };
        up.Add(NaturalTile());

        var down = new Viewbox
        {
            Width = 90,
            Height = 46,
            ShowBorder = true,
            Stretch = ViewboxStretch.Uniform,
        };
        down.Add(NaturalTile());

        var fill = new Viewbox
        {
            Width = 280,
            Height = 80,
            ShowBorder = true,
            Stretch = ViewboxStretch.Fill,
        };
        fill.Add(NaturalTile());

        var host = new LPC.Stack { Gap = LPC.StackGap.Md };
        host.Add(new Label { Text = "Uniform — scaled up into a 280 × 150 box:", TextColor = ThemeColor.Muted });
        host.Add(up);
        host.Add(new Label { Text = "Uniform — scaled down into a 90 × 46 box:", TextColor = ThemeColor.Muted });
        host.Add(down);
        host.Add(new Label { Text = "Fill — stretched (aspect ignored) into 280 × 80:", TextColor = ThemeColor.Muted });
        host.Add(fill);
        return host;
    }
}
