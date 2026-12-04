namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using StackPanel = Darkraise.Win32UI.Controls.LayoutPrimitives.StackPanel;

/// <summary>
/// Table of draml elements: name → control factory + typed attribute setters. Hand-written
/// (no reflection over framework types) so markup loading stays NativeAOT-trim-safe for
/// everything except consumer DataContext bindings. Consumers add their own controls via
/// <see cref="RegisterElement"/>.
/// </summary>
public static partial class DramlRegistry
{
    internal sealed record Element(
        Func<Control> Factory,
        IReadOnlyDictionary<string, DramlSetter> Setters,
        bool AllowsChildren,
        IReadOnlyDictionary<string, DramlChildHandler>? Children,
        DramlAttachedHandler? Attached
    );

    private static readonly Dictionary<string, Element> _elements = new(StringComparer.Ordinal);

    // Guards both tables. Every static field initializer, this one included, runs before the static
    // constructor's RegisterBuiltins.
    private static readonly Lock _gate = new();

    static DramlRegistry() => RegisterBuiltins();

    public static void RegisterElement(
        string name,
        Func<Control> factory,
        IReadOnlyDictionary<string, DramlSetter> setters,
        bool allowsChildren = false,
        IReadOnlyDictionary<string, DramlChildHandler>? children = null,
        DramlAttachedHandler? attached = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(setters);
        var element = new Element(factory, setters, allowsChildren, children, attached);
        lock (_gate)
            _elements[name] = element;
    }

    public static void UnregisterElement(string name)
    {
        lock (_gate)
            _elements.Remove(name);
    }

    internal static Element? Find(string name)
    {
        lock (_gate)
            return _elements.GetValueOrDefault(name);
    }

    // ── Markup extensions ({Name argument} attribute syntax; Bind is built into the loader) ──

    private static readonly Dictionary<string, DramlMarkupExtension> _extensions = new(StringComparer.Ordinal)
    {
        ["Token"] = TokenExtension,
    };

