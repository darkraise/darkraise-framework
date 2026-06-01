namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Static factory for creating controls via the fluent builder API.
/// </summary>
public static class View
{
    // ── Primitives ──

    public static LabelBuilder Label(string text = "") => new(text);

    public static ButtonBuilder Button(string text = "") => new(text);

    public static TextBoxBuilder TextBox() => new();

    public static CheckBoxBuilder CheckBox(string text = "") => new(text);

    public static RadioButtonBuilder RadioButton(string text = "") => new(text);

    public static ProgressBarBuilder ProgressBar() => new();

    public static SliderBuilder Slider() => new();

    public static ToggleSwitchBuilder ToggleSwitch() => new();

    public static SegmentedControlBuilder SegmentedControl() => new();

    public static IconBuilder Icon(IconKind kind) => new(kind);

    public static ComboBoxBuilder ComboBox() => new();

    public static MultiSelectBuilder MultiSelect() => new();

    public static ListBoxBuilder ListBox() => new();

    public static DataGridBuilder DataGrid() => new();

    public static TreeViewBuilder TreeView() => new();

    public static MenuBuilder Menu(params MenuItem[] items) => new(items);

    public static ToolBarBuilder ToolBar(params Control[] items) => new(items);

    public static StatusBarBuilder StatusBar(params Control[] items) => new(items);

    public static DatePickerBuilder DatePicker() => new();

    public static CalendarBuilder Calendar() => new();

    public static PopoverBuilder Popover() => new();

    public static PaginationBuilder Pagination() => new();

    // ── Containers ──

    public static StackBuilder Stack(Orientation o, params Control[] children) => new(o, children);

    public static StackBuilder Stack(Orientation o, int spacing, params Control[] children) => new(o, spacing, children);

    public static PanelBuilder Panel(params Control[] children) => new(children);

    public static CardBuilder Card(params Control[] children) => new(children);

    public static PanelBuilder Dock(DockLayout layout, params Control[] children) => new PanelBuilder(children).Layout(layout);

    public static PanelBuilder Dock(params Control[] children)
    {
        var layout = new DockLayout();
        return new PanelBuilder(children).Layout(layout);
    }

    public static ScrollViewerBuilder ScrollViewer(Control child) => new(child);

    public static TabControlBuilder TabControl() => new();

    // ── Phase 3 layout primitives ──
    //
    // The Stack(Orientation, ...) overloads above stay for backward compatibility
    // with existing call sites. The new VStack/HStack entry points produce the
    // Phase 3 primitives with their richer Gap/Align/Justify prop surface and
    // token-driven default gap support; pick those for fresh code.

    public static BoxBuilder Box(params Control[] children) => new(children);

    public static StackPrimitiveBuilder VStack(params Control[] children) => new(children);

    public static InlineBuilder HStack(params Control[] children) => new(children);

    public static InlineBuilder Inline(params Control[] children) => new(children);

    public static CenterBuilder Center(Control child) => new(child);

    public static ContainerBuilder Container(params Control[] children) => new(children);

    public static SectionBuilder Section(params Control[] children) => new(children);

    public static GridBuilder Grid(params Control[] children) => new(children);

    // ── WPF-style layout panels ──
    //
    // GridPanel (explicit row/col tracks, star sizing, spans), DockPanel
    // (edge docking + LastChildFill), WrapPanel (wrapping flow, H or V),
    // UniformGrid (equal cells), Canvas (absolute positioning), and Viewbox
    // (scale a single child to fit). Border → Box, GroupBox → Fieldset,
    // Expander → Collapsible, Separator → Divider already exist.

    public static GridPanelBuilder GridPanel() => new();

    public static DockPanelBuilder DockPanel() => new();

    public static WrapPanelBuilder WrapPanel(params Control[] children) => new(children);

    public static UniformGridBuilder UniformGrid(params Control[] children) => new(children);

    public static CanvasBuilder Canvas() => new();

    public static ViewboxBuilder Viewbox(Control child) => new(child);

    // ── Phase 5a small visual primitives ──

    public static Controls.Badge Badge(
        string text,
        Controls.Badge.BadgeVariant variant = Controls.Badge.BadgeVariant.Default,
        Controls.Badge.BadgeSize size = Controls.Badge.BadgeSize.Md
    ) =>
        new()
        {
            Text = text,
            Variant = variant,
            Size = size,
        };

    public static Controls.Kbd Kbd(string text, Controls.Kbd.KbdSize size = Controls.Kbd.KbdSize.Md) =>
        new() { Text = text, Size = size };

    public static Controls.Spinner Spinner(
        Controls.Spinner.SpinnerSize size = Controls.Spinner.SpinnerSize.Md,
        Controls.Spinner.SpinnerVariant variant = Controls.Spinner.SpinnerVariant.Default
    ) => new() { Size = size, Variant = variant };

    public static Controls.Skeleton Skeleton(int width = 0, int height = 0)
    {
        var s = new Controls.Skeleton();
        if (width > 0)
            s.Width = width;
        if (height > 0)
            s.Height = height;
        return s;
    }

