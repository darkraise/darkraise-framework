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
    // density-aware gap support; pick those for fresh code.

    public static BoxBuilder Box(params Control[] children) => new(children);
    public static StackPrimitiveBuilder VStack(params Control[] children) => new(children);
    public static InlineBuilder HStack(params Control[] children) => new(children);
    public static InlineBuilder Inline(params Control[] children) => new(children);
    public static CenterBuilder Center(Control child) => new(child);
    public static ContainerBuilder Container(params Control[] children) => new(children);
    public static SectionBuilder Section(params Control[] children) => new(children);
    public static GridBuilder Grid(params Control[] children) => new(children);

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
