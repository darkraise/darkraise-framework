namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Static factory for creating controls via the fluent builder API.
/// </summary>
public static partial class View
{
    // ── Primitives ──

    /// <summary>Creates a text label.</summary>
    public static LabelBuilder Label(string text = "") => new(text);

    /// <summary>Creates a push button with the given caption.</summary>
    public static ButtonBuilder Button(string text = "") => new(text);

    /// <summary>Creates a single-line text input.</summary>
    public static TextBoxBuilder TextBox() => new();

    /// <summary>Creates a checkbox with an optional label.</summary>
    public static CheckBoxBuilder CheckBox(string text = "") => new(text);

    /// <summary>Creates a radio button with an optional label; group via <see cref="RadioButtonBuilder.GroupName"/>.</summary>
    public static RadioButtonBuilder RadioButton(string text = "") => new(text);

    /// <summary>Creates a linear progress bar.</summary>
    public static ProgressBarBuilder ProgressBar() => new();

    /// <summary>Creates a circular progress meter (ring or gauge) with optional label and indeterminate mode.</summary>
    public static CircularProgressBarBuilder CircularProgressBar() => new();

    /// <summary>Creates a horizontal value slider.</summary>
    public static SliderBuilder Slider() => new();

    /// <summary>Creates a pill-shaped on/off switch with a sliding thumb.</summary>
    public static ToggleSwitchBuilder ToggleSwitch() => new();

    /// <summary>Creates a row or column of mutually exclusive items inside a rounded border.</summary>
    public static SegmentedControlBuilder SegmentedControl() => new();

    /// <summary>Creates an icon rendering the given glyph.</summary>
    public static IconBuilder Icon(IconKind kind) => new(kind);

    /// <summary>Creates a passive image display (the framework's <c>&lt;img&gt;</c>); set the source and size mode via the fluent builder.</summary>
    public static ImageBuilder Image() => new();

    /// <summary>Creates the interactive image inspector (contain-fit, zoom, drag-to-pan, alpha view); load pixels via LoadFile/SetImage on the built control.</summary>
    public static ImageViewBuilder ImageView() => new();

    /// <summary>Creates a single-selection dropdown list.</summary>
    public static ComboBoxBuilder ComboBox() => new();

    /// <summary>Creates a dropdown that supports selecting multiple items at once.</summary>
    public static MultiSelectBuilder MultiSelect() => new();

    /// <summary>Creates a scrollable list of selectable items.</summary>
    public static ListBoxBuilder ListBox() => new();

    /// <summary>Creates a data grid with columns, sorting, selection, and inline cell editing.</summary>
    public static DataGridBuilder DataGrid() => new();

    /// <summary>Creates a virtualised grid or list of thumbnails over any number of items.</summary>
    public static ThumbnailGridBuilder ThumbnailGrid() => new();

    /// <summary>Creates an <see cref="ImageInspectorBuilder"/>.</summary>
    public static ImageInspectorBuilder ImageInspector() => new();

    /// <summary>Creates a <see cref="WebViewBuilder"/>.</summary>
    public static WebViewBuilder WebView() => new();

    /// <summary>Creates a <see cref="WaveformViewBuilder"/>.</summary>
    public static WaveformViewBuilder WaveformView() => new();

    /// <summary>Creates a <see cref="ModelViewBuilder"/>: a 3D model under an orbit camera.</summary>
    public static ModelViewBuilder ModelView() => new();

    /// <summary>Creates a <see cref="ModelInspectorBuilder"/>: the tree of what a model holds.</summary>
    public static ModelInspectorBuilder ModelInspector() => new();

    /// <summary>Creates a node graph, optionally from a preset such as <c>GraphOptions.DrawIo()</c>.</summary>
    public static NodeGraphBuilder NodeGraph(GraphOptions? options = null) => options is null ? new() : new(options);

    /// <summary>Creates a hierarchical tree view (multi-select, rename, lazy loading, drag &amp; drop).</summary>
    public static TreeViewBuilder TreeView() => new();

    /// <summary>Creates a horizontal menu bar from the given items.</summary>
    public static MenuBuilder Menu(params MenuItem[] items) => new(items);

    /// <summary>Creates a toolbar pre-populated with the given items.</summary>
    public static ToolBarBuilder ToolBar(params Control[] items) => new(items);

    /// <summary>Creates an in-content application bar: leading slot, title/subtitle, optional center, and trailing slot.</summary>
    public static AppBarBuilder AppBar(string title = "") => new(title);

