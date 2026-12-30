namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ButtonsDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Button",
            IconKind.MousePointer,
            () => Page("Button", "Primary action control with five variants.", BuildButton())
        );
        yield return new Entry(
            "ButtonGroup",
            IconKind.AlignJustify,
            () => Page("ButtonGroup", "Joined row of buttons that visually merge.", BuildButtonGroup())
        );
        yield return new Entry(
            "Toggle",
            IconKind.ToggleLeft,
            () => Page("Toggle", "Button-shaped on/off control.", BuildToggle())
        );
        yield return new Entry(
            "ToggleSwitch",
            IconKind.ToggleRight,
            () => Page("ToggleSwitch", "Sliding iOS-style on/off switch.", BuildToggleSwitch())
        );
        yield return new Entry(
            "Swap",
            IconKind.ArrowLeftRight,
            () => Page("Swap", "Click to swap between two states, with a fade, scale, rotate, or flip transition.", BuildSwap())
        );
        yield return new Entry(
            "SplitButton",
            IconKind.ChevronDown,
            () => Page("SplitButton", "A default action fused with a chevron that opens its alternatives.", BuildSplitButton())
        );
    }

    private static Control BuildButton()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Variants",
                """
                new Button { Text = "Primary",     Variant = ButtonVariant.Primary }
                new Button { Text = "Secondary",   Variant = ButtonVariant.Secondary }
                new Button { Text = "Destructive", Variant = ButtonVariant.Destructive }
                new Button { Text = "Ghost",       Variant = ButtonVariant.Ghost }
                new Button { Text = "Outline",     Variant = ButtonVariant.Outline }
                """,
                WrapRow(
                    new Button { Text = "Primary", Variant = ButtonVariant.Primary },
                    new Button { Text = "Secondary", Variant = ButtonVariant.Secondary },
                    new Button { Text = "Destructive", Variant = ButtonVariant.Destructive },
                    new Button { Text = "Ghost", Variant = ButtonVariant.Ghost },
                    new Button { Text = "Outline", Variant = ButtonVariant.Outline }
                )
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new Button { Text = "Small",  Size = ButtonSize.Sm, Variant = ButtonVariant.Primary }
                new Button { Text = "Small",  Size = ButtonSize.Sm, Variant = ButtonVariant.Secondary }
                new Button { Icon = IconKind.Plus, Size = ButtonSize.Sm, Variant = ButtonVariant.Outline }

                new Button { Text = "Medium", Size = ButtonSize.Md, Variant = ButtonVariant.Primary }
                new Button { Text = "Medium", Size = ButtonSize.Md, Variant = ButtonVariant.Secondary }
                new Button { Icon = IconKind.Plus, Size = ButtonSize.Md, Variant = ButtonVariant.Outline }

                new Button { Text = "Large",  Size = ButtonSize.Lg, Variant = ButtonVariant.Primary }
                new Button { Text = "Large",  Size = ButtonSize.Lg, Variant = ButtonVariant.Secondary }
                new Button { Icon = IconKind.Plus, Size = ButtonSize.Lg, Variant = ButtonVariant.Outline }

                // "Go" is short — the anatomy's 2 x Cell (64px) minimum text-button width
                // clamps it wider than its own label + padding would measure.
                new Button { Text = "Go", Size = ButtonSize.Sm, Variant = ButtonVariant.Secondary }
                """,
                SizesRows()
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new Button
                {
                    Text = "Primary",
                    Variant = ButtonVariant.Primary,
                    Enabled = false,
                }
                new Button
                {
                    Text = "Secondary",
                    Variant = ButtonVariant.Secondary,
                    Enabled = false,
                }
                new Button
                {
                    Text = "Destructive",
                    Variant = ButtonVariant.Destructive,
                    Enabled = false,
                }
                new Button
                {
                    Text = "Ghost",
                    Variant = ButtonVariant.Ghost,
                    Enabled = false,
                }
                new Button
                {
                    Text = "Outline",
                    Variant = ButtonVariant.Outline,
                    Enabled = false,
                }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Primary",
                        Variant = ButtonVariant.Primary,
                        Enabled = false,
                    },
                    new Button
                    {
                        Text = "Secondary",
                        Variant = ButtonVariant.Secondary,
                        Enabled = false,
                    },
                    new Button
                    {
                        Text = "Destructive",
                        Variant = ButtonVariant.Destructive,
                        Enabled = false,
                    },
                    new Button
                    {
                        Text = "Ghost",
                        Variant = ButtonVariant.Ghost,
                        Enabled = false,
                    },
                    new Button
                    {
                        Text = "Outline",
                        Variant = ButtonVariant.Outline,
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Disabled Primary: Dimmed or Neutral",
                """
                // Dimmed (the default) dims the accent fill; Neutral greys it at full opacity, in every window.
                ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
                // From the start of an app:
                new ApplicationConfiguration { DisabledPrimaryLook = DisabledPrimaryLook.Neutral }

                new Button
                {
                    Text = "Continue",
                    Variant = ButtonVariant.Primary,
                    Enabled = false,
                }
                """,
                new DisabledPrimaryLookSample(),
                new Label
                {
                    Text =
                        "Rest the pointer on the buttons: the app's theme is Neutral until it leaves, so the second row turns grey.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            )
        );

        stack.Add(
            Section(
                "Busy",
                """
                // A 16px on-color spinner paints in place of the label; Text stays set, so the
                // button holds the width it measured. Clicks and Enter/Space are ignored, and the
                // button does NOT dim — busy is a distinct state from disabled.
                new Button { Text = "Saving", Variant = ButtonVariant.Primary, IsBusy = true }
                new Button { Text = "Publishing", Variant = ButtonVariant.Secondary, IsBusy = true }
                new Button { Text = "Removing", Variant = ButtonVariant.Destructive, IsBusy = true }
                new Button { Text = "Loading", Variant = ButtonVariant.Outline, IsBusy = true }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Saving",
                        Variant = ButtonVariant.Primary,
                        IsBusy = true,
                    },
                    new Button
                    {
                        Text = "Publishing",
                        Variant = ButtonVariant.Secondary,
                        IsBusy = true,
                    },
                    new Button
                    {
                        Text = "Removing",
                        Variant = ButtonVariant.Destructive,
                        IsBusy = true,
                    },
                    new Button
                    {
                        Text = "Loading",
                        Variant = ButtonVariant.Outline,
                        IsBusy = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Custom width",
                """
                new Button
                {
                    Text = "Narrow",
                    Variant = ButtonVariant.Secondary,
                    Width = 96,
                }
                new Button
                {
                    Text = "Wide button",
                    Variant = ButtonVariant.Secondary,
                    Width = 220,
                }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Narrow",
                        Variant = ButtonVariant.Secondary,
                        Width = 96,
                    },
                    new Button
                    {
                        Text = "Wide button",
                        Variant = ButtonVariant.Secondary,
                        Width = 220,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Default width fits content",
                """
                var col = new Card { Width = 360 };
                // Default (FullWidth = false) — shrink-wraps to its own label, start-aligned.
                col.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
                // FullWidth = true — spans the whole column instead.
                col.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary, FullWidth = true });
                // An explicit Width wins over both.
                col.Add(new Button { Text = "Continue", Variant = ButtonVariant.Outline, Width = 240 });
                """,
                DefaultWidthColumn()
            )
        );

        stack.Add(
            Section(
                "Icon + label",
                """
                new Button
                {
                    Text = "Save",
                    Icon = IconKind.Save,
                    Variant = ButtonVariant.Primary,
                }
                new Button
                {
                    Text = "Delete",
                    Icon = IconKind.Trash,
                    Variant = ButtonVariant.Destructive,
                }
                new Button
                {
                    Text = "Download",
                    Icon = IconKind.Download,
                    Variant = ButtonVariant.Outline,
                }
                new Button
                {
                    Text = "Continue",
                    Icon = IconKind.ArrowRight,
                    IconPosition = Button.IconPlacement.Trailing,
                    Variant = ButtonVariant.Secondary,
                }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Save",
                        Icon = IconKind.Save,
                        Variant = ButtonVariant.Primary,
                    },
                    new Button
                    {
                        Text = "Delete",
                        Icon = IconKind.Trash,
                        Variant = ButtonVariant.Destructive,
                    },
                    new Button
                    {
                        Text = "Download",
                        Icon = IconKind.Download,
                        Variant = ButtonVariant.Outline,
                    },
                    new Button
                    {
                        Text = "Continue",
                        Icon = IconKind.ArrowRight,
                        IconPosition = Button.IconPlacement.Trailing,
                        Variant = ButtonVariant.Secondary,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Icon only",
                """
                new Button { Icon = IconKind.Plus,     Variant = ButtonVariant.Primary }
                new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline }
                new Button { Icon = IconKind.Heart,    Variant = ButtonVariant.Ghost }
                """,
                WrapRow(
                    new Button { Icon = IconKind.Plus, Variant = ButtonVariant.Primary },
                    new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline },
                    new Button { Icon = IconKind.Heart, Variant = ButtonVariant.Ghost }
                )
            )
        );

        var held = new Button
        {
            Icon = IconKind.ArrowLeft,
            Text = "Click or hold",
            Variant = ButtonVariant.Outline,
        };
        held.Click += () => held.Text = "Clicked";
        held.Held += () => held.Text = "Held";
        stack.Add(
            Section(
                "Hold",
                """
                // Held is raised after half a second, and the release then clicks nothing.
                var back = new Button { Icon = IconKind.ArrowLeft, Text = "Click or hold", Variant = ButtonVariant.Outline };
                back.Click += () => back.Text = "Clicked";
                back.Held += () => back.Text = "Held";
                """,
                WrapRow(held)
            )
        );

        stack.Add(
            Section(
                "Menu chevron",
                """
                // ShowsChevron draws a small ▾ in the icon's colour: right of the icon when it sits above the
                // label or stands alone, after the label otherwise. The whole button still opens the menu.
                new Button { Text = "Branch", Icon = IconKind.GitBranch, IconPosition = Button.IconPlacement.Above, IconSize = 20, Size = ButtonSize.Sm, Variant = ButtonVariant.Ghost, ShowsChevron = true }
                new Button { Text = "Open in", Icon = IconKind.ExternalLink, Variant = ButtonVariant.Outline, ShowsChevron = true }
                new Button { Text = "Layout", Variant = ButtonVariant.Secondary, ShowsChevron = true }
                new Button { Icon = IconKind.Undo, Variant = ButtonVariant.Ghost, ShowsChevron = true }
                new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline, ShowsChevron = true }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Branch",
                        Icon = IconKind.GitBranch,
                        IconPosition = Button.IconPlacement.Above,
                        IconSize = 20,
                        Size = ButtonSize.Sm,
                        Variant = ButtonVariant.Ghost,
                        ShowsChevron = true,
                    },
                    new Button
                    {
                        Text = "Open in",
                        Icon = IconKind.ExternalLink,
                        Variant = ButtonVariant.Outline,
                        ShowsChevron = true,
                    },
                    new Button
                    {
                        Text = "Layout",
                        Variant = ButtonVariant.Secondary,
                        ShowsChevron = true,
                    },
                    new Button
                    {
                        Icon = IconKind.Undo,
                        Variant = ButtonVariant.Ghost,
                        ShowsChevron = true,
                    },
                    new Button
                    {
                        Icon = IconKind.Settings,
                        Variant = ButtonVariant.Outline,
                        ShowsChevron = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Label weight",
                """
                // Labels are bold by default; LabelFontWeight = 400 paints (and measures) a regular label.
                new Button { Text = "Fetch", Icon = IconKind.Download, IconPosition = Button.IconPlacement.Above, Size = ButtonSize.Sm, Variant = ButtonVariant.Ghost }
                new Button { Text = "Fetch", Icon = IconKind.Download, IconPosition = Button.IconPlacement.Above, Size = ButtonSize.Sm, Variant = ButtonVariant.Ghost, LabelFontWeight = 400 }
                new Button { Text = "Commit changes", Variant = ButtonVariant.Secondary }
                new Button { Text = "Commit changes", Variant = ButtonVariant.Secondary, LabelFontWeight = 400 }
                """,
                WrapRow(
                    new Button
                    {
                        Text = "Fetch",
                        Icon = IconKind.Download,
                        IconPosition = Button.IconPlacement.Above,
                        Size = ButtonSize.Sm,
                        Variant = ButtonVariant.Ghost,
                    },
                    new Button
                    {
                        Text = "Fetch",
                        Icon = IconKind.Download,
                        IconPosition = Button.IconPlacement.Above,
                        Size = ButtonSize.Sm,
                        Variant = ButtonVariant.Ghost,
                        LabelFontWeight = 400,
                    },
                    new Button { Text = "Commit changes", Variant = ButtonVariant.Secondary },
                    new Button
                    {
                        Text = "Commit changes",
                        Variant = ButtonVariant.Secondary,
                        LabelFontWeight = 400,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Trimmed caption",
                """
                // A button narrower than its caption trims it with an ellipsis inside its padding.
                new Button { Text = "Commit 12 files to feature/long-branch", Width = 140, TrimText = true, Size = ButtonSize.Sm, Variant = ButtonVariant.Primary }
                new Button { Text = "Commit 12 files to feature/long-branch", Width = 160, TrimText = true, Variant = ButtonVariant.Secondary }
                new Button { Text = "Commit 12 files to feature/long-branch", Width = 180, TrimText = true, Size = ButtonSize.Lg, Variant = ButtonVariant.Outline }
                """,
                WrapRow(
                    TrimmedButton(140, ButtonSize.Sm, ButtonVariant.Primary),
                    TrimmedButton(160, ButtonSize.Md, ButtonVariant.Secondary),
                    TrimmedButton(180, ButtonSize.Lg, ButtonVariant.Outline)
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Delete project?",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(new Label
                {
                    Text = "This action cannot be undone.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });
                var footer = new Inline { Gap = StackGap.Sm, Justify = StackJustify.End };
                footer.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
                footer.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
                card.Add(footer);
                """,
                ConfirmCard()
            )
        );

        return stack;
    }

    private static Button TrimmedButton(int width, ButtonSize size, ButtonVariant variant) =>
        new()
        {
            Text = "Commit 12 files to feature/long-branch",
            Width = width,
            TrimText = true,
            Size = size,
            Variant = variant,
        };

    private static Control SizesRows()
    {
        var rows = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        rows.Add(
            WrapRow(
                new Button
                {
                    Text = "Small",
                    Size = ButtonSize.Sm,
                    Variant = ButtonVariant.Primary,
                },
                new Button
                {
                    Text = "Small",
                    Size = ButtonSize.Sm,
                    Variant = ButtonVariant.Secondary,
                },
                new Button
                {
                    Icon = IconKind.Plus,
                    Size = ButtonSize.Sm,
                    Variant = ButtonVariant.Outline,
                }
            )
        );
        rows.Add(
            WrapRow(
                new Button
                {
                    Text = "Medium",
                    Size = ButtonSize.Md,
                    Variant = ButtonVariant.Primary,
                },
                new Button
                {
                    Text = "Medium",
                    Size = ButtonSize.Md,
                    Variant = ButtonVariant.Secondary,
                },
                new Button
                {
                    Icon = IconKind.Plus,
                    Size = ButtonSize.Md,
                    Variant = ButtonVariant.Outline,
                }
            )
        );
        rows.Add(
            WrapRow(
                new Button
                {
                    Text = "Large",
                    Size = ButtonSize.Lg,
                    Variant = ButtonVariant.Primary,
                },
                new Button
                {
                    Text = "Large",
                    Size = ButtonSize.Lg,
                    Variant = ButtonVariant.Secondary,
                },
                new Button
                {
                    Icon = IconKind.Plus,
                    Size = ButtonSize.Lg,
                    Variant = ButtonVariant.Outline,
                }
            )
        );
        rows.Add(
            WrapRow(
                new Button
                {
                    Text = "Go",
                    Size = ButtonSize.Sm,
                    Variant = ButtonVariant.Secondary,
                }
            )
        );
        return rows;
    }

    // A Card, not a bare Stack: its surface gives the 360-wide column a visible edge, so each
    // button's width can be read against the column it sits in.
    private static Control DefaultWidthColumn()
    {
        var col = new Card { Width = 360 };
        col.Add(new Label { Text = "Default — fits content", TextColor = ThemeColor.Muted });
        col.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
        col.Add(new Label { Text = "FullWidth = true", TextColor = ThemeColor.Muted });
        col.Add(
            new Button
            {
                Text = "Continue",
                Variant = ButtonVariant.Primary,
                FullWidth = true,
            }
        );
        col.Add(new Label { Text = "Width = 240", TextColor = ThemeColor.Muted });
        col.Add(
            new Button
            {
                Text = "Continue",
                Variant = ButtonVariant.Outline,
                Width = 240,
            }
        );
        return col;
    }

    private static Control ConfirmCard()
    {
        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Delete project?",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(
            new Label
            {
                Text = "This action cannot be undone.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
        footer.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
        card.Add(footer);
        return card;
    }

    private static Control BuildButtonGroup()
    {
        // actions.md §ButtonGroup: Secondary is the default and only generally recommended
        // variant, and every segment shares one variant/size — Save/Save-as/Discard "mixed
        // variants" and a hand-mixed selected-page fill are both A-31 banned patterns, so neither
        // survives here (Phase 7.1). Where selection semantics were being faked, see
        // SegmentedControl instead — it keeps a real selected-fill state; ButtonGroup never does.
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var actions = new ButtonGroup();
        actions.Add(new Button { Text = "Copy", Variant = ButtonVariant.Secondary });
        actions.Add(new Button { Text = "Cut", Variant = ButtonVariant.Secondary });
        actions.Add(new Button { Text = "Paste", Variant = ButtonVariant.Secondary });
        stack.Add(
            Section(
                "Joined row",
                """
                var actions = new ButtonGroup();
                actions.Add(new Button { Text = "Copy",  Variant = ButtonVariant.Secondary });
                actions.Add(new Button { Text = "Cut",   Variant = ButtonVariant.Secondary });
                actions.Add(new Button { Text = "Paste", Variant = ButtonVariant.Secondary });
                """,
                actions
            )
        );

        var toolbar = new ButtonGroup();
        toolbar.Add(new Button { Icon = IconKind.Bold, Variant = ButtonVariant.Ghost });
        toolbar.Add(new Button { Icon = IconKind.Italic, Variant = ButtonVariant.Ghost });
        toolbar.Add(new Button { Icon = IconKind.Underline, Variant = ButtonVariant.Ghost });
        stack.Add(
            Section(
                "Icon-only toolbar (Ghost)",
                """
                // Ghost groups are allowed inside toolbars on SurfaceHeader (actions.md).
                var toolbar = new ButtonGroup();
                toolbar.Add(new Button { Icon = IconKind.Bold,      Variant = ButtonVariant.Ghost });
                toolbar.Add(new Button { Icon = IconKind.Italic,    Variant = ButtonVariant.Ghost });
                toolbar.Add(new Button { Icon = IconKind.Underline, Variant = ButtonVariant.Ghost });
                """,
                toolbar
            )
        );

        var withDisabled = new ButtonGroup();
        withDisabled.Add(new Button { Text = "Left", Variant = ButtonVariant.Secondary });
        withDisabled.Add(
            new Button
            {
                Text = "Center",
                Variant = ButtonVariant.Secondary,
                Enabled = false,
            }
        );
        withDisabled.Add(new Button { Text = "Right", Variant = ButtonVariant.Secondary });
        stack.Add(
            Section(
                "Disabled segment",
                """
                // Per-segment Enabled = false dims that button to 45% and drops ITS dividers to
                // BorderSubtle — the group stays interactive around it.
                var withDisabled = new ButtonGroup();
                withDisabled.Add(new Button { Text = "Left", Variant = ButtonVariant.Secondary });
                withDisabled.Add(new Button
                {
                    Text = "Center",
                    Variant = ButtonVariant.Secondary,
                    Enabled = false,
                });
                withDisabled.Add(new Button { Text = "Right", Variant = ButtonVariant.Secondary });
                """,
                withDisabled
            )
        );

        var pager = new ButtonGroup();
        pager.Add(new Button { Icon = IconKind.ChevronLeft, Variant = ButtonVariant.Secondary });
        pager.Add(new Button { Text = "1", Variant = ButtonVariant.Secondary });
        pager.Add(
            new Button
            {
                Text = "2",
                Variant = ButtonVariant.Secondary,
                Enabled = false,
            }
        );
        pager.Add(new Button { Text = "3", Variant = ButtonVariant.Secondary });
        pager.Add(new Button { Icon = IconKind.ChevronRight, Variant = ButtonVariant.Secondary });
        stack.Add(
            Section(
                "Pager",
                """
                // The current page is Enabled = false, not a hand-rolled "selected" Primary fill —
                // ButtonGroup segments fire independent commands, they don't hold selection state.
                // A one-of-N selector (tabs, view switcher) belongs in SegmentedControl instead.
                var pager = new ButtonGroup();
                pager.Add(new Button { Icon = IconKind.ChevronLeft,  Variant = ButtonVariant.Secondary });
                pager.Add(new Button { Text = "1", Variant = ButtonVariant.Secondary });
                pager.Add(new Button { Text = "2", Variant = ButtonVariant.Secondary, Enabled = false });
                pager.Add(new Button { Text = "3", Variant = ButtonVariant.Secondary });
                pager.Add(new Button { Icon = IconKind.ChevronRight, Variant = ButtonVariant.Secondary });
                """,
                pager
            )
        );

        var primaryGroup = new ButtonGroup();
        primaryGroup.Add(new Button { Text = "Undo", Variant = ButtonVariant.Primary });
        primaryGroup.Add(new Button { Text = "Redo", Variant = ButtonVariant.Primary });
        stack.Add(
            Section(
                "Variant: Primary",
                """
                // Primary has no border for the -1px overlap to collapse, so the GROUP paints the
                // seam: Primary.Foreground (the fill's guaranteed contrast on-color) at 25% alpha,
                // drawn after the segments so a hover fill stops at the hairline.
                var primaryGroup = new ButtonGroup();
                primaryGroup.Add(new Button { Text = "Undo", Variant = ButtonVariant.Primary });
                primaryGroup.Add(new Button { Text = "Redo", Variant = ButtonVariant.Primary });
                """,
                primaryGroup
            )
        );

        var destructiveGroup = new ButtonGroup();
        destructiveGroup.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
        destructiveGroup.Add(new Button { Text = "Archive", Variant = ButtonVariant.Destructive });
        stack.Add(
            Section(
                "Variant: Destructive",
                """
                // Same painted seam as Primary, in Destructive's own on-color — the hairline tracks
                // the variant rather than a fixed neutral, so it reads on red as it does on blue.
                var destructiveGroup = new ButtonGroup();
                destructiveGroup.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
                destructiveGroup.Add(new Button { Text = "Archive", Variant = ButtonVariant.Destructive });
                """,
                destructiveGroup
            )
        );

        var outlineGroup = new ButtonGroup();
        outlineGroup.Add(new Button { Text = "Save", Variant = ButtonVariant.Outline });
        outlineGroup.Add(new Button { Text = "Discard", Variant = ButtonVariant.Outline });
        outlineGroup.Add(new Button { Text = "Reset", Variant = ButtonVariant.Outline });
        // Keep the disabled segment at an END of the group. Only First/Last get asymmetric radii, which
        // is what routes a border into IDrawingContext's per-corner stroke path; a Middle segment is
        // square and takes the plain DrawRectangle branch instead. Moved inward, this stops exercising
        // the path it exists to show, and nothing in the build or the suite would flag it.
        outlineGroup.Add(
            new Button
            {
                Text = "Publish",
                Variant = ButtonVariant.Outline,
                Enabled = false,
            }
        );
        stack.Add(
            Section(
                "Variant: Outline",
                """
                // Outline needs no painted seam: its 60% alpha primary-tinted border IS the divider,
                // collapsed to one hairline by the -1px overlap. Painting on top would double it.
                //
                // Four segments so every seam shows. The end caps round their outer corners only, which
                // sends their border down the per-corner path in IDrawingContext; the square middle
                // segments take the axis-aligned primitive, which the D2D backend has always inset by
                // half the stroke width. The per-corner path now does the same, so every edge lands
                // inside one whole device pixel column instead of straddling two and the border reads
                // as a single crisp 1px line, at the seams and around the outside.
                //
                // Hover an end cap. Outline rests on a transparent fill, so at rest it STROKES its
                // border; the hover fill is opaque, which switches it to the two-concentric-fills
                // border-box route that was already crisp. Those two routes used to disagree — hovering
                // visibly sharpened the border — and now they agree.
                //
                // Publish is disabled, and disabled is the OTHER state that keeps the transparent rest
                // fill, so it stays on the stroke route. As an end cap it also keeps the per-corner
                // radii. Its border drops to BorderSubtle and dims with the segment, so it reads
                // fainter than its neighbours — but just as sharp.
                var outlineGroup = new ButtonGroup();
                outlineGroup.Add(new Button { Text = "Save",    Variant = ButtonVariant.Outline });
                outlineGroup.Add(new Button { Text = "Discard", Variant = ButtonVariant.Outline });
                outlineGroup.Add(new Button { Text = "Reset",   Variant = ButtonVariant.Outline });
                outlineGroup.Add(new Button { Text = "Publish", Variant = ButtonVariant.Outline, Enabled = false });
                """,
                outlineGroup
            )
        );

        var warningGroup = new ButtonGroup();
        warningGroup.Add(new Button { Text = "Confirm", Variant = ButtonVariant.Warning });
        warningGroup.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Warning });
        stack.Add(
            Section(
                "Variant: Warning",
                """
                // Warning is the third painted-seam variant. Because the seam is 25% of the variant's
                // own on-color, and the palette picks that on-color for maximum contrast against the
                // fill, the hairline lightens or darkens to suit the amber — flip the theme to see it
                // invert. A fixed neutral would stay visible, but it would fix the polarity; deriving
                // from the on-color lets one rule follow every theme and accent preset.
                var warningGroup = new ButtonGroup();
                warningGroup.Add(new Button { Text = "Confirm", Variant = ButtonVariant.Warning });
                warningGroup.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Warning });
                """,
                warningGroup
            )
        );

        var seamRuleGroup = new ButtonGroup();
        seamRuleGroup.Add(new Button { Text = "Undo", Variant = ButtonVariant.Primary });
        seamRuleGroup.Add(new Button { Text = "Redo", Variant = ButtonVariant.Primary });
        seamRuleGroup.Add(new Button { Text = "History", Variant = ButtonVariant.Secondary });
        stack.Add(
            Section(
                "Seams are decided per pair",
                """
                // Undo|Redo is two borderless fills, so the group PAINTS that seam. Redo|History is
                // not, because Secondary already carries a Border the -1px overlap collapses into a
                // divider — painting there too would stack two hairlines on one column. Every
                // interior seam ends up with exactly one, whichever way it was produced.
                //
                // The mixed variants are a demo-only device for showing both seam kinds side by side.
                // actions.md is explicit that a real group keeps ONE variant throughout; the per-pair
                // rule exists to keep the paint honest, not to invite mixing.
                var seamRuleGroup = new ButtonGroup();
                seamRuleGroup.Add(new Button { Text = "Undo",    Variant = ButtonVariant.Primary });
                seamRuleGroup.Add(new Button { Text = "Redo",    Variant = ButtonVariant.Primary });
                seamRuleGroup.Add(new Button { Text = "History", Variant = ButtonVariant.Secondary });
                """,
                seamRuleGroup
            )
        );

        var ghostGroup = new ButtonGroup();
        ghostGroup.Add(new Button { Icon = IconKind.Eye, Variant = ButtonVariant.Ghost });
        ghostGroup.Add(new Button { Icon = IconKind.EyeOff, Variant = ButtonVariant.Ghost });
        stack.Add(
            Section(
                "Variant: Ghost",
                """
                // Ghost is the one variant that stays seamless: it is borderless like Primary, but
                // it has no fill for a painted hairline to sit on, so a seam would hang in mid-air.
                // Its hover wash separates the segments instead. Icon-only glyphs rest muted
                // (ForegroundMuted) while text rests in Foreground; both rise on hover.
                var ghostGroup = new ButtonGroup();
                ghostGroup.Add(new Button { Icon = IconKind.Eye,    Variant = ButtonVariant.Ghost });
                ghostGroup.Add(new Button { Icon = IconKind.EyeOff, Variant = ButtonVariant.Ghost });
                """,
                ghostGroup
            )
        );

        var disabledInGroupGroup = new ButtonGroup();
        disabledInGroupGroup.Add(new Button { Text = "Enabled", Variant = ButtonVariant.Primary });
        disabledInGroupGroup.Add(
            new Button
            {
                Text = "Disabled",
                Variant = ButtonVariant.Primary,
                Enabled = false,
            }
        );
        disabledInGroupGroup.Add(new Button { Text = "Enabled", Variant = ButtonVariant.Primary });
        stack.Add(
            Section(
                "Disabled segment (in Primary group)",
                """
                // A disabled segment dims to 45% opacity, and BOTH of its painted seams dim with it.
                // They have to do it themselves: the group draws them outside the segment's opacity
                // layer, so at full alpha they would ring the dimmed button. BorderSubtle is not the
                // answer here — that is a border token, and Primary has no border.
                var disabledInGroupGroup = new ButtonGroup();
                disabledInGroupGroup.Add(new Button { Text = "Enabled",  Variant = ButtonVariant.Primary });
                disabledInGroupGroup.Add(new Button
                {
                    Text = "Disabled",
                    Variant = ButtonVariant.Primary,
                    Enabled = false,
                });
                disabledInGroupGroup.Add(new Button { Text = "Enabled",  Variant = ButtonVariant.Primary });
                """,
                disabledInGroupGroup
            )
        );

        var iconGroup = new ButtonGroup();
        iconGroup.Add(new Button { Icon = IconKind.Plus, Variant = ButtonVariant.Primary });
        iconGroup.Add(new Button { Icon = IconKind.Minus, Variant = ButtonVariant.Secondary });
        iconGroup.Add(new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline });
        stack.Add(
            Section(
                "Icon-only segments (mixed variants for variety)",
                """
                // Icon-only buttons in a group. Each segment still requires Text to be empty and
                // Icon to be set. The mixed variants also show the per-SEAM rule: a hairline is
                // painted only where BOTH sides are borderless solid fills, so neither seam here
                // gets one — Secondary and Outline each bring their own border. Mixing variants is
                // a demo-only device; a real group keeps one.
                var iconGroup = new ButtonGroup();
                iconGroup.Add(new Button { Icon = IconKind.Plus,     Variant = ButtonVariant.Primary });
                iconGroup.Add(new Button { Icon = IconKind.Minus,    Variant = ButtonVariant.Secondary });
                iconGroup.Add(new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline });
                """,
                iconGroup
            )
        );

        var navGroup = new ButtonGroup();
        navGroup.Add(new Button { Icon = IconKind.ChevronLeft, Variant = ButtonVariant.Secondary });
        navGroup.Add(new Button { Text = "Prev", Variant = ButtonVariant.Secondary });
        navGroup.Add(new Button { Text = "Next", Variant = ButtonVariant.Secondary });
        navGroup.Add(new Button { Icon = IconKind.ChevronRight, Variant = ButtonVariant.Secondary });
        stack.Add(
            Section(
                "Keyboard navigation: Left/Right arrow focus roving",
                """
                // Tab enters the group and focuses the first segment. Left/Right arrows then move
                // focus between segments. The group acts as a single tab stop (roving tabindex pattern).
                // Shift+Tab moves focus backward out of the group.
                var navGroup = new ButtonGroup();
                navGroup.Add(new Button { Icon = IconKind.ChevronLeft, Variant = ButtonVariant.Secondary });
                navGroup.Add(new Button { Text = "Prev", Variant = ButtonVariant.Secondary });
                navGroup.Add(new Button { Text = "Next", Variant = ButtonVariant.Secondary });
                navGroup.Add(new Button { Icon = IconKind.ChevronRight, Variant = ButtonVariant.Secondary });
                """,
                navGroup
            )
        );

        return stack;
    }

    private static Control BuildToggle()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new Toggle { Text = "Off" }
                new Toggle { Text = "On", IsOn = true }
                """,
                WrapRow(new Toggle { Text = "Off" }, new Toggle { Text = "On", IsOn = true })
            )
        );

        Toggle IconToggle(IconKind icon, string name, bool on = false)
        {
            var t = new Toggle { Icon = icon, IsOn = on };
            View.Tooltip(t, name);
            return t;
        }
        stack.Add(
            Section(
                "Icon only (square — the primary toolbar use)",
                """
                // With no Text the toggle renders as a square icon button. Icon-only toggles
                // require a constant tooltip naming the property ("Bold" — never a flipping verb).
                var bold = new Toggle { Icon = IconKind.Bold, IsOn = true };
                View.Tooltip(bold, "Bold");
                """,
                WrapRow(
                    IconToggle(IconKind.Bold, "Bold", on: true),
                    IconToggle(IconKind.Italic, "Italic"),
                    IconToggle(IconKind.Underline, "Underline"),
                    IconToggle(IconKind.Grid3x3, "Grid snap")
                )
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new Toggle { Text = "Off", Enabled = false }
                new Toggle { Text = "On", IsOn = true, Enabled = false }
                """,
                WrapRow(
                    new Toggle { Text = "Off", Enabled = false },
                    new Toggle
                    {
                        Text = "On",
                        IsOn = true,
                        Enabled = false,
                    }
                )
            )
        );

        var formatting = new LPC.Inline { Gap = LPC.StackGap.Xs };
        formatting.Add(new Toggle { Text = "B", IsOn = true });
        formatting.Add(new Toggle { Text = "I" });
        formatting.Add(new Toggle { Text = "U" });
        stack.Add(
            Section(
                "Formatting bar",
                """
                var formatting = new Inline { Gap = StackGap.Xs };
                formatting.Add(new Toggle { Text = "B", IsOn = true });
                formatting.Add(new Toggle { Text = "I" });
                formatting.Add(new Toggle { Text = "U" });
                """,
                formatting
            )
        );

        var alignment = new LPC.Inline { Gap = LPC.StackGap.Xs };
        alignment.Add(new Toggle { Text = "Left", IsOn = true });
        alignment.Add(new Toggle { Text = "Center" });
        alignment.Add(new Toggle { Text = "Right" });
        alignment.Add(new Toggle { Text = "Justify" });
        stack.Add(
            Section(
                "In context",
                """
                var alignment = new Inline { Gap = StackGap.Xs };
                alignment.Add(new Toggle { Text = "Left", IsOn = true });
                alignment.Add(new Toggle { Text = "Center" });
                alignment.Add(new Toggle { Text = "Right" });
                alignment.Add(new Toggle { Text = "Justify" });
                """,
                alignment
            )
        );

        stack.Add(
            Section(
                "Swap content",
                """
                new Toggle
                {
                    Content = new Swap
                    {
                        Animation = SwapAnimation.Rotate,
                        OnContent = new Icon { Kind = IconKind.Moon, IconSize = 18 },
                        OffContent = new Icon { Kind = IconKind.Sun, IconSize = 18 },
                    },
                }
                """,
                WrapRow(
                    new Toggle
                    {
                        Content = new Swap
                        {
                            Animation = SwapAnimation.Rotate,
                            OnContent = new Icon { Kind = IconKind.Moon, IconSize = 18 },
                            OffContent = new Icon { Kind = IconKind.Sun, IconSize = 18 },
                        },
                    },
                    new Toggle
                    {
                        IsOn = true,
                        Content = new Swap
                        {
                            Animation = SwapAnimation.Scale,
                            OnContent = new Icon { Kind = IconKind.Eye, IconSize = 18 },
                            OffContent = new Icon { Kind = IconKind.EyeOff, IconSize = 18 },
                        },
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Manual size",
                """
                new Toggle { Text = "Bold", Width = 140, Height = 48 }
                new Toggle { Icon = IconKind.Bold, Width = 56, Height = 56 }
                new Toggle
                {
                    Content = new Swap
                    {
                        OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                        OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                    },
                    Width = 64,
                    Height = 64,
                }
                """,
                WrapRow(
                    new Toggle
                    {
                        Text = "Bold",
                        Width = 140,
                        Height = 48,
                    },
                    new Toggle
                    {
                        Icon = IconKind.Bold,
                        Width = 56,
                        Height = 56,
                    },
                    new Toggle
                    {
                        Content = new Swap
                        {
                            OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                            OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                        },
                        Width = 64,
                        Height = 64,
                    }
                )
            )
        );

        return stack;
    }

    private static Control BuildToggleSwitch()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new ToggleSwitch()
                new ToggleSwitch { IsOn = true }
                """,
                WrapRow(new ToggleSwitch(), new ToggleSwitch { IsOn = true })
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new ToggleSwitch { Enabled = false }
                new ToggleSwitch { IsOn = true, Enabled = false }
                """,
                WrapRow(new ToggleSwitch { Enabled = false }, new ToggleSwitch { IsOn = true, Enabled = false })
            )
        );

        stack.Add(
            Section(
                "Variants",
                """
                new ToggleSwitch { Variant = ToggleSwitchVariant.Filled }
                new ToggleSwitch { Variant = ToggleSwitchVariant.Filled, IsOn = true }
                new ToggleSwitch { Variant = ToggleSwitchVariant.Outlined }
                new ToggleSwitch { Variant = ToggleSwitchVariant.Outlined, IsOn = true }
                """,
                WrapRow(
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Filled },
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Filled, IsOn = true },
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Outlined },
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Outlined, IsOn = true }
                ),
                WrapRow(
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Filled, Enabled = false },
                    new ToggleSwitch
                    {
                        Variant = ToggleSwitchVariant.Filled,
                        IsOn = true,
                        Enabled = false,
                    },
                    new ToggleSwitch { Variant = ToggleSwitchVariant.Outlined, Enabled = false },
                    new ToggleSwitch
                    {
                        Variant = ToggleSwitchVariant.Outlined,
                        IsOn = true,
                        Enabled = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Size ramp",
                """
                new ToggleSwitch { Size = ControlSize.Sm }
                new ToggleSwitch { Size = ControlSize.Md }
                new ToggleSwitch { Size = ControlSize.Lg }
                new ToggleSwitch { Size = ControlSize.Sm, IsOn = true }
                new ToggleSwitch { Size = ControlSize.Md, IsOn = true }
                new ToggleSwitch { Size = ControlSize.Lg, IsOn = true }
                """,
                WrapRow(
                    new ToggleSwitch { Size = ControlSize.Sm },
                    new ToggleSwitch { Size = ControlSize.Md },
                    new ToggleSwitch { Size = ControlSize.Lg }
                ),
                WrapRow(
                    new ToggleSwitch { Size = ControlSize.Sm, IsOn = true },
                    new ToggleSwitch { Size = ControlSize.Md, IsOn = true },
                    new ToggleSwitch { Size = ControlSize.Lg, IsOn = true }
                )
            )
        );

        stack.Add(
            Section(
                "With label",
                """
                new ToggleSwitch { Label = "Enable notifications" }
                new ToggleSwitch { Label = "Dark mode", IsOn = true }
                """,
                new ToggleSwitch { Label = "Enable notifications" },
                new ToggleSwitch { Label = "Dark mode", IsOn = true }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 380 };
                card.Add(new Label
                {
                    Text = "Preferences",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(
                    SettingsRow("Email alerts", "Send a summary every morning.", on: true));
                card.Add(new Divider());
                card.Add(
                    SettingsRow("Push notifications", "Notify on this device.", on: false));
                card.Add(new Divider());
                card.Add(
                    SettingsRow(
                        "Sync (read-only)",
                        "Managed by your administrator.",
                        on: true,
                        enabled: false));
                """,
                SettingsCard()
            )
        );

        return stack;
    }

    private static Control SettingsCard()
    {
        var card = new Card { Width = 380 };
        card.Add(
            new Label
            {
                Text = "Preferences",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(SettingsRow("Email alerts", "Send a summary every morning.", on: true));
        card.Add(new Divider());
        card.Add(SettingsRow("Push notifications", "Notify on this device.", on: false));
        card.Add(new Divider());
        card.Add(SettingsRow("Sync (read-only)", "Managed by your administrator.", on: true, enabled: false));
        return card;
    }

    private static Control SettingsRow(string title, string subtitle, bool on, bool enabled = true)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Justify = StackJustify.Between };
        var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        text.Add(new Label { Text = title, FontWeight = 500 });
        text.Add(new Label { Text = subtitle, TextColor = ThemeColor.Muted });
        row.Add(text);
        row.Add(new ToggleSwitch { IsOn = on, Enabled = enabled });
        return row;
    }

    private static Control BuildSwap()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        static Swap VariantSwap(SwapVariant v) =>
            new()
            {
                Variant = v,
                OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                Width = 40,
                Height = 40,
            };

        stack.Add(
            Section(
                "Variants",
                """
                new Swap
                {
                    Variant = SwapVariant.Outlined, // Default / Outlined / Filled
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                    Width = 40,
                    Height = 40,
                }
                """,
                WrapRow(VariantSwap(SwapVariant.Default), VariantSwap(SwapVariant.Outlined), VariantSwap(SwapVariant.Filled))
            )
        );

        static Swap ColorSwap(SwapVariant v, ThemeColor c) =>
            new()
            {
                Variant = v,
                Color = c,
                OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                Width = 40,
                Height = 40,
            };

        stack.Add(
            Section(
                "Color (ThemeColor axis)",
                """
                new Swap
                {
                    Variant = SwapVariant.Filled, // Default / Outlined / Filled
                    Color = ThemeColor.Primary, // tints both glyph faces and the chrome
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                    Width = 40,
                    Height = 40,
                }
                """,
                WrapRow(
                    ColorSwap(SwapVariant.Default, ThemeColor.Primary),
                    ColorSwap(SwapVariant.Outlined, ThemeColor.Primary),
                    ColorSwap(SwapVariant.Filled, ThemeColor.Primary),
                    ColorSwap(SwapVariant.Default, ThemeColor.Destructive),
                    ColorSwap(SwapVariant.Outlined, ThemeColor.Destructive),
                    ColorSwap(SwapVariant.Filled, ThemeColor.Destructive)
                )
            )
        );

        stack.Add(
            Section(
                "Color + caller-tinted face (guard-respect)",
                """
                new Swap
                {
                    Variant = SwapVariant.Filled,
                    Color = ThemeColor.Primary,
                    // The on-content's own Color is a caller statement — Swap.Color never overwrites it.
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20, Color = ThemeColor.Destructive },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                    Width = 40,
                    Height = 40,
                }
                """,
                new Swap
                {
                    Variant = SwapVariant.Filled,
                    Color = ThemeColor.Primary,
                    OnContent = new Icon
                    {
                        Kind = IconKind.Sun,
                        IconSize = 20,
                        Color = ThemeColor.Destructive,
                    },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        stack.Add(
            Section(
                "Text labels",
                """
                new Swap
                {
                    OnContent = new Label { Text = "Light" },
                    OffContent = new Label { Text = "Dark" },
                    Width = 100,
                    Height = 32,
                }
                """,
                new Swap
                {
                    OnContent = new Label { Text = "Light" },
                    OffContent = new Label { Text = "Dark" },
                    Width = 100,
                    Height = 32,
                }
            )
        );

        stack.Add(
            Section(
                "Theme mode (icons)",
                """
                new Swap
                {
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 22 },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 22 },
                    Width = 40,
                    Height = 40,
                }
                """,
                new Swap
                {
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 22 },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 22 },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        stack.Add(
            Section(
                "Play / pause",
                """
                new Swap
                {
                    IsOn = true,
                    OnContent = new Icon
                    {
                        Kind = IconKind.Pause,
                        IconSize = 22,
                        Color = ThemeColor.Primary,
                    },
                    OffContent = new Icon
                    {
                        Kind = IconKind.Play,
                        IconSize = 22,
                        Color = ThemeColor.Primary,
                    },
                    Width = 40,
                    Height = 40,
                }
                """,
                new Swap
                {
                    IsOn = true,
                    OnContent = new Icon
                    {
                        Kind = IconKind.Pause,
                        IconSize = 22,
                        Color = ThemeColor.Primary,
                    },
                    OffContent = new Icon
                    {
                        Kind = IconKind.Play,
                        IconSize = 22,
                        Color = ThemeColor.Primary,
                    },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new Swap
                {
                    OnContent = new Icon { Kind = IconKind.Volume, IconSize = 22 },
                    OffContent = new Icon
                    {
                        Kind = IconKind.VolumeX,
                        IconSize = 22,
                        Color = ThemeColor.Muted,
                    },
                    Width = 40,
                    Height = 40,
                }
                """,
                new Swap
                {
                    OnContent = new Icon { Kind = IconKind.Volume, IconSize = 22 },
                    OffContent = new Icon
                    {
                        Kind = IconKind.VolumeX,
                        IconSize = 22,
                        Color = ThemeColor.Muted,
                    },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        stack.Add(
            Section(
                "Transition animations (fade / scale / rotate / flip)",
                """
                new Swap { Animation = SwapAnimation.Fade, ... }
                new Swap { Animation = SwapAnimation.Scale, ... }
                new Swap { Animation = SwapAnimation.Rotate, ... }
                // click any of them to swap between sun and moon
                """,
                SwapAnimRow()
            )
        );

        return stack;
    }

    private static Control SwapAnimRow()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        foreach (
            var (anim, on) in new[]
            {
                (SwapAnimation.Fade, false),
                (SwapAnimation.Scale, true),
                (SwapAnimation.Rotate, false),
                (SwapAnimation.Flip, true),
            }
        )
        {
            var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
            col.Add(
                new Swap
                {
                    Animation = anim,
                    IsOn = on,
                    OnContent = new Icon { Kind = IconKind.Sun, IconSize = 22 },
                    OffContent = new Icon { Kind = IconKind.Moon, IconSize = 22 },
                    Width = 40,
                    Height = 40,
                }
            );
            col.Add(new Label { Text = anim.ToString(), TextColor = ThemeColor.Muted });
            row.Add(col);
        }
        return row;
    }

    private static Control BuildSplitButton()
    {
        static SplitButton Save(SplitButtonVariant variant = SplitButtonVariant.Primary, ButtonSize size = ButtonSize.Md)
        {
            var split = new SplitButton
            {
                Text = "Save",
                Variant = variant,
                Size = size,
                ChevronTooltip = "More save options",
            };
            split.Menu.AddItem("Save as…", null, () => { });
            split.Menu.AddItem("Save all", null, () => { });
            return split;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Primary and Secondary",
                """
                var split = new SplitButton { Text = "Save", ChevronTooltip = "More save options" };
                split.Menu.AddItem("Save as…", null, SaveAs);
                split.Menu.AddItem("Save all", null, SaveAll);
                """,
                Row(Save(), Save(SplitButtonVariant.Secondary))
            )
        );
        stack.Add(
            Section(
                "Sizes",
                """
                new SplitButton { Text = "Save", Size = ButtonSize.Sm }
                """,
                Row(Save(size: ButtonSize.Sm), Save(), Save(size: ButtonSize.Lg))
            )
        );

        var run = new SplitButton
        {
            Text = "Run",
            Icon = IconKind.Play,
            ChevronTooltip = "More run options",
        };
        run.Menu.AddItem("Run without debugging", null, () => { });
        run.Menu.AddItem("Profile", null, () => { });
        stack.Add(
            Section(
                "With an icon",
                """
                new SplitButton { Text = "Run", Icon = IconKind.Play }
                """,
                Row(run)
            )
        );

        var busy = Save();
        busy.IsBusy = true;
        var disabled = Save();
        disabled.Enabled = false;
        stack.Add(
            Section(
                "Busy and disabled",
                """
                split.IsBusy = true;   // the chevron stays live
                split.Enabled = false; // both segments
                """,
                Row(busy, disabled)
            )
        );
        return stack;
    }

    /// <summary>
    /// The disabled Primary as the theme paints it, under the same buttons in the Dimmed look. The look is one setting
    /// for the whole app, so the sample turns Neutral on only while the pointer is on it, and keeps it out of the saved
    /// theme. <c>tools/capture.sh --state neutral</c> captures it.
    /// </summary>
    private sealed class DisabledPrimaryLookSample : LPC.StackPanel, ICaptureStates
    {
        private DisabledPrimaryLook _before;
        private System.IDisposable? _unsaved;
        private bool _showsNeutral;

        public DisabledPrimaryLookSample()
        {
            Gap = LPC.StackGap.Sm;
            Add(SampleRow("Dimmed", asDimmed: true));
            Add(SampleRow("This theme", asDimmed: false));
            PointerWithinChanged += () => ShowNeutral(IsPointerWithin);
        }

        public IReadOnlyList<string> States { get; } = ["page", "neutral"];

        public Task EnterAsync(string state)
        {
            ShowNeutral(state == "neutral");
            return Task.CompletedTask;
        }

        public Task LeaveAsync() => EnterAsync("page");

        private void ShowNeutral(bool neutral)
        {
            if (neutral == _showsNeutral)
                return;
            _showsNeutral = neutral;
            if (neutral)
            {
                _before = ThemeManager.DisabledPrimaryLook;
                _unsaved = DarkraiseApplication.Current?.SuspendThemePersistence();
                ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
            }
            else
            {
                ThemeManager.SetDisabledPrimaryLook(_before);
                _unsaved?.Dispose();
            }
        }

        // asDimmed: enabled buttons that take no input, at the disabled opacity, which is what Dimmed paints whatever the
        // theme says.
        private static Control SampleRow(string label, bool asDimmed)
        {
            Button[] buttons =
            [
                new() { Text = "Continue", Size = ButtonSize.Sm },
                new() { Text = "Commit merge" },
                new() { Text = "Save", Icon = IconKind.Save },
                new() { Icon = IconKind.Save },
                new() { Text = "Undo" },
                new() { Text = "Redo" },
            ];
            foreach (var button in buttons)
            {
                button.Variant = ButtonVariant.Primary;
                button.Enabled = asDimmed;
                button.IsHitTestVisible = !asDimmed;
                button.Focusable = !asDimmed;
            }
            var group = new ButtonGroup();
            group.Add(buttons[^2]);
            group.Add(buttons[^1]);
            var samples = WrapRow([.. buttons[..^2], group]);
            if (asDimmed)
                samples.Opacity = ThemeTokens.DisabledOpacity;
            return WrapRow(new Label { Text = label, Width = 80 }, samples);
        }
    }
}
