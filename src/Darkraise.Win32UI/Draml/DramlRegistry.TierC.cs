namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public static partial class DramlRegistry
{
    private static void RegisterContainers()
    {
        // -- G1: Collapsible, Border, AdornedInput, InputGroup, ButtonGroup, NotificationCard --
        // Collapsible — show/hide pane; its single hosted control is the Content property
        // (not a Children collection), so a named <Content> slot routes through the setter that
        // manages child visibility and the reveal tween.
        RegisterElement(
            "Collapsible",
            () => new Collapsible(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.Text((c, v) => ((Collapsible)c).Title = v),
                ["IsOpen"] = DramlSetter.BindableBool(
                    (c, v) => ((Collapsible)c).IsOpen = v,
                    (c, push) => ((Collapsible)c).OpenChanged += b => push(b)
                ),
                ["ChevronPlacement"] = DramlSetter.Enum<ChevronPlacement>((c, v) => ((Collapsible)c).ChevronPlacement = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Collapsible)c).Content = content;
                    }
                ),
            }
        );

        // SettingRow / CardHead — the settings-card pieces; their one hosted control is a <Content> slot
        // (the row's control, or the head's trailing control), matching the showcase markup they replace.
        RegisterElement(
            "SettingRow",
            () => new SettingRow(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.Text((c, v) => ((SettingRow)c).Title = v),
                ["Description"] = DramlSetter.Text((c, v) => ((SettingRow)c).Description = v),
                ["Stacked"] = DramlSetter.Bool((c, v) => ((SettingRow)c).Stacked = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((SettingRow)c).Content = content;
                    }
                ),
            }
        );
        RegisterElement(
            "CardHead",
            () => new CardHead(),
            new Dictionary<string, DramlSetter>
            {
                ["Icon"] = DramlSetter.Enum<IconKind>((c, v) => ((CardHead)c).Icon = v),
                ["Title"] = DramlSetter.Text((c, v) => ((CardHead)c).Title = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } trailing)
                            ((CardHead)c).Trailing = trailing;
                    }
                ),
            }
        );

        // Border — single-child bordered container. BorderColor / CornerRadius are the universal
        // Control knobs handled by the loader, so only Background needs a setter; the single hosted
        // control is the Child property, registered as a named <Child> slot.
        RegisterElement(
            "Border",
            () => new Border(),
            new Dictionary<string, DramlSetter> { ["Background"] = DramlSetter.Color((c, v) => ((Border)c).Background = v) },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Child"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } child)
                            ((Border)c).Child = child;
                    }
                ),
            }
        );

        // AdornedInput — single-line field with leading/trailing adornment controls exposed as the
        // Prefix and Suffix properties, registered as two named slots.
        RegisterElement(
            "AdornedInput",
            () => new AdornedInput(),
            new Dictionary<string, DramlSetter>
            {
                ["Text"] = DramlSetter.BindableString(
                    (c, v) => ((AdornedInput)c).Text = v,
                    (c, push) => ((AdornedInput)c).TextChanged += t => push(t)
                ),
                ["Placeholder"] = DramlSetter.Text((c, v) => ((AdornedInput)c).Placeholder = v),
                ["HasError"] = DramlSetter.Bool((c, v) => ((AdornedInput)c).HasError = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Prefix"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } prefix)
                            ((AdornedInput)c).Prefix = prefix;
                    }
                ),
                ["Suffix"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } suffix)
                            ((AdornedInput)c).Suffix = suffix;
                    }
                ),
            }
        );

        // InputGroup — composer surface: inner text area (text proxied via Value) over a caller-supplied
        // Footer control, registered as a named <Footer> slot.
        RegisterElement(
            "InputGroup",
            () => new InputGroup(),
            new Dictionary<string, DramlSetter>
            {
                ["Value"] = DramlSetter.BindableString(
                    (c, v) => ((InputGroup)c).Value = v,
                    (c, push) => ((InputGroup)c).TextChanged += t => push(t)
                ),
                ["ShowFooterDivider"] = DramlSetter.Bool((c, v) => ((InputGroup)c).ShowFooterDivider = v),
                ["HasError"] = DramlSetter.Bool((c, v) => ((InputGroup)c).HasError = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Footer"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } footer)
                            ((InputGroup)c).Footer = footer;
                    }
                ),
            }
        );

        // ButtonGroup — fused horizontal row of arbitrary Button children: a real ContainerControl with a
        // Children collection, so allowsChildren:true. It has no scalar props of its own.
        RegisterElement("ButtonGroup", () => new ButtonGroup(), None(), allowsChildren: true);

        // NotificationCard — notification surface with a built-in Title/Message body OR rich Content
        // (a single hosted control), registered as a named <Content> slot.
        RegisterElement(
            "NotificationCard",
            () => new NotificationCard(),
            new Dictionary<string, DramlSetter>
            {
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((NotificationCard)c).Variant = v),
                ["Title"] = DramlSetter.BindableString((c, v) => ((NotificationCard)c).Title = v),
                ["Message"] = DramlSetter.BindableString((c, v) => ((NotificationCard)c).Message = v),
                ["VariantBorder"] = DramlSetter.Bool((c, v) => ((NotificationCard)c).VariantBorder = v),
                ["ShowClose"] = DramlSetter.Bool((c, v) => ((NotificationCard)c).ShowClose = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((NotificationCard)c).Content = content;
                    }
                ),
            }
        );

        // -- G2: Drawer, Sheet, Popover, Tooltip, HoverCard --
        // ── G2 overlays (Drawer / Sheet / Popover / Tooltip / HoverCard) ──
        // Overlays are declarable in markup but SHOWN imperatively (IsOpen is set by the app / a
        // two-way bind, Target is a Control reference not expressible in markup). Each exposes a
        // single Content slot, not a Children collection.

        // Drawer — side-anchored sliding panel over a dimmed/blurred backdrop.
        RegisterElement(
            "Drawer",
            () => new Drawer(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOpen"] = DramlSetter.BindableBool((c, v) => ((Drawer)c).IsOpen = v),
                ["Side"] = DramlSetter.Enum<Drawer.DrawerSide>((c, v) => ((Drawer)c).Side = v),
                ["Extent"] = DramlSetter.WholeNumber((c, v) => ((Drawer)c).Extent = v),
                ["Dismissible"] = DramlSetter.Bool((c, v) => ((Drawer)c).Dismissible = v),
                ["ShowCloseButton"] = DramlSetter.Bool((c, v) => ((Drawer)c).ShowCloseButton = v),
                ["BackdropBlur"] = DramlSetter.Number((c, v) => ((Drawer)c).BackdropBlur = (float)v),
                ["ScrollBody"] = DramlSetter.Bool((c, v) => ((Drawer)c).ScrollBody = v),
                ["ShowDragHandle"] = DramlSetter.Bool((c, v) => ((Drawer)c).ShowDragHandle = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Drawer)c).Content = content;
                    }
                ),
                ["Header"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } header)
                            ((Drawer)c).Header = header;
                    }
                ),
                ["Footer"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } footer)
                            ((Drawer)c).Footer = footer;
                    }
                ),
            }
        );

        // Sheet — a Drawer that defaults to the bottom edge; identical settable surface (subclass).
        RegisterElement(
            "Sheet",
            () => new Sheet(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOpen"] = DramlSetter.BindableBool((c, v) => ((Drawer)c).IsOpen = v),
                ["Side"] = DramlSetter.Enum<Drawer.DrawerSide>((c, v) => ((Drawer)c).Side = v),
                ["Extent"] = DramlSetter.WholeNumber((c, v) => ((Drawer)c).Extent = v),
                ["Dismissible"] = DramlSetter.Bool((c, v) => ((Drawer)c).Dismissible = v),
                ["ShowCloseButton"] = DramlSetter.Bool((c, v) => ((Drawer)c).ShowCloseButton = v),
                ["BackdropBlur"] = DramlSetter.Number((c, v) => ((Drawer)c).BackdropBlur = (float)v),
                ["ScrollBody"] = DramlSetter.Bool((c, v) => ((Drawer)c).ScrollBody = v),
                ["ShowDragHandle"] = DramlSetter.Bool((c, v) => ((Drawer)c).ShowDragHandle = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Drawer)c).Content = content;
                    }
                ),
                ["Header"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } header)
                            ((Drawer)c).Header = header;
                    }
                ),
                ["Footer"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } footer)
                            ((Drawer)c).Footer = footer;
                    }
                ),
            }
        );

        // Popover — click-anchored floating content panel (12-position placement, auto-flip).
        RegisterElement(
            "Popover",
            () => new Popover(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOpen"] = DramlSetter.BindableBool((c, v) => ((Popover)c).IsOpen = v),
                ["Placement"] = DramlSetter.Enum<PopoverPlacement>((c, v) => ((Popover)c).Placement = v),
                ["Offset"] = DramlSetter.WholeNumber((c, v) => ((Popover)c).Offset = v),
                ["ContentPadding"] = DramlSetter.WholeNumber((c, v) => ((Popover)c).ContentPadding = v),
                ["DismissOnTriggerClick"] = DramlSetter.Bool((c, v) => ((Popover)c).DismissOnTriggerClick = v),
                ["AttachTriggerEvents"] = DramlSetter.Bool((c, v) => ((Popover)c).AttachTriggerEvents = v),
                ["Text"] = DramlSetter.BindableString((c, v) => ((Popover)c).Text = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Popover)c).Content = content;
                    }
                ),
            }
        );

        // Tooltip — hover-triggered floating label (Popover subclass; dwell-open, no capture).
        RegisterElement(
            "Tooltip",
            () => new Tooltip(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOpen"] = DramlSetter.BindableBool((c, v) => ((Popover)c).IsOpen = v),
                ["Text"] = DramlSetter.BindableString((c, v) => ((Popover)c).Text = v),
                ["Placement"] = DramlSetter.Enum<PopoverPlacement>((c, v) => ((Popover)c).Placement = v),
                ["Offset"] = DramlSetter.WholeNumber((c, v) => ((Popover)c).Offset = v),
                ["AnchorToCursor"] = DramlSetter.Bool((c, v) => ((Tooltip)c).AnchorToCursor = v),
                ["FollowCursor"] = DramlSetter.Bool((c, v) => ((Tooltip)c).FollowCursor = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Popover)c).Content = content;
                    }
                ),
            }
        );

        // HoverCard — hover-triggered rich popover (Tooltip subclass; arbitrary Content, close-grace).
        RegisterElement(
            "HoverCard",
            () => new HoverCard(),
            new Dictionary<string, DramlSetter>
            {
                ["IsOpen"] = DramlSetter.BindableBool((c, v) => ((Popover)c).IsOpen = v),
                ["Text"] = DramlSetter.BindableString((c, v) => ((Popover)c).Text = v),
                ["Placement"] = DramlSetter.Enum<PopoverPlacement>((c, v) => ((Popover)c).Placement = v),
                ["Offset"] = DramlSetter.WholeNumber((c, v) => ((Popover)c).Offset = v),
                ["ContentPadding"] = DramlSetter.WholeNumber((c, v) => ((Popover)c).ContentPadding = v),
                ["AnchorToCursor"] = DramlSetter.Bool((c, v) => ((Tooltip)c).AnchorToCursor = v),
                ["FollowCursor"] = DramlSetter.Bool((c, v) => ((Tooltip)c).FollowCursor = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Popover)c).Content = content;
                    }
                ),
            }
        );

        // -- G3: ModalDialog, AlertDialog, DockPane, Resizable --
        // ── Tier C · G3: ModalDialog, AlertDialog, DockPane, Resizable ──

        // ModalDialog — ContainerControl, but its two real slots are the Content and Footer
        // PROPERTIES (not an arbitrary Children collection), so it registers named content
        // slots rather than allowsChildren. Overlay: shown imperatively via IsOpen at runtime.
        RegisterElement(
            "ModalDialog",
            () => new ModalDialog(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.BindableString((c, v) => ((ModalDialog)c).Title = v),
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((ModalDialog)c).Variant = v),
                ["Dismissible"] = DramlSetter.Bool((c, v) => ((ModalDialog)c).Dismissible = v),
                ["ShowCloseButton"] = DramlSetter.Bool((c, v) => ((ModalDialog)c).ShowCloseButton = v),
                ["TitleIcon"] = DramlSetter.Enum<IconKind>((c, v) => ((ModalDialog)c).TitleIcon = v),
                ["BackdropBlur"] = DramlSetter.Number((c, v) => ((ModalDialog)c).BackdropBlur = (float)v),
                ["CardWidth"] = DramlSetter.WholeNumber((c, v) => ((ModalDialog)c).CardWidth = v),
                ["CardHeight"] = DramlSetter.WholeNumber((c, v) => ((ModalDialog)c).CardHeight = v),
                ["IsOpen"] = DramlSetter.BindableBool(
                    (c, v) => ((ModalDialog)c).IsOpen = v,
                    (c, push) =>
                    {
                        var dialog = (ModalDialog)c;
                        dialog.Opened += () => push(true);
                        dialog.Closed += () => push(false);
                    }
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((ModalDialog)c).Content = content;
                    }
                ),
                ["Footer"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } footer)
                            ((ModalDialog)c).Footer = footer;
                    }
                ),
            }
        );

        // AlertDialog : ModalDialog — owns its entire anatomy (badge + title + copy + optional
        // type-to-confirm input + Cancel/verb footer), so NO Content/Footer slots. Title and Variant
        // are `new`-shadowed on AlertDialog; casting the control to AlertDialog invokes the shadowed
        // setters (body title / guarded Destructive|Warning variant). Overlay: shown imperatively.
        RegisterElement(
            "AlertDialog",
            () => new AlertDialog(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.BindableString((c, v) => ((AlertDialog)c).Title = v),
                ["Message"] = DramlSetter.BindableString((c, v) => ((AlertDialog)c).Message = v),
                ["ConfirmText"] = DramlSetter.BindableString((c, v) => ((AlertDialog)c).ConfirmText = v),
                ["CancelText"] = DramlSetter.Text((c, v) => ((AlertDialog)c).CancelText = v),
                ["BadgeIcon"] = DramlSetter.Enum<IconKind>((c, v) => ((AlertDialog)c).BadgeIcon = v),
                ["TypeToConfirm"] = DramlSetter.Text((c, v) => ((AlertDialog)c).TypeToConfirm = v),
                ["Variant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((AlertDialog)c).Variant = v),
                ["ContentAlignment"] = DramlSetter.Enum<AlertDialog.AlertContentAlignment>(
                    (c, v) => ((AlertDialog)c).ContentAlignment = v
                ),
                ["IsOpen"] = DramlSetter.BindableBool(
                    (c, v) => ((AlertDialog)c).IsOpen = v,
                    (c, push) =>
                    {
                        var dialog = (AlertDialog)c;
                        dialog.Opened += () => push(true);
                        dialog.Closed += () => push(false);
                    }
                ),
            },
            // The no-body-slots rule above is about the dialog's OWN anatomy; BadgeContent is the separate
            // 40px badge glyph override, a hosted child like any other slot, so it does get a markup path.
            children: new Dictionary<string, DramlChildHandler>
            {
                ["BadgeContent"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } badge)
                            ((AlertDialog)c).BadgeContent = badge;
                    }
                ),
            }
        );

        // DockPane : Panel — inline edge-docked pane. Its user content goes through the Content
        // PROPERTY (wrapped in an internal ScrollViewer + EnsureChildOrder), so it uses a named
        // Content slot; allowsChildren would add controls directly and bypass that wrapping.
        RegisterElement(
            "DockPane",
            () => new DockPane(),
            new Dictionary<string, DramlSetter>
            {
                ["Edge"] = DramlSetter.Enum<DockEdge>((c, v) => ((DockPane)c).Edge = v),
                ["Extent"] = DramlSetter.WholeNumber((c, v) => ((DockPane)c).Extent = v),
                ["MinExtent"] = DramlSetter.WholeNumber((c, v) => ((DockPane)c).MinExtent = v),
                ["MaxExtent"] = DramlSetter.WholeNumber((c, v) => ((DockPane)c).MaxExtent = v),
                ["CollapsedExtent"] = DramlSetter.WholeNumber((c, v) => ((DockPane)c).CollapsedExtent = v),
                ["ShowResizeGrip"] = DramlSetter.Bool((c, v) => ((DockPane)c).ShowResizeGrip = v),
                ["Title"] = DramlSetter.BindableString((c, v) => ((DockPane)c).Title = v),
                ["IsOpen"] = DramlSetter.BindableBool(
                    (c, v) => ((DockPane)c).IsOpen = v,
                    (c, push) => ((DockPane)c).OpenChanged += open => push(open)
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Content"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((DockPane)c).Content = content;
                    }
                ),
            }
        );

        // Resizable : ContainerControl — a split of 2+ percentage-sized panels. Panels live in a
        // private list (PerformLayout iterates it, not Children), so a raw allowsChildren container
        // would never render them; instead a named <Panel> slot maps to AddPanel(content, size, min,
        // max). Percentages parse as integers (Size="30"), matching DataGrid's Width/Flex convention.
        RegisterElement(
            "Resizable",
            () => new Resizable(),
            new Dictionary<string, DramlSetter>
            {
                ["Orientation"] = DramlSetter.Enum<Orientation>((c, v) => ((Resizable)c).Orientation = v),
                ["HandleSize"] = DramlSetter.WholeNumber((c, v) => ((Resizable)c).HandleSize = v),
                ["ShowGrip"] = DramlSetter.Bool((c, v) => ((Resizable)c).ShowGrip = v),
                ["HandleStyle"] = DramlSetter.Enum<ResizeHandleStyle>((c, v) => ((Resizable)c).HandleStyle = v),
                ["LeftFraction"] = DramlSetter.Number((c, v) => ((Resizable)c).LeftFraction = (float)v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Panel"] = new(
                    ["Size", "MinSize", "MaxSize"],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        var content = ctx.BuildContent() ?? throw new FormatException("<Panel> requires a child control");
                        ((Resizable)c).AddPanel(
                            content,
                            (float)(ctx.IntAttribute("Size") ?? 0),
                            (float)(ctx.IntAttribute("MinSize") ?? 0),
                            (float)(ctx.IntAttribute("MaxSize") ?? 100)
                        );
                    }
                ),
            }
        );

        // -- G4: Animate, Transition, Swap, AppBar, AppShell, ThemeSwitcher, ThemeSettings --
        // ── Effect containers (single Child / dual content slots) ──
        RegisterElement(
            "Animate",
            () => new Animate(),
            new Dictionary<string, DramlSetter>
            {
                ["Type"] = DramlSetter.Enum<AnimationType>((c, v) => ((Animate)c).Type = v),
                ["IsActive"] = DramlSetter.Bool((c, v) => ((Animate)c).IsActive = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Child"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } child)
                            ((Animate)c).Child = child;
                    }
                ),
            }
        );

        RegisterElement(
            "Transition",
            () => new Transition(),
            new Dictionary<string, DramlSetter>
            {
                ["Type"] = DramlSetter.Enum<TransitionType>((c, v) => ((Transition)c).Type = v),
                ["Direction"] = DramlSetter.Enum<TransitionDirection>((c, v) => ((Transition)c).Direction = v),
                ["Distance"] = DramlSetter.Number((c, v) => ((Transition)c).Distance = (float)v),
                ["Show"] = DramlSetter.BindableBool((c, v) => ((Transition)c).Show = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Child"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } child)
                            ((Transition)c).Child = child;
                    }
                ),
            }
        );

        RegisterElement(
            "Swap",
            () => new Swap(),
            new Dictionary<string, DramlSetter>
            {
                ["Animation"] = DramlSetter.Enum<SwapAnimation>((c, v) => ((Swap)c).Animation = v),
                ["Variant"] = DramlSetter.Enum<SwapVariant>((c, v) => ((Swap)c).Variant = v),
                ["Color"] = DramlSetter.Enum<ThemeColor>((c, v) => ((Swap)c).Color = v),
                ["IsOn"] = DramlSetter.BindableBool(
                    (c, v) => ((Swap)c).IsOn = v,
                    (c, push) => ((Swap)c).IsOnChanged += b => push(b)
                ),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["OnContent"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Swap)c).OnContent = content;
                    }
                ),
                ["OffContent"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } content)
                            ((Swap)c).OffContent = content;
                    }
                ),
            }
        );

        // ── Shell / header containers (named property slots, not arbitrary Children) ──
        RegisterElement(
            "AppBar",
            () => new AppBar(),
            new Dictionary<string, DramlSetter>
            {
                ["Title"] = DramlSetter.Text((c, v) => ((AppBar)c).Title = v),
                ["Subtitle"] = DramlSetter.Text((c, v) => ((AppBar)c).Subtitle = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Leading"] = new([], allowsContent: true, (c, ctx) => ((AppBar)c).Leading = ctx.BuildContent()),
                ["Center"] = new([], allowsContent: true, (c, ctx) => ((AppBar)c).Center = ctx.BuildContent()),
                ["Trailing"] = new([], allowsContent: true, (c, ctx) => ((AppBar)c).Trailing = ctx.BuildContent()),
            }
        );

        RegisterElement(
            "AppShell",
            () => new AppShell(),
            new Dictionary<string, DramlSetter> { ["ShowSidebar"] = DramlSetter.Bool((c, v) => ((AppShell)c).ShowSidebar = v) },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["TopBar"] = new([], allowsContent: true, (c, ctx) => ((AppShell)c).TopBar = ctx.BuildContent()),
                ["RightPanel"] = new([], allowsContent: true, (c, ctx) => ((AppShell)c).RightPanel = ctx.BuildContent()),
                ["BottomPanel"] = new([], allowsContent: true, (c, ctx) => ((AppShell)c).BottomPanel = ctx.BuildContent()),
                ["StatusBar"] = new([], allowsContent: true, (c, ctx) => ((AppShell)c).StatusBar = ctx.BuildContent()),
            }
        );

        // The bar owns its own two-zone dock internally, so cells arrive through the AddCell seam rather
        // than as free children; several cells go in one container, per the framework's <Cells> convention.
        RegisterElement(
            "StatusBar",
            () => new StatusBar(),
            new Dictionary<string, DramlSetter>
            {
                ["Message"] = DramlSetter.BindableString((c, v) => ((StatusBar)c).Message = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Leading"] = new([], allowsContent: true, (c, ctx) => ((StatusBar)c).Leading = ctx.BuildContent()),
                ["Cells"] = new(
                    [],
                    allowsContent: true,
                    (c, ctx) =>
                    {
                        if (ctx.BuildContent() is { } cells)
                            ((StatusBar)c).AddCell(cells);
                    }
                ),
            }
        );

        // ── Theme controls ──
        // ThemeSwitcher has no cleanly-settable own properties (Settings is read-only); declare it bare.
        RegisterElement("ThemeSwitcher", () => new ThemeSwitcher(), None());

        RegisterElement(
            "ThemeSettings",
            () => new ThemeSettings(),
            new Dictionary<string, DramlSetter>
            {
                ["Size"] = DramlSetter.Enum<ThemeSettingsSize>((c, v) => ((ThemeSettings)c).Size = v),
                ["DiscreteEditor"] = DramlSetter.Enum<AxisEditor>((c, v) => ((ThemeSettings)c).DiscreteEditor = v),
                ["SegmentedVariant"] = DramlSetter.Enum<SegmentedVariant>((c, v) => ((ThemeSettings)c).SegmentedVariant = v),
                ["VisibleAxes"] = DramlSetter.Enum<ThemeAxis>((c, v) => ((ThemeSettings)c).VisibleAxes = v),
                ["Chromeless"] = DramlSetter.Bool((c, v) => ((ThemeSettings)c).Chromeless = v),
                ["LabelWidth"] = DramlSetter.WholeNumber((c, v) => ((ThemeSettings)c).LabelWidth = v),
            }
        );

        // Sun/moon Swap wired to ThemeManager. Variant/Color are the same two Swap axes as <Swap>
        // above — this element only adds the ThemeManager wiring, not a new axis of its own.
        RegisterElement(
            "ThemeModeToggle",
            () => new ThemeModeToggle(),
            new Dictionary<string, DramlSetter>
            {
                ["Variant"] = DramlSetter.Enum<SwapVariant>((c, v) => ((ThemeModeToggle)c).Variant = v),
                ["Color"] = DramlSetter.Enum<ThemeColor>((c, v) => ((ThemeModeToggle)c).Color = v),
            }
        );
    }
}
