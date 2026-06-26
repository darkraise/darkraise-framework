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

    public static CircularProgressBarBuilder CircularProgressBar() => new();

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

    public static GridBuilder Grid(params Control[] children) => new(children);

    // ── WPF-style layout panels ──
    //
    // GridPanel (explicit row/col tracks, star sizing, spans), DockPanel
    // (edge docking + LastChildFill), WrapPanel (wrapping flow, H or V), and
    // UniformGrid (equal cells). Border → Box, Expander → Collapsible,
    // Separator → Divider already exist.

    public static GridPanelBuilder GridPanel() => new();

    public static DockPanelBuilder DockPanel() => new();

    public static WrapPanelBuilder WrapPanel(params Control[] children) => new(children);

    public static UniformGridBuilder UniformGrid(params Control[] children) => new(children);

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

    public static Controls.Badge Badge(
        Control child,
        string text = "",
        Controls.Badge.BadgePosition position = Controls.Badge.BadgePosition.TopRight,
        Controls.Badge.BadgeVariant variant = Controls.Badge.BadgeVariant.Default,
        Controls.Badge.BadgeSize size = Controls.Badge.BadgeSize.Md,
        bool dot = false
    ) =>
        new()
        {
            Child = child,
            Text = text,
            Position = position,
            Variant = variant,
            Size = size,
            Dot = dot,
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
        Controls.SemanticVariant variant = Controls.SemanticVariant.Default
    ) =>
        new()
        {
            Title = title,
            Description = description,
            Variant = variant,
        };

    public static Controls.Banner Banner(string text, Controls.SemanticVariant variant = Controls.SemanticVariant.Default) =>
        new() { Text = text, Variant = variant };

    public static Controls.Stat Stat(string label, string value, string trend = "", bool trendIsPositive = true) =>
        new()
        {
            Label = label,
            Value = value,
            Trend = trend,
            TrendIsPositive = trendIsPositive,
        };

    public static Controls.ModalDialog ModalDialog(string title, Control? content = null, Control? footer = null) =>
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

    public static Controls.WindowDialog WindowDialog(string title, Control? content = null, Control? footer = null) =>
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

    public static Controls.HoverCard HoverCard(Control target, Control content) => new() { Target = target, Content = content };

    public static Controls.Avatar Avatar(string initials, Controls.Avatar.AvatarSize size = Controls.Avatar.AvatarSize.Md) =>
        new() { Initials = initials, Size = size };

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

    public static InputGroupBuilder InputGroup() => new();

    public static Controls.NumberInput NumberInput() => new();

    public static Controls.PasswordInput PasswordInput() => new();

    public static Controls.Drawer Drawer(Control content, Controls.Drawer.DrawerSide side = Controls.Drawer.DrawerSide.Right) =>
        new() { Content = content, Side = side };

    public static Controls.Sheet Sheet(Control content) => new() { Content = content };

    public static Controls.RadioGroup RadioGroup() => new();

    public static Controls.Marquee Marquee(string text) => new() { Text = text };

    public static Controls.RatingGroup RatingGroup(int max = 5, double value = 0, bool allowHalf = false) =>
        new()
        {
            Max = max,
            Value = value,
            AllowHalf = allowHalf,
        };

    public static Controls.Highlight Highlight(string text, string query = "") => new() { Text = text, Query = query };

    public static Controls.Toggle Toggle(string text, bool isOn = false) => new() { Text = text, IsOn = isOn };

    /// <summary>A toggle button whose glyph is a <see cref="Controls.Swap"/> — clicking toggles and animates it.</summary>
    public static Controls.Toggle Toggle(Controls.Swap swap, bool isOn = false) => new() { Content = swap, IsOn = isOn };

    public static Controls.Swap Swap(
        Control on,
        Control off,
        bool isOn = false,
        Controls.SwapVariant variant = Controls.SwapVariant.Default
    ) =>
        new()
        {
            OnContent = on,
            OffContent = off,
            IsOn = isOn,
            Variant = variant,
        };

    public static Controls.Timer Timer(System.TimeSpan initial) => new() { Initial = initial };

    public static Controls.DateInput DateInput() => new();

    public static Controls.TimePicker TimePicker() => new();

    public static Controls.TagsInput TagsInput() => new();

    public static Controls.InputOTP InputOTP(int length = 6) => new() { Length = length };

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

    // ── P5c heavies (stubs/functional) ──

    public static Controls.Chart Chart(double[] series, Controls.Chart.ChartKind kind = Controls.Chart.ChartKind.Line) =>
        new() { Series = series, Kind = kind };

    public static Controls.ColorPicker ColorPicker() => new();

    public static Controls.QrCode QrCode(string text) => new() { Text = text };

    public static CodeDisplayBuilder Code(
        string code = "",
        Controls.CodeHighlighting.CodeLanguage language = Controls.CodeHighlighting.CodeLanguage.PlainText
    ) => new(code, language);

    /// <summary>An editable <see cref="Controls.CodeDisplay"/> (read-only disabled).</summary>
    public static CodeDisplayBuilder CodeEditor(
        string code = "",
        Controls.CodeHighlighting.CodeLanguage language = Controls.CodeHighlighting.CodeLanguage.PlainText
    ) => new CodeDisplayBuilder(code, language).ReadOnly(false);

    public static Controls.SignaturePad SignaturePad() => new();

    public static Controls.VirtualizedDropdownMenu VirtualizedDropdownMenu(Control target) => new() { Target = target };

    public static Controls.CascadeSelect CascadeSelect() => new();

    public static Controls.NotificationBell NotificationBell(int unreadCount = 0) => new() { UnreadCount = unreadCount };

    public static Controls.ThemeSwitcher ThemeSwitcher() => new();

    public static ThemeSettingsBuilder ThemeSettings() => new();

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
