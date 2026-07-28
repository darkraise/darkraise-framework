namespace Darkraise.Win32UI.Generators;

using System.Collections.Generic;

internal enum AttrKind
{
    String,
    Int,
    Double,
    Bool,
    Date,
    Enum,
    Items,
}

internal sealed record AttrSpec(
    string Property,
    AttrKind Kind,
    string? EnumType = null,
    string? TwoWayEvent = null,
    bool Bindable = false,
    // True when TwoWayEvent is parameterless and the new value must be read back from the
    // control property instead of an event argument (e.g. NumberInput.Submitted).
    bool TwoWayReadsControlProperty = false
);

internal sealed record ElementSpec(string TypeName, bool Container, IReadOnlyDictionary<string, AttrSpec> Attrs);

internal static class DramlEmitSchema
{
    private const string C = "Darkraise.Win32UI.Controls";
    private const string LP = "Darkraise.Win32UI.Controls.LayoutPrimitives";
    private const string TH = "Darkraise.Win32UI.Theming";
    private const string LY = "Darkraise.Win32UI.Layout";
    private const string GR = "Darkraise.Win32UI.Graphics";

    private static Dictionary<string, AttrSpec> StackAttrs() =>
        new()
        {
            ["Gap"] = new("Gap", AttrKind.Enum, $"{LP}.StackGap"),
            ["Align"] = new("Align", AttrKind.Enum, $"{LY}.StackAlign"),
            ["Justify"] = new("Justify", AttrKind.Enum, $"{LY}.StackJustify"),
        };