    public static Controls.Tooltip Tooltip(Control target, string text, PopoverPlacement placement = PopoverPlacement.Top) =>
        new()
        {
            Target = target,
            Text = text,
            Placement = placement,
        };

    public static Controls.Alert Alert(
        string title,
        string description = "",
        Controls.Alert.AlertVariant variant = Controls.Alert.AlertVariant.Default
    ) =>
        new()
        {
            Title = title,
            Description = description,
            Variant = variant,
        };

    public static Controls.Banner Banner(
        string text,
        Controls.Banner.BannerVariant variant = Controls.Banner.BannerVariant.Default
    ) => new() { Text = text, Variant = variant };

    public static Controls.EmptyState EmptyState(string title, string description = "") =>
        new() { Title = title, Description = description };

    public static Controls.Stat Stat(string label, string value, string trend = "", bool trendIsPositive = true) =>
        new()
        {
            Label = label,
            Value = value,
            Trend = trend,
            TrendIsPositive = trendIsPositive,
        };

    public static Controls.Dialog Dialog(string title, Control? content = null, Control? footer = null) =>
        new()
        {
            Title = title,
            Content = content,
            Footer = footer,
        };

    public static Controls.AlertDialog AlertDialog(string title, Control? content = null, Control? footer = null) =>
        new()
        {
            Title = title,
            Content = content,
            Footer = footer,
        };

    public static Controls.DropdownMenu DropdownMenu(Control target) => new() { Target = target };

    public static Controls.Field Field(string label, Control input, string hint = "", string error = "", bool required = false) =>
        new()
        {
            Label = label,
            Input = input,
            Hint = hint,
            Error = error,
            Required = required,
        };

    public static Controls.Fieldset Fieldset(string legend, params Control[] children)
    {
        var fs = new Controls.Fieldset { Legend = legend };
        foreach (var c in children)
            fs.Add(c);
        return fs;
    }

    public static Controls.HoverCard HoverCard(Control target, Control content) => new() { Target = target, Content = content };

    public static Controls.Avatar Avatar(string initials, Controls.Avatar.AvatarSize size = Controls.Avatar.AvatarSize.Md) =>
        new() { Initials = initials, Size = size };

    public static Controls.Switch Switch() => new();

    public static Controls.ButtonGroup ButtonGroup(params Control[] children)
    {
        var g = new Controls.ButtonGroup();
        foreach (var c in children)
            g.Add(c);
        return g;
    }

    public static Controls.Collapsible Collapsible(string title, Control content, bool startOpen = true) =>
        new()
        {
            Title = title,
            Content = content,
            IsOpen = startOpen,
        };

    public static Controls.Accordion Accordion() => new();

    public static Controls.Steps Steps(string[] labels, int currentStep = 0) =>
        new() { Labels = labels, CurrentStep = currentStep };

    public static Controls.Textarea Textarea() => new();

    public static Controls.NumberInput NumberInput() => new();

    public static Controls.PasswordInput PasswordInput() => new();

    // ── Composite layouts (Phase 6) ──

    public static Controls.PageHeader PageHeader(
        string title,
        string description = "",
        string[]? breadcrumbs = null,
        Control? actions = null
    ) =>
        new()
        {
            Title = title,
            Description = description,
            Breadcrumbs = breadcrumbs ?? [],
            Actions = actions,
        };

    public static Controls.BrandLogo BrandLogo(string name = "Darkraise", string initial = "D") =>
        new() { Name = name, Initial = initial };

    public static Controls.SidebarLayout SidebarLayout(Control sidebar, Control content) =>
        new() { Sidebar = sidebar, Content = content };

    public static Controls.TopNavLayout TopNavLayout(Control header, Control content) =>
        new() { Header = header, Content = content };

    public static Controls.Drawer Drawer(Control content, Controls.Drawer.DrawerSide side = Controls.Drawer.DrawerSide.Right) =>
        new() { Content = content, Side = side };

    public static Controls.Sheet Sheet(Control content) => new() { Content = content };

    public static Controls.Command Command(string[] items) => new() { Items = items };

    public static Controls.RadioGroup RadioGroup() => new();

    public static Controls.Marquee Marquee(string text) => new() { Text = text };

    public static Controls.RatingGroup RatingGroup(int max = 5, int value = 0) => new() { Max = max, Value = value };

    public static Controls.AspectRatio AspectRatio(float ratio, Control child)
    {
        var ar = new Controls.AspectRatio { Ratio = ratio };
        ar.Add(child);
        return ar;
    }

    public static Controls.Highlight Highlight(string text, string query = "") => new() { Text = text, Query = query };

    public static Controls.Toggle Toggle(string text, bool isOn = false) => new() { Text = text, IsOn = isOn };

    public static Controls.ToggleGroup ToggleGroup(bool singleSelect = false) => new() { SingleSelect = singleSelect };

    public static Controls.SegmentGroup SegmentGroup() => new();

    public static Controls.Clipboard Clipboard(string text) => new() { Text = text };