    /// <summary>Creates a bottom-edge status strip: a flexible leading message plus right-aligned cells.</summary>
    public static StatusBarBuilder StatusBar(string message = "") => new(message);

    /// <summary>Creates a date input that opens a calendar popup.</summary>
    public static DatePickerBuilder DatePicker() => new();

    /// <summary>Creates an inline month calendar.</summary>
    public static CalendarBuilder Calendar() => new();

    /// <summary>Creates a floating popup anchored to a target control, with 12-position placement and auto-flip.</summary>
    public static PopoverBuilder Popover() => new();

    /// <summary>Creates a page-navigation control.</summary>
    public static PaginationBuilder Pagination() => new();

    // ── Containers ──

    /// <summary>Creates a panel that stacks children in the given orientation.</summary>
    public static StackBuilder Stack(Orientation o, params Control[] children) => new(o, children);

    /// <summary>Creates a panel that stacks children in the given orientation with fixed spacing between them.</summary>
    public static StackBuilder Stack(Orientation o, int spacing, params Control[] children) => new(o, spacing, children);

    /// <summary>Creates a plain container panel.</summary>
    public static PanelBuilder Panel(params Control[] children) => new(children);

    /// <summary>Creates a themed card container: raised surface, border, rounded corners, and a subtle drop shadow.</summary>
    public static CardBuilder Card(params Control[] children) => new(children);

    /// <summary>Creates a panel arranged by the given <see cref="DockLayout"/>.</summary>
    public static PanelBuilder Dock(DockLayout layout, params Control[] children) => new PanelBuilder(children).Layout(layout);

    /// <summary>Creates a dock-layout panel; children dock to edges in declaration order.</summary>
    public static PanelBuilder Dock(params Control[] children)
    {
        var layout = new DockLayout();
        return new PanelBuilder(children).Layout(layout);
    }

    /// <summary>Creates a dock-layout panel: each child is added in order and docked at its position.</summary>
    public static PanelBuilder Dock(params (Control Child, DockPosition Position)[] children)
    {
        var layout = new DockLayout();
        var controls = new Control[children.Length];
        for (var i = 0; i < children.Length; i++)
        {
            var (child, position) = children[i];
            layout.SetDockPosition(child, position);
            controls[i] = child;
        }

        return new PanelBuilder(controls).Layout(layout);
    }

    /// <summary>Wraps a control in a clipping viewport that scrolls with the mouse wheel and themed overlay scrollbars.</summary>
    public static ScrollViewerBuilder ScrollViewer(Control child) => new(child);

    /// <summary>Creates a tab control; add tabs via <see cref="TabControlBuilder.Tab(string, Control)"/>.</summary>
    public static TabControlBuilder TabControl() => new();

    // ── Phase 3 layout primitives ──
    //
    // The Stack(Orientation, ...) overloads above stay for backward compatibility
    // with existing call sites. The new VStack/HStack entry points produce the
    // Phase 3 primitives with their richer Gap/Align/Justify prop surface and
    // token-driven default gap support; pick those for fresh code.

    /// <summary>Creates a padded surface block with token-driven spacing, surface, and radius presets.</summary>
    public static BoxBuilder Box(params Control[] children) => new(children);

    /// <summary>Creates a vertical stack with Gap / Align / Justify props and a token-driven default gap.</summary>
    public static StackPrimitiveBuilder VStack(params Control[] children) => new(children);

    /// <summary>Creates a horizontal stack with Gap / Align / Justify props and a token-driven default gap.</summary>
    public static InlineBuilder HStack(params Control[] children) => new(children);

    /// <summary>Creates a horizontal stack; alias of <see cref="HStack"/>.</summary>
    public static InlineBuilder Inline(params Control[] children) => new(children);

    /// <summary>Creates a container that centers its single child.</summary>
    public static CenterBuilder Center(Control child) => new(child);

    /// <summary>Creates an equal-column grid with a fixed column count and token-driven gaps.</summary>
    public static GridBuilder Grid(params Control[] children) => new(children);

    // ── WPF-style layout panels ──
    //
    // GridPanel (explicit row/col tracks, star sizing, spans), DockPanel
    // (edge docking + LastChildFill), WrapPanel (wrapping flow, H or V), and
    // UniformGrid (equal cells). Border → Box, Expander → Collapsible,
    // Separator → Divider already exist.

