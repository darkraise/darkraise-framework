namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class DramlRegistry
{
    private static void RegisterItemModel()
    {
        // -- G1: RadioGroup, ListBox, MultiSelect, TagsInput --
        // ── RadioGroup: single-selection group, one tab stop. Item: <Option Label= Value=> ──
        RegisterElement(
            "RadioGroup",
            () => new RadioGroup(),
            new Dictionary<string, DramlSetter>
            {
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((RadioGroup)c).HasError = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Option"] = new(
                    ["Label", "Value"],
                    allowsContent: false,
                    (c, ctx) => ((RadioGroup)c).AddOption(ctx.Require("Label"), ctx.Require("Value"))
                ),
            }
        );

        // ── ListBox: string Items list + ItemsSource repopulation (ComboBox precedent). Item: <Item Text=> ──
        RegisterElement(
            "ListBox",
            () => new ListBox(),
            new Dictionary<string, DramlSetter>
            {
                ["SelectionMode"] = DramlSetter.Enum<ListSelectionMode>((c, v) => ((ListBox)c).SelectionMode = v),
                ["SelectedIndex"] = DramlSetter.BindableInt(
                    (c, v) => ((ListBox)c).SelectedIndex = v,
                    (c, push) => ((ListBox)c).SelectionChanged += i => push(i)
                ),
                ["ShowBorder"] = DramlSetter.Bool((c, v) => ((ListBox)c).ShowBorder = v),
                ["TypeAhead"] = DramlSetter.Bool((c, v) => ((ListBox)c).TypeAhead = v),
                ["ActivateOnClick"] = DramlSetter.Bool((c, v) => ((ListBox)c).ActivateOnClick = v),
                ["ItemHeight"] = DramlSetter.WholeNumber((c, v) => ((ListBox)c).ItemHeight = v),
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((ListBox)c).HasError = v),
                ["IsBusy"] = DramlSetter.BindableBool((c, v) => ((ListBox)c).IsBusy = v),
                ["ItemsSource"] = DramlSetter.BindableItems(
                    (c, items) =>
                    {
                        var list = (ListBox)c;
                        list.Items.Clear();
                        if (items is null)
                            return;
                        foreach (var item in items)
                            list.Items.Add(item?.ToString() ?? "");
                        list.RefreshItems();
                    }
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Item"] = new(["Text"], allowsContent: false, (c, ctx) => ((ListBox)c).Items.Add(ctx.Require("Text"))),
            }
        );

        // ── MultiSelect: string Items + optional <Item Selected="true"> pre-check + ItemsSource ──
        RegisterElement(
            "MultiSelect",
            () => new MultiSelect(),
            new Dictionary<string, DramlSetter>
            {
                ["Placeholder"] = DramlSetter.Text((c, v) => ((MultiSelect)c).Placeholder = v),
                ["MaxVisibleItems"] = DramlSetter.WholeNumber((c, v) => ((MultiSelect)c).MaxVisibleItems = v),
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((MultiSelect)c).HasError = v),
                ["IsBusy"] = DramlSetter.BindableBool((c, v) => ((MultiSelect)c).IsBusy = v),
                ["ItemsSource"] = DramlSetter.BindableItems(
                    (c, items) =>
                    {
                        var ms = (MultiSelect)c;
                        ms.ClearSelection(); // drop indices that would dangle past the rebuilt item set
                        ms.Items.Clear();
                        if (items is null)
                            return;
                        foreach (var item in items)
                            ms.Items.Add(item?.ToString() ?? "");
                    }
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Item"] = new(
                    ["Text", "Selected"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var ms = (MultiSelect)c;
                        ms.Items.Add(ctx.Require("Text"));
                        if (ctx.BoolAttribute("Selected") is true)
                            ms.Select(ms.Items.Count - 1);
                    }
                ),
            }
        );

        // ── TagsInput: seeds committed Tags via AddTag. Item: <Tag Text=> ──
        RegisterElement(
            "TagsInput",
            () => new TagsInput(),
            new Dictionary<string, DramlSetter>
            {
                ["HasError"] = DramlSetter.BindableBool((c, v) => ((TagsInput)c).HasError = v),
                ["SingleRow"] = DramlSetter.Bool((c, v) => ((TagsInput)c).SingleRow = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Tag"] = new(["Text"], allowsContent: false, (c, ctx) => ((TagsInput)c).AddTag(ctx.Require("Text"))),
            }
        );

        // ── Accordion: content-slot panes. <Pane Title= StartOpen=> with one nested control ──
        RegisterElement(
            "Accordion",
            () => new Accordion(),
            new Dictionary<string, DramlSetter>
            {
                ["SingleExpansion"] = DramlSetter.Bool((c, v) => ((Accordion)c).SingleExpansion = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Pane"] = new(
                    ["Title", "StartOpen"],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        var content =
                            ctx.BuildContent() ?? throw new FormatException("<Pane> requires one nested control element");
                        ((Accordion)c).AddPane(ctx.Require("Title"), content, ctx.BoolAttribute("StartOpen") ?? false);
                    }
                ),
            }
        );

        // ── Carousel: each nested control is a slide (added via ContainerControl.Add) ──
        RegisterElement(
            "Carousel",
            () => new Carousel(),
            new Dictionary<string, DramlSetter>
            {
                ["ActiveIndex"] = DramlSetter.BindableInt(
                    (c, v) => ((Carousel)c).ActiveIndex = v,
                    (c, push) => ((Carousel)c).ActiveIndexChanged += i => push(i)
                ),
                ["Transition"] = DramlSetter.Enum<Carousel.CarouselTransition>((c, v) => ((Carousel)c).Transition = v),
                ["Rounded"] = DramlSetter.Enum<Carousel.CarouselRounded>((c, v) => ((Carousel)c).Rounded = v),
                ["Loop"] = DramlSetter.Bool((c, v) => ((Carousel)c).Loop = v),
                ["ShowArrows"] = DramlSetter.Bool((c, v) => ((Carousel)c).ShowArrows = v),
                ["TransitionDuration"] = DramlSetter.Text(
                    (c, v) =>
                        ((Carousel)c).TransitionDuration = TimeSpan.TryParse(
                            v,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out var ts
                        )
                            ? ts
                            : throw new FormatException($"expected a duration (e.g. 00:00:00.240), got '{v}'")
                ),
            },
            allowsChildren: true
        );

        // ── DropdownMenu (a Popover): flat menu rows. <Item Text= Icon= Variant= Enabled=> and <Separator> ──
        RegisterElement(
            "DropdownMenu",
            () => new DropdownMenu(),
            new Dictionary<string, DramlSetter>
            {
                ["MaxVisibleItems"] = DramlSetter.WholeNumber((c, v) => ((DropdownMenu)c).MaxVisibleItems = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Item"] = new(
                    ["Text", "Icon", "Variant", "Enabled", "IsChecked"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var item = new MenuItem
                        {
                            Text = ctx.Require("Text"),
                            Icon = ctx.EnumAttribute<IconKind>("Icon"),
                            IsEnabled = ctx.BoolAttribute("Enabled") ?? true,
                            IsChecked = ctx.BoolAttribute("IsChecked") ?? false,
                        };
                        if (ctx.EnumAttribute<SemanticVariant>("Variant") is { } variant)
                            item.Variant = variant;
                        ((DropdownMenu)c).AddItem(item);
                    }
                ),
                ["Separator"] = new([], allowsContent: false, (c, ctx) => ((DropdownMenu)c).AddSeparator()),
            }
        );

        // ── ToolBar: one child handler per structured item builder. Orientation/Variant setters
        //    (DefaultButtonVariant/IconSize still deliberately omitted — draml applies attributes AFTER item
        //    children, so those two bake into a Button/Toggle at ADD time and could never affect
        //    markup-declared children retroactively; a wrong attribute now errors clearly instead of
        //    silently mis-sizing). Orientation and Variant are both safe despite the same after-children
        //    ordering: Orientation's setter reflows existing Divider children live, and the Variant setter
        //    reflows existing SegmentedControl children the same way (see ToolBar.AddToggleGroup), so it
        //    doesn't matter whether the attribute lands before or after the item children — even though
        //    this surface has no <ToggleGroup> child handler to exercise that path today. ──
        RegisterElement(
            "ToolBar",
            () => new ToolBar(),
            new Dictionary<string, DramlSetter>
            {
                ["Orientation"] = DramlSetter.Enum<Orientation>((c, v) => ((ToolBar)c).Orientation = v),
                ["Variant"] = DramlSetter.Enum<ToolBarVariant>((c, v) => ((ToolBar)c).Variant = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Button"] = new(
                    ["Text", "Icon"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var toolbar = (ToolBar)c;
                        var icon = ctx.EnumAttribute<IconKind>("Icon");
                        if (ctx.Attribute("Text") is { } text)
                            toolbar.AddButton(text, icon);
                        else if (icon is { } iconKind)
                            toolbar.AddIconButton(iconKind);
                        else
                            throw new FormatException("<Button> requires a 'Text' or 'Icon' attribute");
                    }
                ),
                ["Toggle"] = new(
                    ["Text", "Icon", "IsOn"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var toolbar = (ToolBar)c;
                        var isOn = ctx.BoolAttribute("IsOn") ?? false;
                        if (ctx.Attribute("Text") is { } text)
                            toolbar.AddToggle(text, isOn);
                        else if (ctx.EnumAttribute<IconKind>("Icon") is { } icon)
                            toolbar.AddToggle(icon, isOn);
                        else
                            throw new FormatException("<Toggle> requires a 'Text' or 'Icon' attribute");
                    }
                ),
                ["Separator"] = new([], allowsContent: false, (c, ctx) => ((ToolBar)c).AddSeparator()),
                ["Spacer"] = new(
                    ["Size"],
                    allowsContent: false,
                    (c, ctx) => ((ToolBar)c).AddSpacer(ctx.IntAttribute("Size") ?? 0)
                ),
                ["Label"] = new(["Text"], allowsContent: false, (c, ctx) => ((ToolBar)c).AddLabel(ctx.Require("Text"))),
            }
        );
    }
}
