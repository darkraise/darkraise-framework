namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class StatusDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Badge",
            IconKind.BadgeCheck,
            () => Page("Badge", "Pill-shaped status indicator with semantic and fixed-accent variants.", BuildBadge())
        );
        yield return new Entry(
            "Kbd",
            IconKind.Keyboard,
            () => Page("Kbd", "Inline keycap label rendered in a monospace font.", BuildKbd())
        );
        yield return new Entry(
            "Spinner",
            IconKind.LoaderCircle,
            () => Page("Spinner", "Continuously rotating loading indicator.", BuildSpinner())
        );
        yield return new Entry(
            "Skeleton",
            IconKind.Square,
            () => Page("Skeleton", "Pulsing placeholder for loading content.", BuildSkeleton())
        );
        yield return new Entry(
            "Stat",
            IconKind.BarChart3,
            () => Page("Stat", "Numeric KPI display with optional trend delta.", BuildStat())
        );
        yield return new Entry(
            "Avatar",
            IconKind.User,
            () => Page("Avatar", "Circular avatar: image content, initials, or an icon fallback.", BuildAvatar())
        );
        yield return new Entry(
            "CircularProgressBar",
            IconKind.LoaderCircle,
            () => Page("CircularProgressBar", "Circular, gauge, and indeterminate progress.", BuildCircularProgressBar())
        );
        yield return new Entry(
            "ProgressBar",
            IconKind.Loader,
            () => Page("ProgressBar", "Determinate and indeterminate progress.", BuildProgressBar())
        );
        yield return new Entry(
            "NotificationBell",
            IconKind.Bell,
            () => Page("NotificationBell", "Header bell with an unread-count badge.", BuildNotificationBell())
        );
        yield return new Entry(
            "StatusBar",
            IconKind.PanelBottom,
            () =>
                Page(
                    "StatusBar",
                    "The persistent strip at the bottom edge of a main window for ambient, glanceable state — "
                        + "a docked composition of existing controls (window-shell pattern), not a widget.",
                    BuildStatusBar()
                )
        );
    }

    private static Control BuildStatusBar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Read-only (message + indicator cells)",
                """
                // CellSm strip on SurfaceHeader with a 1px BorderSubtle top hairline; the leading
                // message flexes, fixed indicator cells right-align. Inert and interactive cells
                // look identical at rest. The resting message is "Ready" — never blank.
                var bar = new StatusBar { Message = "Ready" };
                bar.AddCell(StatusBar.MonoCell("Ln 42, Col 8"));
                bar.AddCell(StatusBar.TextCell("UTF-8"));
                """,
                MockWindow(
                    StatusBarStrip(
                        "Ready",
                        StatusBar.MonoCell("Ln 42, Col 8"),
                        StatusBar.TextCell("UTF-8"),
                        StatusBar.TextCell("120%")
                    )
                )
            )
        );

        var encoding = new Button
        {
            Text = "UTF-8",
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Sm,
        };
        View.Tooltip(encoding, "Change file encoding");
        var zoom = new Button
        {
            Text = "120%",
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Sm,
        };
        View.Tooltip(zoom, "Change zoom");
        stack.Add(
            Section(
                "Interactive cells (flat buttons opening pickers)",
                """
                // Only cells with an action get interactivity — hover and a tooltip naming the
                // action ("Change file encoding") carry clickability. Ghost Sm buttons are
                // CellSm-high, matching the bar; note the pattern wants interactive cells styled
                // identically to inert ones at rest, while Ghost's label sits a step brighter —
                // the closest shipped primitive.
                var encoding = new Button { Text = "UTF-8", Variant = ButtonVariant.Ghost, Size = ButtonSize.Sm };
                View.Tooltip(encoding, "Change file encoding");
                """,
                MockWindow(StatusBarStrip("Saved 2 minutes ago", StatusBar.MonoCell("Ln 42, Col 8"), encoding, zoom))
            )
        );

        var progressCell = new LPC.Inline { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        progressCell.Add(StatusBar.TextCell("Indexing"));
        progressCell.Add(
            new ProgressBar
            {
                Width = 120,
                Height = 4,
                Value = 48,
            }
        );
        stack.Add(
            Section(
                "Progress-bearing (inline 120px determinate cell)",
                """
                // Background work adds one fixed 120px determinate cell; it appears and
                // disappears with the work — the bar itself never grows (one height, always).
                // The message zone may narrate: "Indexing 3,204 files…".
                var cell = new Inline { Gap = StackGap.Xs, Align = StackAlign.Center };
                cell.Add(label);
                cell.Add(new ProgressBar { Width = 120, Height = 4, Value = 48 });
                """,
                MockWindow(StatusBarStrip("Indexing 3,204 files…", progressCell, StatusBar.TextCell("main")))
            )
        );

        return stack;
    }

    // A bordered mock window frame so the bar reads as bottom-docked chrome, not a floating strip.
    private static Control MockWindow(Control statusBar)
    {
        var frame = new Panel
        {
            Width = 560,
            Height = 130,
            ShowBorder = true,
        };
        var dock = new DockLayout();
        frame.Layout = dock;
        dock.SetDockPosition(statusBar, DockPosition.Bottom);
        frame.Add(statusBar);
        var content = new Panel { Padding = new Padding(12) };
        content.Add(new Label { Text = "Document content", TextColor = ThemeColor.Subtle });
        frame.Add(content);
        return frame;
    }

    private static Control StatusBarStrip(string message, params Control[] trailingCells)
    {
        var bar = new StatusBar { Message = message };
        foreach (var cell in trailingCells)
            bar.AddCell(cell);
        return bar;
    }

    private static Control BuildBadge()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Semantic variants",
                """
                new Badge { Text = "Default" }
                new Badge { Text = "Secondary", Variant = Badge.BadgeVariant.Secondary }
                new Badge { Text = "Destructive", Variant = Badge.BadgeVariant.Destructive }
                new Badge { Text = "Outline", Variant = Badge.BadgeVariant.Outline }
                """,
                WrapRow(
                    new Badge { Text = "Default" },
                    new Badge { Text = "Secondary", Variant = Badge.BadgeVariant.Secondary },
                    new Badge { Text = "Destructive", Variant = Badge.BadgeVariant.Destructive },
                    new Badge { Text = "Outline", Variant = Badge.BadgeVariant.Outline }
                )
            )
        );

        stack.Add(
            Section(
                "Accent palette",
                """
                new Badge { Text = "Red", Variant = Badge.BadgeVariant.Red }
                new Badge { Text = "Green", Variant = Badge.BadgeVariant.Green }
                new Badge { Text = "Blue", Variant = Badge.BadgeVariant.Blue }
                new Badge { Text = "Violet", Variant = Badge.BadgeVariant.Violet }
                new Badge { Text = "Rose", Variant = Badge.BadgeVariant.Rose }
                """,
                WrapRow(
                    new Badge { Text = "Red", Variant = Badge.BadgeVariant.Red },
                    new Badge { Text = "Orange", Variant = Badge.BadgeVariant.Orange },
                    new Badge { Text = "Amber", Variant = Badge.BadgeVariant.Amber },
                    new Badge { Text = "Yellow", Variant = Badge.BadgeVariant.Yellow },
                    new Badge { Text = "Lime", Variant = Badge.BadgeVariant.Lime },
                    new Badge { Text = "Green", Variant = Badge.BadgeVariant.Green },
                    new Badge { Text = "Emerald", Variant = Badge.BadgeVariant.Emerald },
                    new Badge { Text = "Teal", Variant = Badge.BadgeVariant.Teal },
                    new Badge { Text = "Cyan", Variant = Badge.BadgeVariant.Cyan },
                    new Badge { Text = "Sky", Variant = Badge.BadgeVariant.Sky },
                    new Badge { Text = "Blue", Variant = Badge.BadgeVariant.Blue },
                    new Badge { Text = "Indigo", Variant = Badge.BadgeVariant.Indigo },
                    new Badge { Text = "Violet", Variant = Badge.BadgeVariant.Violet },
                    new Badge { Text = "Purple", Variant = Badge.BadgeVariant.Purple },
                    new Badge { Text = "Fuchsia", Variant = Badge.BadgeVariant.Fuchsia },
                    new Badge { Text = "Pink", Variant = Badge.BadgeVariant.Pink },
                    new Badge { Text = "Rose", Variant = Badge.BadgeVariant.Rose }
                )
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                new Badge { Text = "Small", Size = Badge.BadgeSize.Sm }
                new Badge { Text = "Medium", Size = Badge.BadgeSize.Md }
                new Badge { Text = "Large", Size = Badge.BadgeSize.Lg }
                """,
                WrapRow(
                    new Badge { Text = "Small", Size = Badge.BadgeSize.Sm },
                    new Badge { Text = "Medium", Size = Badge.BadgeSize.Md },
                    new Badge { Text = "Large", Size = Badge.BadgeSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "With count",
                """
                new Badge
                {
                    Text = "3",
                    Variant = Badge.BadgeVariant.Destructive,
                    Size = Badge.BadgeSize.Sm,
                }
                new Badge { Text = "12", Variant = Badge.BadgeVariant.Secondary }
                new Badge { Text = "99+", Variant = Badge.BadgeVariant.Default }
                """,
                WrapRow(
                    new Badge
                    {
                        Text = "3",
                        Variant = Badge.BadgeVariant.Destructive,
                        Size = Badge.BadgeSize.Sm,
                    },
                    new Badge { Text = "12", Variant = Badge.BadgeVariant.Secondary },
                    new Badge { Text = "99+", Variant = Badge.BadgeVariant.Default }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                Row(
                    new Label { Text = "Build status", FontWeight = 600 },
                    new Badge { Text = "Passing", Variant = Badge.BadgeVariant.Green }
                )
                Row(
                    new Label { Text = "Deployment", FontWeight = 600 },
                    new Badge { Text = "Failed", Variant = Badge.BadgeVariant.Destructive }
                )
                Row(
                    new Label { Text = "Plan", FontWeight = 600 },
                    new Badge { Text = "Beta", Variant = Badge.BadgeVariant.Outline }
                )
                """,
                Row(
                    new Label { Text = "Build status", FontWeight = 600 },
                    new Badge { Text = "Passing", Variant = Badge.BadgeVariant.Green }
                ),
                Row(
                    new Label { Text = "Deployment", FontWeight = 600 },
                    new Badge { Text = "Failed", Variant = Badge.BadgeVariant.Destructive }
                ),
                Row(
                    new Label { Text = "Plan", FontWeight = 600 },
                    new Badge { Text = "Beta", Variant = Badge.BadgeVariant.Outline }
                )
            )
        );

        stack.Add(
            Section(
                "Overlay positions",
                """
                static Control OverlayCell(Badge.BadgePosition position) =>
                    new Badge
                    {
                        Child = new Avatar { Initials = "AB" },
                        Text = "5",
                        Variant = Badge.BadgeVariant.Destructive,
                        Position = position,
                    };

                WrapRow(
                    OverlayCell(Badge.BadgePosition.TopLeft),
                    OverlayCell(Badge.BadgePosition.Top),
                    OverlayCell(Badge.BadgePosition.TopRight),
                    OverlayCell(Badge.BadgePosition.Right),
                    OverlayCell(Badge.BadgePosition.BottomRight),
                    OverlayCell(Badge.BadgePosition.Bottom),
                    OverlayCell(Badge.BadgePosition.BottomLeft),
                    OverlayCell(Badge.BadgePosition.Left)
                )
                """,
                WrapRow(
                    OverlayCell(Badge.BadgePosition.TopLeft),
                    OverlayCell(Badge.BadgePosition.Top),
                    OverlayCell(Badge.BadgePosition.TopRight),
                    OverlayCell(Badge.BadgePosition.Right),
                    OverlayCell(Badge.BadgePosition.BottomRight),
                    OverlayCell(Badge.BadgePosition.Bottom),
                    OverlayCell(Badge.BadgePosition.BottomLeft),
                    OverlayCell(Badge.BadgePosition.Left)
                )
            )
        );

        stack.Add(
            Section(
                "Status dot",
                """
                new Badge
                {
                    Child = new Avatar { Initials = "QT" },
                    Dot = true,
                    Variant = Badge.BadgeVariant.Green,
                    Position = Badge.BadgePosition.BottomRight,
                }
                // OffsetX/OffsetY tuck the dot inward on a circular child
                new Badge { /* ... */ OffsetX = -4, OffsetY = -4 }
                """,
                WrapRow(
                    new Badge
                    {
                        Child = new Avatar { Initials = "QT" },
                        Dot = true,
                        Variant = Badge.BadgeVariant.Green,
                        Position = Badge.BadgePosition.BottomRight,
                    },
                    new Badge
                    {
                        Child = new Avatar { Initials = "QT" },
                        Dot = true,
                        Variant = Badge.BadgeVariant.Red,
                        Position = Badge.BadgePosition.BottomRight,
                        OffsetX = -4,
                        OffsetY = -4,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Leading icon",
                """
                View.Badge("Verified", Badge.BadgeVariant.Green, Badge.BadgeSize.Md, IconKind.Check)
                View.Badge("Pending", Badge.BadgeVariant.Amber, Badge.BadgeSize.Md, IconKind.Clock)
                new Badge { Text = "Error", Variant = Badge.BadgeVariant.Destructive, Icon = IconKind.TriangleAlert }
                """,
                WrapRow(
                    View.Badge("Verified", Badge.BadgeVariant.Green, Badge.BadgeSize.Md, IconKind.Check),
                    View.Badge("Pending", Badge.BadgeVariant.Amber, Badge.BadgeSize.Md, IconKind.Clock),
                    new Badge
                    {
                        Text = "Error",
                        Variant = Badge.BadgeVariant.Destructive,
                        Icon = IconKind.TriangleAlert,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Trailing icon",
                """
                new Badge { Text = "Verified", Variant = Badge.BadgeVariant.Green, Size = Badge.BadgeSize.Md, Icon = IconKind.Check, IconPosition = Button.IconPlacement.Trailing }
                new Badge { Text = "Pending", Variant = Badge.BadgeVariant.Amber, Size = Badge.BadgeSize.Md, Icon = IconKind.Clock, IconPosition = Button.IconPlacement.Trailing }
                """,
                WrapRow(
                    new Badge
                    {
                        Text = "Verified",
                        Variant = Badge.BadgeVariant.Green,
                        Size = Badge.BadgeSize.Md,
                        Icon = IconKind.Check,
                        IconPosition = Button.IconPlacement.Trailing,
                    },
                    new Badge
                    {
                        Text = "Pending",
                        Variant = Badge.BadgeVariant.Amber,
                        Size = Badge.BadgeSize.Md,
                        Icon = IconKind.Clock,
                        IconPosition = Button.IconPlacement.Trailing,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Explicit icon size",
                """
                new Badge { Text = "Small", Size = Badge.BadgeSize.Sm, Icon = IconKind.Check, IconSize = 16f }
                new Badge { Text = "Medium", Size = Badge.BadgeSize.Md, Icon = IconKind.Check, IconSize = 20f }
                new Badge { Text = "Large", Size = Badge.BadgeSize.Lg, Icon = IconKind.Check, IconSize = 24f }
                """,
                WrapRow(
                    new Badge
                    {
                        Text = "Small",
                        Size = Badge.BadgeSize.Sm,
                        Icon = IconKind.Check,
                        IconSize = 16f,
                    },
                    new Badge
                    {
                        Text = "Medium",
                        Size = Badge.BadgeSize.Md,
                        Icon = IconKind.Check,
                        IconSize = 20f,
                    },
                    new Badge
                    {
                        Text = "Large",
                        Size = Badge.BadgeSize.Lg,
                        Icon = IconKind.Check,
                        IconSize = 24f,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Counts over a control",
                """
                new Badge { Child = new Button { Text = "Inbox" }, Text = "12", Variant = Badge.BadgeVariant.Destructive }
                new Badge { Child = new Button { Text = "Archive" }, Text = "" }              // empty text — overlay hidden
                new Badge { Child = new Button { Text = "Spam" }, Text = "99+", BadgeVisible = false } // force-hidden
                """,
                WrapRow(
                    new Badge
                    {
                        Child = new Button { Text = "Inbox" },
                        Text = "12",
                        Variant = Badge.BadgeVariant.Destructive,
                    },
                    new Badge
                    {
                        Child = new Button { Text = "Archive" },
                        Text = "",
                    },
                    new Badge
                    {
                        Child = new Button { Text = "Spam" },
                        Text = "99+",
                        BadgeVisible = false,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Overlay z-order (badge over badge)",
                """
                // Both cells are overlay Badges, so ranking whole subtrees puts the Archive button
                // in the SAME layer as the Inbox pill and the later button lands on the pill. The
                // renderer composites overlay decorations in their own layer above the bodies of the
                // siblings they sit among, so the "9" pill stays whole where it crosses onto the
                // Archive button.
                var row = new LPC.Inline { Gap = LPC.StackGap.None };
                row.Add(new Badge
                {
                    Child = new Button { Text = "Inbox" },
                    Text = "9",
                    Variant = Badge.BadgeVariant.Destructive,
                    Position = Badge.BadgePosition.Right,
                });
                row.Add(new Badge
                {
                    Child = new Button { Text = "Archive" },
                    Dot = true,
                    Variant = Badge.BadgeVariant.Green,
                });
                """,
                BuildBadgeOverBadgeRow()
            )
        );

        stack.Add(
            Section(
                "Overlay stays under a modal",
                """
                // The overlay layer stops INSIDE any scope whose subtree holds a VISIBLE window-level
                // overlay, so while this dialog is open a badge beside it cannot composite over the
                // scrim or the card. Closed, the dialog is inert and the badges keep their overhang.
                // Scoped to this panel rather than the window, so the whole interaction is local.
                var surface = new Panel { Surface = SurfaceLevel.Surface1 };
                surface.Add(body);   // header row with the two overlay badges
                surface.Add(dialog); // ModalDialog — a topmost child of THIS panel
                open.Click += () => dialog.IsOpen = true;
                """,
                BuildOverlayUnderModalDemo()
            )
        );

        stack.Add(
            Section(
                "Reserved overlay space (tight row)",
                """
                // Overlay pills bleed outside the Badge's own bounds by design and paint above the
                // neighbour they cross onto. ReserveOverlaySpace is the LAYOUT opt-out: it grows the
                // Badge's footprint on the anchored side, so the row spaces around the pill instead
                // of letting it sit on top of the next avatar.
                var tight = new LPC.Inline { Gap = LPC.StackGap.None };
                tight.Add(new Badge
                {
                    Child = new Avatar { Initials = "AB" },
                    Text = "5",
                    Variant = Badge.BadgeVariant.Destructive,
                    Position = Badge.BadgePosition.Right,
                });
                tight.Add(new Avatar { Initials = "CD" });
                tight.Add(new Avatar { Initials = "EF" });
                // ... same row again with ReserveOverlaySpace = true on the badge
                """,
                BuildTightOverlayDemo()
            )
        );

        return stack;
    }

    private static Control BuildBadgeOverBadgeRow()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.None };
        row.Add(
            new Badge
            {
                Child = new Button { Text = "Inbox" },
                Text = "9",
                Variant = Badge.BadgeVariant.Destructive,
                Position = Badge.BadgePosition.Right,
            }
        );
        row.Add(
            new Badge
            {
                Child = new Button { Text = "Archive" },
                Dot = true,
                Variant = Badge.BadgeVariant.Green,
            }
        );
        return row;
    }

    private static Control BuildOverlayUnderModalDemo()
    {
        var surface = new Panel { Surface = SurfaceLevel.Surface1, Height = 170 };

        var body = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        body.Add(new Label { Text = "Header badges", TextColor = ThemeColor.Muted });
        body.Add(BuildBadgeOverBadgeRow());

        var dialog = new ModalDialog { Title = "Confirm", TitleIcon = IconKind.TriangleAlert };
        dialog.Content = new Label
        {
            Text =
                "The badges behind this dialog stay under the scrim and the card — an overlay decoration "
                + "never crosses a window-level overlay.",
            Wrap = true,
        };

        var open = new Button { Text = "Open a dialog over the badges", Variant = ButtonVariant.Outline };
        open.Click += () => dialog.IsOpen = true;
        body.Add(open);

        surface.Add(body);
        surface.Add(dialog); // topmost child of this panel — scopes the whole demo locally
        return surface;
    }

    private static Control BuildTightOverlayRow(bool reserve)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.None };
        row.Add(
            new Badge
            {
                Child = new Avatar { Initials = "AB" },
                Text = "5",
                Variant = Badge.BadgeVariant.Destructive,
                Position = Badge.BadgePosition.Right,
                ReserveOverlaySpace = reserve,
            }
        );
        row.Add(new Avatar { Initials = "CD" });
        row.Add(new Avatar { Initials = "EF" });
        return row;
    }

    private static Control BuildTightOverlayDemo()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(new Label { Text = "Unreserved — pill sits on top of the next avatar", TextColor = ThemeColor.Muted });
        stack.Add(BuildTightOverlayRow(reserve: false));
        stack.Add(new Label { Text = "ReserveOverlaySpace — row spaces around the pill", TextColor = ThemeColor.Muted });
        stack.Add(BuildTightOverlayRow(reserve: true));
        return stack;
    }

    private static Control BuildKbd()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Sizes",
                """
                new Kbd { Text = "Esc", Size = Kbd.KbdSize.Sm }
                new Kbd { Text = "Esc", Size = Kbd.KbdSize.Md }
                new Kbd { Text = "Esc", Size = Kbd.KbdSize.Lg }
                """,
                WrapRow(
                    new Kbd { Text = "Esc", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "Esc", Size = Kbd.KbdSize.Md },
                    new Kbd { Text = "Esc", Size = Kbd.KbdSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "Single keys",
                """
                new Kbd { Text = "Ctrl" }
                new Kbd { Text = "Shift" }
                new Kbd { Text = "Alt" }
                new Kbd { Text = "Tab" }
                new Kbd { Text = "Enter" }
                new Kbd { Text = "Esc" }
                """,
                WrapRow(
                    new Kbd { Text = "Ctrl" },
                    new Kbd { Text = "Shift" },
                    new Kbd { Text = "Alt" },
                    new Kbd { Text = "Tab" },
                    new Kbd { Text = "Enter" },
                    new Kbd { Text = "Space" },
                    new Kbd { Text = "Esc" },
                    new Kbd { Text = "/" }
                )
            )
        );

        stack.Add(
            Section(
                "Combinations",
                """
                Row(new Kbd { Text = "Ctrl" }, new Label { Text = "+" }, new Kbd { Text = "S" })
                Row(
                    new Kbd { Text = "Ctrl" },
                    new Label { Text = "+" },
                    new Kbd { Text = "Shift" },
                    new Label { Text = "+" },
                    new Kbd { Text = "P" })
                Row(new Kbd { Text = "Cmd" }, new Label { Text = "+" }, new Kbd { Text = "K" })
                """,
                Row(new Kbd { Text = "Ctrl" }, new Label { Text = "+" }, new Kbd { Text = "S" }),
                Row(
                    new Kbd { Text = "Ctrl" },
                    new Label { Text = "+" },
                    new Kbd { Text = "Shift" },
                    new Label { Text = "+" },
                    new Kbd { Text = "P" }
                ),
                Row(new Kbd { Text = "Cmd" }, new Label { Text = "+" }, new Kbd { Text = "K" })
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                Row(new Label { Text = "Save the document" },
                    new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "S", Size = Kbd.KbdSize.Sm })
                Row(new Label { Text = "Open command palette" },
                    new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "Shift", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "P", Size = Kbd.KbdSize.Sm })
                """,
                Row(
                    new Label { Text = "Save the document" },
                    new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "S", Size = Kbd.KbdSize.Sm }
                ),
                Row(
                    new Label { Text = "Open command palette" },
                    new Kbd { Text = "Ctrl", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "Shift", Size = Kbd.KbdSize.Sm },
                    new Kbd { Text = "P", Size = Kbd.KbdSize.Sm }
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => new Kbd { Text = "Esc" }));

        return stack;
    }

    private static Control BuildSpinner()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Sizes",
                """
                new Spinner { Size = Spinner.SpinnerSize.Sm }
                new Spinner { Size = Spinner.SpinnerSize.Md }
                new Spinner { Size = Spinner.SpinnerSize.Lg }
                """,
                WrapRow(
                    new Spinner { Size = Spinner.SpinnerSize.Sm },
                    new Spinner { Size = Spinner.SpinnerSize.Md },
                    new Spinner { Size = Spinner.SpinnerSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "Variants",
                """
                new Spinner
                {
                    Variant = Spinner.SpinnerVariant.Default,
                    Size = Spinner.SpinnerSize.Lg,
                }
                new Spinner
                {
                    Variant = Spinner.SpinnerVariant.Primary,
                    Size = Spinner.SpinnerSize.Lg,
                }
                new Spinner
                {
                    Variant = Spinner.SpinnerVariant.Muted,
                    Size = Spinner.SpinnerSize.Lg,
                }
                """,
                WrapRow(
                    new Spinner { Variant = Spinner.SpinnerVariant.Default, Size = Spinner.SpinnerSize.Lg },
                    new Spinner { Variant = Spinner.SpinnerVariant.Primary, Size = Spinner.SpinnerSize.Lg },
                    new Spinner { Variant = Spinner.SpinnerVariant.Muted, Size = Spinner.SpinnerSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                Row(
                    new Spinner { Variant = Spinner.SpinnerVariant.Primary },
                    new Label { Text = "Loading data..." })

                var card = new Card { Width = 320 };
                var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
                row.Add(new Spinner
                {
                    Variant = Spinner.SpinnerVariant.Primary,
                    Size = Spinner.SpinnerSize.Lg,
                });
                var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
                text.Add(new Label { Text = "Syncing workspace", FontWeight = 600 });
                text.Add(new Label
                {
                    Text = "This may take a few moments.",
                    TextColor = ThemeColor.Muted,
                });
                row.Add(text);
                card.Add(row);
                """,
                Row(new Spinner { Variant = Spinner.SpinnerVariant.Primary }, new Label { Text = "Loading data..." }),
                BuildSpinnerCard()
            )
        );

        return stack;
    }

    private static Control BuildSpinnerCard()
    {
        var card = new Card { Width = 320 };
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        row.Add(new Spinner { Variant = Spinner.SpinnerVariant.Primary, Size = Spinner.SpinnerSize.Lg });
        var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        text.Add(new Label { Text = "Syncing workspace", FontWeight = 600 });
        text.Add(new Label { Text = "This may take a few moments.", TextColor = ThemeColor.Muted });
        row.Add(text);
        card.Add(row);
        return card;
    }

    private static Control BuildSkeleton()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Lines",
                """
                new Skeleton { Width = 320, Height = 14 }
                new Skeleton { Width = 280, Height = 14 }
                new Skeleton { Width = 200, Height = 14 }
                """,
                new Skeleton { Width = 320, Height = 14 },
                new Skeleton { Width = 280, Height = 14 },
                new Skeleton { Width = 200, Height = 14 }
            )
        );

        stack.Add(
            Section(
                "Block",
                """
                new Skeleton { Width = 320, Height = 96, CornerRadius = 8 }
                """,
                new Skeleton
                {
                    Width = 320,
                    Height = 96,
                    CornerRadius = 8,
                }
            )
        );

        stack.Add(
            Section(
                "Avatar circle",
                """
                new Skeleton { Width = 24, Height = 24, CornerRadius = 9999 }
                new Skeleton { Width = 32, Height = 32, CornerRadius = 9999 }
                new Skeleton { Width = 48, Height = 48, CornerRadius = 9999 }
                """,
                WrapRow(
                    new Skeleton
                    {
                        Width = 24,
                        Height = 24,
                        CornerRadius = 9999,
                    },
                    new Skeleton
                    {
                        Width = 32,
                        Height = 32,
                        CornerRadius = 9999,
                    },
                    new Skeleton
                    {
                        Width = 48,
                        Height = 48,
                        CornerRadius = 9999,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Composed card",
                """
                var card = new Card { Width = 340 };
                var header = new LPC.Inline
                {
                    Gap = LPC.StackGap.Md,
                    Align = StackAlign.Center,
                };
                header.Add(new Skeleton { Width = 48, Height = 48, CornerRadius = 9999 });
                var headerText = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                headerText.Add(new Skeleton { Width = 160, Height = 14 });
                headerText.Add(new Skeleton { Width = 100, Height = 12 });
                header.Add(headerText);
                card.Add(header);
                card.Add(new Skeleton { Width = 300, Height = 14 });
                card.Add(new Skeleton { Width = 96, Height = 32, CornerRadius = 6 });
                """,
                BuildSkeletonCard()
            )
        );

        return stack;
    }

    private static Control BuildSkeletonCard()
    {
        var card = new Card { Width = 340 };

        var header = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        header.Add(
            new Skeleton
            {
                Width = 48,
                Height = 48,
                CornerRadius = 9999,
            }
        );
        var headerText = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        headerText.Add(new Skeleton { Width = 160, Height = 14 });
        headerText.Add(new Skeleton { Width = 100, Height = 12 });
        header.Add(headerText);
        card.Add(header);

        card.Add(new Skeleton { Width = 300, Height = 14 });
        card.Add(new Skeleton { Width = 280, Height = 14 });
        card.Add(new Skeleton { Width = 220, Height = 14 });
        card.Add(
            new Skeleton
            {
                Width = 96,
                Height = 32,
                CornerRadius = 6,
            }
        );

        return card;
    }

    private static Control BuildStat()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "With icon and caption",
                """
                new Stat
                {
                    Icon = IconKind.DollarSign,
                    Label = "Revenue",
                    Value = "$48,290",
                    Trend = "+12.5%",
                    TrendIsPositive = true,
                    Caption = "vs last month",
                }
                """,
                new Stat
                {
                    Icon = IconKind.DollarSign,
                    Label = "Revenue",
                    Value = "$48,290",
                    Trend = "+12.5%",
                    TrendIsPositive = true,
                    Caption = "vs last month",
                }
            )
        );

        stack.Add(
            Section(
                "Positive trend",
                """
                new Stat
                {
                    Label = "Revenue",
                    Value = "$48,290",
                    Trend = "+12.5%",
                    TrendIsPositive = true,
                }
                """,
                new Stat
                {
                    Label = "Revenue",
                    Value = "$48,290",
                    Trend = "+12.5%",
                    TrendIsPositive = true,
                }
            )
        );

        stack.Add(
            Section(
                "Negative trend",
                """
                new Stat
                {
                    Label = "Sessions",
                    Value = "12,431",
                    Trend = "-3.1%",
                    TrendIsPositive = false,
                }
                """,
                new Stat
                {
                    Label = "Sessions",
                    Value = "12,431",
                    Trend = "-3.1%",
                    TrendIsPositive = false,
                }
            )
        );

        stack.Add(
            Section(
                "No trend",
                """
                new Stat { Label = "Active users", Value = "8,204" }
                """,
                new Stat { Label = "Active users", Value = "8,204" }
            )
        );

        stack.Add(
            Section(
                "KPI row",
                """
                WrapRow(
                    new Stat
                    {
                        Label = "Revenue",
                        Value = "$48,290",
                        Trend = "+12.5%",
                        TrendIsPositive = true,
                        Width = 150,
                    },
                    new Stat
                    {
                        Label = "Orders",
                        Value = "1,284",
                        Trend = "+4.0%",
                        TrendIsPositive = true,
                        Width = 150,
                    },
                    new Stat
                    {
                        Label = "Refunds",
                        Value = "37",
                        Trend = "-8.2%",
                        TrendIsPositive = false,
                        Width = 150,
                    },
                    new Stat { Label = "Uptime", Value = "99.9%", Width = 150 }
                )
                """,
                WrapRow(
                    new Stat
                    {
                        Label = "Revenue",
                        Value = "$48,290",
                        Trend = "+12.5%",
                        TrendIsPositive = true,
                        Width = 150,
                    },
                    new Stat
                    {
                        Label = "Orders",
                        Value = "1,284",
                        Trend = "+4.0%",
                        TrendIsPositive = true,
                        Width = 150,
                    },
                    new Stat
                    {
                        Label = "Refunds",
                        Value = "37",
                        Trend = "-8.2%",
                        TrendIsPositive = false,
                        Width = 150,
                    },
                    new Stat
                    {
                        Label = "Uptime",
                        Value = "99.9%",
                        Width = 150,
                    }
                )
            )
        );

        return stack;
    }

    // Decoded once and shared across the page's lifetime, mirroring MediaDemos' _demoImage pattern —
    // caller-owned, so Avatar draws it but never disposes it; the same source backs every avatar below.
    private static readonly ImageSource? _avatarPhoto = ImageSource.FromBytes(
        PngEncoder.EncodeRgb(AvatarPhotoRgb(96, 64), 96, 64)
    );

    // Wide (96x64) diagonal gradient so the avatar's circular Fill crop visibly centers and crops the
    // photo rather than letterboxing it — a square source wouldn't prove the crop is actually happening.
    private static byte[] AvatarPhotoRgb(int w, int h)
    {
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 3;
                rgb[i] = (byte)(250 - 140 * x / w);
                rgb[i + 1] = (byte)(120 + 100 * y / h);
                rgb[i + 2] = (byte)(80 + 150 * x / w);
            }
        }
        return rgb;
    }

    private static Control BuildAvatar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Sizes",
                """
                new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Sm }
                new Avatar { Initials = "CD", Size = Avatar.AvatarSize.Md }
                new Avatar { Initials = "EF", Size = Avatar.AvatarSize.Lg }
                """,
                WrapRow(
                    new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Sm },
                    new Avatar { Initials = "CD", Size = Avatar.AvatarSize.Md },
                    new Avatar { Initials = "EF", Size = Avatar.AvatarSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "Shape",
                """
                new Avatar { Initials = "AB" }                              // Circle, the default
                new Avatar { Initials = "CD", Shape = AvatarShape.Square } // small corner radius
                new Avatar { Source = photo, Shape = AvatarShape.Square }
                """,
                WrapRow(
                    new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Lg },
                    new Avatar
                    {
                        Initials = "CD",
                        Size = Avatar.AvatarSize.Lg,
                        Shape = AvatarShape.Square,
                    },
                    new Avatar
                    {
                        Source = _avatarPhoto,
                        Size = Avatar.AvatarSize.Lg,
                        Shape = AvatarShape.Square,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Image content",
                """
                new Avatar { Source = photo, Size = Avatar.AvatarSize.Sm }
                new Avatar { Source = photo, Size = Avatar.AvatarSize.Md }
                new Avatar { Source = photo, Size = Avatar.AvatarSize.Lg }
                """,
                WrapRow(
                    new Avatar { Source = _avatarPhoto, Size = Avatar.AvatarSize.Sm },
                    new Avatar { Source = _avatarPhoto, Size = Avatar.AvatarSize.Md },
                    new Avatar { Source = _avatarPhoto, Size = Avatar.AvatarSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "Content precedence: image > initials > icon fallback",
                """
                new Avatar { Source = photo, Initials = "AB", Size = Avatar.AvatarSize.Lg } // Source wins
                new Avatar { Initials = "CD", Size = Avatar.AvatarSize.Lg }                 // no Source -> Initials
                new Avatar { Size = Avatar.AvatarSize.Lg }                                  // neither -> User icon
                """,
                WrapRow(
                    new Avatar
                    {
                        Source = _avatarPhoto,
                        Initials = "AB",
                        Size = Avatar.AvatarSize.Lg,
                    },
                    new Avatar { Initials = "CD", Size = Avatar.AvatarSize.Lg },
                    new Avatar { Size = Avatar.AvatarSize.Lg }
                )
            )
        );

        stack.Add(
            Section(
                "Custom background",
                """
                new Avatar
                {
                    Initials = "JS",
                    Size = Avatar.AvatarSize.Lg,
                    CustomBackground = new Color(220, 60, 70),
                }
                new Avatar
                {
                    Initials = "ML",
                    Size = Avatar.AvatarSize.Lg,
                    CustomBackground = new Color(50, 150, 90),
                }
                new Avatar
                {
                    Initials = "RK",
                    Size = Avatar.AvatarSize.Lg,
                    CustomBackground = new Color(70, 110, 220),
                }
                """,
                WrapRow(
                    new Avatar
                    {
                        Initials = "JS",
                        Size = Avatar.AvatarSize.Lg,
                        CustomBackground = new Color(220, 60, 70),
                    },
                    new Avatar
                    {
                        Initials = "ML",
                        Size = Avatar.AvatarSize.Lg,
                        CustomBackground = new Color(50, 150, 90),
                    },
                    new Avatar
                    {
                        Initials = "RK",
                        Size = Avatar.AvatarSize.Lg,
                        CustomBackground = new Color(70, 110, 220),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Stacked group",
                """
                var group = new AvatarGroup { Size = size, Max = 10 };
                for (var i = 0; i < 4; i++)
                    group.AddAvatar(new Avatar { Initials = ..., CustomBackground = ... });
                // Discs overlap by a third; the leftmost paints on top with a host-surface ring.

                Row(
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Sm),
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Md),
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Lg)
                )
                """,
                Row(
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Sm),
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Md),
                    BuildStackedAvatarGroup(Avatar.AvatarSize.Lg)
                )
            )
        );

        stack.Add(
            Section(
                "Overflow",
                """
                var group = new AvatarGroup { Size = Avatar.AvatarSize.Md, Max = 3 };
                for (var i = 0; i < 7; i++)
                    group.AddAvatar(new Avatar { Initials = ..., CustomBackground = ... });
                // Shows the first 3, then a neutral "+4" disc for the remainder.
                """,
                BuildOverflowAvatarGroup()
            )
        );

        stack.Add(
            Section(
                "Ring over two surfaces",
                """
                // The ring resolves to the host surface, so it reads on the page AND inside a Card.
                var onPage = BuildStackedAvatarGroup(Avatar.AvatarSize.Md);
                var card = new Card();
                card.Add(BuildStackedAvatarGroup(Avatar.AvatarSize.Md));
                """,
                BuildAvatarGroupOnSurfaces()
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
                col.Add(new Label { Text = "Ada Byron", FontWeight = 600 });
                col.Add(new Label { Text = "ada@example.com", TextColor = ThemeColor.Muted });

                Row(new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Md }, col)
                """,
                Row(new Avatar { Initials = "AB", Size = Avatar.AvatarSize.Md }, BuildAvatarMeta())
            )
        );

        return stack;
    }

    private static readonly (string Initials, Color Color)[] _avatarGroupMembers =
    [
        ("AB", new Color(70, 110, 220)),
        ("CD", new Color(50, 150, 90)),
        ("EF", new Color(220, 60, 70)),
        ("GH", new Color(150, 90, 200)),
        ("IJ", new Color(210, 140, 40)),
        ("KL", new Color(40, 170, 180)),
    ];

    private static AvatarGroup BuildStackedAvatarGroup(Avatar.AvatarSize size)
    {
        var group = new AvatarGroup { Size = size, Max = 10 };
        for (var i = 0; i < 4; i++)
        {
            var (initials, color) = _avatarGroupMembers[i];
            group.AddAvatar(new Avatar { Initials = initials, CustomBackground = color });
        }
        return group;
    }

    private static Control BuildOverflowAvatarGroup()
    {
        var group = new AvatarGroup { Size = Avatar.AvatarSize.Md, Max = 3 };
        for (var i = 0; i < 7; i++)
        {
            var (initials, color) = _avatarGroupMembers[i % _avatarGroupMembers.Length];
            group.AddAvatar(new Avatar { Initials = initials, CustomBackground = color });
        }
        return group;
    }

    // The ring colour resolves from the host surface (GetInheritedBackground), so the same group reads
    // correctly on the page background and inside a raised Card — a side-by-side proof of the ring.
    private static Control BuildAvatarGroupOnSurfaces()
    {
        var card = new Card();
        card.Add(BuildStackedAvatarGroup(Avatar.AvatarSize.Md));
        return Row(BuildStackedAvatarGroup(Avatar.AvatarSize.Md), card);
    }

    private static Control BuildAvatarMeta()
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = "Ada Byron", FontWeight = 600 });
        col.Add(new Label { Text = "ada@example.com", TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildCircularProgressBar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var percents = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        percents.Add(new CircularProgressBar { Value = 25 });
        percents.Add(new CircularProgressBar { Value = 50 });
        percents.Add(new CircularProgressBar { Value = 75 });
        percents.Add(new CircularProgressBar { Value = 100 });
        stack.Add(Section("Determinate", "new CircularProgressBar { Value = 75 }", percents));

        var sizes = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        sizes.Add(new CircularProgressBar { Value = 66, Size = CircularProgressBar.CircularProgressSize.Sm });
        sizes.Add(new CircularProgressBar { Value = 66, Size = CircularProgressBar.CircularProgressSize.Md });
        sizes.Add(new CircularProgressBar { Value = 66, Size = CircularProgressBar.CircularProgressSize.Lg });
        stack.Add(Section("Sizes", "new CircularProgressBar { Value = 66, Size = CircularProgressSize.Lg }", sizes));

        var gauge = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        gauge.Add(
            new CircularProgressBar
            {
                Value = 40,
                Shape = CircularProgressBar.CircularProgressShape.Gauge,
                Size = CircularProgressBar.CircularProgressSize.Lg,
            }
        );
        gauge.Add(
            new CircularProgressBar
            {
                Value = 80,
                Shape = CircularProgressBar.CircularProgressShape.Gauge,
                Size = CircularProgressBar.CircularProgressSize.Lg,
            }
        );
        stack.Add(Section("Gauge", "new CircularProgressBar { Shape = CircularProgressShape.Gauge }", gauge));

        var colors = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        colors.Add(new CircularProgressBar { Value = 70, Variant = SemanticVariant.Success });
        colors.Add(new CircularProgressBar { Value = 55, Variant = SemanticVariant.Warning });
        colors.Add(new CircularProgressBar { Value = 90, Variant = SemanticVariant.Destructive });
        colors.Add(new CircularProgressBar { Value = 40, Variant = SemanticVariant.Info });
        stack.Add(Section("Semantic colors", "new CircularProgressBar { Variant = SemanticVariant.Success }", colors));

        var labels = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        labels.Add(new CircularProgressBar { Value = 62 });
        labels.Add(
            new CircularProgressBar
            {
                Min = 0,
                Max = 5,
                Value = 3,
                Label = "3/5",
            }
        );
        labels.Add(new CircularProgressBar { Value = 62, ShowLabel = false });
        labels.Add(new CircularProgressBar { Value = 100 });
        stack.Add(Section("Labels", "auto percent / custom Label / ShowLabel=false / checkmark at 100%", labels));

        var indeterminate = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Center };
        indeterminate.Add(new CircularProgressBar { IsIndeterminate = true });
        indeterminate.Add(
            new CircularProgressBar
            {
                IsIndeterminate = true,
                Variant = SemanticVariant.Success,
                Size = CircularProgressBar.CircularProgressSize.Lg,
            }
        );
        stack.Add(Section("Indeterminate", "new CircularProgressBar { IsIndeterminate = true }", indeterminate));

        return stack;
    }

    private static Control BuildProgressBar()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Values",
                """
                ProgressRow("0%", new ProgressBar { Value = 0, Width = 320 })
                ProgressRow("35%", new ProgressBar { Value = 35, Width = 320 })
                ProgressRow("60%", new ProgressBar { Value = 60, Width = 320 })
                ProgressRow("100%", new ProgressBar { Value = 100, Width = 320 })
                """,
                ProgressRow("0%", new ProgressBar { Value = 0, Width = 320 }),
                ProgressRow("35%", new ProgressBar { Value = 35, Width = 320 }),
                ProgressRow("60%", new ProgressBar { Value = 60, Width = 320 }),
                ProgressRow("100%", new ProgressBar { Value = 100, Width = 320 })
            )
        );

        stack.Add(
            Section(
                "Widths",
                """
                new ProgressBar { Value = 50, Width = 160 }
                new ProgressBar { Value = 50, Width = 240 }
                new ProgressBar { Value = 50, Width = 360 }
                """,
                new ProgressBar { Value = 50, Width = 160 },
                new ProgressBar { Value = 50, Width = 240 },
                new ProgressBar { Value = 50, Width = 360 }
            )
        );

        stack.Add(
            Section(
                "Heights",
                """
                new ProgressBar { Value = 70, Width = 320, Height = 4 }
                new ProgressBar { Value = 70, Width = 320, Height = 8 }
                new ProgressBar { Value = 70, Width = 320, Height = 14 }
                """,
                new ProgressBar
                {
                    Value = 70,
                    Width = 320,
                    Height = 4,
                },
                new ProgressBar
                {
                    Value = 70,
                    Width = 320,
                    Height = 8,
                },
                new ProgressBar
                {
                    Value = 70,
                    Width = 320,
                    Height = 14,
                }
            )
        );

        stack.Add(
            Section(
                "Indeterminate",
                """
                new ProgressBar { IsIndeterminate = true, Width = 320 }
                """,
                new ProgressBar { IsIndeterminate = true, Width = 320 }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label { Text = "Uploading files", FontWeight = 600 });
                card.Add(new Label
                {
                    Text = "3 of 5 files complete",
                    TextColor = ThemeColor.Muted,
                });
                card.Add(new ProgressBar { Value = 60, Width = 320 });
                """,
                BuildProgressCard()
            )
        );

        return stack;
    }

    private static Control ProgressRow(string label, Control bar)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        row.Add(
            new Label
            {
                Text = label,
                Width = 48,
                TextColor = ThemeColor.Muted,
            }
        );
        row.Add(bar);
        return row;
    }

    private static Control BuildProgressCard()
    {
        var card = new Card { Width = 360 };
        card.Add(new Label { Text = "Uploading files", FontWeight = 600 });
        card.Add(new Label { Text = "3 of 5 files complete", TextColor = ThemeColor.Muted });
        card.Add(new ProgressBar { Value = 60, Width = 320 });
        return card;
    }

    private static Control BuildNotificationBell()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Counts",
                """
                BellCell("None", new NotificationBell { UnreadCount = 0 })
                BellCell("Small", new NotificationBell { UnreadCount = 3 })
                BellCell("Double", new NotificationBell { UnreadCount = 42 })
                BellCell("Overflow", new NotificationBell { UnreadCount = 128 })
                """,
                WrapRow(
                    BellCell("None", new NotificationBell { UnreadCount = 0 }),
                    BellCell("Small", new NotificationBell { UnreadCount = 3 }),
                    BellCell("Double", new NotificationBell { UnreadCount = 42 }),
                    BellCell("Overflow", new NotificationBell { UnreadCount = 128 })
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var panel = new Panel
                {
                    Surface = SurfaceLevel.Header,
                    ShowBorder = true,
                    Padding = new Padding(12),
                    Width = 320,
                };
                var row = new LPC.Inline
                {
                    Gap = LPC.StackGap.Md,
                    Align = StackAlign.Center,
                    Justify = StackJustify.Between,
                };
                row.Add(new Label { Text = "Dashboard", FontWeight = 700 });
                row.Add(new NotificationBell { UnreadCount = 5 });
                panel.Add(row);
                """,
                BuildBellHeader()
            )
        );

        return stack;
    }

    private static Control OverlayCell(Badge.BadgePosition position)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        col.Add(
            new Badge
            {
                Child = new Avatar { Initials = "AB" },
                Text = "5",
                Variant = Badge.BadgeVariant.Destructive,
                Position = position,
            }
        );
        col.Add(new Label { Text = position.ToString(), TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BellCell(string label, Control bell)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Center };
        col.Add(bell);
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return col;
    }

    private static Control BuildBellHeader()
    {
        var panel = new Panel
        {
            Surface = SurfaceLevel.Header,
            ShowBorder = true,
            Padding = new Padding(12),
            Width = 320,
        };
        var row = new LPC.Inline
        {
            Gap = LPC.StackGap.Md,
            Align = StackAlign.Center,
            Justify = StackJustify.Between,
        };
        row.Add(new Label { Text = "Dashboard", FontWeight = 700 });
        row.Add(new NotificationBell { UnreadCount = 5 });
        panel.Add(row);
        return panel;
    }
}