    /// <summary>Creates a WPF-style grid with explicit row/column tracks, star sizing, and cell spans.</summary>
    public static GridPanelBuilder GridPanel() => new();

    /// <summary>Creates a WPF-style dock panel: children dock to edges, and the last child can fill the rest.</summary>
    public static DockPanelBuilder DockPanel() => new();

    /// <summary>Creates a panel whose children flow along one axis and wrap to a new line (or column) when full.</summary>
    public static WrapPanelBuilder WrapPanel(params Control[] children) => new(children);

    /// <summary>Creates a grid of equally sized cells, filled row-major.</summary>
    public static UniformGridBuilder UniformGrid(params Control[] children) => new(children);

    // ── Phase 5a small visual primitives ──

    /// <summary>Creates a standalone badge pill with the given text and an optional leading glyph.</summary>
    public static Controls.Badge Badge(
        string text,
        Controls.Badge.BadgeVariant variant = Controls.Badge.BadgeVariant.Default,
        Controls.Badge.BadgeSize size = Controls.Badge.BadgeSize.Md,
        IconKind? icon = null
    ) =>
        new()
        {
            Text = text,
            Variant = variant,
            Size = size,
            Icon = icon,
        };

    /// <summary>Wraps a child with a paint-only badge (pill, or status dot when <paramref name="dot"/> is set)
    /// overlaid at the given anchor position; the child stays fully interactive.</summary>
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

    /// <summary>Creates an inline keycap label rendered like a physical keyboard key.</summary>
    public static Controls.Kbd Kbd(string text, Controls.Kbd.KbdSize size = Controls.Kbd.KbdSize.Md) =>
        new() { Text = text, Size = size };

    /// <summary>Creates a small indeterminate spinner; for determinate progress use a CircularProgressBar.</summary>
    public static Controls.Spinner Spinner(
        Controls.Spinner.SpinnerSize size = Controls.Spinner.SpinnerSize.Md,
        Controls.Spinner.SpinnerVariant variant = Controls.Spinner.SpinnerVariant.Default
    ) => new() { Size = size, Variant = variant };

    /// <summary>Creates a pulsing placeholder block for loading states.</summary>
    public static Controls.Skeleton Skeleton(int width = 0, int height = 0)
    {
        var s = new Controls.Skeleton();
        if (width > 0)
            s.Width = width;
        if (height > 0)
            s.Height = height;
        return s;
    }

    /// <summary>Attaches a hover tooltip with the given text to the target control.</summary>
    public static Controls.Tooltip Tooltip(Control target, string text, PopoverPlacement placement = PopoverPlacement.Top) =>
        new()
        {
            Target = target,
            Text = text,
            Placement = placement,
        };

    /// <summary>Creates an inline status panel with a variant-colored border, title, and description.</summary>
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

    /// <summary>Creates a full-width inline status row with a variant-colored border and tinted background.</summary>
    public static Controls.Banner Banner(
        string text,
        Controls.SemanticVariant variant = Controls.SemanticVariant.Default,
        Controls.IconKind? icon = null,
        Control? action = null
    ) =>
        new()
        {
            Text = text,
            Variant = variant,
            Icon = icon,
            Action = action,
        };

    /// <summary>Creates a KPI display: optional leading icon, label, large value, an optional trend delta, and an optional neutral caption.</summary>
    public static Controls.Stat Stat(
        string label,
        string value,
        string trend = "",
        bool trendIsPositive = true,
        string caption = "",
        IconKind? icon = null
    ) =>
        new()
        {
            Label = label,
            Value = value,
            Trend = trend,
            TrendIsPositive = trendIsPositive,
            Caption = caption,
            Icon = icon,
        };

    /// <summary>Creates an in-window modal dialog (shown by setting <c>IsOpen</c>) over a blurred, dimmed backdrop.</summary>
    public static Controls.ModalDialog ModalDialog(string title, Control? content = null, Control? footer = null) =>
        new()
        {
            Title = title,
            Content = content,
            Footer = footer,
        };