    public static void RegisterMarkupExtension(string name, DramlMarkupExtension extension)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(extension);
        lock (_gate)
            _extensions[name] = extension;
    }

    public static void UnregisterMarkupExtension(string name)
    {
        lock (_gate)
            _extensions.Remove(name);
    }

    internal static DramlMarkupExtension? FindExtension(string name)
    {
        lock (_gate)
            return _extensions.GetValueOrDefault(name);
    }

    internal static IEnumerable<string> ExtensionNames
    {
        get
        {
            string[] names;
            lock (_gate)
                names = [.. _extensions.Keys];
            return names.Append("Bind").Order(StringComparer.Ordinal);
        }
    }

    /// <summary>Theme-token references: applies the color now and re-applies on every theme change.</summary>
    private static void TokenExtension(DramlExtensionContext context)
    {
        var path = context.Argument;
        if (path.Length == 0)
            throw new FormatException("{Token} requires a token path, e.g. {Token Primary.Base}");
        if (!_tokenMap.TryGetValue(path, out var resolve))
            throw new FormatException($"unknown theme token '{path}'");

        void Push() => context.ApplyValue(resolve(ThemeManager.Current));
        Push();
        ThemeManager.TokensChanged += Push;
        context.Track(new DramlDisposable(() => ThemeManager.TokensChanged -= Push));
    }

    // Hand-written (no reflection over ThemeTokens) so {Token} stays trim-safe by construction.
    private static readonly Dictionary<string, Func<ThemeTokens, Graphics.Color>> _tokenMap = BuildTokenMap();

    private static Dictionary<string, Func<ThemeTokens, Graphics.Color>> BuildTokenMap()
    {
        var map = new Dictionary<string, Func<ThemeTokens, Graphics.Color>>(StringComparer.Ordinal)
        {
            ["Background"] = t => t.Background,
            ["Surface1"] = t => t.Surface1,
            ["Surface2"] = t => t.Surface2,
            ["Surface3"] = t => t.Surface3,
            ["SurfaceBase"] = t => t.SurfaceBase,
            ["SurfaceRaised"] = t => t.SurfaceRaised,
            ["SurfaceOverlay"] = t => t.SurfaceOverlay,
            ["SurfaceSunken"] = t => t.SurfaceSunken,
            ["SurfaceSidebar"] = t => t.SurfaceSidebar,
            ["SurfaceHeader"] = t => t.SurfaceHeader,
            ["Foreground"] = t => t.Foreground,
            ["ForegroundMuted"] = t => t.ForegroundMuted,
            ["ForegroundSubtle"] = t => t.ForegroundSubtle,
            ["Border"] = t => t.Border,
            ["BorderSubtle"] = t => t.BorderSubtle,
            ["BorderHover"] = t => t.BorderHover,
            ["BorderFocus"] = t => t.BorderFocus,
        };
        AddSet(map, "Primary", t => t.Primary);
        AddSet(map, "Destructive", t => t.Destructive);
        AddSet(map, "Success", t => t.Success);
        AddSet(map, "Warning", t => t.Warning);
        AddSet(map, "Info", t => t.Info);
        return map;

        static void AddSet(
            Dictionary<string, Func<ThemeTokens, Graphics.Color>> map,
            string name,
            Func<ThemeTokens, ColorSet> set
        )
        {
            map[$"{name}.Base"] = t => set(t).Base;
            map[$"{name}.Hover"] = t => set(t).Hover;
            map[$"{name}.Pressed"] = t => set(t).Pressed;
            map[$"{name}.Foreground"] = t => set(t).Foreground;
        }
    }

    private static void RegisterBuiltins()
    {
        // ── Containers ──
        RegisterElement("Stack", () => new StackPanel(), StackSetters(), allowsChildren: true);
        RegisterElement("Inline", () => new Inline(), StackSetters(), allowsChildren: true);
        RegisterElement("Panel", () => new Panel(), None(), allowsChildren: true);
        RegisterElement("Center", () => new Center(), None(), allowsChildren: true);
        RegisterElement("WrapPanel", () => new WrapPanel(), None(), allowsChildren: true);
        RegisterElement("UniformGrid", () => new UniformGrid(), None(), allowsChildren: true);
        RegisterElement("ScrollViewer", () => new ScrollViewer(), None(), allowsChildren: true);
        RegisterElement("Card", () => new Card(), None(), allowsChildren: true);
        RegisterElement(
            "GridPanel",
            () => new GridPanel(),
            new Dictionary<string, DramlSetter>
            {
                ["Rows"] = DramlSetter.Text((c, v) => AddGridDefinitions(v, ((GridPanel)c).AddRow)),
                ["Columns"] = DramlSetter.Text((c, v) => AddGridDefinitions(v, ((GridPanel)c).AddColumn)),
            },
            allowsChildren: true,
            attached: new DramlAttachedHandler(
                ["Row", "Column", "RowSpan", "ColumnSpan"],
                (parent, child, ctx) =>
                    ((GridPanel)parent).SetCell(
                        child,
                        ctx.IntAttribute("Row") ?? 0,
                        ctx.IntAttribute("Column") ?? 0,
                        ctx.IntAttribute("RowSpan") ?? 1,
                        ctx.IntAttribute("ColumnSpan") ?? 1
                    )
            )
        );

        RegisterElement(
            "DockPanel",
            () => new DockPanel(),
            None(),
            allowsChildren: true,
            attached: new DramlAttachedHandler(
                ["Dock"],
                (parent, child, ctx) =>
                    ((DockPanel)parent).SetDock(
                        child,
                        ctx.EnumAttribute<DockPosition>("Dock") ?? throw new FormatException("'Dock' requires a value")
                    )
            )
        );
        RegisterElement(
            "Field",
            () => new Field(),
            new Dictionary<string, DramlSetter>
            {
                ["Label"] = DramlSetter.Text((c, v) => ((Field)c).Label = v),
                ["Hint"] = DramlSetter.Text((c, v) => ((Field)c).Hint = v),
                ["Error"] = DramlSetter.BindableString((c, v) => ((Field)c).Error = v),
                ["Required"] = DramlSetter.Bool((c, v) => ((Field)c).Required = v),
                ["Orientation"] = DramlSetter.Enum<Orientation>((c, v) => ((Field)c).Orientation = v),
                ["LabelWidth"] = DramlSetter.WholeNumber((c, v) => ((Field)c).LabelWidth = v),
                ["LabelAlign"] = DramlSetter.Enum<LabelAlign>((c, v) => ((Field)c).LabelAlign = v),
                ["LabelTextAlign"] = DramlSetter.Enum<LabelTextAlign>((c, v) => ((Field)c).LabelTextAlign = v),
            },
            allowsChildren: true
        );

        // ── Leaves ──
        RegisterElement(
            "Label",
            () => new Label(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Label)c).Text = v),
                ["FontSize"] = DramlSetter.Enum<FontSize>((c, v) => ((Label)c).FontSizeKind = v),
                ["Bold"] = DramlSetter.Bool((c, v) => ((Label)c).FontWeight = v ? 700 : 400),
                ["VAlign"] = DramlSetter.WholeNumber((c, v) => ((Label)c).VAlign = v),
            }
        );
        RegisterElement(
            "Button",
            () => new Button(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString((c, v) => ((Button)c).Text = v),
                ["Variant"] = DramlSetter.Enum<ButtonVariant>((c, v) => ((Button)c).Variant = v),
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((Button)c).Icon = v),
                ["FullWidth"] = DramlSetter.Bool((c, v) => ((Button)c).FullWidth = v),
            }
        );
        RegisterElement(
            "TextBox",
            () => new TextBox(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString(
                    (c, v) => ((TextBox)c).Text = v,
                    (c, push) => ((TextBox)c).TextChanged += t => push(t)
                ),
                ["Placeholder"] = DramlSetter.Text((c, v) => ((TextBox)c).Placeholder = v),
            }
        );
        RegisterElement(
            "CheckBox",
            () => new CheckBox(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.Text((c, v) => ((CheckBox)c).Text = v),
                ["IsChecked"] = DramlSetter.BindableBool(
                    (c, v) => ((CheckBox)c).IsChecked = v,
                    (c, push) => ((CheckBox)c).CheckedChanged += b => push(b)
                ),
                ["Size"] = DramlSetter.Enum<ControlSize>((c, v) => ((CheckBox)c).Size = v),
                ["IsReadOnly"] = DramlSetter.Bool((c, v) => ((CheckBox)c).IsReadOnly = v),
            }
        );
        RegisterElement(
            "RadioButton",
            () => new RadioButton(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.Text((c, v) => ((RadioButton)c).Text = v),
                ["IsSelected"] = DramlSetter.Bool((c, v) => ((RadioButton)c).IsSelected = v),
                ["Size"] = DramlSetter.Enum<ControlSize>((c, v) => ((RadioButton)c).Size = v),
            }
        );
        RegisterElement(
            "ToggleSwitch",
            () => new ToggleSwitch(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOn"] = DramlSetter.BindableBool(
                    (c, v) => ((ToggleSwitch)c).IsOn = v,
                    (c, push) => ((ToggleSwitch)c).IsOnChanged += b => push(b)
                ),
                ["Size"] = DramlSetter.Enum<ControlSize>((c, v) => ((ToggleSwitch)c).Size = v),
                ["Variant"] = DramlSetter.Enum<ToggleSwitchVariant>((c, v) => ((ToggleSwitch)c).Variant = v),
            }
        );
        RegisterElement(
            "Slider",
            () => new Slider(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableDouble(
                    (c, v) => ((Slider)c).Value = v,
                    (c, push) => ((Slider)c).ValueChanged += d => push(d)
                ),
                ["ShowValueTooltip"] = DramlSetter.Bool((c, v) => ((Slider)c).ShowValueTooltip = v),
                ["ShowStepDots"] = DramlSetter.Bool((c, v) => ((Slider)c).ShowStepDots = v),
                ["ShowTicks"] = DramlSetter.Bool((c, v) => ((Slider)c).ShowTicks = v),
                ["ShowTickLabels"] = DramlSetter.Bool((c, v) => ((Slider)c).ShowTickLabels = v),
            }
        );
        RegisterElement(
            "ProgressBar",
            () => new ProgressBar(),
            new Dictionary<string, DramlSetter> { ["Value"] = DramlSetter.BindableDouble((c, v) => ((ProgressBar)c).Value = v) }
        );
        RegisterElement(
            "Icon",
            () => new Icon(),
            new Dictionary<string, DramlSetter>
            {
                ["Kind"] = DramlSetter.Enum<IconKind>((c, v) => ((Icon)c).Kind = v),
                ["IconSize"] = DramlSetter.WholeNumber((c, v) => ((Icon)c).IconSize = v),
            }
        );
        RegisterElement("Divider", () => new Divider(), None());
        RegisterElement(
            "PasswordInput",
            () => new PasswordInput(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString(
                    (c, v) => ((PasswordInput)c).Text = v,
                    (c, push) => ((PasswordInput)c).TextChanged += t => push(t)
                ),
                ["Placeholder"] = DramlSetter.Text((c, v) => ((PasswordInput)c).Placeholder = v),
                ["Revealed"] = DramlSetter.Bool((c, v) => ((PasswordInput)c).Revealed = v),
            }
        );
        RegisterElement(
            "NumberInput",
            () => new NumberInput(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableDouble(
                    (c, v) => ((NumberInput)c).Value = v,
                    (c, push) =>
                    {
                        var input = (NumberInput)c;
                        input.Submitted += () => push(input.Value); // commits on Enter/blur, not per keystroke
                    }
                ),
            }
        );
        RegisterElement(
            "Textarea",
            () => new Textarea(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString(
                    (c, v) => ((Textarea)c).Text = v,
                    (c, push) => ((Textarea)c).TextChanged += t => push(t)
                ),
                ["Placeholder"] = DramlSetter.Text((c, v) => ((Textarea)c).Placeholder = v),
            }
        );
        RegisterElement(
            "DatePicker",
            () => new DatePicker(),
            new Dictionary<string, DramlSetter>
            {
                ["SelectedDate"] = DramlSetter.BindableDate(
                    (c, v) => ((DatePicker)c).SelectedDate = v,
                    (c, push) => ((DatePicker)c).DateChanged += d => push(d)
                ),
                ["Format"] = DramlSetter.Text((c, v) => ((DatePicker)c).Format = v),
            }
        );
        RegisterElement(
            "Alert",
            () => new Alert(),
            new Dictionary<string, DramlSetter>
            {
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((Alert)c).Variant = v),
                ["Title"] = DramlSetter.Text((c, v) => ((Alert)c).Title = v),
                ["Description"] = DramlSetter.BindableString((c, v) => ((Alert)c).Description = v),
            }
        );
        RegisterElement(
            "Avatar",
            () => new Avatar(),
            new Dictionary<string, DramlSetter>
            {
                ["Initials"] = DramlSetter.BindableString((c, v) => ((Avatar)c).Initials = v),
                ["Size"] = DramlSetter.Enum<Avatar.AvatarSize>((c, v) => ((Avatar)c).Size = v),
            }
        );
        // AvatarGroup owns its discs in a private slot list (self-painted, overflow-aware), so a raw
        // allowsChildren container would never render them — a named <Avatar> child slot maps to AddAvatar
        // instead (the Resizable/<Panel> precedent). The group owns the disc size: every slot is re-stamped
        // with the group's Size, so a per-avatar Size could never survive and the slot does not accept one.
        RegisterElement(
            "AvatarGroup",
            () => new AvatarGroup(),
            new Dictionary<string, DramlSetter>
            {
                ["Max"] = DramlSetter.WholeNumber((c, v) => ((AvatarGroup)c).Max = v),
                ["Size"] = DramlSetter.Enum<Avatar.AvatarSize>((c, v) => ((AvatarGroup)c).Size = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Avatar"] = new(
                    ["Initials"],
                    allowsContent: false,
                    (c, ctx) => ((AvatarGroup)c).AddAvatar(new Avatar { Initials = ctx.Attribute("Initials") ?? "" })
                ),
            }
        );
        RegisterElement(
            "DataGrid",
            () => new DataGrid(),
            new Dictionary<string, DramlSetter>
            {
                ["ItemsSource"] = DramlSetter.BindableItems(
                    (c, items) =>
                    {
                        var grid = (DataGrid)c;
                        var list = items as System.Collections.IList;
                        // Property reassignment resets the grid; content-only changes just
                        // repaint so selection and scroll position survive.
                        if (!ReferenceEquals(grid.ItemsSource, list))
                            grid.ItemsSource = list;
                        else
                            grid.Invalidate();
                    }
                ),
                ["CellPadding"] = DramlSetter.WholeNumber((c, v) => ((DataGrid)c).CellPadding = v),
                ["HeaderPadding"] = DramlSetter.WholeNumber((c, v) => ((DataGrid)c).HeaderPadding = v),
                ["ShowSelectionBorder"] = DramlSetter.Bool((c, v) => ((DataGrid)c).ShowSelectionBorder = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Column"] = new(
                    ["Header", "Bind", "Width", "Flex", "Align", "HeaderAlign", "Sortable", "Format"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var column = new DataGridColumn
                        {
                            Header = ctx.Require("Header"),
                            ValueGetter = CreateRowValueGetter(ctx.Require("Bind"), ctx.Attribute("Format")),
                        };
                        if (ctx.IntAttribute("Width") is { } width)
                            column.Width = width;
                        if (ctx.IntAttribute("Flex") is { } flex)
                            column.Flex = flex;
                        if (ctx.EnumAttribute<DataGridColumnAlignment>("Align") is { } align)
                            column.Alignment = align;
                        if (ctx.EnumAttribute<DataGridColumnAlignment>("HeaderAlign") is { } headerAlign)
                            column.HeaderAlignment = headerAlign;
                        if (ctx.BoolAttribute("Sortable") is { } sortable)
                            column.Sortable = sortable;
                        ((DataGrid)c).Columns.Add(column);
                    }
                ),
            }
        );
        RegisterElement("Spinner", () => new Spinner(), None());
        RegisterElement("Skeleton", () => new Skeleton(), None());
        RegisterElement(
            "ImageView",
            () => new ImageView(),
            new Dictionary<string, DramlSetter>
            {
                ["Source"] = DramlSetter.Text(
                    (c, v) =>
                    {
                        if (!((ImageView)c).LoadFile(v))
                            throw new FormatException($"could not load image '{v}'");
                    }
                ),
                ["Zoom"] = DramlSetter.Number((c, v) => ((ImageView)c).Zoom = (float)v),
                ["SizeMode"] = DramlSetter.Enum<ImageSizeMode>((c, v) => ((ImageView)c).SizeMode = v),
            }
        );
        RegisterElement(
            "Image",
            () => new Image(),
            new Dictionary<string, DramlSetter>
            {
                ["Source"] = DramlSetter.Text(
                    (c, v) =>
                    {
                        var image = (Image)c;
                        image.SourcePath = v;
                        if (image.Source is null)
                            throw new FormatException($"could not load image '{v}'");
                    }
                ),
                ["SizeMode"] = DramlSetter.Enum<ImageSizeMode>((c, v) => ((Image)c).SizeMode = v),
                ["Interpolation"] = DramlSetter.Enum<Graphics.BitmapInterpolation>((c, v) => ((Image)c).Interpolation = v),
            }
        );
        RegisterElement(
            "SegmentedControl",
            () => new SegmentedControl(),
            new Dictionary<string, DramlSetter>
            {
                ["SelectedIndex"] = DramlSetter.BindableInt(
                    (c, v) => ((SegmentedControl)c).SelectedIndex = v,
                    (c, push) => ((SegmentedControl)c).SelectionChanged += i => push(i)
                ),
                ["Variant"] = DramlSetter.Enum<SegmentedVariant>((c, v) => ((SegmentedControl)c).Variant = v),
                ["Orientation"] = DramlSetter.Enum<Orientation>((c, v) => ((SegmentedControl)c).Orientation = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Segment"] = new(
                    ["Text", "Icon"],
                    allowsContent: false,
                    (c, ctx) => ((SegmentedControl)c).AddItem(ctx.Require("Text"), ctx.EnumAttribute<IconKind>("Icon"))
                ),
            }
        );
        RegisterElement(
            "TabControl",
            () => new Controls.Tabs.TabControl(),
            new Dictionary<string, DramlSetter>
            {
                ["ActiveTabIndex"] = DramlSetter.BindableInt(
                    (c, v) => ((Controls.Tabs.TabControl)c).ActiveTabIndex = v,
                    (c, push) => ((Controls.Tabs.TabControl)c).ActiveTabChanged += i => push(i)
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Tab"] = new(
                    ["Header"],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        var header = ctx.Require("Header");
                        var tab = ctx.BuildContent() is { } content
                            ? new Controls.Tabs.TabItem(header, content)
                            : new Controls.Tabs.TabItem(header);
                        ((Controls.Tabs.TabControl)c).AddTab(tab);
                    }
                ),
            }
        );
        RegisterElement(
            "Badge",
            () => new Badge(),
            new Dictionary<string, DramlSetter> { ["Text"] = DramlSetter.BindableString((c, v) => ((Badge)c).Text = v) }
        );
        RegisterElement(
            "ComboBox",
            () => new ComboBox(),
            new Dictionary<string, DramlSetter>
            {
                ["Items"] = DramlSetter.Text(
                    (c, v) =>
                    {
                        var combo = (ComboBox)c;
                        combo.Items.Clear();
                        combo.Items.AddRange(v.Split(';', StringSplitOptions.RemoveEmptyEntries));
                    }
                ),
                ["Placeholder"] = DramlSetter.Text((c, v) => ((ComboBox)c).Placeholder = v),
                ["MaxVisibleItems"] = DramlSetter.WholeNumber((c, v) => ((ComboBox)c).MaxVisibleItems = v),
                ["SelectedIndex"] = DramlSetter.BindableInt(
                    (c, v) => ((ComboBox)c).SelectedIndex = v,
                    (c, push) => ((ComboBox)c).SelectionChanged += i => push(i)
                ),
                ["ItemsSource"] = DramlSetter.BindableItems(
                    (c, items) =>
                    {
                        var combo = (ComboBox)c;
                        combo.Items.Clear();
                        if (items is null)
                            return;
                        foreach (var item in items)
                            combo.Items.Add(item?.ToString() ?? "");
                    }
                ),
            }
        );

        // ── Extended coverage (added 2026-07-20; registrations live in partial files) ──
        RegisterTierALeaves();
        RegisterHierarchies();
        RegisterItemModel();
        RegisterContainers();
    }

    // ValueGetter runs during paint, so data problems (a row type missing the property) render a
    // marker instead of throwing a frame down. PropertyInfo is cached per row type.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = "draml row binding reflects over consumer row types by design; AOT consumers root their app assembly (TrimmerRootAssembly), the same requirement as every draml binding."
    )]
    private static Func<object, string> CreateRowValueGetter(string propertyName, string? format)
    {
        var cache = new Dictionary<Type, System.Reflection.PropertyInfo?>();
        return row =>
        {
            var type = row.GetType();
            if (!cache.TryGetValue(type, out var property))
                cache[type] = property = type.GetProperty(propertyName);
            if (property is null)
                return $"‹no {propertyName}›";
            var value = property.GetValue(row);
            return value switch
            {
                null => "",
                IFormattable formattable when format is not null => formattable.ToString(
                    format,
                    System.Globalization.CultureInfo.InvariantCulture
                ),
                _ => value.ToString() ?? "",
            };
        };
    }

    private static void AddGridDefinitions(string list, Action<GridDefinition> add)
    {
        foreach (var part in list.Split(',', StringSplitOptions.TrimEntries))
            add(ParseGridDefinition(part));
    }

    private static GridDefinition ParseGridDefinition(string part) =>
        part switch
        {
            "Auto" => GridDefinition.Auto,
            "*" => GridDefinition.Star(),
            _ when part.EndsWith('*')
                    && float.TryParse(
                        part.AsSpan(0, part.Length - 1),
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var weight
                    ) => GridDefinition.Star(weight),
            _ when float.TryParse(part, System.Globalization.CultureInfo.InvariantCulture, out var pixels) =>
                GridDefinition.Pixel(pixels),
            _ => throw new FormatException($"expected Auto, *, N*, or a pixel size, got '{part}'"),
        };

    private static Dictionary<string, DramlSetter> StackSetters() =>
        new()
        {
            ["Gap"] = DramlSetter.Enum<StackGap>((c, v) => ((StackPanel)c).Gap = v),
            ["Align"] = DramlSetter.Enum<StackAlign>((c, v) => ((StackPanel)c).Align = v),
            ["Justify"] = DramlSetter.Enum<StackJustify>((c, v) => ((StackPanel)c).Justify = v),
        };

    private static Dictionary<string, DramlSetter> None() => [];
}