    public static readonly IReadOnlyDictionary<string, ElementSpec> Elements = new Dictionary<string, ElementSpec>
    {
        // ── Containers ──
        ["Stack"] = new($"{LP}.Stack", true, StackAttrs()),
        ["Inline"] = new($"{LP}.Inline", true, StackAttrs()),
        ["Panel"] = new($"{C}.Panel", true, new Dictionary<string, AttrSpec>()),
        ["Center"] = new($"{LP}.Center", true, new Dictionary<string, AttrSpec>()),
        ["WrapPanel"] = new($"{LP}.WrapPanel", true, new Dictionary<string, AttrSpec>()),
        ["UniformGrid"] = new($"{LP}.UniformGrid", true, new Dictionary<string, AttrSpec>()),
        ["ScrollViewer"] = new($"{C}.ScrollViewer", true, new Dictionary<string, AttrSpec>()),
        ["Card"] = new($"{C}.Card", true, new Dictionary<string, AttrSpec>()),
        // GridPanel/DockPanel definitions + attached placement are special-cased in the emitter (Task 4).
        ["GridPanel"] = new($"{LP}.GridPanel", true, new Dictionary<string, AttrSpec>()),
        ["DockPanel"] = new($"{LP}.DockPanel", true, new Dictionary<string, AttrSpec>()),
        ["Field"] = new(
            $"{C}.Field",
            true,
            new Dictionary<string, AttrSpec>
            {
                ["Label"] = new("Label", AttrKind.String),
                ["Hint"] = new("Hint", AttrKind.String),
                ["Error"] = new("Error", AttrKind.String, Bindable: true),
                ["Required"] = new("Required", AttrKind.Bool),
                ["Orientation"] = new("Orientation", AttrKind.Enum, $"{LY}.Orientation"),
                ["LabelWidth"] = new("LabelWidth", AttrKind.Int),
                ["LabelAlign"] = new("LabelAlign", AttrKind.Enum, $"{C}.LabelAlign"),
                ["LabelTextAlign"] = new("LabelTextAlign", AttrKind.Enum, $"{C}.LabelTextAlign"),
            }
        ),

        // ── Leaves ──
        // "Bold" is a transform attribute (true → FontWeight = 700) special-cased in the emitter;
        // Property records the real target so the parity test still checks the runtime has "Bold".
        ["Label"] = new(
            $"{C}.Label",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String, Bindable: true),
                ["FontSize"] = new("FontSizeKind", AttrKind.Enum, $"{TH}.FontSize"),
                ["Bold"] = new("FontWeight", AttrKind.Bool),
                ["VAlign"] = new("VAlign", AttrKind.Int),
            }
        ),
        ["Button"] = new(
            $"{C}.Button",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String, Bindable: true),
                ["Variant"] = new("Variant", AttrKind.Enum, $"{C}.ButtonVariant"),
                ["Icon"] = new("Icon", AttrKind.Enum, $"{C}.IconKind"),
                ["FullWidth"] = new("FullWidth", AttrKind.Bool),
            }
        ),
        ["TextBox"] = new(
            $"{C}.TextBox",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String, TwoWayEvent: "TextChanged", Bindable: true),
                ["Placeholder"] = new("Placeholder", AttrKind.String),
            }
        ),
        ["CheckBox"] = new(
            $"{C}.CheckBox",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String),
                ["IsChecked"] = new("IsChecked", AttrKind.Bool, TwoWayEvent: "CheckedChanged", Bindable: true),
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.ControlSize"),
                ["IsReadOnly"] = new("IsReadOnly", AttrKind.Bool),
            }
        ),
        ["RadioButton"] = new(
            $"{C}.RadioButton",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String),
                ["IsSelected"] = new("IsSelected", AttrKind.Bool),
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.ControlSize"),
            }
        ),
        ["ToggleSwitch"] = new(
            $"{C}.ToggleSwitch",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["IsOn"] = new("IsOn", AttrKind.Bool, TwoWayEvent: "IsOnChanged", Bindable: true),
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.ControlSize"),
                ["Variant"] = new("Variant", AttrKind.Enum, $"{C}.ToggleSwitchVariant"),
            }
        ),
        ["Slider"] = new(
            $"{C}.Slider",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Value"] = new("Value", AttrKind.Double, TwoWayEvent: "ValueChanged", Bindable: true),
                ["ShowValueTooltip"] = new("ShowValueTooltip", AttrKind.Bool),
                ["ShowStepDots"] = new("ShowStepDots", AttrKind.Bool),
                ["ShowTicks"] = new("ShowTicks", AttrKind.Bool),
                ["ShowTickLabels"] = new("ShowTickLabels", AttrKind.Bool),
            }
        ),
        ["ColorPicker"] = new(
            $"{C}.ColorPicker",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Label"] = new("Label", AttrKind.String),
                ["Embedded"] = new("Embedded", AttrKind.Bool),
                ["ShowHexInput"] = new("ShowHexInput", AttrKind.Bool),
                ["ShowTrigger"] = new("ShowTrigger", AttrKind.Bool),
                ["ShowPresets"] = new("ShowPresets", AttrKind.Bool),
                ["ShowArea"] = new("ShowArea", AttrKind.Bool),
                ["ShowAlpha"] = new("ShowAlpha", AttrKind.Bool),
                ["Disabled"] = new("Disabled", AttrKind.Bool),
            }
        ),
        ["ProgressBar"] = new(
            $"{C}.ProgressBar",
            false,
            new Dictionary<string, AttrSpec> { ["Value"] = new("Value", AttrKind.Double, Bindable: true) }
        ),
        ["Icon"] = new(
            $"{C}.Icon",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Kind"] = new("Kind", AttrKind.Enum, $"{C}.IconKind"),
                ["IconSize"] = new("IconSize", AttrKind.Int),
            }
        ),
        ["Divider"] = new($"{C}.Divider", false, new Dictionary<string, AttrSpec>()),
        ["Badge"] = new(
            $"{C}.Badge",
            false,
            new Dictionary<string, AttrSpec> { ["Text"] = new("Text", AttrKind.String, Bindable: true) }
        ),
        ["ComboBox"] = new(
            $"{C}.ComboBox",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Items"] = new("Items", AttrKind.Items),
                ["Placeholder"] = new("Placeholder", AttrKind.String),
                ["MaxVisibleItems"] = new("MaxVisibleItems", AttrKind.Int),
                ["SelectedIndex"] = new("SelectedIndex", AttrKind.Int, TwoWayEvent: "SelectionChanged", Bindable: true),
            }
        ),
        ["PasswordInput"] = new(
            $"{C}.PasswordInput",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String, TwoWayEvent: "TextChanged", Bindable: true),
                ["Placeholder"] = new("Placeholder", AttrKind.String),
                ["Revealed"] = new("Revealed", AttrKind.Bool),
            }
        ),
        ["NumberInput"] = new(
            $"{C}.NumberInput",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Value"] = new(
                    "Value",
                    AttrKind.Double,
                    TwoWayEvent: "Submitted",
                    Bindable: true,
                    TwoWayReadsControlProperty: true
                ),
            }
        ),
        ["Textarea"] = new(
            $"{C}.Textarea",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Text"] = new("Text", AttrKind.String, TwoWayEvent: "TextChanged", Bindable: true),
                ["Placeholder"] = new("Placeholder", AttrKind.String),
            }
        ),
        ["DatePicker"] = new(
            $"{C}.DatePicker",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["SelectedDate"] = new("SelectedDate", AttrKind.Date, TwoWayEvent: "DateChanged", Bindable: true),
                ["Format"] = new("Format", AttrKind.String),
            }
        ),
        ["Alert"] = new(
            $"{C}.Alert",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Variant"] = new("Variant", AttrKind.Enum, $"{C}.SemanticVariant"),
                ["Title"] = new("Title", AttrKind.String),
                ["Description"] = new("Description", AttrKind.String, Bindable: true),
            }
        ),
        ["Avatar"] = new(
            $"{C}.Avatar",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Initials"] = new("Initials", AttrKind.String, Bindable: true),
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.Avatar.AvatarSize"),
            }
        ),
        // AvatarGroup paints a private slot list, not Children — its <Avatar> children are special-cased in
        // the emitter onto AddAvatar (Task 4), mirroring the runtime registry's named child slot.
        ["AvatarGroup"] = new(
            $"{C}.AvatarGroup",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Max"] = new("Max", AttrKind.Int),
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.Avatar.AvatarSize"),
            }
        ),
        ["Spinner"] = new($"{C}.Spinner", false, new Dictionary<string, AttrSpec>()),
        ["Skeleton"] = new($"{C}.Skeleton", false, new Dictionary<string, AttrSpec>()),
        ["Image"] = new(
            $"{C}.Image",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Source"] = new("SourcePath", AttrKind.String),
                ["SizeMode"] = new("SizeMode", AttrKind.Enum, $"{C}.ImageSizeMode"),
                ["Interpolation"] = new("Interpolation", AttrKind.Enum, $"{GR}.BitmapInterpolation"),
            }
        ),
        // SegmentedControl/TabControl item children are special-cased in the emitter (Task 4).
        ["SegmentedControl"] = new(
            $"{C}.SegmentedControl",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["SelectedIndex"] = new("SelectedIndex", AttrKind.Int, TwoWayEvent: "SelectionChanged", Bindable: true),
                ["Variant"] = new("Variant", AttrKind.Enum, $"{C}.SegmentedVariant"),
                ["Orientation"] = new("Orientation", AttrKind.Enum, $"{LY}.Orientation"),
            }
        ),
        ["TabControl"] = new(
            $"{C}.Tabs.TabControl",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["ActiveTabIndex"] = new("ActiveTabIndex", AttrKind.Int, TwoWayEvent: "ActiveTabChanged", Bindable: true),
            }
        ),
        // VisibleAxes (a [Flags] enum) stays runtime-only: the emitter interpolates enum values
        // verbatim, so a comma list like "Mode, Accent" would emit invalid code.
        ["ThemeSettings"] = new(
            $"{C}.ThemeSettings",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Size"] = new("Size", AttrKind.Enum, $"{C}.ThemeSettingsSize"),
                ["DiscreteEditor"] = new("DiscreteEditor", AttrKind.Enum, $"{C}.AxisEditor"),
                ["SegmentedVariant"] = new("SegmentedVariant", AttrKind.Enum, $"{C}.SegmentedVariant"),
                ["OnOverlay"] = new("OnOverlay", AttrKind.Bool),
                ["Chromeless"] = new("Chromeless", AttrKind.Bool),
                ["LabelWidth"] = new("LabelWidth", AttrKind.Int),
            }
        ),
        // Sun/moon Swap wired to ThemeManager — Variant/Color are the same Swap axes, not a new pair.
        ["ThemeModeToggle"] = new(
            $"{C}.ThemeModeToggle",
            false,
            new Dictionary<string, AttrSpec>
            {
                ["Variant"] = new("Variant", AttrKind.Enum, $"{C}.SwapVariant"),
                ["Color"] = new("Color", AttrKind.Enum, $"{TH}.ThemeColor"),
            }
        ),
        // The bar owns its own two-zone dock, so cells arrive through AddCell rather than as free children;
        // its <Cells> child is special-cased in the emitter (as AvatarGroup's <Avatar> is).
        ["StatusBar"] = new(
            $"{C}.StatusBar",
            false,
            new Dictionary<string, AttrSpec> { ["Message"] = new("Message", AttrKind.String, Bindable: true) }
        ),
    };
}
