using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// design-system.md §6 over every Tab stop: each control is hosted in a never-shown window, its stops are walked as
/// Tab walks them, and each stop must paint a focus mark when focus-visible that it does not paint when focused by a
/// pointer, with that mark inside the clip it is painted under.
/// </summary>
[Collection("ThemeManager")]
public class FocusRingSweepTests
{
    private const int W = 480;
    private const int H = 320;

    public FocusRingSweepTests() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index) =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"subject {index}",
            "Ada Lovelace",
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static Menu PopulatedMenu()
    {
        var menu = new Menu();
        foreach (var title in new[] { "File", "Edit" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item" });
            menu.Items.Add(top);
        }
        return menu;
    }

    private static TreeView PopulatedTree()
    {
        var tree = new TreeView();
        var root = new TreeNode { Text = "Root" };
        root.Children.Add(new TreeNode { Text = "Child" });
        tree.Nodes.Add(root);
        return tree;
    }

    private static DataGrid Grid(bool populated)
    {
        var grid = new DataGrid();
        grid.Columns.Add(new DataGridColumn { Header = "Name", Width = 200 });
        if (populated)
            grid.ItemsSource = new List<object> { "Alice", "Bob" };
        return grid;
    }

    private static TabControl Tabs(bool populated)
    {
        var tabs = new TabControl();
        if (populated)
        {
            tabs.AddTab(new TabItem { Header = "One", Content = new Panel() });
            tabs.AddTab(new TabItem { Header = "Two", Content = new Panel() });
        }
        return tabs;
    }

    private static ListBox List(bool populated, bool showBorder)
    {
        var list = new ListBox { ShowBorder = showBorder };
        if (populated)
            list.Items.AddRange(["one", "two"]);
        return list;
    }

    private static LogView Log(bool populated)
    {
        var log = new LogView();
        if (populated)
            log.Append(new LogViewLine(LogViewLevel.Info, "first"));
        return log;
    }

    private static Chart PopulatedChart()
    {
        var chart = new Chart
        {
            Kind = Chart.ChartKind.Bar,
            Labels = ["Jan", "Feb"],
            Height = 160,
        };
        chart.AddSeries(new ChartSeries("Revenue", [1.0, 2.0]));
        return chart;
    }

    private static Carousel PopulatedCarousel()
    {
        var carousel = new Carousel { Height = 160 };
        carousel.Add(new Panel());
        carousel.Add(new Panel());
        return carousel;
    }

    private static Accordion PopulatedAccordion()
    {
        var accordion = new Accordion();
        accordion.AddPane("One", new Panel { Height = 10 }, startOpen: false);
        accordion.AddPane("Two", new Panel { Height = 10 }, startOpen: false);
        return accordion;
    }

    private static FilterChipGroup PopulatedChipGroup()
    {
        var group = new FilterChipGroup();
        group.AddChip(new FilterChip { Text = "One" });
        group.AddChip(new FilterChip { Text = "Two" });
        return group;
    }

    private static ToolBar PopulatedToolBar()
    {
        var bar = new ToolBar();
        bar.AddButton("Run");
        bar.AddToggle("Wrap");
        return bar;
    }

    private static (string Case, Func<Control> Build)[] One(Func<Control> build) => [("default", build)];

    private static (string Case, Func<Control> Build)[] Items(Func<Control> populated, Func<Control> empty) =>
        [("populated", populated), ("empty", empty)];

    /// <summary>Every type swept, with each instance it is swept as.</summary>
    internal static readonly IReadOnlyDictionary<Type, (string Case, Func<Control> Build)[]> Factories = new Dictionary<
        Type,
        (string Case, Func<Control> Build)[]
    >
    {
        [typeof(Accordion)] = One(PopulatedAccordion),
        [typeof(AdornedInput)] = One(() => new AdornedInput()),
        [typeof(AlphaSlider)] = One(() => new AlphaSlider()),
        [typeof(AngleSlider)] = One(() => new AngleSlider()),
        [typeof(Breadcrumb)] = Items(
            () => new Breadcrumb { Items = [new BreadcrumbItem("Home"), new BreadcrumbItem("Docs")] },
            () => new Breadcrumb()
        ),
        [typeof(Button)] = One(() => new Button { Text = "OK" }),
        [typeof(Calendar)] = One(() => new Calendar()),
        [typeof(Carousel)] = One(PopulatedCarousel),
        [typeof(CascadeSelect)] = One(() => new CascadeSelect()),
        [typeof(Chart)] = One(PopulatedChart),
        [typeof(CheckBox)] = One(() => new CheckBox { Text = "Check" }),
        [typeof(ClipTimeline)] = One(() => new ClipTimeline()),
        [typeof(CodeDisplay)] = One(() => new CodeDisplay()),
        [typeof(Collapsible)] =
        [
            (
                "titled",
                () =>
                    new Collapsible
                    {
                        Title = "Pane",
                        Content = new Panel { Height = 10 },
                    }
            ),
            ("untitled", () => new Collapsible { Content = new Panel { Height = 10 } }),
        ],
        [typeof(ColorPicker)] = One(() => new ColorPicker()),
        [typeof(ColorSpectrum)] = One(() => new ColorSpectrum()),
        [typeof(ColorSwatchButton)] = One(() => new ColorSwatchButton()),
        [typeof(ComboBox)] = One(() => new ComboBox()),
        [typeof(CommitGraph)] = Items(
            () => new CommitGraph { Rows = Enumerable.Range(0, 3).Select(Row).ToArray() },
            () => new CommitGraph()
        ),
        [typeof(DataGrid)] = Items(() => Grid(populated: true), () => Grid(populated: false)),
        [typeof(DateInput)] = One(() => new DateInput()),
        [typeof(DatePicker)] = One(() => new DatePicker()),
        [typeof(DiffView)] = One(() => new DiffView()),
        [typeof(FilterChip)] = One(() => new FilterChip { Text = "Chip" }),
        [typeof(FilterChipGroup)] = One(PopulatedChipGroup),
        [typeof(HotkeyInput)] = One(() => new HotkeyInput()),
        [typeof(HueSlider)] = One(() => new HueSlider()),
        [typeof(ImageInspector)] = One(() => new ImageInspector()),
        [typeof(InputGroup)] = One(() => new InputGroup()),
        [typeof(InputOTP)] = One(() => new InputOTP()),
        [typeof(ListBox)] =
        [
            ("populated", () => List(populated: true, showBorder: true)),
            ("empty", () => List(populated: false, showBorder: true)),
            ("populated borderless", () => List(populated: true, showBorder: false)),
            ("empty borderless", () => List(populated: false, showBorder: false)),
        ],
        [typeof(LogView)] = Items(() => Log(populated: true), () => Log(populated: false)),
        [typeof(Menu)] = Items(PopulatedMenu, () => new Menu()),
        [typeof(MergePanes)] = One(() => new MergePanes()),
        [typeof(MergeView)] = One(() => new MergeView()),
        [typeof(ModelInspector)] = One(() => new ModelInspector()),
        [typeof(ModelView)] = One(() => new ModelView()),
        [typeof(MultiSelect)] = One(() => new MultiSelect()),
        [typeof(NavItem)] = One(() => new NavItem(IconKind.Folder, "Documents")),
        [typeof(NodeGraph)] = One(() => new NodeGraph { Height = 240 }),
        [typeof(NotificationBell)] = One(() => new NotificationBell()),
        [typeof(NumberInput)] = One(() => new NumberInput()),
        [typeof(Pagination)] = Items(() => new Pagination { TotalPages = 5 }, () => new Pagination()),
        [typeof(PasswordInput)] = One(() => new PasswordInput()),
        [typeof(RadioButton)] = One(() => new RadioButton { Text = "Radio" }),
        [typeof(RadioGroup)] = One(() => new RadioGroup().AddOption("One", "1").AddOption("Two", "2")),
        [typeof(RangeSlider)] = One(() => new RangeSlider()),
        [typeof(RatingGroup)] = One(() => new RatingGroup()),
        [typeof(ScrubField)] = One(() => new ScrubField()),
        [typeof(SegmentedControl)] = Items(
            () =>
            {
                var segments = new SegmentedControl();
                segments.AddItem("One");
                segments.AddItem("Two");
                return segments;
            },
            () => new SegmentedControl()
        ),
        [typeof(Sidebar)] = One(() => new Sidebar()),
        [typeof(SidebarItem)] = One(() => new SidebarItem(IconKind.House, "Home")),
        [typeof(SignaturePad)] = One(() => new SignaturePad { Height = 120 }),
        [typeof(Slider)] = One(() => new Slider()),
        [typeof(SplitButton)] = One(() => new SplitButton { Text = "Run" }),
        [typeof(Swap)] = One(() => new Swap { Width = 32, Height = 32 }),
        [typeof(TabControl)] = Items(() => Tabs(populated: true), () => Tabs(populated: false)),
        [typeof(TagsInput)] = One(() => new TagsInput()),
        [typeof(Textarea)] = One(() => new Textarea()),
        [typeof(TextBox)] = One(() => new TextBox()),
        [typeof(ThemeModeToggle)] = One(() => new ThemeModeToggle()),
        [typeof(ThemeSettings)] = One(() => new ThemeSettings()),
        [typeof(ThemeSwitcher)] = One(() => new ThemeSwitcher()),
        [typeof(TimelineStrip)] = Items(
            () =>
                new TimelineStrip
                {
                    Items =
                    [
                        new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                        new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
                    ],
                },
            () => new TimelineStrip()
        ),
        [typeof(ThumbnailGrid)] = One(() => new ThumbnailGrid()),
        [typeof(TimePicker)] = One(() => new TimePicker()),
        [typeof(Toggle)] = One(() => new Toggle()),
        [typeof(ToggleSwitch)] = One(() => new ToggleSwitch()),
        [typeof(ToolBar)] = One(PopulatedToolBar),
        [typeof(TreeView)] = Items(PopulatedTree, () => new TreeView()),
        [typeof(WaveformView)] = One(() => new WaveformView()),
        [typeof(WebView)] = One(() => new WebView()),
    };

    private const string NoTabStop = "no Tab stop";

    /// <summary>Public control types not swept, each with why.</summary>
    internal static readonly IReadOnlyDictionary<Type, string> Excluded = new Dictionary<Type, string>
    {
        [typeof(Alert)] = NoTabStop,
        [typeof(AlertDialog)] = "a modal overlay; its footer buttons are Button, swept through it",
        [typeof(Animate)] = NoTabStop,
        [typeof(AppBar)] = "a layout container; its children are swept as their own types",
        [typeof(AppShell)] = "a layout container; its children are swept as their own types",
        [typeof(AsyncContent)] = "a layout container; its content is swept as its own type",
        [typeof(Avatar)] = NoTabStop,
        [typeof(AvatarGroup)] = NoTabStop,
        [typeof(Badge)] = NoTabStop,
        [typeof(Banner)] = NoTabStop,
        [typeof(Border)] = "a layout container; its child is swept as its own type",
        [typeof(ButtonGroup)] = "a layout container; its buttons are Button, swept through it",
        [typeof(Card)] = "a layout container; its children are swept as their own types",
        [typeof(CardHead)] = NoTabStop,
        [typeof(CircularProgressBar)] = NoTabStop,
        [typeof(ContainerControl)] = "the container base; its subclasses are swept as their own types",
        [typeof(CountdownTimer)] = NoTabStop,
        [typeof(DateRangePicker)] = NoTabStop,
        [typeof(Divider)] = NoTabStop,
        [typeof(DockPane)] = "a layout container; its children are swept as their own types",
        [typeof(Drawer)] = "an overlay, hidden until a host opens it; its content is swept as its own types",
        [typeof(DropdownMenu)] = NoTabStop,
        [typeof(EmptyState)] = NoTabStop,
        [typeof(Field)] = "a layout container; its input is swept as its own type",
        [typeof(FormGrid)] = "a layout container; its children are swept as their own types",
        [typeof(GraphPanel)] = "a part of NodeGraph, swept through it",
        [typeof(Highlight)] = NoTabStop,
        [typeof(HoverCard)] = NoTabStop,
        [typeof(Icon)] = NoTabStop,
        [typeof(Image)] = NoTabStop,
        [typeof(ImageView)] = NoTabStop,
        [typeof(Kbd)] = NoTabStop,
        [typeof(Label)] = NoTabStop,
        [typeof(Controls.LayoutPrimitives.Box)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.Center)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.DockPanel)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.Grid)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.GridPanel)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.Inline)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.StackPanel)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.UniformGrid)] = "a layout container; its children are swept as their own types",
        [typeof(Controls.LayoutPrimitives.WrapPanel)] = "a layout container; its children are swept as their own types",
        [typeof(Marquee)] = NoTabStop,
        [typeof(ModalDialog)] = "a modal overlay; its body and footer controls are swept as their own types",
        [typeof(NavigationHost)] = "a layout container; its pages are swept as their own types",
        [typeof(NotificationBanner)] = NoTabStop,
        [typeof(NotificationCard)] = NoTabStop,
        [typeof(NumberInputStepper)] = "a part of NumberInput, swept through it",
        [typeof(Panel)] = "a layout container; its children are swept as their own types",
        [typeof(Popover)] = NoTabStop,
        [typeof(ProgressBar)] = NoTabStop,
        [typeof(QrCode)] = NoTabStop,
        [typeof(Resizable)] = "a layout container; its panes are swept as their own types",
        [typeof(ScrollViewer)] = "a scroll container; its content is swept as its own types",
        [typeof(SettingRow)] = "a layout container; its control is swept as its own type",
        [typeof(Sheet)] = "an overlay, hidden until a host opens it; its content is swept as its own types",
        [typeof(SidebarSection)] = "a layout container; its items are SidebarItem, swept through it",
        [typeof(Skeleton)] = NoTabStop,
        [typeof(SpacerControl)] = NoTabStop,
        [typeof(SpectrogramView)] = NoTabStop,
        [typeof(Spinner)] = NoTabStop,
        [typeof(Stat)] = NoTabStop,
        [typeof(StatusBar)] = NoTabStop,
        [typeof(StatusBarItem)] = NoTabStop,
        [typeof(Steps)] = NoTabStop,
        [typeof(SystemCaptionButton)] = NoTabStop,
        [typeof(Toast)] = NoTabStop,
        [typeof(Tooltip)] = NoTabStop,
        [typeof(Transition)] = NoTabStop,
        [typeof(WindowTitleBar)] = NoTabStop,
    };

    /// <summary>Excluded types with no public parameterless constructor, built as their own factories build them
    /// (without the <c>Show</c> factories, which open a window).</summary>
    private static readonly Dictionary<Type, Func<Control>> ExcludedBuilders = new Dictionary<Type, Func<Control>>
    {
        [typeof(AsyncContent)] = () =>
            (Control)
                Activator.CreateInstance(
                    typeof(AsyncContent),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                    null,
                    [new Panel()],
                    null
                )!,
        [typeof(GraphPanel)] = () => new GraphPanel(GraphPanelPosition.TopLeft, new Panel()),
        [typeof(NotificationBanner)] = () => (Control)Activator.CreateInstance(typeof(NotificationBanner), nonPublic: true)!,
        [typeof(SidebarSection)] = () => new SidebarSection("Section"),
        [typeof(SpacerControl)] = () => new SpacerControl(8),
        [typeof(SystemCaptionButton)] = () => new SystemCaptionButton(SystemCaptionButtonKind.Minimize),
        [typeof(Toast)] = () => (Control)Activator.CreateInstance(typeof(Toast), nonPublic: true)!,
    };

    private static Control? Probe(Type type) =>
        ExcludedBuilders.TryGetValue(type, out var build) ? build()
        : type.GetConstructor(Type.EmptyTypes) is not null ? (Control)Activator.CreateInstance(type)!
        : null;

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var (type, cases) in Factories.OrderBy(entry => entry.Key.Name))
        foreach (var (name, _) in cases)
            data.Add($"{type.Name} / {name}");
        return data;
    }

    private static Control Build(string caseName)
    {
        var (typeName, name) = (caseName.Split(" / ")[0], caseName.Split(" / ")[1]);
        return Factories.Single(entry => entry.Key.Name == typeName).Value.Single(c => c.Case == name).Build();
    }

    /// <summary>
    /// C4: every recorded rectangle painted in a focus colour — the theme's <c>BorderFocus</c> or primary, the
    /// default ring's halo or inner colour, or <paramref name="controlRing"/>'s when given.
    /// </summary>
    internal static IReadOnlyList<RecordingDrawingContext.RecordedRect> FocusMarks(
        RecordingDrawingContext recording,
        FocusRing? controlRing = null
    )
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Default(tokens);
        var colours = new HashSet<Color> { tokens.BorderFocus, tokens.Primary.Base, ring.Color };
        if (ring.InnerColor is { } inner)
            colours.Add(inner);
        if (controlRing is { } own)
        {
            colours.Add(own.Color);
            if (own.InnerColor is { } ownInner)
                colours.Add(ownInner);
        }
        return recording.Rects.Where(rect => colours.Contains(rect.Color)).ToList();
    }

    // An outline is visible only along its stroke, so it counts as inside its clip when one of its four stroke bands
    // is; a ring stroked just outside a clip its bounding box overlaps is invisible. A fill counts by its own rectangle.
    private static bool IsInsideClip(RecordingDrawingContext.RecordedRect mark)
    {
        if (mark.ActiveClip is not { } clip)
            return true;
        if (!mark.Op.StartsWith("Draw", StringComparison.Ordinal) && !mark.Op.StartsWith("Stroke", StringComparison.Ordinal))
            return Overlaps(mark.X, mark.Y, MathF.Max(mark.W, 1f), MathF.Max(mark.H, 1f), clip);
        float t = MathF.Max(mark.Thickness, 1f);
        float half = t / 2f;
        return Overlaps(mark.X - half, mark.Y - half, mark.W + t, t, clip)
            || Overlaps(mark.X - half, mark.Y + mark.H - half, mark.W + t, t, clip)
            || Overlaps(mark.X - half, mark.Y - half, t, mark.H + t, clip)
            || Overlaps(mark.X + mark.W - half, mark.Y - half, t, mark.H + t, clip);
    }

    private static bool Overlaps(float x, float y, float w, float h, (float X, float Y, float W, float H) clip) =>
        MathF.Min(x + w, clip.X + clip.W) > MathF.Max(x, clip.X) && MathF.Min(y + h, clip.Y + clip.H) > MathF.Max(y, clip.Y);

    private static (Window Window, int Height) Host(Control control)
    {
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical) };
        body.Add(control);
        var window = new Window { Width = W, Height = H };
        window.Add(body);
        window.AttachInputForHostTest();
        // A never-shown window has no client rectangle to fill its body to, so the body is laid out directly. The
        // renderer culls what lies below the paint height, so a taller control is painted at its own height.
        body.LayOutForHostTest(W, H);
        int height = Math.Max(H, control.Y + control.Height);
        if (height > H)
            body.LayOutForHostTest(W, height);
        return (window, height);
    }

    private static bool HasAStop(Control control)
    {
        var window = new Window { Width = W, Height = H };
        window.Add(control);
        window.AttachInputForHostTest();
        return window.MoveFocusForHostTest() is not null;
    }

    private static List<Control> Stops(Window window)
    {
        var stops = new List<Control>();
        while (stops.Count < 64 && window.MoveFocusForHostTest() is { } stop && !stops.Contains(stop.Control))
            stops.Add(stop.Control);
        return stops;
    }

    private static RecordingDrawingContext Paint(Window window, int height)
    {
        var recording = new RecordingDrawingContext();
        window.RenderForHostTest(recording, W, height);
        return recording;
    }

    private static (string Op, float X, float Y, float W, float H, Color Color, float Thickness) Key(
        RecordingDrawingContext.RecordedRect rect
    ) => (rect.Op, rect.X, rect.Y, rect.W, rect.H, rect.Color, rect.Thickness);

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryTabStop_PaintsARingInsideItsClipOnlyWhenFocusVisible(string caseName)
    {
        var (window, height) = Host(Build(caseName));
        var stops = Stops(window);
        Assert.NotEmpty(stops);

        var failures = new List<string>();
        for (int i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            window.SetFocus(stop, focusVisible: true);
            var ringOwn = stop.CurrentBoxStyle.FocusRing;
            var visible = FocusMarks(Paint(window, height), ringOwn);
            window.SetFocus(stop, focusVisible: false);
            var hidden = FocusMarks(Paint(window, height), ringOwn).Select(Key).ToHashSet();

            var ring = visible.Where(mark => !hidden.Contains(Key(mark))).ToList();
            var label = $"stop {i} {stop.GetType().Name} at ({stop.X},{stop.Y},{stop.Width},{stop.Height})";
            if (ring.Count == 0)
                failures.Add($"{label}: no focus mark only while focus-visible");
            else if (!ring.Any(IsInsideClip))
                failures.Add($"{label}: every ring mark lies outside its clip ({ring[0].ActiveClip})");
        }

        Assert.True(failures.Count == 0, $"{caseName}:\n{string.Join("\n", failures)}");
    }

    [Fact]
    public void EveryPublicControlType_IsInTheSweepOrExcludedWithAReason()
    {
        var types = typeof(Control)
            .Assembly.GetTypes()
            .Where(type => type.IsPublic && !type.IsAbstract && typeof(Control).IsAssignableFrom(type))
            .Where(type => !typeof(Window).IsAssignableFrom(type))
            .ToList();

        var missing = types.Where(type => !Factories.ContainsKey(type) && !Excluded.ContainsKey(type)).Select(t => t.FullName);
        var unreasoned = Excluded.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => entry.Key.FullName);
        var probes = Excluded.Keys.ToDictionary(type => type, Probe);
        var unprobed = probes.Where(probe => probe.Value is null).Select(probe => probe.Key.FullName);
        var excludedWithAStop = probes
            .Where(probe => probe.Value is { } control && HasAStop(control))
            .Select(probe => probe.Key.FullName);

        Assert.Empty(missing);
        Assert.Empty(unreasoned);
        Assert.True(!unprobed.Any(), "no parameterless constructor: " + string.Join(", ", unprobed));
        Assert.True(!excludedWithAStop.Any(), "excluded but a Tab stop: " + string.Join(", ", excludedWithAStop));
    }

    [Fact]
    public void ARingStrokedJustOutsideItsClip_IsNotInsideIt()
    {
        var outside = new RecordingDrawingContext.RecordedRect(
            "DrawRectangle",
            -2f,
            -2f,
            14f,
            14f,
            default,
            Thickness: 1f,
            ActiveClip: (0f, 0f, 10f, 10f)
        );

        Assert.False(IsInsideClip(outside));
        Assert.True(IsInsideClip(outside with { X = 1f, Y = 1f, W = 8f, H = 8f }));
    }

    [Fact]
    public void AnEmptyRadioGroup_IsATabStopOnlyOnceItHasAnOption()
    {
        var group = new RadioGroup();
        Assert.False(HasAStop(group));

        Assert.True(HasAStop(new RadioGroup().AddOption("One", "1")));
    }

    [Fact]
    public void ATabControl_MovesItsRing_WhenItsTabCountChangesWhileFocusVisible()
    {
        var tabs = Tabs(populated: false);
        var (window, _) = Host(tabs);
        window.SetFocus(tabs, focusVisible: true);
        Assert.NotNull(tabs.CurrentBoxStyle.FocusRing);

        var tab = new TabItem { Header = "One", Content = new Panel() };
        tabs.AddTab(tab);
        Assert.Null(tabs.CurrentBoxStyle.FocusRing);

        tabs.RemoveTab(tab);
        Assert.NotNull(tabs.CurrentBoxStyle.FocusRing);
    }

    private static (Window Window, int Height) FocusVisibleAndPainted(Menu menu)
    {
        var (window, height) = Host(menu);
        window.SetFocus(menu, focusVisible: true);
        Paint(window, height);
        return (window, height);
    }

    [Fact]
    public void A_focused_empty_menu_bar_that_gains_items_drops_its_ring()
    {
        var menu = new Menu();
        FocusVisibleAndPainted(menu);
        Assert.NotNull(menu.CurrentBoxStyle.FocusRing);

        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Invalidate();

        Assert.Null(menu.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void A_focused_menu_bar_that_loses_all_items_gains_its_ring_inside_the_dirty_rectangle()
    {
        var menu = PopulatedMenu();
        var (window, height) = FocusVisibleAndPainted(menu);
        Assert.Null(menu.CurrentBoxStyle.FocusRing);
        window.TakePendingInvalidation();

        menu.Items.Clear();
        menu.Invalidate();

        var ring = menu.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        int reach = (int)MathF.Ceiling(ring.Value.Offset + ring.Value.Width);
        var (x, y) = (0, 0);
        for (Control? c = menu; c is not null and not Window; c = c.Parent)
            (x, y) = (x + c.X, y + c.Y);
        int left = x - reach,
            top = y - reach,
            right = x + menu.Width + reach,
            bottom = y + menu.Height + reach;
        (left, top, right, bottom) = (Math.Max(left, 0), Math.Max(top, 0), Math.Min(right, W), Math.Min(bottom, height));
        for (var (ancestor, ox, oy) = (menu.Parent, x - menu.X, y - menu.Y); ancestor is not null and not Window; )
        {
            if (ancestor.CurrentBoxStyle.ClipChildren)
                (left, top, right, bottom) = (
                    Math.Max(left, ox),
                    Math.Max(top, oy),
                    Math.Min(right, ox + ancestor.Width),
                    Math.Min(bottom, oy + ancestor.Height)
                );
            (ox, oy) = (ox - ancestor.X, oy - ancestor.Y);
            ancestor = ancestor.Parent;
        }

        var (dirty, whole) = window.TakePendingInvalidation();
        Assert.False(whole);
        Assert.NotNull(dirty);
        var d = dirty.Value;
        Assert.True(
            left >= d.Left && top >= d.Top && right <= d.Right && bottom <= d.Bottom,
            $"dirty {d} does not hold the ring's extent ({left}, {top})-({right}, {bottom})"
        );
    }

    [Fact]
    public void An_empty_menu_bar_rendered_after_gaining_items_paints_no_ring()
    {
        var menu = new Menu();
        var (window, height) = Host(menu);
        window.SetFocus(menu, focusVisible: true);
        Assert.NotEmpty(FocusMarks(Paint(window, height)));

        menu.Items.Add(new MenuItem { Text = "File" });
        var recording = new RecordingDrawingContext();
        VisualTreeRenderer.Render(window, recording, W, height);

        Assert.Null(menu.CurrentBoxStyle.FocusRing);
        Assert.Empty(FocusMarks(recording));
    }
}