    public static Controls.Swap Swap(Control on, Control off, bool isOn = false) =>
        new()
        {
            OnContent = on,
            OffContent = off,
            IsOn = isOn,
        };

    public static Controls.Timer Timer(System.TimeSpan initial) => new() { Initial = initial };

    public static Controls.DateInput DateInput() => new();

    public static Controls.TimePicker TimePicker() => new();

    public static Controls.TagsInput TagsInput() => new();

    public static Controls.Editable Editable(string value = "") => new() { Value = value };

    public static Controls.InputOTP InputOTP(int length = 6) => new() { Length = length };

    public static Controls.FloatingPanel FloatingPanel(string title, params Control[] children)
    {
        var fp = new Controls.FloatingPanel { Title = title };
        foreach (var c in children)
            fp.Add(c);
        return fp;
    }

    public static Controls.Resizable Resizable(Control left, Control right, Orientation orientation = Orientation.Horizontal) =>
        new()
        {
            Left = left,
            Right = right,
            Orientation = orientation,
        };

    public static Controls.Carousel Carousel(params Control[] slides)
    {
        var c = new Controls.Carousel();
        foreach (var s in slides)
            c.Add(s);
        c.ActiveIndex = 0;
        return c;
    }

    public static Controls.AngleSlider AngleSlider(float startDegrees = 0) => new() { ValueDegrees = startDegrees };

    public static Controls.FileUpload FileUpload(string prompt = "Drop files here or click to browse") =>
        new() { Prompt = prompt };

    public static Controls.Tour Tour() => new();

    public static Controls.Menubar Menubar() => new();

    public static Controls.NavigationMenu NavigationMenu() => new();

    public static Controls.Sonner Sonner() => new();

    public static Controls.Select Select() => new();

    // ── P5c heavies (stubs/functional) ──

    public static Controls.Chart Chart(double[] series, Controls.Chart.ChartKind kind = Controls.Chart.ChartKind.Line) =>
        new() { Series = series, Kind = kind };

    public static Controls.ColorPicker ColorPicker() => new();

    public static Controls.QrCode QrCode(string text) => new() { Text = text };

    public static Controls.JsonTreeView JsonTreeView(string json) => new() { Json = json };

    public static Controls.SignaturePad SignaturePad() => new();

    public static Controls.ImageCropper ImageCropper(float aspectRatio = 1f) => new() { AspectRatio = aspectRatio };

    public static Controls.ImageEditor ImageEditor() => new();

    public static Controls.VirtualizedDropdownMenu VirtualizedDropdownMenu(Control target) => new() { Target = target };

    public static Controls.CascadeSelect CascadeSelect() => new();

    // ── P6 remaining composites ──

    public static Controls.StackedLayout StackedLayout(Control header, Control subHeader, Control content) =>
        new()
        {
            Header = header,
            SubHeader = subHeader,
            Content = content,
        };

    public static Controls.SplitPanelLayout SplitPanelLayout(Control left, Control right) => new() { Left = left, Right = right };

    public static Controls.LayoutSwitcher LayoutSwitcher() => new();

    public static Controls.NotificationBell NotificationBell(int unreadCount = 0) => new() { UnreadCount = unreadCount };

    public static Controls.UserMenu UserMenu(string initials = "U")
    {
        var um = new Controls.UserMenu();
        um.Initials = initials;
        return um;
    }

    public static Controls.SearchCommand SearchCommand() => new();

    public static Controls.LayoutHeader LayoutHeader() => new();

    public static Controls.MobileDrawer MobileDrawer(Control content) => new() { Content = content };

    // ── Phase 7 higher-level systems ──

    public static Controls.DataTable DataTable() => new();

    public static Controls.ErrorLayout ErrorLayout(
        string code = "404",
        string title = "Page not found",
        string description = ""
    ) =>
        new()
        {
            StatusCode = code,
            Title = title,
            Description = description,
        };

    public static Controls.ThemeSwitcher ThemeSwitcher() => new();

    // ── Final additions after coverage audit ──

    public static Controls.Breadcrumb Breadcrumb(params string[] items) => new() { Items = items };

    public static Controls.DownloadTrigger DownloadTrigger(string text, string fileName, byte[] data) =>
        new()
        {
            Text = text,
            FileName = fileName,
            Data = data,
        };

    public static Controls.Frame Frame(params Control[] children)
    {
        var f = new Controls.Frame();
        foreach (var c in children)
            f.Add(c);
        return f;
    }

    // ── Decorators ──

    public static Control Spacer(int size = 0) => new SpacerControl(size);

    public static Control Divider() => new Controls.Divider();

    public static Control Divider(Orientation o) => new Controls.Divider { Orientation = o };

    public static AnimateBuilder Animate(AnimationType type, Control child) => new(type, child);

    // ── Layouts ──

    public static PanelBuilder Flow(params Control[] children) => new PanelBuilder(children).Layout(new FlowLayout());

    public static PanelBuilder Flow(int hSpacing, int vSpacing, params Control[] children) =>
        new PanelBuilder(children).Layout(new FlowLayout(hSpacing, vSpacing));
}