    /// <summary>Creates a destructive/warning confirmation dialog (shown by setting <c>IsOpen</c>): icon badge,
    /// title, consequences copy, and a Cancel + verb footer the control assembles itself — subscribe
    /// <see cref="Controls.AlertDialog.Confirmed"/> for the verb action. Unlike <see cref="ModalDialog"/>, the
    /// body and footer are NOT caller-supplied: the control owns its whole anatomy (modals.md §AlertDialog).</summary>
    public static Controls.AlertDialog AlertDialog(
        string title,
        string message,
        string confirmText,
        string cancelText = "Cancel",
        Controls.SemanticVariant variant = Controls.SemanticVariant.Destructive,
        IconKind badgeIcon = IconKind.TriangleAlert,
        string? typeToConfirm = null,
        Control? badgeContent = null,
        Controls.AlertDialog.AlertContentAlignment contentAlignment = Controls.AlertDialog.AlertContentAlignment.Left
    ) =>
        new()
        {
            Title = title,
            Message = message,
            ConfirmText = confirmText,
            CancelText = cancelText,
            Variant = variant,
            BadgeIcon = badgeIcon,
            TypeToConfirm = typeToConfirm,
            BadgeContent = badgeContent,
            ContentAlignment = contentAlignment,
        };

    /// <summary>Creates a modal dialog hosted in its own owned top-level window (disables the owner while shown).</summary>
    public static Controls.WindowDialog WindowDialog(string title, Control? content = null, Control? footer = null) =>
        new()
        {
            Title = title,
            Content = content,
            Footer = footer,
        };

    /// <summary>Creates a menu popup that opens when the target control is clicked.</summary>
    public static Controls.DropdownMenu DropdownMenu(Control target) => new() { Target = target };

    /// <summary>Creates a form-field scaffold stacking a label, the input, and an optional hint or error message.</summary>
    public static Controls.Field Field(string label, Control input, string hint = "", string error = "", bool required = false) =>
        new()
        {
            Label = label,
            Input = input,
            Hint = hint,
            Error = error,
            Required = required,
        };

    /// <summary>Creates a popover with arbitrary content that opens when the target control is hovered.</summary>
    public static Controls.HoverCard HoverCard(Control target, Control content) => new() { Target = target, Content = content };

    /// <summary>Creates a circular avatar displaying the given initials.</summary>
    public static Controls.Avatar Avatar(string initials, Controls.Avatar.AvatarSize size = Controls.Avatar.AvatarSize.Md) =>
        new() { Initials = initials, Size = size };

    /// <summary>
    /// Creates a circular avatar displaying a caller-owned <see cref="ImageSource"/>, cover-fit and clipped
    /// to the disc (see <see cref="Controls.Avatar.Source"/>).
    /// </summary>
    public static Controls.Avatar Avatar(ImageSource source, Controls.Avatar.AvatarSize size = Controls.Avatar.AvatarSize.Md) =>
        new() { Source = source, Size = size };

    /// <summary>
    /// Creates a stacked, overlapping group of the given avatars. Discs overlap by a third, the leftmost
    /// paints on top, and each carries a host-surface ring; set <see cref="Controls.AvatarGroup.Max"/> to
    /// collapse the excess into a "+N" overflow disc.
    /// </summary>
    public static Controls.AvatarGroup AvatarGroup(
        Controls.Avatar.AvatarSize size = Controls.Avatar.AvatarSize.Md,
        params Controls.Avatar[] avatars
    )
    {
        var group = new Controls.AvatarGroup { Size = size };
        foreach (var avatar in avatars)
            group.AddAvatar(avatar);
        return group;
    }

    /// <summary>
    /// Creates a stacked avatar group that collapses everything past <paramref name="max"/> discs into a
    /// "+N" overflow disc. A separate overload rather than an optional parameter on the one above, because
    /// a defaulted parameter cannot sit in front of a <c>params</c> list without displacing the avatars.
    /// </summary>
    public static Controls.AvatarGroup AvatarGroup(int max, Controls.Avatar.AvatarSize size, params Controls.Avatar[] avatars)
    {
        var group = AvatarGroup(size, avatars);
        group.Max = max;
        return group;
    }

    /// <summary>Creates a zero-gap row of buttons that reads as a single connected group.</summary>
    public static Controls.ButtonGroup ButtonGroup(params Control[] children)
    {
        var g = new Controls.ButtonGroup();
        foreach (var c in children)
            g.Add(c);
        return g;
    }

    /// <summary>Creates a show/hide pane with a clickable header that slides its content open and closed.</summary>
    public static Controls.Collapsible Collapsible(string title, Control content, bool startOpen = true) =>
        new()
        {
            Title = title,
            Content = content,
            IsOpen = startOpen,
        };

    /// <summary>Creates a set of collapsible panes; by default opening one pane closes the others.</summary>
    public static Controls.Accordion Accordion() => new();

