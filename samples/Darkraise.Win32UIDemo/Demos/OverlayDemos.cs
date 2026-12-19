namespace Darkraise.Win32UIDemo.Demos;

using System.Windows.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using NativeIcon = Darkraise.Win32UI.Automation.Os.Icon;

internal static class OverlayDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Tooltip",
            IconKind.MessageSquare,
            () =>
                Page(
                    "Tooltip",
                    "Hover-triggered floating label — opens at the mouse cursor (configurable placement + edge-anchor opt-out) with open-delay control.",
                    BuildTooltip()
                )
        );
        yield return new Entry(
            "HoverCard",
            IconKind.MessageSquare,
            () => Page("HoverCard", "Hover for rich, composed content instead of plain text.", BuildHoverCard())
        );
        yield return new Entry(
            "Popover",
            IconKind.MessageSquare,
            () => Page("Popover", "Click-anchored floating panel with 12 placements and rich content.", BuildPopover())
        );
        yield return new Entry(
            "DropdownMenu",
            IconKind.ChevronDown,
            () => Page("DropdownMenu", "Click-anchored vertical menu of actions with separators.", BuildDropdownMenu())
        );
        yield return new Entry(
            "ContextMenu",
            IconKind.MoreVertical,
            () =>
                Page(
                    "ContextMenu",
                    "Right-click a region to open a menu with icons, shortcuts, and submenus.",
                    BuildContextMenu()
                )
        );
        yield return new Entry(
            "Menu",
            IconKind.Menu,
            () => Page("Menu", "Horizontal menubar with File / Edit / View dropdowns and submenus.", BuildMenu())
        );
        yield return new Entry(
            "Large lists",
            IconKind.ChevronDown,
            () =>
                Page(
                    "DropdownMenu — large lists",
                    "DropdownMenu caps its height, scrolls, and paints only visible rows, so it stays responsive even backed by thousands of items.",
                    BuildLargeListDropdownMenu()
                )
        );
        yield return new Entry(
            "CommandPalette",
            IconKind.Command,
            () =>
                Page(
                    "CommandPalette",
                    "A Ctrl+K overlay that fuzzy-filters commands and files into a grouped, keyboard-driven list.",
                    BuildCommandPalette()
                )
        );
    }

    private sealed class RelayCommand(Action execute) : ICommand
    {
        private readonly Action _execute = execute;

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _execute();
    }

    // ── Tooltip ──

    private static Control BuildTooltip()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Basic",
                """
                var button = new Button { Text = "Hover me", Variant = ButtonVariant.Outline };
                var tip = new Tooltip
                {
                    Target = button,
                    Text = "I'm a tooltip.",
                    Placement = PopoverPlacement.Bottom,
                };
                """,
                AttachTooltip(
                    new Button { Text = "Hover me", Variant = ButtonVariant.Outline },
                    "I'm a tooltip.",
                    PopoverPlacement.Bottom
                )
            )
        );

        stack.Add(
            Section(
                "Anchor: cursor (default) / follow / edge",
                """
                // Default: opens at the cursor and stays there, configured by Placement + Offset.
                new Tooltip { Target = a, Text = "Opens at the pointer", Placement = PopoverPlacement.Bottom };
                // Track the pointer while open:
                new Tooltip { Target = b, Text = "Follows the pointer", FollowCursor = true };
                // Or pin it to the trigger's edge (like a plain Popover):
                new Tooltip { Target = c, Text = "Pinned to the edge", AnchorToCursor = false };
                """,
                WrapRow(
                    AttachTooltip(
                        new Button { Text = "At cursor", Variant = ButtonVariant.Secondary },
                        "Opens at the pointer.",
                        PopoverPlacement.Bottom
                    ),
                    AttachTooltip(
                        new Button { Text = "Follows cursor", Variant = ButtonVariant.Secondary },
                        "Tracks the pointer while open.",
                        PopoverPlacement.Bottom,
                        followCursor: true
                    ),
                    AttachTooltip(
                        new Button { Text = "At edge", Variant = ButtonVariant.Secondary },
                        "Pinned to the button edge.",
                        PopoverPlacement.Bottom,
                        anchorToCursor: false
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Placements",
                """
                new Tooltip
                {
                    Target = top,
                    Text = "Top tooltip",
                    Placement = PopoverPlacement.Top,
                };
                new Tooltip
                {
                    Target = bottom,
                    Text = "Bottom tooltip",
                    Placement = PopoverPlacement.Bottom,
                };
                new Tooltip
                {
                    Target = left,
                    Text = "Left tooltip",
                    Placement = PopoverPlacement.Left,
                };
                new Tooltip
                {
                    Target = right,
                    Text = "Right tooltip",
                    Placement = PopoverPlacement.Right,
                };
                """,
                WrapRow(
                    AttachTooltip(
                        new Button { Text = "Top", Variant = ButtonVariant.Secondary },
                        "Top tooltip",
                        PopoverPlacement.Top
                    ),
                    AttachTooltip(
                        new Button { Text = "Bottom", Variant = ButtonVariant.Secondary },
                        "Bottom tooltip",
                        PopoverPlacement.Bottom
                    ),
                    AttachTooltip(
                        new Button { Text = "Left", Variant = ButtonVariant.Secondary },
                        "Left tooltip",
                        PopoverPlacement.Left
                    ),
                    AttachTooltip(
                        new Button { Text = "Right", Variant = ButtonVariant.Secondary },
                        "Right tooltip",
                        PopoverPlacement.Right
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Open delay",
                """
                new Tooltip
                {
                    Target = instant,
                    Text = "Opens immediately.",
                    Placement = PopoverPlacement.Top,
                    OpenDelay = TimeSpan.Zero,
                };
                new Tooltip
                {
                    Target = standard,
                    Text = "Default dwell delay.",
                    Placement = PopoverPlacement.Top,
                };
                new Tooltip
                {
                    Target = slow,
                    Text = "Opens after a full second.",
                    Placement = PopoverPlacement.Top,
                    OpenDelay = TimeSpan.FromSeconds(1),
                };
                """,
                WrapRow(
                    AttachTooltip(
                        new Button { Text = "Instant", Variant = ButtonVariant.Outline },
                        "Opens immediately.",
                        PopoverPlacement.Top,
                        System.TimeSpan.Zero
                    ),
                    AttachTooltip(
                        new Button { Text = "Default (500ms)", Variant = ButtonVariant.Outline },
                        "Default dwell delay.",
                        PopoverPlacement.Top
                    ),
                    AttachTooltip(
                        new Button { Text = "Slow (1s)", Variant = ButtonVariant.Outline },
                        "Opens after a full second.",
                        PopoverPlacement.Top,
                        System.TimeSpan.FromSeconds(1)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
                new Tooltip
                {
                    Target = save,
                    Text = "Save changes (Ctrl+S)",
                    Placement = PopoverPlacement.Bottom,
                };
                """,
                AttachTooltip(
                    new Button { Text = "Save", Variant = ButtonVariant.Primary },
                    "Save changes (Ctrl+S)",
                    PopoverPlacement.Bottom
                )
            )
        );

        stack.Add(
            Section(
                "On a disabled control",
                """
                var button = new Button
                {
                    Text = "Continue",
                    Variant = ButtonVariant.Primary,
                    Enabled = false,
                };
                new Tooltip
                {
                    Target = button,
                    Text = "Resolve 2 conflicts first",
                    Placement = PopoverPlacement.Bottom,
                    ShowWhenDisabled = true,
                };
                """,
                WrapRow(
                    AttachTooltip(
                        new Button
                        {
                            Text = "Continue",
                            Variant = ButtonVariant.Primary,
                            Enabled = false,
                        },
                        "Resolve 2 conflicts first",
                        PopoverPlacement.Bottom,
                        showWhenDisabled: true
                    ),
                    AttachTooltip(
                        new Button
                        {
                            Text = "No tip while disabled",
                            Variant = ButtonVariant.Secondary,
                            Enabled = false,
                        },
                        "Only shows once the button is enabled",
                        PopoverPlacement.Bottom
                    )
                ),
                new Label
                {
                    Text = "ShowWhenDisabled says why a control is disabled. The control still takes no hover, press or click.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            )
        );

        stack.Add(
            Section(
                "Rows of a list",
                """
                // The author column explains itself on every row; the subject shows whole only where it is cut.
                const float AuthorWidth = 96;
                var list = new ListBox { Width = 360, Height = 140 };
                list.Items.AddRange(commits.Select(c => c.Subject));
                list.ItemTemplate = (ctx, row) =>
                {
                    var commit = commits[row.Index];
                    var b = row.Bounds;
                    ThemeRenderer.DrawText(ctx, commit.Author, row.Tokens.ForegroundMuted, b.X, b.Y, AuthorWidth, b.Height, vAlign: 1);
                    subjectX = b.X + AuthorWidth;
                    subjectWidth = b.Width - AuthorWidth;
                    ThemeRenderer.DrawText(ctx, commit.Subject, row.Foreground, subjectX, b.Y, subjectWidth, b.Height, vAlign: 1, trim: true);
                };
                // x is in the coordinates of row.Bounds.
                list.RowTooltipFor = (row, x) =>
                    x < subjectX ? $"{commits[row].Author}, {commits[row].Date}"
                    : ThemeRenderer.MeasureText(commits[row].Subject).Width > subjectWidth ? commits[row].Subject
                    : null;
                """,
                CommitList(),
                new Label
                {
                    Text = "Rest the pointer on an author, then on a subject: only a cut subject has a tip.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            )
        );

        stack.Add(
            Section(
                "Rich tooltip",
                """
                var brush = new Button { Icon = IconKind.Brush, Variant = ButtonVariant.Ghost };
                RichTooltip.Attach(brush, "Brush", "B", "Paints strokes with the foreground color.");

                var heal = new Button { Icon = IconKind.Bandage, Variant = ButtonVariant.Ghost };
                RichTooltip.Attach(
                    heal,
                    "Healing Brush",
                    "J",
                    "Blends sampled texture into the target.",
                    new Icon { Kind = IconKind.Bandage, IconSize = 32 }
                );
                // A title longer than the width wraps; the shortcut chip stays beside it.
                var spot = new Button { Icon = IconKind.Bandage, Variant = ButtonVariant.Ghost };
                RichTooltip.Attach(spot, "Healing Brush that blends sampled texture into the target area", "J");
                // Same 500 ms dwell and cursor anchoring as a plain Tooltip; 264 px wide.
                """,
                WrapRow(
                    RichTipButton(IconKind.Brush, "Brush", "B", "Paints strokes with the foreground color.", null),
                    RichTipButton(
                        IconKind.Bandage,
                        "Healing Brush",
                        "J",
                        "Blends sampled texture into the target.",
                        new Icon { Kind = IconKind.Bandage, IconSize = 32 }
                    ),
                    RichTipButton(IconKind.Move, "Move", null, null, null),
                    RichTipButton(
                        IconKind.Bandage,
                        "Healing Brush that blends sampled texture into the target area",
                        "J",
                        null,
                        null
                    )
                )
            )
        );

        return stack;
    }

    private static ListBox CommitList()
    {
        const float AuthorWidth = 96;
        (string Author, string Date, string Subject)[] commits =
        [
            ("Ada Novak", "12 Mar 2026", "Keep the selected row in view when the list is filtered"),
            ("Ben Ortiz", "11 Mar 2026", "Fix a typo"),
            ("Ada Novak", "9 Mar 2026", "Read the line height from the font, not from a fixed number"),
            ("Chloe Park", "2 Mar 2026", "Add a dark icon"),
        ];
        float subjectX = 0;
        float subjectWidth = 0;
        var list = new ListBox { Width = 360, Height = 140 };
        list.Items.AddRange(commits.Select(c => c.Subject));
        list.ItemTemplate = (ctx, row) =>
        {
            var commit = commits[row.Index];
            var b = row.Bounds;
            ThemeRenderer.DrawText(ctx, commit.Author, row.Tokens.ForegroundMuted, b.X, b.Y, AuthorWidth, b.Height, vAlign: 1);
            subjectX = b.X + AuthorWidth;
            subjectWidth = b.Width - AuthorWidth;
            ThemeRenderer.DrawText(
                ctx,
                commit.Subject,
                row.Foreground,
                subjectX,
                b.Y,
                subjectWidth,
                b.Height,
                vAlign: 1,
                trim: true
            );
        };
        list.RowTooltipFor = (row, x) =>
            x < subjectX ? $"{commits[row].Author}, {commits[row].Date}"
            : ThemeRenderer.MeasureText(commits[row].Subject).Width > subjectWidth ? commits[row].Subject
            : null;
        return list;
    }

    private static Control AttachTooltip(
        Control target,
        string text,
        PopoverPlacement placement,
        System.TimeSpan? delay = null,
        bool anchorToCursor = true,
        bool followCursor = false,
        bool showWhenDisabled = false
    )
    {
        var tip = new Tooltip
        {
            Target = target,
            Text = text,
            Placement = placement,
            AnchorToCursor = anchorToCursor,
            FollowCursor = followCursor,
            ShowWhenDisabled = showWhenDisabled,
        };
        if (delay is { } d)
            tip.OpenDelay = d;
        return target;
    }

    private static Control RichTipButton(
        IconKind icon,
        string title,
        string? shortcut,
        string? description,
        Control? illustration
    )
    {
        var button = new Button { Icon = icon, Variant = ButtonVariant.Ghost };
        // The tooltip stays alive through the button's hover subscriptions, as AttachTooltip's does.
        _ = RichTooltip.Attach(button, title, shortcut, description, illustration);
        return button;
    }

    // ── HoverCard ──

    private static Control BuildHoverCard()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Plain text",
                """
                var label = new Label { Text = "@octocat", TextColor = ThemeColor.Primary };
                var profile = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
                profile.Add(new Avatar { Initials = "OC", Size = Avatar.AvatarSize.Lg });
                profile.Add(new Label { Text = "The Octocat", FontWeight = 600 });
                profile.Add(new Label { Text = "GitHub mascot", TextColor = ThemeColor.Muted });
                new HoverCard { Target = label, Content = profile, MaxWidth = 280 };
                """,
                BuildHoverCardTrigger("@octocat", BuildHoverProfile())
            )
        );

        stack.Add(
            Section(
                "Rich content",
                """
                var label = new Label
                {
                    Text = "Hover for details",
                    TextColor = ThemeColor.Primary,
                };
                var card = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
                card.Add(
                    new Label
                    {
                        Text = "Darkraise.Win32UI",
                        FontWeight = 700,
                        FontSizeKind = FontSize.Lg,
                    }
                );
                card.Add(
                    new Label
                    {
                        Text = "Pure Win32/Direct2D desktop UI framework...",
                        Wrap = true,
                        Width = 240,
                        TextColor = ThemeColor.Muted,
                    }
                );
                card.Add(new Divider { OnOverlay = true });
                card.Add(
                    new Label { Text = "Updated 2 hours ago", TextColor = ThemeColor.Subtle }
                );
                new HoverCard { Target = label, Content = card, MaxWidth = 280 };
                """,
                BuildHoverCardTrigger("Hover for details", BuildHoverDetailCard())
            )
        );

        stack.Add(
            Section(
                "Placement",
                """
                new HoverCard
                {
                    Target = above,
                    Content = profile,
                    Placement = PopoverPlacement.Top,
                    MaxWidth = 280,
                };
                new HoverCard
                {
                    Target = right,
                    Content = profile,
                    Placement = PopoverPlacement.Right,
                    MaxWidth = 280,
                };
                """,
                Row(
                    BuildHoverCardTrigger("Above", BuildHoverProfile(), PopoverPlacement.Top),
                    BuildHoverCardTrigger("Right", BuildHoverProfile(), PopoverPlacement.Right)
                )
            )
        );

        stack.Add(
            Section(
                "Crossable gap (close grace)",
                """
                var label = new Label { Text = "Hover for actions", TextColor = ThemeColor.Primary };
                var card = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
                card.Add(new Label { Text = "The Octocat", FontWeight = 600 });
                card.Add(new Label { Text = "GitHub mascot", TextColor = ThemeColor.Muted });
                var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
                actions.Add(new Button { Text = "Follow", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm });
                actions.Add(new Button { Text = "Open profile", Variant = ButtonVariant.Ghost, Size = ButtonSize.Sm });
                card.Add(actions);
                // Leaving the trigger keeps the card open for a 300ms grace, crossable by moving the
                // pointer through the gap onto the card — this is what makes "Follow" reachable at all.
                new HoverCard { Target = label, Content = card, MaxWidth = 280 };
                """,
                BuildHoverCardTrigger("Hover for actions", BuildHoverActionsCard())
            )
        );

        return stack;
    }

    private static Control BuildHoverCardTrigger(
        string triggerText,
        Control content,
        PopoverPlacement placement = PopoverPlacement.Bottom
    )
    {
        var label = new Label { Text = triggerText, TextColor = ThemeColor.Primary };
        var card = new HoverCard
        {
            Target = label,
            Content = content,
            Placement = placement,
            MaxWidth = 280,
        };
        _ = card;
        // Wrap the trigger in a content-sized inline so the label hugs its text. A bare
        // Label dropped into the section's vertical Stack stretches to the full row width
        // (StackAlign.Stretch), and the hover card — anchored to that full-width box —
        // opens centred on the window instead of under the text.
        return Row(label);
    }

    private static Control BuildHoverProfile()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        stack.Add(new Avatar { Initials = "OC", Size = Avatar.AvatarSize.Lg });
        stack.Add(new Label { Text = "The Octocat", FontWeight = 600 });
        stack.Add(new Label { Text = "GitHub mascot", TextColor = ThemeColor.Muted });
        return stack;
    }

    private static Control BuildHoverDetailCard()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
        stack.Add(
            new Label
            {
                Text = "Darkraise.Win32UI",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        stack.Add(
            new Label
            {
                Text = "Pure Win32/Direct2D desktop UI framework with zero WPF dependencies.",
                Wrap = true,
                Width = 240,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(new Divider());
        stack.Add(new Label { Text = "Updated 2 hours ago", TextColor = ThemeColor.Subtle });
        return stack;
    }

    // Exercises the close-grace crossable gap (Phase 7.11, ON-6): leaving the trigger keeps the card
    // open for 300ms, so the pointer can travel through the SpacingSm gap onto these footer buttons
    // without the card vanishing first — the whole point of a HoverCard with actions in it.
    private static Control BuildHoverActionsCard()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
        stack.Add(new Label { Text = "The Octocat", FontWeight = 600 });
        stack.Add(new Label { Text = "GitHub mascot", TextColor = ThemeColor.Muted });
        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
        actions.Add(
            new Button
            {
                Text = "Follow",
                Variant = ButtonVariant.Outline,
                Size = ButtonSize.Sm,
            }
        );
        actions.Add(
            new Button
            {
                Text = "Open profile",
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
            }
        );
        stack.Add(actions);
        return stack;
    }

    // ── Popover ──

    private static Control BuildPopover()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Text popover",
                """
                var button = new Button
                {
                    Text = "Open popover",
                    Variant = ButtonVariant.Outline,
                };
                var pop = new Popover
                {
                    Target = button,
                    Text = "Anchored popover content.",
                    Placement = PopoverPlacement.Bottom,
                };
                """,
                AttachTextPopover(
                    new Button { Text = "Open popover", Variant = ButtonVariant.Outline },
                    "Anchored popover content.",
                    PopoverPlacement.Bottom
                )
            )
        );

        stack.Add(
            Section(
                "Placements",
                """
                new Popover
                {
                    Target = top,
                    Text = "Top placement.",
                    Placement = PopoverPlacement.Top,
                };
                new Popover
                {
                    Target = topStart,
                    Text = "Top start.",
                    Placement = PopoverPlacement.TopStart,
                };
                new Popover
                {
                    Target = topEnd,
                    Text = "Top end.",
                    Placement = PopoverPlacement.TopEnd,
                };
                new Popover
                {
                    Target = bottom,
                    Text = "Bottom placement.",
                    Placement = PopoverPlacement.Bottom,
                };
                new Popover
                {
                    Target = left,
                    Text = "Left placement.",
                    Placement = PopoverPlacement.Left,
                };
                new Popover
                {
                    Target = right,
                    Text = "Right placement.",
                    Placement = PopoverPlacement.Right,
                };
                """,
                WrapRow(
                    AttachTextPopover(
                        new Button { Text = "Top", Variant = ButtonVariant.Secondary },
                        "Top placement.",
                        PopoverPlacement.Top
                    ),
                    AttachTextPopover(
                        new Button { Text = "Top start", Variant = ButtonVariant.Secondary },
                        "Top start.",
                        PopoverPlacement.TopStart
                    ),
                    AttachTextPopover(
                        new Button { Text = "Top end", Variant = ButtonVariant.Secondary },
                        "Top end.",
                        PopoverPlacement.TopEnd
                    ),
                    AttachTextPopover(
                        new Button { Text = "Bottom", Variant = ButtonVariant.Secondary },
                        "Bottom placement.",
                        PopoverPlacement.Bottom
                    ),
                    AttachTextPopover(
                        new Button { Text = "Bottom start", Variant = ButtonVariant.Secondary },
                        "Bottom start.",
                        PopoverPlacement.BottomStart
                    ),
                    AttachTextPopover(
                        new Button { Text = "Bottom end", Variant = ButtonVariant.Secondary },
                        "Bottom end.",
                        PopoverPlacement.BottomEnd
                    ),
                    AttachTextPopover(
                        new Button { Text = "Left", Variant = ButtonVariant.Secondary },
                        "Left placement.",
                        PopoverPlacement.Left
                    ),
                    AttachTextPopover(
                        new Button { Text = "Right", Variant = ButtonVariant.Secondary },
                        "Right placement.",
                        PopoverPlacement.Right
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Rich content",
                """
                var button = new Button
                {
                    Text = "Edit profile",
                    Variant = ButtonVariant.Primary,
                };
                var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
                content.Add(new Label { Text = "Dimensions", FontWeight = 600 });
                content.Add(
                    new Label
                    {
                        Text = "Set the dimensions for the layer...",
                        Wrap = true,
                        Width = 240,
                        TextColor = ThemeColor.Muted,
                    }
                );
                content.Add(new TextBox { Width = 220 });
                content.Add(new Button { Text = "Apply", Variant = ButtonVariant.Primary });
                new Popover
                {
                    Target = button,
                    Content = content,
                    Placement = PopoverPlacement.Bottom,
                    MaxWidth = 300,
                };
                """,
                AttachRichPopover(new Button { Text = "Edit profile", Variant = ButtonVariant.Primary })
            )
        );

        stack.Add(
            Section(
                "Keyboard in hosted content",
                """
                // A popup is WS_EX_NOACTIVATE, so its keystrokes are delivered to the OWNER window
                // and dispatched from InputRouter.FocusedControl. Clicking a focusable child hands
                // the router that child, so hosted editors get keys like any embedded control.
                var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 320 };
                content.Add(new TextBox { Width = 300, Placeholder = "Tab cycles inside the popover" });
                content.Add(
                    new CodeDisplay
                    {
                        Code = "var copied = \"Click me, then Ctrl+A, Ctrl+C.\";",
                        Language = CodeLanguage.CSharp,
                        Width = 300,
                        Height = 84,
                        ShowLineNumbers = false,
                    }
                );
                new Popover
                {
                    Target = button,
                    Content = content,
                    Placement = PopoverPlacement.Bottom,
                    MaxWidth = 360,
                };
                """,
                AttachKeyboardPopover(new Button { Text = "Copy from a popover", Variant = ButtonVariant.Outline })
            )
        );

        return stack;
    }

    private static Control AttachTextPopover(Control target, string text, PopoverPlacement placement)
    {
        var pop = new Popover
        {
            Target = target,
            Text = text,
            Placement = placement,
        };
        _ = pop;
        return target;
    }

    private static Control AttachRichPopover(Control target)
    {
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 240 };
        content.Add(new Label { Text = "Dimensions", FontWeight = 600 });
        content.Add(
            new Label
            {
                Text = "Set the dimensions for the layer. Drag the handles to resize.",
                Wrap = true,
                Width = 240,
                TextColor = ThemeColor.Muted,
            }
        );
        content.Add(new TextBox { Width = 220 });
        content.Add(new Button { Text = "Apply", Variant = ButtonVariant.Primary });

        var pop = new Popover
        {
            Target = target,
            Content = content,
            Placement = PopoverPlacement.Bottom,
            MaxWidth = 300,
        };
        _ = pop;
        return target;
    }

    private static Control AttachKeyboardPopover(Control target)
    {
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 320 };
        content.Add(
            new Label
            {
                Text = "Click the code, then Ctrl+A and Ctrl+C. Tab cycles the two fields without leaving the popover.",
                Wrap = true,
                Width = 320,
                TextColor = ThemeColor.Muted,
            }
        );
        content.Add(new TextBox { Width = 300, Placeholder = "Tab cycles inside the popover" });
        content.Add(
            new CodeDisplay
            {
                Code = "var copied = \"Click me, then Ctrl+A, Ctrl+C.\";",
                Language = Darkraise.Win32UI.Controls.CodeHighlighting.CodeLanguage.CSharp,
                Width = 300,
                Height = 84,
                ShowLineNumbers = false,
                ShowCopyButton = false,
            }
        );

        var pop = new Popover
        {
            Target = target,
            Content = content,
            Placement = PopoverPlacement.Bottom,
            MaxWidth = 360,
        };
        _ = pop;
        return target;
    }

    // ── DropdownMenu ──

    private static Control BuildDropdownMenu()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Basic",
                """
                var button = new Button
                {
                    Text = "Open menu ▾",
                    Variant = ButtonVariant.Secondary,
                };
                var dm = new DropdownMenu { Target = button };
                dm.AddItem("Profile", () => { });
                dm.AddItem("Billing", () => { });
                dm.AddItem("Settings", () => { });
                dm.AddSeparator();
                dm.AddItem("Sign out", () => { });
                """,
                BuildAccountDropdown(new Button { Text = "Open menu ▾", Variant = ButtonVariant.Secondary })
            )
        );

        stack.Add(
            Section(
                "On different triggers",
                """
                var dm = new DropdownMenu { Target = button };
                dm.AddItem("Profile", () => { });
                dm.AddSeparator();
                dm.AddItem("Sign out", () => { });
                """,
                Row(
                    BuildAccountDropdown(new Button { Text = "Outline", Variant = ButtonVariant.Outline }),
                    BuildAccountDropdown(new Button { Text = "Ghost", Variant = ButtonVariant.Ghost })
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var button = new Button
                {
                    Text = "Account ▾",
                    Variant = ButtonVariant.Primary,
                };
                var dm = new DropdownMenu { Target = button };
                dm.AddItem("Profile", () => { });
                dm.AddSeparator();
                dm.AddItem("Sign out", () => { });
                """,
                BuildAccountDropdown(new Button { Text = "Account ▾", Variant = ButtonVariant.Primary })
            )
        );

        stack.Add(
            Section(
                "With icons & shortcuts",
                """
                var dm = new DropdownMenu { Target = button };
                dm.AddItem("Profile", IconKind.User, () => { });
                dm.AddItem("Billing", IconKind.CreditCard, () => { });
                dm.AddItem("Settings", IconKind.Settings, () => { });
                dm.AddSeparator();
                dm.AddItem(new MenuItem { Text = "Sign out", Icon = IconKind.LogOut, ShortcutText = "Ctrl+Q" });
                dm.AddItem("Delete", IconKind.Trash2, () => { }, SemanticVariant.Destructive);
                """,
                BuildRichDropdown(new Button { Text = "Account ▾", Variant = ButtonVariant.Secondary })
            )
        );

        return stack;
    }

    private static Control BuildAccountDropdown(Control target)
    {
        var dm = new DropdownMenu { Target = target };
        dm.AddItem("Profile", () => { });
        dm.AddItem("Billing", () => { });
        dm.AddItem("Settings", () => { });
        dm.AddSeparator();
        dm.AddItem("Sign out", () => { });
        return target;
    }

    private static Control BuildRichDropdown(Control target)
    {
        var dm = new DropdownMenu { Target = target };
        dm.AddItem("Profile", IconKind.User, () => { });
        dm.AddItem("Billing", IconKind.CreditCard, () => { });
        dm.AddItem("Settings", IconKind.Settings, () => { });
        dm.AddSeparator();
        dm.AddItem(
            new MenuItem
            {
                Text = "Sign out",
                Icon = IconKind.LogOut,
                ShortcutText = "Ctrl+Q",
            }
        );
        dm.AddItem("Delete", IconKind.Trash2, () => { }, SemanticVariant.Destructive);
        return target;
    }

    // ── ContextMenu ──

    private static Control BuildContextMenu()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Right-click region",
                """
                var menu = new ContextMenu();
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Cut",
                        Icon = IconKind.Scissors,
                        ShortcutText = "Ctrl+X",
                        Command = cutCommand,
                    }
                );
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Copy",
                        Icon = IconKind.Copy,
                        ShortcutText = "Ctrl+C",
                        Command = copyCommand,
                    }
                );
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Paste",
                        Icon = IconKind.Clipboard,
                        ShortcutText = "Ctrl+V",
                        IsEnabled = false,
                    }
                );
                menu.Items.Add(MenuItem.Separator());

                var share = new MenuItem { Text = "Share", Icon = IconKind.Share2 };
                share.Children.Add(
                    new MenuItem
                    {
                        Text = "Copy link",
                        Icon = IconKind.Copy,
                        Command = copyLinkCommand,
                    }
                );
                share.Children.Add(
                    new MenuItem
                    {
                        Text = "Email",
                        Icon = IconKind.Mail,
                        Command = emailCommand,
                    }
                );
                menu.Items.Add(share);
                """,
                BuildContextRegion("Right-click anywhere inside this region.", SurfaceLevel.Surface1),
                new Label
                {
                    Text =
                        "The menu's own corners follow the Theme page's Radius setting, same mechanism as "
                        + "Popover: open this menu, switch to the Theme page and change Radius, then "
                        + "right-click again. DWM only offers four corner shapes, so Rounded and Pill "
                        + "look identical — that's expected, not a bug.",
                    Wrap = true,
                    Width = 460,
                    TextColor = ThemeColor.Muted,
                }
            )
        );

        stack.Add(
            Section(
                "Application icons (MenuImage.FromIconHandle)",
                """
                // The painter keeps its own copy of the pixels, so the icon goes at once.
                using var icon = Darkraise.Win32UI.Automation.Os.Icon.FromFile(exePath);
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "File Explorer",
                        Icon = IconKind.AppWindow,           // shown when the file has no icon
                        CustomIcon = icon is null ? null : MenuImage.FromIconHandle(icon.Handle),
                    }
                );
                """,
                new AppIconMenuSample()
            )
        );

        stack.Add(
            Section(
                "Taller than the screen (2,000 items)",
                """
                var menu = new ContextMenu();
                for (int i = 1; i <= 2000; i++)
                {
                    if (i > 1 && i % 50 == 1)
                        menu.Items.Add(MenuItem.Separator());
                    menu.Items.Add(new MenuItem { Text = $"Item {i}", Command = pickCommand });
                }
                // The menu stops at the screen's work area and scrolls: the wheel, the
                // scrollbar, the arrow keys, Home / End and type-ahead reach every row.
                menu.Show(IntPtr.Zero, region);
                """,
                BuildTallContextRegion()
            )
        );

        stack.Add(
            Section(
                "In context (canvas)",
                """
                var menu = new ContextMenu();
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Cut",
                        Icon = IconKind.Scissors,
                        ShortcutText = "Ctrl+X",
                    }
                );
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Copy",
                        Icon = IconKind.Copy,
                        ShortcutText = "Ctrl+C",
                    }
                );
                menu.Items.Add(MenuItem.Separator());
                menu.Items.Add(
                    new MenuItem
                    {
                        Text = "Delete",
                        Icon = IconKind.Trash2,
                        ShortcutText = "Del",
                        Variant = SemanticVariant.Destructive,
                    }
                );
                // Show via menu.Show() from the region's right-click handler.
                """,
                BuildContextRegion("Right-click this canvas to open editing actions.", SurfaceLevel.Surface2)
            )
        );

        stack.Add(
            Section(
                "Inside a popover",
                """
                // Both popup families take the mouse capture for light-dismiss, so a context menu
                // opened from inside a live popover has to be handed the capture rather than fight
                // for it. PopupCaptureArbiter arbitrates: the popover stands down while the menu is
                // up, and gets the capture back when the menu closes.
                var region = new ContextRegion(menu); // right-click target, hosted in the popup
                var pop = new Popover
                {
                    Target = button,
                    Content = region,
                    Placement = PopoverPlacement.Bottom,
                };
                """,
                BuildContextMenuInPopover()
            )
        );

        return stack;
    }

    /// <summary>
    /// A context menu opened from a control hosted INSIDE an open popover — the cross-popup capture
    /// case. Both popup families take the native mouse capture for light-dismiss, so this is where a
    /// menu used to end up orphaned on screen (topmost, unclickable, deaf to Esc) after the popover
    /// took the capture straight back from it.
    /// </summary>
    private static Control BuildContextMenuInPopover()
    {
        var button = new Button { Text = "Open popover", Variant = ButtonVariant.Outline };
        _ = new Popover
        {
            Target = button,
            Content = BuildContextRegion("Right-click inside this popover — the menu opens over it.", SurfaceLevel.Overlay),
            Placement = PopoverPlacement.Bottom,
            ContentPadding = 0,
        };
        return button;
    }

    private static Control BuildContextRegion(string text, SurfaceLevel surface)
    {
        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Cut",
                Icon = IconKind.Scissors,
                ShortcutText = "Ctrl+X",
                Command = new RelayCommand(() => { }),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Copy",
                Icon = IconKind.Copy,
                ShortcutText = "Ctrl+C",
                Command = new RelayCommand(() => { }),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Paste",
                Icon = IconKind.Clipboard,
                ShortcutText = "Ctrl+V",
                IsEnabled = false,
            }
        );
        menu.Items.Add(MenuItem.Separator());

        var shareItem = new MenuItem { Text = "Share", Icon = IconKind.Share2 };
        shareItem.Children.Add(
            new MenuItem
            {
                Text = "Copy link",
                Icon = IconKind.Copy,
                Command = new RelayCommand(() => { }),
            }
        );
        shareItem.Children.Add(
            new MenuItem
            {
                Text = "Email",
                Icon = IconKind.Mail,
                Command = new RelayCommand(() => { }),
            }
        );
        menu.Items.Add(shareItem);

        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Delete",
                Icon = IconKind.Trash2,
                ShortcutText = "Del",
                Variant = SemanticVariant.Destructive,
                Command = new RelayCommand(() => { }),
            }
        );

        return ContextRegionFor(menu, text, surface);
    }

    /// <summary>A 2,000-row context menu, far taller than any screen, so the cap and the scrolling can be tried (XP-151).</summary>
    private static Control BuildTallContextRegion()
    {
        var menu = new ContextMenu();
        var pick = new RelayCommand(() => { });
        for (int i = 1; i <= 2000; i++)
        {
            if (i > 1 && i % 50 == 1)
                menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(new MenuItem { Text = $"Item {i}", Command = pick });
        }
        return ContextRegionFor(menu, "Right-click inside this region to open a 2,000-item menu.", SurfaceLevel.Surface1);
    }

    /// <summary>A menu with the icons of installed programs; <c>tools/capture.sh --state menu</c> pictures it, unopened.</summary>
    private sealed class AppIconMenuSample : LPC.StackPanel, ICaptureStates
    {
        private readonly ContextMenu _menu = new();
        private ImageView? _picture;

        public AppIconMenuSample()
        {
            Gap = LPC.StackGap.Md;
            string system = Environment.SystemDirectory;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            AddTool("File Explorer", Path.Combine(windows, "explorer.exe"));
            AddTool("Command Prompt", Path.Combine(system, "cmd.exe"));
            AddTool("Registry Editor", Path.Combine(windows, "regedit.exe"));
            AddTool("Registry Editor (disabled)", Path.Combine(windows, "regedit.exe"), enabled: false);
            AddTool("No such program", Path.Combine(windows, "no-such-program.exe"));
            _menu.Items.Add(MenuItem.Separator());
            _menu.Items.Add(new MenuItem { Text = "Copy path", Icon = IconKind.Copy });
            Add(ContextRegionFor(_menu, "Right-click to open the folder in a program.", SurfaceLevel.Surface1));
        }

        private void AddTool(string name, string path, bool enabled = true)
        {
            using var icon = NativeIcon.FromFile(path);
            _menu.Items.Add(
                new MenuItem
                {
                    Text = name,
                    Icon = IconKind.AppWindow,
                    CustomIcon = icon is null ? null : MenuImage.FromIconHandle(icon.Handle),
                    IsEnabled = enabled,
                    Command = new RelayCommand(() => { }),
                }
            );
        }

        public IReadOnlyList<string> States { get; } = ["page", "menu"];

        public Task EnterAsync(string state)
        {
            ClearPicture();
            if (state == "menu" && _menu.RenderToBitmap(out int width, out int height) is { } pixels)
            {
                _picture = new ImageView
                {
                    Width = width,
                    Height = height,
                    ShowCheckerboard = false,
                };
                _picture.SetImage(pixels, width, height);
                Insert(0, _picture);
            }
            return Task.CompletedTask;
        }

        public Task LeaveAsync()
        {
            ClearPicture();
            return Task.CompletedTask;
        }

        private void ClearPicture()
        {
            if (_picture is null)
                return;
            Remove(_picture);
            _picture.Dispose();
            _picture = null;
        }
    }

    private static Control ContextRegionFor(ContextMenu menu, string text, SurfaceLevel surface)
    {
        var region = new ContextRegion(menu)
        {
            Surface = surface,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(24),
            Width = 360,
            Height = 140,
        };
        region.Add(
            new Label
            {
                Text = text,
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 300,
                // The label fills the region; without this it absorbs the right-click (hit-testing
                // returns the deepest control and does not bubble), so the menu never opened.
                IsHitTestVisible = false,
            }
        );
        return region;
    }

    private sealed class ContextRegion(ContextMenu menu) : Panel
    {
        private readonly ContextMenu _menu = menu;

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button == MouseButton.Right)
                // Passing the trigger is what scopes the menu to the owner window's Esc stack;
                // without it Esc cannot close the menu (ContextMenu.Show's own contract).
                _menu.Show(System.IntPtr.Zero, this);
        }
    }

    // ── Menu ──

    private static Control BuildMenu()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Menubar",
                """
                var m = new Menu { Width = 320 };

                var file = new MenuItem { Text = "File" };
                file.Children.Add(
                    new MenuItem
                    {
                        Text = "New",
                        Icon = IconKind.Plus,
                        ShortcutText = "Ctrl+N",
                        Command = newCommand,
                    }
                );
                file.Children.Add(
                    new MenuItem
                    {
                        Text = "Open",
                        Icon = IconKind.Folder,
                        ShortcutText = "Ctrl+O",
                        Command = openCommand,
                    }
                );
                file.Children.Add(MenuItem.Separator());

                var recent = new MenuItem { Text = "Open Recent", Icon = IconKind.FileText };
                recent.Children.Add(
                    new MenuItem
                    {
                        Text = "project-one.sln",
                        Command = openRecentCommand,
                    }
                );
                file.Children.Add(recent);

                m.Items.Add(file);
                m.Items.Add(edit);
                m.Items.Add(view);
                """,
                BuildMenuBar()
            )
        );
        stack.Add(
            Section(
                "Menubar — customized",
                """
                var accent = AccentColor.GetBaseColor(AccentPreset.Teal);
                var m = new Menu
                {
                    Width = 320,
                    BackgroundColor = accent.WithAlpha(24),
                    ItemPadding = 16,
                    ItemCornerRadius = 8,
                    ItemHoverFill = accent.WithAlpha(28),
                    ItemOpenFill = accent.WithAlpha(48),
                };

                m.Items.Add(file);
                m.Items.Add(edit);
                """,
                BuildCustomMenuBar()
            )
        );
        stack.Add(
            Section(
                "Menubar — item styles and checked rows",
                """
                var m = new Menu { Width = 320, ItemStyle = MenuItemStyle.Ghost };
                var wrap = new MenuItem { Text = "Word Wrap", IsChecked = true };
                wrap.Command = new RelayCommand(() => wrap.IsChecked = !wrap.IsChecked);
                """,
                new Label { Text = "ItemStyle = Pill (default)" },
                BuildStyledMenuBar(MenuItemStyle.Pill),
                new Label { Text = "ItemStyle = Strip" },
                BuildStyledMenuBar(MenuItemStyle.Strip),
                new Label { Text = "ItemStyle = Ghost" },
                BuildStyledMenuBar(MenuItemStyle.Ghost)
            )
        );
        return stack;
    }

    private static Control BuildCustomMenuBar()
    {
        var accent = AccentColor.GetBaseColor(AccentPreset.Teal);
        var m = new Menu
        {
            Width = 320,
            BackgroundColor = accent.WithAlpha(24),
            ItemPadding = 16,
            ItemCornerRadius = 8,
            ItemHoverFill = accent.WithAlpha(28),
            ItemOpenFill = accent.WithAlpha(48),
        };

        var file = new MenuItem { Text = "File" };
        file.Children.Add(
            new MenuItem
            {
                Text = "New",
                Icon = IconKind.Plus,
                ShortcutText = "Ctrl+N",
                Command = new RelayCommand(() => { }),
            }
        );
        file.Children.Add(
            new MenuItem
            {
                Text = "Open",
                Icon = IconKind.Folder,
                ShortcutText = "Ctrl+O",
                Command = new RelayCommand(() => { }),
            }
        );
        file.Children.Add(MenuItem.Separator());
        file.Children.Add(
            new MenuItem
            {
                Text = "Exit",
                Icon = IconKind.LogOut,
                ShortcutText = "Alt+F4",
                Command = new RelayCommand(() => { }),
            }
        );

        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(
            new MenuItem
            {
                Text = "Copy",
                Icon = IconKind.Copy,
                ShortcutText = "Ctrl+C",
                Command = new RelayCommand(() => { }),
            }
        );
        edit.Children.Add(
            new MenuItem
            {
                Text = "Paste",
                Icon = IconKind.Clipboard,
                ShortcutText = "Ctrl+V",
                Command = new RelayCommand(() => { }),
            }
        );

        m.Items.Add(file);
        m.Items.Add(edit);
        return m;
    }

    private static Menu BuildStyledMenuBar(MenuItemStyle style)
    {
        var m = new Menu { Width = 320, ItemStyle = style };

        var file = new MenuItem { Text = "File" };
        file.Children.Add(
            new MenuItem
            {
                Text = "New",
                Icon = IconKind.Plus,
                ShortcutText = "Ctrl+N",
                Command = new RelayCommand(() => { }),
            }
        );

        var view = new MenuItem { Text = "View" };
        var wrap = new MenuItem { Text = "Word Wrap", IsChecked = true };
        wrap.Command = new RelayCommand(() => wrap.IsChecked = !wrap.IsChecked);
        var byName = new MenuItem { Text = "Sort by Name", IsChecked = true };
        var byDate = new MenuItem { Text = "Sort by Date" };
        byName.Command = new RelayCommand(() =>
        {
            byName.IsChecked = true;
            byDate.IsChecked = false;
        });
        byDate.Command = new RelayCommand(() =>
        {
            byDate.IsChecked = true;
            byName.IsChecked = false;
        });
        view.Children.Add(wrap);
        view.Children.Add(MenuItem.Separator());
        view.Children.Add(byName);
        view.Children.Add(byDate);

        m.Items.Add(file);
        m.Items.Add(view);
        return m;
    }

    private static Control BuildMenuBar()
    {
        var m = new Menu { Width = 320 };

        var file = new MenuItem { Text = "File" };
        file.Children.Add(
            new MenuItem
            {
                Text = "New",
                Icon = IconKind.Plus,
                ShortcutText = "Ctrl+N",
                Command = new RelayCommand(() => { }),
            }
        );
        file.Children.Add(
            new MenuItem
            {
                Text = "Open",
                Icon = IconKind.Folder,
                ShortcutText = "Ctrl+O",
                Command = new RelayCommand(() => { }),
            }
        );
        file.Children.Add(
            new MenuItem
            {
                Text = "Save",
                Icon = IconKind.Save,
                ShortcutText = "Ctrl+S",
                Command = new RelayCommand(() => { }),
            }
        );
        file.Children.Add(MenuItem.Separator());

        var openRecent = new MenuItem { Text = "Open Recent", Icon = IconKind.FileText };
        openRecent.Children.Add(new MenuItem { Text = "project-one.sln", Command = new RelayCommand(() => { }) });
        openRecent.Children.Add(new MenuItem { Text = "project-two.sln", Command = new RelayCommand(() => { }) });
        file.Children.Add(openRecent);

        file.Children.Add(MenuItem.Separator());
        file.Children.Add(
            new MenuItem
            {
                Text = "Exit",
                Icon = IconKind.LogOut,
                ShortcutText = "Alt+F4",
                Command = new RelayCommand(() => { }),
            }
        );

        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(
            new MenuItem
            {
                Text = "Undo",
                ShortcutText = "Ctrl+Z",
                Command = new RelayCommand(() => { }),
            }
        );
        edit.Children.Add(
            new MenuItem
            {
                Text = "Redo",
                ShortcutText = "Ctrl+Y",
                IsEnabled = false,
            }
        );
        edit.Children.Add(MenuItem.Separator());
        edit.Children.Add(
            new MenuItem
            {
                Text = "Cut",
                Icon = IconKind.Scissors,
                ShortcutText = "Ctrl+X",
                Command = new RelayCommand(() => { }),
            }
        );
        edit.Children.Add(
            new MenuItem
            {
                Text = "Copy",
                Icon = IconKind.Copy,
                ShortcutText = "Ctrl+C",
                Command = new RelayCommand(() => { }),
            }
        );
        edit.Children.Add(
            new MenuItem
            {
                Text = "Paste",
                Icon = IconKind.Clipboard,
                ShortcutText = "Ctrl+V",
                Command = new RelayCommand(() => { }),
            }
        );

        var view = new MenuItem { Text = "View" };
        view.Children.Add(
            new MenuItem
            {
                Text = "Zoom In",
                ShortcutText = "Ctrl++",
                Command = new RelayCommand(() => { }),
            }
        );
        view.Children.Add(
            new MenuItem
            {
                Text = "Zoom Out",
                ShortcutText = "Ctrl+-",
                Command = new RelayCommand(() => { }),
            }
        );
        view.Children.Add(MenuItem.Separator());
        view.Children.Add(
            new MenuItem
            {
                Text = "Toggle Sidebar",
                Icon = IconKind.Menu,
                Command = new RelayCommand(() => { }),
            }
        );

        m.Items.Add(file);
        m.Items.Add(edit);
        m.Items.Add(view);
        return m;
    }

    // ── DropdownMenu — large lists ──

    private static Control BuildLargeListDropdownMenu()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Large list (2,000 items)",
                """
                var button = new Button
                {
                    Text = "Pick an item ▾",
                    Variant = ButtonVariant.Secondary,
                };
                var dm = new DropdownMenu { Target = button, MaxHeight = 320 };
                for (int i = 1; i <= 2000; i++)
                    dm.AddItem($"Item {i}", () => { });
                """,
                BuildLargeListTrigger(new Button { Text = "Pick an item ▾", Variant = ButtonVariant.Secondary }, 2000)
            )
        );

        stack.Add(
            Section(
                "Very large list (5,000 items)",
                """
                var button = new Button
                {
                    Text = "Pick from 5,000 ▾",
                    Variant = ButtonVariant.Outline,
                };
                var dm = new DropdownMenu { Target = button, MaxHeight = 320 };
                for (int i = 1; i <= 5000; i++)
                    dm.AddItem($"Item {i}", () => { });
                """,
                BuildLargeListTrigger(new Button { Text = "Pick from 5,000 ▾", Variant = ButtonVariant.Outline }, 5000)
            )
        );

        return stack;
    }

    private static Control BuildLargeListTrigger(Control target, int count)
    {
        var dm = new DropdownMenu { Target = target, MaxHeight = 320 };
        for (int i = 1; i <= count; i++)
            dm.AddItem($"Item {i}", () => { });
        return target;
    }

    // ── CommandPalette ──

    private sealed class DemoSource(string? prefix, string title, string placeholder, int delayMs, CommandPaletteItem[] items)
        : ICommandPaletteSource
    {
        public string? Prefix => prefix;
        public string Title => title;
        public string Placeholder => placeholder;

        public async Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default)
        {
            if (delayMs > 0)
                await Task.Delay(delayMs, cancellationToken);
            return items;
        }
    }

    private static Control BuildCommandPalette()
    {
        var last = new Label { Text = "Nothing chosen yet", TextColor = ThemeColor.Muted };
        CommandPaletteItem Command(string label, string group, string? shortcut = null) =>
            new(label)
            {
                Group = group,
                Shortcut = shortcut,
                Invoke = () => last.Text = $"Ran: {label}",
            };
        CommandPaletteItem File(string name, string folder) =>
            new(name)
            {
                Detail = folder,
                Icon = IconKind.FileText,
                Invoke = () => last.Text = $"Opened: {name}",
            };

        var commands = new DemoSource(
            ">",
            "Commands",
            "Type a command",
            0,
            [
                Command("Save", "File", "Ctrl+S"),
                Command("Save all", "File", "Ctrl+K S"),
                Command("Close editor", "File", "Ctrl+W"),
                Command("Toggle theme", "View"),
                Command("Go to definition", "Go", "F12"),
                Command("Open settings", "Preferences", "Ctrl+,"),
            ]
        );
        var files = new DemoSource(
            null,
            "Files",
            "Search files by name (type > for commands)",
            300,
            [
                File("Breadcrumb.cs", "src/Darkraise.Win32UI/Controls"),
                File("CommandPalette.cs", "src/Darkraise.Win32UI/Controls"),
                File("FuzzyMatcher.cs", "src/Darkraise/Text/Matching"),
                File("README.md", "docs/win32ui/design"),
            ]
        );
        var palette = new CommandPalette();
        palette.Sources.Add(files);
        palette.Sources.Add(commands);

        var open = new Button { Text = "Open command palette", Icon = IconKind.Command };
        open.Click += () =>
        {
            if (Window.MainWindow is { } window)
                palette.Open(window);
        };
        var openCommands = new Button { Text = "Open in command mode", Variant = ButtonVariant.Secondary };
        openCommands.Click += () =>
        {
            if (Window.MainWindow is { } window)
                palette.Open(window, ">");
        };

        var page = new PalettePage(palette) { Gap = LPC.StackGap.Lg };
        page.Add(
            Section(
                "Files by default, commands after >",
                """
                var palette = new CommandPalette();
                palette.Sources.Add(filesSource);     // Prefix null: the default
                palette.Sources.Add(commandsSource);  // Prefix ">"
                palette.Open(window);                 // from the app's own Ctrl+K
                palette.Open(window, ">");            // from its Ctrl+Shift+P
                """,
                Row(open, openCommands, last)
            )
        );
        return page;
    }

    /// <summary>Lets <c>tools/capture.sh --state files,commands</c> capture the open palette.</summary>
    private sealed class PalettePage(CommandPalette palette) : LPC.StackPanel, ICaptureStates
    {
        public IReadOnlyList<string> States { get; } = ["page", "files", "commands"];

        public async Task EnterAsync(string state)
        {
            palette.Close();
            if (state != "page" && Window.MainWindow is { } window)
                palette.Open(window, state == "commands" ? ">sa" : null);
            await Task.Delay(400);
        }

        public Task LeaveAsync()
        {
            palette.Close();
            return Task.CompletedTask;
        }

        protected override void OnDisposing()
        {
            palette.Dispose();
            base.OnDisposing();
        }
    }
}
