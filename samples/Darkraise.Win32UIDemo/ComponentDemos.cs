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
        var stack = new Panel { Padding = new Padding(24), Layout = new StackLayout(Orientation.Vertical, 16) };
        stack.Add(new Label { Text = title, FontSizeKind = FontSize.Xl, FontWeight = 700 });
        stack.Add(new Label { Text = description, TextColor = ThemeColor.Muted, Wrap = true });
        stack.Add(new Divider());
        var contentStack = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Vertical, 12) };
        foreach (var c in body) contentStack.Add(c);
        stack.Add(contentStack);
        var sv = new ScrollViewer();
        sv.Add(stack);
        return sv;
    }

    private static Control Row(params Control[] items)
    {
        var p = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Horizontal, 8) };
        foreach (var c in items) p.Add(c);
        return p;
    }

    public static readonly List<Entry> All = new()
    {
        new("Button", IconKind.MousePointer, () => Page("Button", "Primary action control with five variants.",
            Row(new Button { Text = "Primary", Variant = ButtonVariant.Primary },
                new Button { Text = "Secondary", Variant = ButtonVariant.Secondary },
                new Button { Text = "Destructive", Variant = ButtonVariant.Destructive },
                new Button { Text = "Ghost", Variant = ButtonVariant.Ghost },
                new Button { Text = "Outline", Variant = ButtonVariant.Outline }))),

        new("ButtonGroup", IconKind.AlignJustify, () => Page("ButtonGroup", "Joined row of buttons.", BuildButtonGroup())),
        new("Toggle", IconKind.ToggleLeft, () => Page("Toggle", "Button-shaped on/off.",
            Row(new Toggle { Text = "B" }, new Toggle { Text = "I" }, new Toggle { Text = "U", IsOn = true }))),
        new("ToggleGroup", IconKind.ListChecks, () => Page("ToggleGroup", "Row of Toggles.", BuildToggleGroup())),
        new("Switch", IconKind.ToggleRight, () => Page("Switch", "Alias of ToggleSwitch.", new Switch())),
        new("ToggleSwitch", IconKind.ToggleRight, () => Page("ToggleSwitch", "Sliding on/off switch.", new ToggleSwitch())),
        new("RadioButton", IconKind.CircleDot, () => Page("RadioButton", "Single radio choice.",
            new RadioButton { Text = "Option A", IsSelected = true }, new RadioButton { Text = "Option B" })),
        new("RadioGroup", IconKind.CircleDot, () => Page("RadioGroup", "Mutually-exclusive options.", BuildRadioGroup())),
        new("Swap", IconKind.ArrowLeftRight, () => Page("Swap", "Click to swap content.",
            new Swap { OnContent = new Label { Text = "Light" }, OffContent = new Label { Text = "Dark" }, Width = 100, Height = 32 })),

        new("TextBox", IconKind.FormInput, () => Page("TextBox", "Single-line text input.",
            new TextBox { Width = 320, Placeholder = "Enter text…" })),
        new("Textarea", IconKind.AlignLeft, () => Page("Textarea", "Multi-line text input.",
            new Textarea { Width = 480, Height = 96, Placeholder = "Type here…" })),
        new("NumberInput", IconKind.Hash, () => Page("NumberInput", "Numeric input with step buttons.",
            new NumberInput { Width = 160, Value = 10, Step1 = 1, Min = 0, Max = 100 })),
        new("PasswordInput", IconKind.KeyRound, () => Page("PasswordInput", "Masked text input.",
            new PasswordInput { Width = 280, Placeholder = "••••••••" })),
        new("DateInput", IconKind.CalendarDays, () => Page("DateInput", "yyyy-MM-dd placeholder.",
            new DateInput { Width = 160 })),
        new("TimePicker", IconKind.Clock, () => Page("TimePicker", "HH:mm placeholder.",
            new TimePicker { Width = 100 })),
        new("TagsInput", IconKind.Tag, () => Page("TagsInput", "Comma to add a tag.",
            new TagsInput { Width = 480 })),
        new("Editable", IconKind.Pencil, () => Page("Editable", "Click the value to edit.",
            new Editable { Value = "Click to edit" })),
        new("InputOTP", IconKind.KeyboardMusic, () => Page("InputOTP", "Six separated character boxes.",
            new InputOTP { Length = 6 })),
        new("FileUpload", IconKind.Upload, () => Page("FileUpload", "Dashed drop zone.",
            new FileUpload { Width = 480, Height = 96 })),
        new("Field", IconKind.FormInput, () => Page("Field", "Label + Input + Hint/Error.",
            new Field { Label = "Email", Hint = "We'll never share it.", Required = true, Input = new TextBox { Placeholder = "you@example.com", Width = 320 } },
            new Field { Label = "Password", Error = "Must be at least 8 characters.", Input = new PasswordInput { Width = 320 } })),
        new("Fieldset", IconKind.Square, () => Page("Fieldset", "Grouped border with a Legend.", BuildFieldset())),

        new("CheckBox", IconKind.CheckSquare, () => Page("CheckBox", "Toggleable checkbox.",
            new CheckBox { Text = "Accept terms", IsChecked = true },
            new CheckBox { Text = "Subscribe to newsletter" })),
        new("ComboBox", IconKind.ChevronDown, () => Page("ComboBox", "Single-select dropdown.", BuildComboBox())),
        new("Combobox", IconKind.ChevronDown, () => Page("Combobox", "Alias of ComboBox.", BuildComboBox())),
        new("Select", IconKind.ChevronDown, () => Page("Select", "Alias of ComboBox.", BuildComboBox())),
        new("MultiSelect", IconKind.ListChecks, () => Page("MultiSelect", "Multi-option dropdown.", BuildMultiSelect())),
        new("ListBox", IconKind.List, () => Page("ListBox", "Vertical scrollable list.", BuildListBox())),
        new("Slider", IconKind.SlidersHorizontal, () => Page("Slider", "Continuous range input.",
            new Slider { Min = 0, Max = 100, Value = 35, Width = 320 })),
        new("SegmentedControl", IconKind.Columns3, () => Page("SegmentedControl", "Connected pill of options.", BuildSegmented())),
        new("SegmentGroup", IconKind.Columns3, () => Page("SegmentGroup", "Alias for SegmentedControl.", BuildSegmented())),

        new("ColorPicker", IconKind.Palette, () => Page("ColorPicker", "Accent swatch grid.",
            new ColorPicker { Width = 480 })),
        new("AngleSlider", IconKind.Compass, () => Page("AngleSlider", "360-degree angle selector.",
            new AngleSlider { Width = 100, Height = 100, ValueDegrees = 45 })),
        new("RatingGroup", IconKind.Star, () => Page("RatingGroup", "Five-star rating.",
            new RatingGroup { Max = 5, Value = 4 })),
        new("CascadeSelect", IconKind.ChevronsRight, () => Page("CascadeSelect", "Multi-level dropdowns.", BuildCascade())),

        new("Badge", IconKind.BadgeCheck, () => Page("Badge", "Pill-shaped status indicator.",
            Row(new Badge { Text = "Default" }, new Badge { Text = "Secondary", Variant = Badge.BadgeVariant.Secondary },
                new Badge { Text = "Destructive", Variant = Badge.BadgeVariant.Destructive },
                new Badge { Text = "Outline", Variant = Badge.BadgeVariant.Outline }),
            Row(new Badge { Text = "red", Variant = Badge.BadgeVariant.Red },
                new Badge { Text = "amber", Variant = Badge.BadgeVariant.Amber },
                new Badge { Text = "emerald", Variant = Badge.BadgeVariant.Emerald },
                new Badge { Text = "sky", Variant = Badge.BadgeVariant.Sky },
                new Badge { Text = "violet", Variant = Badge.BadgeVariant.Violet }))),
        new("Kbd", IconKind.Keyboard, () => Page("Kbd", "Inline keycap label.",
            Row(new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm }, new Kbd { Text = "Shift" }, new Kbd { Text = "Enter", Size = Kbd.KbdSize.Lg }))),
        new("Spinner", IconKind.LoaderCircle, () => Page("Spinner", "Continuously rotating loading indicator.",
            Row(new Spinner { Size = Spinner.SpinnerSize.Sm }, new Spinner(), new Spinner { Size = Spinner.SpinnerSize.Lg },
                new Spinner { Variant = Spinner.SpinnerVariant.Primary }))),
        new("Skeleton", IconKind.Square, () => Page("Skeleton", "Pulsing placeholder.",
            new Skeleton { Width = 240, Height = 20 }, new Skeleton { Width = 320, Height = 14 }, new Skeleton { Width = 280, Height = 14 })),
        new("Stat", IconKind.BarChart3, () => Page("Stat", "KPI display.",
            Row(new Stat { Label = "Revenue", Value = "$48,290", Trend = "+12.5%", TrendIsPositive = true },
                new Stat { Label = "Sessions", Value = "12,431", Trend = "-3.1%", TrendIsPositive = false }))),
        new("Avatar", IconKind.User, () => Page("Avatar", "Circular initials.",
            Row(new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Sm },
                new Avatar { Initials = "CD" },
                new Avatar { Initials = "EF", Size = Avatar.AvatarSize.Lg }))),
        new("ProgressBar", IconKind.Loader, () => Page("ProgressBar", "Determinate progress.",
            new ProgressBar { Value = 60, Width = 320 })),

        new("Alert", IconKind.AlertCircle, () => Page("Alert", "Bordered status box.",
            new Alert { Title = "Default", Description = "Standard.", Variant = Alert.AlertVariant.Default },
            new Alert { Title = "Destructive", Description = "Failed.", Variant = Alert.AlertVariant.Destructive },
            new Alert { Title = "Success", Description = "Saved.", Variant = Alert.AlertVariant.Success },
            new Alert { Title = "Warning", Description = "Heads up.", Variant = Alert.AlertVariant.Warning },
            new Alert { Title = "Info", Description = "FYI.", Variant = Alert.AlertVariant.Info })),
        new("Banner", IconKind.Megaphone, () => Page("Banner", "Full-width tinted row.",
            new Banner { Text = "System maintenance scheduled.", Variant = Banner.BannerVariant.Info })),
        new("EmptyState", IconKind.Inbox, () => Page("EmptyState", "Centered placeholder.",
            new EmptyState { Title = "No customers yet", Description = "They'll appear here.", Width = 480, Height = 160 })),
        new("Tooltip", IconKind.MessageSquare, () => Page("Tooltip", "Hover the button.", BuildTooltipDemo())),
        new("HoverCard", IconKind.MessageSquare, () => Page("HoverCard", "Hover for rich content.", BuildHoverCardDemo())),
        new("Toast", IconKind.Bell, () => Page("Toast", "Transient status message.",
            new Label { Text = "Toast.Show(message) is the static entry." })),
        new("Sonner", IconKind.Bell, () => Page("Sonner", "Toast queue manager.", new Sonner { Width = 320, Height = 160 })),

        new("Card", IconKind.Square, () => Page("Card", "Surface container.", BuildCard())),
        new("Collapsible", IconKind.ChevronDown, () => Page("Collapsible", "Header click to expand.",
            new Collapsible
            {
                Title = "Click to expand",
                Content = new Label { Text = "Hidden content.", Wrap = true, Width = 480 },
                Width = 520, Height = 80, IsOpen = true,
            })),
        new("Accordion", IconKind.ChevronsDownUp, () => Page("Accordion", "Multiple Collapsibles.", BuildAccordion())),
        new("Steps", IconKind.ListOrdered, () => Page("Steps", "Numbered progress.",
            new Steps { Labels = ["Account", "Profile", "Plan", "Done"], CurrentStep = 1, Width = 540, Height = 60 })),
        new("Frame", IconKind.Frame, () => Page("Frame", "Bordered sunken region.", BuildFrame())),
        new("Resizable", IconKind.MoveHorizontal, () => Page("Resizable", "Drag the handle.",
            new Resizable
            {
                Left = new Panel { Surface = SurfaceLevel.Surface1 },
                Right = new Panel { Surface = SurfaceLevel.Surface2 },
                Width = 520, Height = 120, LeftFraction = 0.4f,
            })),
        new("FloatingPanel", IconKind.AppWindow, () => Page("FloatingPanel", "Draggable header.", BuildFloating())),
        new("Carousel", IconKind.Images, () => Page("Carousel", "Single-slide show.", BuildCarousel())),
        new("Divider", IconKind.Minus, () => Page("Divider", "Separator.",
            new Label { Text = "Above" }, new Divider(), new Label { Text = "Below" })),

        new("Dialog", IconKind.MessageCircle, () => Page("Dialog", "Modal overlay.",
            BuildModalDemo("Open Dialog", () => new Dialog
            {
                Title = "Confirm action",
                Content = new Label { Text = "Are you sure?", Wrap = true, Width = 360 },
            }))),
        new("AlertDialog", IconKind.AlertOctagon, () => Page("AlertDialog", "Destructive-confirmation.",
            BuildModalDemo("Open AlertDialog", () => new AlertDialog
            {
                Title = "Delete this item?",
                Content = new Label { Text = "Cannot be undone.", Wrap = true, Width = 360 },
            }))),
        new("Drawer", IconKind.PanelRightOpen, () => Page("Drawer", "Side-anchored panel.",
            BuildModalDemo("Open Drawer", () => new Drawer
            {
                Side = Drawer.DrawerSide.Right,
                Extent = 320,
                Content = new Label { Text = "Drawer content.", Wrap = true, Width = 280 },
            }))),
        new("Sheet", IconKind.PanelBottomOpen, () => Page("Sheet", "Bottom-anchored sheet.",
            BuildModalDemo("Open Sheet", () => new Sheet { Content = new Label { Text = "Bottom sheet.", Wrap = true, Width = 480 } }))),
        new("Popover", IconKind.MessageSquare, () => Page("Popover", "Anchored popup.", BuildPopoverDemo())),
        new("DropdownMenu", IconKind.ChevronDown, () => Page("DropdownMenu", "Click-anchored menu.", BuildDropdownDemo())),
        new("ContextMenu", IconKind.MoreVertical, () => Page("ContextMenu", "Right-click menu.",
            new Label { Text = "Right-click anywhere." })),
        new("Menu", IconKind.Menu, () => Page("Menu", "Horizontal menubar.", BuildMenu())),
        new("Menubar", IconKind.Menu, () => Page("Menubar", "Alias of Menu.", new Menubar())),
        new("NavigationMenu", IconKind.Navigation, () => Page("NavigationMenu", "Horizontal site-nav scaffold.", new NavigationMenu())),
        new("Command", IconKind.SearchCheck, () => Page("Command", "Cmd-K palette.",
            BuildModalDemo("Open Command palette",
                () => new Command { Items = ["Go to Dashboard", "New Document", "Search Files"] }))),
        new("Tour", IconKind.Compass, () => Page("Tour", "Guided product overlay.",
            BuildModalDemo("Open Tour", () => new Tour().AddStep("Welcome", "Let's start.")))),
        new("VirtualizedDropdownMenu", IconKind.ChevronDown, () => Page("VirtualizedDropdownMenu", "Same as DropdownMenu.", BuildDropdownDemo())),

        new("PageHeader", IconKind.Layout, () => Page("PageHeader", "Breadcrumb + title + description + actions.",
            new PageHeader
            {
                Breadcrumbs = ["Dashboard", "Orders"],
                Title = "Recent Orders",
                Description = "Last 30 days.",
                Width = 720, Height = 100,
            })),
        new("BrandLogo", IconKind.Sparkles, () => Page("BrandLogo", "App logo + name.",
            new BrandLogo { Name = "Darkraise", Initial = "D", Width = 200 })),
        new("Breadcrumb", IconKind.ChevronsRight, () => Page("Breadcrumb", "Navigation trail.",
            new Breadcrumb { Items = ["Home", "Products", "Categories", "Audio"] })),
        new("LayoutHeader", IconKind.PanelTop, () => Page("LayoutHeader", "Header building block.", BuildLayoutHeader())),
        new("LayoutSwitcher", IconKind.LayoutTemplate, () => Page("LayoutSwitcher", "Live layout picker.", new LayoutSwitcher())),
        new("SidebarLayout", IconKind.PanelLeft, () => Page("SidebarLayout", "Sidebar + content.",
            new SidebarLayout
            {
                Sidebar = new Panel { Surface = SurfaceLevel.Sidebar, Width = 240 },
                Content = new Panel { Surface = SurfaceLevel.Base },
                Width = 600, Height = 200,
            })),
        new("TopNavLayout", IconKind.PanelTop, () => Page("TopNavLayout", "Header + main composite.",
            new TopNavLayout
            {
                Header = new Panel { Surface = SurfaceLevel.Header },
                Content = new Panel { Surface = SurfaceLevel.Base },
                Width = 600, Height = 240,
            })),
        new("StackedLayout", IconKind.Rows3, () => Page("StackedLayout", "Header + sub-header + content.",
            new StackedLayout
            {
                Header = new Panel { Surface = SurfaceLevel.Header },
                SubHeader = new Panel { Surface = SurfaceLevel.Surface1 },
                Content = new Panel { Surface = SurfaceLevel.Base },
                Width = 600, Height = 240,
            })),
        new("SplitPanelLayout", IconKind.Columns2, () => Page("SplitPanelLayout", "Resizable two-pane split.",
            new SplitPanelLayout
            {
                Left = new Panel { Surface = SurfaceLevel.Surface1 },
                Right = new Panel { Surface = SurfaceLevel.Surface2 },
                Width = 600, Height = 200,
            })),
        new("MobileDrawer", IconKind.Smartphone, () => Page("MobileDrawer", "Left-anchored Drawer.",
            BuildModalDemo("Open MobileDrawer",
                () => new MobileDrawer { Content = new Label { Text = "Drawer content." } }))),
        new("NotificationBell", IconKind.Bell, () => Page("NotificationBell", "Header bell with badge.",
            Row(new NotificationBell { UnreadCount = 0 },
                new NotificationBell { UnreadCount = 3 },
                new NotificationBell { UnreadCount = 128 }))),
        new("UserMenu", IconKind.User, () => Page("UserMenu", "Avatar + DropdownMenu.", BuildUserMenu())),
        new("SearchCommand", IconKind.Search, () => Page("SearchCommand", "Header search button.", new SearchCommand())),
        new("ThemeSettings", IconKind.Palette, () => Page("ThemeSettings",
            "Reusable theme-axis form. Drop into a Popover, Dialog, or settings page without re-implementing the axis wiring. Mirrors the web template's ThemeSwitcher panel body.",
            new ThemeSettings { Width = 320 })),

        new("ThemeSwitcher", IconKind.Palette, () => Page("ThemeSwitcher",
            "Icon button that opens a popover hosting a ThemeSettings panel. Click the palette glyph below to open. The demo's titlebar uses the same control.",
            new ThemeSwitcher())),
        new("ErrorLayout", IconKind.AlertOctagon, () => Page("ErrorLayout", "404 / 403 / 500 status pages.",
            new ErrorLayout { StatusCode = "404", Title = "Page not found", Description = "We couldn't find that.", Width = 720, Height = 320 })),

        new("DataGrid", IconKind.Table, () => Page("DataGrid", "Tabular data.", BuildDataGrid())),
        new("DataTable", IconKind.Table, () => Page("DataTable", "Alias on DataGrid.", BuildDataGrid())),
        new("TreeView", IconKind.ListTree, () => Page("TreeView", "Hierarchical tree.", BuildTreeView())),
        new("Pagination", IconKind.ChevronsRight, () => Page("Pagination", "Page-number control.",
            new Pagination { TotalPages = 12, CurrentPage = 3 })),
        new("Chart", IconKind.BarChart3, () => Page("Chart", "Line / Area / Bar plot.",
            new Chart { Kind = Chart.ChartKind.Line, Series = [12, 18, 14, 22, 28, 24, 32, 38, 30, 42, 48, 44], Width = 520, Height = 180 })),
        new("JsonTreeView", IconKind.Braces, () => Page("JsonTreeView", "Monospace JSON dump.",
            new JsonTreeView { Json = "{\n  \"name\": \"Darkraise\"\n}", Width = 480, Height = 120 })),
        new("QrCode", IconKind.QrCode, () => Page("QrCode", "Hash-pattern placeholder.",
            new QrCode { Text = "https://darkraise.dev", Width = 160, Height = 160 })),
        new("SignaturePad", IconKind.PenLine, () => Page("SignaturePad", "Click + drag to draw.",
            new SignaturePad { Width = 480, Height = 160 })),
        new("ImageCropper", IconKind.Crop, () => Page("ImageCropper", "Frame + corner handles.",
            new ImageCropper { AspectRatio = 16f / 9f, Width = 320, Height = 240 })),
        new("ImageEditor", IconKind.Image, () => Page("ImageEditor", "Editor surface placeholder.",
            new ImageEditor { Width = 480, Height = 320 })),
        new("Calendar", IconKind.CalendarDays, () => Page("Calendar", "Month-grid calendar.",
            new Calendar { Width = 320, Height = 280 })),
        new("DatePicker", IconKind.CalendarDays, () => Page("DatePicker", "Text input with Calendar popup.",
            new DatePicker { Width = 200 })),

        new("Clipboard", IconKind.Clipboard, () => Page("Clipboard", "Read-only text + copy.",
            new Clipboard { Text = "https://darkraise.dev/share/abc123" })),
        new("Timer", IconKind.Timer, () => Page("Timer", "Countdown display.", BuildTimer())),
        new("Marquee", IconKind.ChevronsRight, () => Page("Marquee", "Scrolling text ticker.",
            new Marquee { Text = "Breaking — Win32UI ships 122+ controls.    ", PixelsPerSecond = 40, Width = 520, Height = 24 })),
        new("Highlight", IconKind.Highlighter, () => Page("Highlight", "Text with matched substring highlighted.",
            new Highlight { Text = "The quick brown fox jumps over the lazy dog", Query = "brown", Width = 520 })),
        new("DownloadTrigger", IconKind.Download, () => Page("DownloadTrigger", "Button that emits DownloadRequested.",
            new DownloadTrigger { Text = "Download notes.txt", FileName = "notes.txt", Data = System.Text.Encoding.UTF8.GetBytes("Hello.") })),
        new("Animate", IconKind.Zap, () => Page("Animate", "CSS-style animation wrapper.",
            new Animate { Type = AnimationType.Spin, Duration = System.TimeSpan.FromSeconds(2), Child = new Icon { Kind = IconKind.LoaderCircle, IconSize = 24 } })),
        new("Icon", IconKind.Sparkles, () => Page("Icon", "Lucide-style icon glyphs.",
            Row(new Icon { Kind = IconKind.Heart, IconSize = 24 },
                new Icon { Kind = IconKind.Star, IconSize = 24 },
                new Icon { Kind = IconKind.Bell, IconSize = 24 },
                new Icon { Kind = IconKind.Settings, IconSize = 24 },
                new Icon { Kind = IconKind.Search, IconSize = 24 }))),
        new("StatusBar", IconKind.PanelBottom, () => Page("StatusBar", "Bottom status strip.",
            new StatusBar { Width = 520, Height = 28 })),
        new("ToolBar", IconKind.Wrench, () => Page("ToolBar", "Horizontal action toolbar.", BuildToolBar())),
        new("TabControl", IconKind.Layers, () => Page("TabControl", "Tabbed page navigation.", BuildTabs())),
        new("ScrollViewer", IconKind.ScrollText, () => Page("ScrollViewer", "Scrollable content host.", BuildScroll())),

        new("Box", IconKind.Box, () => Page("Box", "Padded surface.", BuildLpcBox())),
        new("Stack", IconKind.Layers, () => Page("Stack", "Vertical layout primitive.", BuildLpcStack())),
        new("Inline", IconKind.AlignHorizontalDistributeCenter, () => Page("Inline", "Horizontal counterpart of Stack.", BuildLpcInline())),
        new("Center", IconKind.AlignCenter, () => Page("Center", "Centres a single child.", BuildLpcCenter())),
        new("Container", IconKind.Container, () => Page("Container", "Max-width centred container.", BuildLpcContainer())),
        new("Section", IconKind.Bookmark, () => Page("Section", "Vertical section wrapper.", BuildLpcSection())),
        new("Grid", IconKind.LayoutGrid, () => Page("Grid", "Equal-column grid.", BuildLpcGrid())),
        new("AspectRatio", IconKind.Maximize, () => Page("AspectRatio", "Fixed aspect ratio constraint.", BuildAspectRatio())),

        // ─── Primitives ───
        new("Label", IconKind.Type, () => Page("Label", "Static text. Supports font-size kind, weight, theme colour, wrap.",
            new Label { Text = "Default label" },
            new Label { Text = "Large + bold", FontSizeKind = FontSize.Lg, FontWeight = 700 },
            new Label { Text = "Muted footnote", TextColor = ThemeColor.Muted },
            new Label { Text = "Primary accent", TextColor = ThemeColor.Primary, FontWeight = 600 },
            new Label { Text = "Wrapped paragraph. " + new string('a', 80) + " continues across lines.", Wrap = true, Width = 480 })),

        new("Panel", IconKind.Box, () => Page("Panel", "Generic container — the canonical UsesBoxModel ContainerControl. Surfaces, borders, padding, and a Layout slot.",
            BuildPanelDemo())),

        new("Spacer", IconKind.Minus, () => Page("Spacer", "Fixed-size blank gap inserted into a Stack or Inline. Useful for splitting groups.",
            BuildSpacerDemo())),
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
        tg.AddOption("Left"); tg.AddOption("Center", true); tg.AddOption("Right");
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
        cb.Items.Add("Apples"); cb.Items.Add("Bananas"); cb.Items.Add("Cherries"); cb.Items.Add("Dates");
        return cb;
    }

    private static Control BuildMultiSelect()
    {
        var ms = new MultiSelect { Width = 280 };
        ms.Items.Add("Red"); ms.Items.Add("Green"); ms.Items.Add("Blue"); ms.Items.Add("Yellow");
        return ms;
    }

    private static Control BuildListBox()
    {
        var lb = new ListBox { Width = 240, Height = 160 };
        lb.Items.Add("Apples"); lb.Items.Add("Bananas"); lb.Items.Add("Cherries"); lb.Items.Add("Dates"); lb.Items.Add("Elderberries");
        return lb;
    }

    private static Control BuildSegmented()
    {
        var s = new SegmentedControl { Width = 320 };
        s.Items.Add("Day"); s.Items.Add("Week"); s.Items.Add("Month"); s.Items.Add("Year");
        return s;
    }

    private static Control BuildCascade()
    {
        var cs = new CascadeSelect();
        cs.SetLevels(
            _ => new[] { "United States", "Canada", "Mexico" },
            path => path.Length == 0 ? System.Array.Empty<string>() : path[0] switch
            {
                "United States" => new[] { "California", "Texas", "New York" },
                "Canada" => new[] { "Ontario", "Quebec", "British Columbia" },
                _ => System.Array.Empty<string>(),
            });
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
        card.Add(new Label { Text = "Card Title", FontSizeKind = FontSize.Lg, FontWeight = 700 });
        card.Add(new Label { Text = "Padded surface with border + shadow.", Wrap = true });
        card.Add(new Button { Text = "Action" });
        return card;
    }

    private static Control BuildAccordion()
    {
        var a = new Accordion { SingleExpansion = true };
        a.AddPane("General", new Label { Text = "App-wide preferences.", Wrap = true, Width = 480 }, startOpen: true);
        a.AddPane("Notifications", new Label { Text = "Email and push toggles.", Wrap = true, Width = 480 });
        a.AddPane("Security", new Label { Text = "Two-factor auth.", Wrap = true, Width = 480 });
        a.Width = 540; a.Height = 240;
        return a;
    }

    private static Control BuildFrame()
    {
        var f = new Frame { Width = 480, Height = 120 };
        f.Add(new Label { Text = "Inside a Frame", HAlign = 1 });
        return f;
    }

    private static Control BuildFloating()
    {
        var host = new Panel { Surface = SurfaceLevel.Surface1, Width = 520, Height = 200 };
        host.Add(new FloatingPanel { Title = "Drag me", X = 40, Y = 30, Width = 220, Height = 120 });
        return host;
    }

    private static Control BuildCarousel()
    {
        var c = new Carousel { Width = 520, Height = 180 };
        c.Add(new Panel { Surface = SurfaceLevel.Surface2 });
        c.Add(new Panel { Surface = SurfaceLevel.Surface1 });
        c.Add(new Panel { Surface = SurfaceLevel.Surface3 });
        c.ActiveIndex = 0;
        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();
        var stack = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Vertical, 8) };
        stack.Add(c);
        var ctrlRow = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Horizontal, 6) };
        ctrlRow.Add(prev); ctrlRow.Add(next);
        stack.Add(ctrlRow);
        return stack;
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
                    if (cursor is Window win) { w = win; break; }
                    cursor = cursor.Parent;
                }
                if (w is not null) { w.Add(modal); attached = true; }
            }
            switch (modal)
            {
                case Dialog d: d.IsOpen = true; break;
                case Drawer dw: dw.IsOpen = true; break;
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
        _ = new HoverCard { Target = label, Content = new Label { Text = "Octocat\nGitHub mascot", Wrap = true, Width = 220 } };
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

    private static Control BuildDataGrid()
    {
        var dg = new DataGrid { Width = 520, Height = 200 };
        dg.Columns.Add(new DataGridColumn { Header = "Name", Width = 160 });
        dg.Columns.Add(new DataGridColumn { Header = "Email", Width = 220 });
        dg.Columns.Add(new DataGridColumn { Header = "Role", Width = 120 });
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
        var row = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Horizontal, 6), Width = 480 };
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
        var inner = new Panel { Padding = new Padding(0), Layout = new StackLayout(Orientation.Vertical, 8), Width = 480 };
        for (int i = 0; i < 30; i++) inner.Add(new Label { Text = $"Line {i + 1}" });
        var sv = new ScrollViewer { Width = 520, Height = 200 };
        sv.Add(inner);
        return sv;
    }

    private static Control BuildLpcBox()
    {
        var box = new LPC.Box { Spacing = LPC.Box.BoxPadding.Md, Variant = LPC.Box.BoxSurfaceVariant.Card, Rounded = LPC.Box.BoxRounded.Md, Bordered = true, Width = 320 };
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
        var host = new Panel { Surface = SurfaceLevel.Surface1, Width = 320, Height = 120 };
        var c = new LPC.Center { Width = 320, Height = 120 };
        c.Add(new Button { Text = "Centered" });
        host.Add(c);
        return host;
    }

    private static Control BuildLpcContainer()
    {
        var c = new LPC.Container { Size = LPC.Container.ContainerSize.Md, Width = 800 };
        c.Add(new LPC.Box { Spacing = LPC.Box.BoxPadding.Md, Bordered = true, Variant = LPC.Box.BoxSurfaceVariant.Muted });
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
        var g = new LPC.Grid { Cols = LPC.Grid.GridCols.Cols3, Gap = LPC.Grid.GridGap.Md, Width = 480 };
        for (int i = 0; i < 6; i++) g.Add(new LPC.Box { Spacing = LPC.Box.BoxPadding.Sm, Variant = LPC.Box.BoxSurfaceVariant.Muted, Height = 60 });
        return g;
    }

    private static Control BuildAspectRatio()
    {
        var ar = new AspectRatio { Ratio = 16f / 9f, Width = 320 };
        ar.Add(new Panel { Surface = SurfaceLevel.Surface2 });
        return ar;
    }
}