    /// <summary>Creates a numbered step-progress indicator.</summary>
    public static Controls.Steps Steps(string[] labels, int currentStep = 0) =>
        new() { Labels = labels, CurrentStep = currentStep };

    /// <summary>Creates a multi-line text input with word wrap, scrolling, and optional auto-grow.</summary>
    public static Controls.Textarea Textarea() => new();

    /// <summary>Creates a composite input: a multi-line field above an interactive footer, in one bordered surface.</summary>
    public static InputGroupBuilder InputGroup() => new();

    /// <summary>Creates a numeric input with a stacked chevron up/down stepper column.</summary>
    public static Controls.NumberInput NumberInput() => new();

    /// <summary>Creates a scrub field: a number shown as a filled bar, dragged sideways to change it, clicked to type.</summary>
    public static ScrubFieldBuilder ScrubField(string label) => new(label);

    /// <summary>Creates a masked password field with an eye toggle that reveals or hides the value.</summary>
    public static Controls.PasswordInput PasswordInput() => new();

    /// <summary>Creates a sliding panel anchored to an edge of the parent, shown over a dimmed backdrop.</summary>
    public static DrawerBuilder Drawer(Control content, Controls.Drawer.DrawerSide side = Controls.Drawer.DrawerSide.Right) =>
        new DrawerBuilder().Content(content).Side(side);

    /// <summary>Creates a <see cref="Controls.Drawer"/> variant anchored to the bottom edge.</summary>
    public static SheetBuilder Sheet(Control content) => new SheetBuilder().Content(content);

    /// <summary>Creates a vertical group of radio buttons sharing a single selection.</summary>
    public static Controls.RadioGroup RadioGroup() => new();

    /// <summary>Creates a ticker that continuously scrolls its text right-to-left.</summary>
    public static Controls.Marquee Marquee(string text) => new() { Text = text };

    /// <summary>Creates a star-rating row; clicking commits a value, hovering previews it.</summary>
    public static Controls.RatingGroup RatingGroup(int max = 5, double value = 0, bool allowHalf = false) =>
        new()
        {
            Max = max,
            Value = value,
            AllowHalf = allowHalf,
        };

    /// <summary>Creates a label that renders occurrences of the query substring in the accent color.</summary>
    public static Controls.Highlight Highlight(string text, string query = "") => new() { Text = text, Query = query };

    /// <summary>Creates a button-shaped on/off toggle (a pill that highlights when pressed).</summary>
    public static Controls.Toggle Toggle(string text, bool isOn = false) => new() { Text = text, IsOn = isOn };

    /// <summary>A toggle button whose glyph is a <see cref="Controls.Swap"/> — clicking toggles and animates it.</summary>
    public static Controls.Toggle Toggle(Controls.Swap swap, bool isOn = false) => new() { Content = swap, IsOn = isOn };

    /// <summary>Creates a two-state visual that animates between its on/off content when clicked.</summary>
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

    /// <summary>Creates a live countdown/count-up display starting from the given duration.</summary>
    public static Controls.CountdownTimer CountdownTimer(System.TimeSpan initial) => new() { Initial = initial };

    /// <summary>Creates a masked segment-based date field (typed dd/MM/yyyy segments, no calendar popup).</summary>
    public static Controls.DateInput DateInput() => new();

    /// <summary>Creates a typeable time input with a dropdown for picking hour and minute.</summary>
    public static Controls.TimePicker TimePicker() => new();

    /// <summary>Creates a multi-tag entry; Enter or comma commits the typed text as a new tag pill.</summary>
    public static Controls.TagsInput TagsInput() => new();

    /// <summary>Creates a one-time-passcode entry with auto-advancing character slots.</summary>
    public static Controls.InputOTP InputOTP(int length = 6) => new() { Length = length };

    /// <summary>Creates a two-pane split with a draggable resize handle.</summary>
    public static Controls.Resizable Resizable(Control left, Control right, Orientation orientation = Orientation.Horizontal) =>
        new()
        {
            Left = left,
            Right = right,
            Orientation = orientation,
        };

    /// <summary>Creates a single-pane slideshow with animated navigation between the given slides.</summary>
    public static Controls.Carousel Carousel(params Control[] slides)
    {
        var c = new Controls.Carousel();
        foreach (var s in slides)
            c.Add(s);
        c.ActiveIndex = 0;
        return c;
    }

    /// <summary>Creates a circular 360-degree angle selector with a draggable thumb.</summary>
    public static Controls.AngleSlider AngleSlider(float startDegrees = 0) => new() { ValueDegrees = startDegrees };

    // ── P5c heavies (stubs/functional) ──

    /// <summary>Creates a chart (line, bar, area, scatter, pie, or donut) from a single data series.</summary>
    public static Controls.Chart Chart(double[] series, Controls.Chart.ChartKind kind = Controls.Chart.ChartKind.Line) =>
        new() { Series = series, Kind = kind };

    /// <summary>Creates a hex color picker: swatch and hex input opening an SV square, hue strip, and presets.</summary>
    public static Controls.ColorPicker ColorPicker() => new();

    /// <summary>Creates a scannable QR code encoding the given text.</summary>
    public static Controls.QrCode QrCode(string text) => new() { Text = text };

    /// <summary>Creates a read-only syntax-highlighted code viewer; use <see cref="CodeEditor"/> for an editable one.</summary>
    public static CodeDisplayBuilder Code(
        string code = "",
        Controls.CodeHighlighting.CodeLanguage language = Controls.CodeHighlighting.CodeLanguage.PlainText
    ) => new(code, language);

    /// <summary>An editable <see cref="Controls.CodeDisplay"/> (read-only disabled).</summary>
    public static CodeDisplayBuilder CodeEditor(
        string code = "",
        Controls.CodeHighlighting.CodeLanguage language = Controls.CodeHighlighting.CodeLanguage.PlainText
    ) => new CodeDisplayBuilder(code, language).ReadOnly(false);

    /// <summary>Creates a mouse-drawn signature capture pad with undo, clear, and PNG export.</summary>
    public static Controls.SignaturePad SignaturePad() => new();

    /// <summary>Creates a hierarchical select: one trigger opening a drill-in panel of levels (leaf commit).</summary>
    public static Controls.CascadeSelect CascadeSelect() => new();

    /// <summary>Creates a notification bell icon with an unread-count badge that opens a popover list.</summary>
    public static Controls.NotificationBell NotificationBell(int unreadCount = 0) => new() { UnreadCount = unreadCount };

    /// <summary>Creates a palette button that drops down the theme settings panel.</summary>
    public static Controls.ThemeSwitcher ThemeSwitcher() => new();

    /// <summary>Creates the theme settings form (mode, preset, accent, radius axes) wired to the ThemeManager.</summary>
    public static ThemeSettingsBuilder ThemeSettings() => new();

    /// <summary>
    /// Creates a sun/moon icon toggle wired directly to the ThemeManager — click to flip Light/Dark.
    /// A thin composition over <see cref="Controls.Swap"/>: reuses its <paramref name="variant"/> chrome
    /// and <paramref name="color"/> tint axes directly rather than re-resolving them. Two-state only —
    /// <see cref="Theming.ThemeMode.System"/> stays a <see cref="Controls.ThemeSettings"/> concern.
    /// </summary>
    public static Controls.ThemeModeToggle ThemeModeToggle(
        Controls.SwapVariant variant = Controls.SwapVariant.Default,
        Theming.ThemeColor color = Theming.ThemeColor.Default
    ) => new() { Variant = variant, Color = color };

    // ── Decorators ──

    /// <summary>Creates a fixed square gap of the given size (a zero-size placeholder when omitted).</summary>
    public static Control Spacer(int size = 0) => new SpacerControl(size);

    /// <summary>Creates a horizontal divider line.</summary>
    public static Control Divider() => new Controls.Divider();

    /// <summary>Creates a divider line in the given orientation.</summary>
    public static Control Divider(Orientation o) => new Controls.Divider { Orientation = o };

    /// <summary>Wraps a control in a looping animation (Spin, Bounce, Pulse, or Ping).</summary>
    public static AnimateBuilder Animate(AnimationType type, Control child) => new(type, child);

    // ── Layouts ──

    /// <summary>Creates a panel whose children flow left-to-right and wrap to new lines.</summary>
    public static PanelBuilder Flow(params Control[] children) => new PanelBuilder(children).Layout(new FlowLayout());

    /// <summary>Creates a wrapping flow panel with the given horizontal and vertical spacing.</summary>
    public static PanelBuilder Flow(int hSpacing, int vSpacing, params Control[] children) =>
        new PanelBuilder(children).Layout(new FlowLayout(hSpacing, vSpacing));
}
