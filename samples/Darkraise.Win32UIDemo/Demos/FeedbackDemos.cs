namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class FeedbackDemos
{
    private static readonly (string Label, SemanticVariant Variant)[] Variants =
    [
        ("Default", SemanticVariant.Default),
        ("Accent", SemanticVariant.Accent),
        ("Destructive", SemanticVariant.Destructive),
        ("Warning", SemanticVariant.Warning),
        ("Success", SemanticVariant.Success),
        ("Info", SemanticVariant.Info),
    ];

    private static readonly (string Text, SemanticVariant Variant, IconKind Icon)[] IconBanners =
    [
        ("What's new — a fresh set of components just landed.", SemanticVariant.Accent, IconKind.Sparkles),
        ("Payment failed — update your card to avoid interruption.", SemanticVariant.Destructive, IconKind.CircleX),
        ("Your trial ends in 3 days.", SemanticVariant.Warning, IconKind.TriangleAlert),
        ("Your changes have been saved.", SemanticVariant.Success, IconKind.CircleCheck),
        ("A new version is available. Refresh to update.", SemanticVariant.Info, IconKind.Info),
    ];

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Alert",
            IconKind.AlertCircle,
            () => Page("Alert", "Bordered status box with a title and optional description.", BuildAlert())
        );
        yield return new Entry(
            "Banner",
            IconKind.Megaphone,
            () => Page("Banner", "Full-width status row — bordered, tinted, rounded.", BuildBanner())
        );
        yield return new Entry(
            "Toast",
            IconKind.Bell,
            () =>
                Page(
                    "Toast",
                    "Window-scoped notification — appears inside this window, anchored to any corner (bottom-right by default).",
                    BuildToast()
                )
        );
        yield return new Entry(
            "NotificationBanner",
            IconKind.BellRing,
            () =>
                Page(
                    "NotificationBanner",
                    "Screen-scoped notification — appears at any screen corner (bottom-right by default, global scope).",
                    BuildNotificationBanner()
                )
        );
        yield return new Entry(
            "Highlight",
            IconKind.Highlighter,
            () => Page("Highlight", "Text with the matched query substring highlighted.", BuildHighlight())
        );
        yield return new Entry(
            "Marquee",
            IconKind.ChevronsRight,
            () => Page("Marquee", "Continuously scrolling text ticker.", BuildMarquee())
        );
        yield return new Entry(
            "EmptyState",
            IconKind.Inbox,
            () =>
                Page(
                    "EmptyState",
                    "The invitation shown when a list, grid or pane is empty: one line of what belongs here and the action that puts it there.",
                    BuildEmptyState()
                )
        );
    }

    private static Control BuildAlert()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var variants = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        foreach (var (label, variant) in Variants)
            variants.Add(
                new Alert
                {
                    Title = label,
                    Description = $"{label} variant — colour resolves from the theme tokens.",
                    Variant = variant,
                    Width = 520,
                }
            );
        stack.Add(
            Section(
                "Variants",
                """
                foreach (var (label, variant) in variants)
                    stack.Add(new Alert
                    {
                        Title = label,
                        Description =
                            $"{label} variant — colour resolves from the theme tokens.",
                        Variant = variant,
                        Width = 520,
                    });
                """,
                variants
            )
        );

        stack.Add(
            Section(
                "Title only",
                """
                new Alert
                {
                    Title = "Your session is about to expire.",
                    Variant = SemanticVariant.Warning,
                    Width = 520,
                }
                """,
                new Alert
                {
                    Title = "Your session is about to expire.",
                    Variant = SemanticVariant.Warning,
                    Width = 520,
                }
            )
        );

        stack.Add(
            Section(
                "With description",
                """
                new Alert
                {
                    Title = "Update available",
                    Description =
                        "A new version is ready. Restart the application to apply "
                        + "the latest changes.",
                    Variant = SemanticVariant.Info,
                    Width = 520,
                }
                """,
                new Alert
                {
                    Title = "Update available",
                    Description = "A new version is ready. Restart the application to apply the latest changes.",
                    Variant = SemanticVariant.Info,
                    Width = 520,
                }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 540 };
                var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                body.Add(new Label
                {
                    Text = "Billing",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 600,
                });
                body.Add(new Alert
                {
                    Title = "Payment failed",
                    Description =
                        "We could not charge your card. Update your payment method "
                        + "to keep your subscription active.",
                    Variant = SemanticVariant.Destructive,
                    Width = 500,
                });
                card.Add(body);
                """,
                BuildAlertCard()
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
                new Alert
                {
                    Title = "Border options",
                    Description = "Universal border knobs on the Control base.",
                    Variant = SemanticVariant.Info,
                    Width = 520,
                }
            )
        );

        return stack;
    }

    private static Control BuildAlertCard()
    {
        var card = new Card { Width = 540 };
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        body.Add(
            new Label
            {
                Text = "Billing",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        body.Add(
            new Alert
            {
                Title = "Payment failed",
                Description = "We could not charge your card. Update your payment method to keep your subscription active.",
                Variant = SemanticVariant.Destructive,
                Width = 500,
            }
        );
        card.Add(body);
        return card;
    }

    private static Control BuildBanner()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var variants = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        foreach (var (label, variant) in Variants)
            variants.Add(
                new Banner
                {
                    Text = $"{label} — a {label.ToLowerInvariant()} status message spanning the full width.",
                    Variant = variant,
                    Width = 540,
                }
            );
        stack.Add(
            Section(
                "Variants",
                """
                foreach (var (label, variant) in variants)
                    stack.Add(new Banner
                    {
                        Text =
                            $"{label} — a {label.ToLowerInvariant()} status message "
                            + "spanning the full width.",
                        Variant = variant,
                        Width = 540,
                    });
                """,
                variants
            )
        );

        var dismissibles = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        dismissibles.Add(
            new Banner
            {
                Text = "A new version is available. Refresh to update.",
                Variant = SemanticVariant.Info,
                Dismissible = true,
                Width = 540,
            }
        );
        dismissibles.Add(
            new Banner
            {
                Text = "Your trial ends in 3 days.",
                Variant = SemanticVariant.Warning,
                Dismissible = true,
                Width = 540,
            }
        );
        stack.Add(
            Section(
                "Dismissible",
                """
                new Banner
                {
                    Text = "A new version is available. Refresh to update.",
                    Variant = SemanticVariant.Info,
                    Dismissible = true,
                    Width = 540,
                }
                new Banner
                {
                    Text = "Your trial ends in 3 days.",
                    Variant = SemanticVariant.Warning,
                    Dismissible = true,
                    Width = 540,
                }
                """,
                dismissibles
            )
        );

        var icons = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        foreach (var (text, variant, icon) in IconBanners)
            icons.Add(
                new Banner
                {
                    Text = text,
                    Variant = variant,
                    Icon = icon,
                    Width = 540,
                }
            );
        stack.Add(
            Section(
                "Icon",
                """
                new Banner
                {
                    Text = "Your changes have been saved.",
                    Variant = SemanticVariant.Success,
                    Icon = IconKind.CircleCheck,
                    Width = 540,
                }
                """,
                icons
            )
        );

        var actions = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        actions.Add(
            new Banner
            {
                Text = "A new version is available.",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
                Action = new Button { Text = "Refresh", Variant = ButtonVariant.Outline },
                Width = 540,
            }
        );
        actions.Add(
            new Banner
            {
                Text = "Your trial ends in 3 days.",
                Variant = SemanticVariant.Warning,
                Icon = IconKind.TriangleAlert,
                Action = new Button { Text = "Upgrade", Variant = ButtonVariant.Primary },
                Dismissible = true,
                Width = 540,
            }
        );
        stack.Add(
            Section(
                "Action",
                """
                // Any control renders as the trailing action; a Button is the common case.
                new Banner
                {
                    Text = "A new version is available.",
                    Variant = SemanticVariant.Info,
                    Icon = IconKind.Info,
                    Action = new Button { Text = "Refresh", Variant = ButtonVariant.Outline },
                    Width = 540,
                }
                // Action + Dismissible coexist: the action sits left of the close (×) button.
                new Banner
                {
                    Text = "Your trial ends in 3 days.",
                    Variant = SemanticVariant.Warning,
                    Icon = IconKind.TriangleAlert,
                    Action = new Button { Text = "Upgrade", Variant = ButtonVariant.Primary },
                    Dismissible = true,
                    Width = 540,
                }
                """,
                actions
            )
        );

        var spread = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        spread.Add(MergeBanner(width: 580, dismissible: false));
        spread.Add(MergeBanner(width: 580, dismissible: true));
        spread.Add(MergeBanner(width: 400, dismissible: false));
        stack.Add(
            Section(
                "Arrangement: Spread",
                """
                // Action takes one control: several buttons go in an Inline with a Md gap.
                var actions = new Inline { Gap = StackGap.Md };
                actions.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary, Size = ButtonSize.Sm });
                actions.Add(new Button { Text = "Skip", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm });
                actions.Add(new Button { Text = "Abort", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm });

                new Banner
                {
                    Text = "Merging 'import' into 'main'. 2 conflicts left.",
                    Variant = SemanticVariant.Warning,
                    Arrangement = Banner.BannerArrangement.Spread,
                    Action = actions,
                    Width = 580, // at 400 the message ends with an ellipsis
                }
                """,
                spread,
                new Label
                {
                    Text = "The actions keep their width. Rest the pointer on the cut message to read it whole.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            )
        );

        var rounded = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        rounded.Add(
            new Banner
            {
                Text = "Rounded (default) — a uniform 1px ring, matching the web template.",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
                Width = 540,
            }
        );
        rounded.Add(
            new Banner
            {
                Text = "Rounded=\"None\" — the docked strip: square corners, bottom hairline only.",
                Variant = SemanticVariant.Info,
                Icon = IconKind.Info,
                Rounded = Banner.BannerRounded.None,
                Width = 540,
            }
        );
        stack.Add(
            Section(
                "Rounded",
                """
                new Banner
                {
                    Text = "A uniform 1px ring, matching the web template.",
                    Variant = SemanticVariant.Info,
                    Width = 540,
                }
                // Rounded="None" reproduces the original square-docked strip — a single 1px bottom
                // hairline for banners truly pinned above the page content, flush with the window chrome.
                new Banner
                {
                    Text = "The docked strip: square corners, bottom hairline only.",
                    Variant = SemanticVariant.Info,
                    Rounded = Banner.BannerRounded.None,
                    Width = 540,
                }
                """,
                rounded
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
                new Banner
                {
                    Text = "Border options — universal knobs on the Control base.",
                    Variant = SemanticVariant.Info,
                    Width = 540,
                }
            )
        );

        return stack;
    }

    private static Banner MergeBanner(int width, bool dismissible)
    {
        var actions = new LPC.Inline { Gap = LPC.StackGap.Md };
        actions.Add(
            new Button
            {
                Text = "Continue",
                Variant = ButtonVariant.Primary,
                Size = ButtonSize.Sm,
            }
        );
        actions.Add(
            new Button
            {
                Text = "Skip",
                Variant = ButtonVariant.Outline,
                Size = ButtonSize.Sm,
            }
        );
        actions.Add(
            new Button
            {
                Text = "Abort",
                Variant = ButtonVariant.Outline,
                Size = ButtonSize.Sm,
            }
        );
        return new Banner
        {
            Text = "Merging 'import' into 'main'. 2 conflicts left.",
            Variant = SemanticVariant.Warning,
            Arrangement = Banner.BannerArrangement.Spread,
            Action = actions,
            Dismissible = dismissible,
            Width = width,
        };
    }

    private static Control BuildToast()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var triggers = new List<Control>();
        foreach (var (label, variant) in Variants)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = variant;
            // Window-scoped: pass the button so the toast resolves the owner window and shows inside it.
            btn.Click += () => Toast.Show(btn, $"{label} notification.", captured);
            triggers.Add(btn);
        }
        stack.Add(
            Section(
                "Variants",
                """
                // Window-scoped: the toast appears inside the owner window (resolved from the trigger).
                btn.Click += () => Toast.Show(btn, $"{label} notification.", variant);
                """,
                WrapRow([.. triggers])
            )
        );

        // The card centres the leading icon and close button on the title's first line (title present),
        // on the message's first line (message only), or top-aligns them beside rich content — one shared
        // header row per mode, so the close button is always clickable exactly where its X is drawn.
        var alignMsg = new Button { Text = "Message only", Variant = ButtonVariant.Secondary };
        alignMsg.Click += () => Toast.Show(alignMsg, "Your changes have been saved.", SemanticVariant.Success);
        var alignTitle = new Button { Text = "Title + message", Variant = ButtonVariant.Secondary };
        alignTitle.Click += () =>
            Toast.Show(alignTitle, "Upload complete", "3 files were uploaded to the shared folder.", SemanticVariant.Info);
        var alignRich = new Button { Text = "Rich content", Variant = ButtonVariant.Secondary };
        alignRich.Click += () =>
        {
            var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
            row.Add(new Label { Text = "Message archived.", FontWeight = 500 });
            row.Add(
                new Button
                {
                    Text = "Undo",
                    Variant = ButtonVariant.Outline,
                    Height = 26,
                }
            );
            Toast.Show(alignRich, row, SemanticVariant.Accent, TimeSpan.FromSeconds(6));
        };
        stack.Add(
            Section(
                "Header alignment (icon · text · close share one row)",
                """
                // Icon and close centre on the title's first line, the message's first line, or top-align
                // beside rich content — three header modes, one derivation, paint == hit for the close X.
                Toast.Show(owner, "Your changes have been saved.", SemanticVariant.Success);          // message only
                Toast.Show(owner, "Upload complete", "3 files were uploaded.", SemanticVariant.Info);  // title + message
                Toast.Show(owner, richRow, SemanticVariant.Accent);                                    // rich content
                """,
                WrapRow(alignMsg, alignTitle, alignRich)
            )
        );

        var borderTriggers = new List<Control>();
        foreach (var (label, variant) in Variants)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = variant;
            // variantBorder: true paints the card's border in the variant colour (matching the leading icon).
            btn.Click += () => Toast.Show(btn, $"{label} notification.", captured, variantBorder: true);
            borderTriggers.Add(btn);
        }
        stack.Add(
            Section(
                "Variant border (per-message)",
                """
                // variantBorder colours the card's border to match its variant:
                Toast.Show(btn, $"{label} notification.", variant, variantBorder: true);
                """,
                WrapRow([.. borderTriggers])
            )
        );

        var titled = new Button { Text = "Title + message", Variant = ButtonVariant.Secondary };
        titled.Click += () =>
            Toast.Show(titled, "Upload complete", "3 files were uploaded to the shared folder.", SemanticVariant.Success);
        stack.Add(
            Section(
                "Title + message",
                """
                Toast.Show(owner, "Upload complete", "3 files were uploaded.", SemanticVariant.Success);
                """,
                WrapRow(titled)
            )
        );

        var richBtn = new Button { Text = "Rich content", Variant = ButtonVariant.Primary };
        richBtn.Click += () =>
        {
            var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
            row.Add(new Label { Text = "Message archived.", FontWeight = 500 });
            var undo = new Button
            {
                Text = "Undo",
                Variant = ButtonVariant.Outline,
                Height = 26,
            };
            row.Add(undo);
            Toast.Show(richBtn, row, SemanticVariant.Accent, TimeSpan.FromSeconds(6));
        };
        stack.Add(
            Section(
                "Rich content",
                """
                var row = new Inline(...); row.Add(new Label{...}); row.Add(new Button{ Text = "Undo" });
                Toast.Show(owner, row, SemanticVariant.Accent); // any Control as the body
                """,
                WrapRow(richBtn)
            )
        );

        var durations = new List<Control>();
        (string Label, double Seconds)[] timings = [("Quick (1s)", 1), ("Default (4s)", 4), ("Long (8s)", 8)];
        foreach (var (label, seconds) in timings)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Secondary };
            var captured = seconds;
            var captionLabel = label;
            btn.Click += () => Toast.Show(btn, $"{captionLabel} toast.", SemanticVariant.Info, TimeSpan.FromSeconds(captured));
            durations.Add(btn);
        }
        stack.Add(
            Section(
                "Duration",
                """
                btn.Click += () => Toast.Show(btn, $"{label} toast.", SemanticVariant.Info, TimeSpan.FromSeconds(seconds));
                """,
                WrapRow([.. durations])
            )
        );

        var forcedClose = new Button { Text = "Persistent, forced close", Variant = ButtonVariant.Primary };
        forcedClose.Click += () =>
            Toast.Show(
                forcedClose,
                "This persistent toast has no auto-dismiss. The close button is forced on even though showClose: false was passed — a persistent notification must always be dismissible.",
                SemanticVariant.Warning,
                duration: TimeSpan.Zero,
                showClose: false
            );
        stack.Add(
            Section(
                "Persistent notification forced-close guard",
                """
                // A persistent notification (TimeSpan.Zero) that passed showClose: false would be stuck.
                // The guard forces the close button on regardless, so it can never become un-dismissable.
                Toast.Show(owner, "Persistent message...", duration: TimeSpan.Zero, showClose: false);
                // Result: the close button appears anyway.
                """,
                WrapRow(forcedClose)
            )
        );

        // Sonner-style collapsed deck (opt-in): newest card in front at the corner, older cards peeking
        // behind it depth-scaled; hover expands the deck and pauses every dwell clock; un-hover collapses.
        var sonner = new Button { Text = "Fire 5 stacked toasts", Variant = ButtonVariant.Primary };
        sonner.Click += () => FireStackedDeck(sonner, withActions: false);

        // The same deck with an embedded action on two of the five cards. Sliding from a card onto its own
        // Undo button hands the hover to a child control that bubbles nothing, so the deck sees a card
        // leave with the pointer still inside it — an exit shape a plain-text deck cannot produce at all.
        var sonnerRich = new Button { Text = "Fire 5 stacked toasts with actions", Variant = ButtonVariant.Secondary };
        sonnerRich.Click += () => FireStackedDeck(sonnerRich, withActions: true);
        stack.Add(
            Section(
                "Sonner stack (opt-in)",
                """
                // Opt-in collapsed deck (the default StackBehavior = Expand keeps the classic run):
                Toast.StackBehavior = ToastStackBehavior.Stack;
                // Newest in front at the corner; older cards peek behind at 0.95^depth scale, fading
                // past depth 3. Hover any card: the deck expands and every auto-dismiss clock pauses.
                // Un-hover: it collapses again. Collapsed, only the front card's close X is clickable.
                for (int i = 1; i <= 5; i++) Toast.Show(btn, $"Notification {i}");

                // Walkthrough, driven from the two buttons above rather than the snippet: their five
                // messages dwell 12s to 20s, not the 4s default shown here. Give each run half a
                // minute — the deck must always finish draining on its own, whatever the pointer did.
                //  1. Fire a deck and do not touch it.
                //  2. Hover a card, then move the pointer clear of the deck.
                //  3. Hover to expand, then close the card FURTHEST from the corner with its X.
                //     Removing that one reflows nothing, so the pointer is left over a gap; move
                //     straight out without crossing another card.
                //  4. Fire the deck WITH ACTIONS, hover a card, slide onto its Undo button, then leave
                //     the deck from the button without touching a card again.
                // 3 and 4 are the two exits that deliver no card leave at all, which is why the leave
                // grace re-checks true pointer containment instead of being spent once.
                """,
                WrapRow(sonner, sonnerRich)
            )
        );

        var toastPositions = new List<Control>();
        foreach (var pos in CornerPositions)
        {
            var btn = new Button { Text = pos.ToString(), Variant = ButtonVariant.Secondary };
            var captured = pos;
            // position anchors the toast to any window corner; toasts stack within their own corner.
            btn.Click += () => Toast.Show(btn, $"{captured} toast.", SemanticVariant.Info, position: captured);
            toastPositions.Add(btn);
        }
        stack.Add(
            Section(
                "Position (4 corners)",
                """
                // App-wide default (set once at startup); per-message position overrides it:
                Toast.DefaultPosition = NotificationPosition.BottomRight;
                Toast.Show(btn, "Uses the default corner.");
                Toast.Show(btn, "Overrides it.", position: NotificationPosition.TopLeft);
                """,
                WrapRow([.. toastPositions])
            )
        );

        return stack;
    }

    /// <summary>The payload behind both "Fire 5 stacked toasts" buttons — five messages whose dwell clocks
    /// run 12s to 20s. With <paramref name="withActions"/> the second card and the front (newest) card carry
    /// an embedded Undo button, so the pointer's last hover target inside the deck can be a child control
    /// rather than a card; the front card is one of the two because it is the only card hittable while the
    /// deck is collapsed.</summary>
    private static void FireStackedDeck(Control owner, bool withActions)
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        try
        {
            Toast.Show(owner, "Deploy started", "Pipeline #4821 is now running.", SemanticVariant.Info, TimeSpan.FromSeconds(12));
            if (withActions)
                Toast.Show(owner, UndoRow("Cache warmed"), SemanticVariant.Success, TimeSpan.FromSeconds(14));
            else
                Toast.Show(owner, "Cache warmed", SemanticVariant.Success, TimeSpan.FromSeconds(14));
            Toast.Show(owner, "3 jobs queued for tonight's window.", SemanticVariant.Default, TimeSpan.FromSeconds(16));
            Toast.Show(
                owner,
                "Disk space low",
                "The build agent is below 10% free space.",
                SemanticVariant.Warning,
                TimeSpan.FromSeconds(18)
            );
            if (withActions)
                Toast.Show(owner, UndoRow("All checks passed."), SemanticVariant.Success, TimeSpan.FromSeconds(20));
            else
                Toast.Show(owner, "All checks passed.", SemanticVariant.Success, TimeSpan.FromSeconds(20));
        }
        finally
        {
            Toast.StackBehavior = previous;
        }
    }

    private static Control UndoRow(string message)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        row.Add(new Label { Text = message, FontWeight = 500 });
        row.Add(
            new Button
            {
                Text = "Undo",
                Variant = ButtonVariant.Outline,
                Height = 26,
            }
        );
        return row;
    }

    private static readonly NotificationPosition[] CornerPositions =
    [
        NotificationPosition.TopLeft,
        NotificationPosition.TopRight,
        NotificationPosition.BottomLeft,
        NotificationPosition.BottomRight,
    ];

    private static Control BuildNotificationBanner()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var triggers = new List<Control>();
        foreach (var (label, variant) in Variants)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = variant;
            // Screen-scoped: no owner needed — appears at the bottom-right of the screen.
            btn.Click += () => NotificationBanner.Show($"{label} notification.", captured);
            triggers.Add(btn);
        }
        stack.Add(
            Section(
                "Variants",
                """
                // Screen-scoped — global, no owner window required.
                btn.Click += () => NotificationBanner.Show($"{label} notification.", variant);
                """,
                WrapRow([.. triggers])
            )
        );

        // Same shared NotificationCard as Toast, so the header alignment is identical: icon and close
        // centre on the title's / message's first line, or top-align beside rich content.
        var bAlignMsg = new Button { Text = "Message only", Variant = ButtonVariant.Secondary };
        bAlignMsg.Click += () => NotificationBanner.Show("Your changes have been saved.", SemanticVariant.Success);
        var bAlignTitle = new Button { Text = "Title + message", Variant = ButtonVariant.Secondary };
        bAlignTitle.Click += () =>
            NotificationBanner.Show("New message", "Ada sent you a message in #general.", SemanticVariant.Info);
        var bAlignRich = new Button { Text = "Rich content", Variant = ButtonVariant.Secondary };
        bAlignRich.Click += () =>
        {
            var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            col.Add(new Label { Text = "Deployment finished", FontWeight = 600 });
            col.Add(new Label { Text = "v2.4.1 is live on production.", TextColor = ThemeColor.Muted });
            col.Add(
                new Button
                {
                    Text = "View build",
                    Variant = ButtonVariant.Outline,
                    Height = 26,
                }
            );
            NotificationBanner.Show(col, SemanticVariant.Success, TimeSpan.FromSeconds(8));
        };
        stack.Add(
            Section(
                "Header alignment (icon · text · close share one row)",
                """
                // The screen-scoped banner embeds the same NotificationCard, so all three header modes
                // align exactly as the Toast does — icon and close never drift from the text row.
                NotificationBanner.Show("Your changes have been saved.", SemanticVariant.Success);       // message only
                NotificationBanner.Show("New message", "Ada sent you a message.", SemanticVariant.Info); // title + message
                NotificationBanner.Show(richColumn, SemanticVariant.Success);                            // rich content
                """,
                WrapRow(bAlignMsg, bAlignTitle, bAlignRich)
            )
        );

        var borderTriggers = new List<Control>();
        foreach (var (label, variant) in Variants)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = variant;
            // variantBorder: true paints the card's border in the variant colour (matching the leading icon).
            btn.Click += () => NotificationBanner.Show($"{label} notification.", captured, variantBorder: true);
            borderTriggers.Add(btn);
        }
        stack.Add(
            Section(
                "Variant border (per-message)",
                """
                // variantBorder colours the card's border to match its variant:
                NotificationBanner.Show($"{label} notification.", variant, variantBorder: true);
                """,
                WrapRow([.. borderTriggers])
            )
        );

        var noClose = new Button { Text = "No close button", Variant = ButtonVariant.Secondary };
        noClose.Click += () =>
            NotificationBanner.Show("Auto-dismisses; no close button.", SemanticVariant.Info, null, showClose: false);
        stack.Add(
            Section(
                "Close button (per-message)",
                """
                // showClose is optional per message:
                NotificationBanner.Show("Auto-dismisses; no close button.", SemanticVariant.Info, showClose: false);
                """,
                WrapRow(noClose)
            )
        );

        var titled = new Button { Text = "Title + message", Variant = ButtonVariant.Secondary };
        titled.Click += () => NotificationBanner.Show("New message", "Ada sent you a message in #general.", SemanticVariant.Info);
        stack.Add(
            Section(
                "Title + message",
                """
                NotificationBanner.Show("New message", "Ada sent you a message.", SemanticVariant.Info);
                """,
                WrapRow(titled)
            )
        );

        var richBtn = new Button { Text = "Rich content", Variant = ButtonVariant.Primary };
        richBtn.Click += () =>
        {
            var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            col.Add(new Label { Text = "Deployment finished", FontWeight = 600 });
            col.Add(new Label { Text = "v2.4.1 is live on production.", TextColor = ThemeColor.Muted });
            var view = new Button
            {
                Text = "View build",
                Variant = ButtonVariant.Outline,
                Height = 26,
            };
            col.Add(view);
            NotificationBanner.Show(col, SemanticVariant.Success, TimeSpan.FromSeconds(8));
        };
        stack.Add(
            Section(
                "Rich content",
                """
                var col = new StackPanel(...); col.Add(new Label{...}); col.Add(new Button{ Text = "View build" });
                NotificationBanner.Show(col, SemanticVariant.Success); // any Control as the body
                """,
                WrapRow(richBtn)
            )
        );

        var durations = new List<Control>();
        (string Label, double Seconds)[] timings = [("Quick (1s)", 1), ("Default (4s)", 4), ("Long (8s)", 8)];
        foreach (var (label, seconds) in timings)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Secondary };
            var capturedSeconds = seconds;
            var captionLabel = label;
            btn.Click += () =>
                NotificationBanner.Show($"{captionLabel} banner.", SemanticVariant.Info, TimeSpan.FromSeconds(capturedSeconds));
            durations.Add(btn);
        }
        var persist = new Button { Text = "Persist (no auto-dismiss)", Variant = ButtonVariant.Outline };
        // TimeSpan.Zero (any non-positive Duration) keeps the banner up until the close button is used.
        persist.Click += () => NotificationBanner.Show("Stays until you close it.", SemanticVariant.Warning, TimeSpan.Zero);
        durations.Add(persist);
        stack.Add(
            Section(
                "Duration",
                """
                NotificationBanner.Show($"{label} banner.", SemanticVariant.Info, TimeSpan.FromSeconds(seconds));
                // TimeSpan.Zero (or any non-positive value) = persist until dismissed:
                NotificationBanner.Show("Stays until you close it.", SemanticVariant.Warning, TimeSpan.Zero);
                """,
                WrapRow([.. durations])
            )
        );

        var forcedCloseBanner = new Button { Text = "Persistent, forced close", Variant = ButtonVariant.Primary };
        forcedCloseBanner.Click += () =>
            NotificationBanner.Show(
                "This persistent banner has no auto-dismiss. The close button is forced on even though showClose: false was passed — a persistent notification must always be dismissible.",
                SemanticVariant.Warning,
                duration: TimeSpan.Zero,
                showClose: false
            );
        stack.Add(
            Section(
                "Persistent notification forced-close guard",
                """
                // A persistent notification (TimeSpan.Zero) that passed showClose: false would be stuck.
                // The guard forces the close button on regardless, so it can never become un-dismissable.
                NotificationBanner.Show("Persistent message...", duration: TimeSpan.Zero, showClose: false);
                // Result: the close button appears anyway.
                """,
                WrapRow(forcedCloseBanner)
            )
        );

        var bannerPositions = new List<Control>();
        foreach (var pos in CornerPositions)
        {
            var btn = new Button { Text = pos.ToString(), Variant = ButtonVariant.Secondary };
            var captured = pos;
            // position anchors the banner to any screen corner; banners stack within their own corner.
            btn.Click += () => NotificationBanner.Show($"{captured} banner.", SemanticVariant.Info, position: captured);
            bannerPositions.Add(btn);
        }
        stack.Add(
            Section(
                "Position (4 corners)",
                """
                // App-wide default (set once at startup); per-message position overrides it:
                NotificationBanner.DefaultPosition = NotificationPosition.BottomLeft;
                NotificationBanner.Show("Uses the default corner.");
                NotificationBanner.Show("Overrides it.", position: NotificationPosition.TopRight);
                """,
                WrapRow([.. bannerPositions])
            )
        );

        var workArea = new Button { Text = "Bottom-right, persistent", Variant = ButtonVariant.Primary };
        // Bottom-anchored banners place against the monitor's work area (excludes the taskbar), not
        // the raw screen height — manually confirm this one's bottom edge clears the taskbar.
        workArea.Click += () =>
            NotificationBanner.Show(
                "Sits above the taskbar — check its bottom edge clears it.",
                SemanticVariant.Accent,
                TimeSpan.Zero,
                position: NotificationPosition.BottomRight
            );
        stack.Add(
            Section(
                "Work area (clears the taskbar)",
                """
                // Bottom-anchored banners place against the monitor work area, not the raw screen
                // height, so they clear the taskbar (manual visual check — no taskbar in headless tests).
                NotificationBanner.Show(
                    "Sits above the taskbar.",
                    SemanticVariant.Accent,
                    TimeSpan.Zero,
                    position: NotificationPosition.BottomRight);
                """,
                WrapRow(workArea)
            )
        );

        return stack;
    }

    private static Control BuildHighlight()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Query match",
                """
                new Highlight
                {
                    Text = "The quick brown fox jumps over the lazy dog",
                    Query = "brown",
                    Width = 520,
                }
                """,
                new Highlight
                {
                    Text = "The quick brown fox jumps over the lazy dog",
                    Query = "brown",
                    Width = 520,
                }
            )
        );

        stack.Add(
            Section(
                "No match",
                """
                new Highlight
                {
                    Text = "The quick brown fox jumps over the lazy dog",
                    Query = "zebra",
                    Width = 520,
                }
                """,
                new Highlight
                {
                    Text = "The quick brown fox jumps over the lazy dog",
                    Query = "zebra",
                    Width = 520,
                }
            )
        );

        stack.Add(
            Section(
                "No query",
                """
                new Highlight
                {
                    Text = "Plain text with no highlight applied",
                    Query = "",
                    Width = 520,
                }
                """,
                new Highlight
                {
                    Text = "Plain text with no highlight applied",
                    Query = "",
                    Width = 520,
                }
            )
        );

        // The match colours are fixed values, so the page sets them again whenever the theme changes.
        var marked = new Highlight
        {
            Text = "invoice 2024-001",
            Query = "2024",
            Width = 520,
        };
        void Mark()
        {
            marked.MatchColor = ThemeManager.Current.Foreground;
            marked.MatchFill = ThemeManager.Current.Warning.Base.WithAlpha(102);
        }
        Mark();
        ThemeManager.TokensChanged += Mark;
        stack.Add(
            Section(
                "Match colours",
                """
                var marked = new Highlight { Text = "invoice 2024-001", Query = "2024", Width = 520 };
                void Mark()
                {
                    marked.MatchColor = ThemeManager.Current.Foreground;
                    marked.MatchFill = ThemeManager.Current.Warning.Base.WithAlpha(102);
                }
                Mark();
                ThemeManager.TokensChanged += Mark;
                """,
                marked
            )
        );

        var results = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        string[] rows = ["darkraise-framework", "darkraise-web-template", "darkraise-automation-helper"];
        foreach (var row in rows)
            results.Add(
                new Highlight
                {
                    Text = row,
                    Query = "darkraise",
                    Width = 520,
                }
            );
        stack.Add(
            Section(
                "In context — filtered list",
                """
                foreach (var row in rows)
                    results.Add(new Highlight
                    {
                        Text = row,
                        Query = "darkraise",
                        Width = 520,
                    });
                """,
                results
            )
        );

        return stack;
    }

    private static Control BuildEmptyState()
    {
        static Control Pane(EmptyState empty)
        {
            empty.Width = 420;
            empty.Height = 220;
            var card = new Card();
            card.Add(empty);
            return card;
        }

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Functional, in a pane",
                """
                new EmptyState { Icon = IconKind.Inbox, Text = "No files in this folder", ActionText = "Add file" }
                """,
                Pane(
                    new EmptyState
                    {
                        Icon = IconKind.Inbox,
                        Text = "No files in this folder",
                        ActionText = "Add file",
                    }
                )
            )
        );
        stack.Add(
            Section(
                "No matches, with a hint",
                """
                new EmptyState
                {
                    Icon = IconKind.Search,
                    Text = "No matching files",
                    Hint = "Try a shorter search or clear the filters",
                    ActionText = "Clear filters",
                }
                """,
                Pane(
                    new EmptyState
                    {
                        Icon = IconKind.Search,
                        Text = "No matching files",
                        Hint = "Try a shorter search or clear the filters",
                        ActionText = "Clear filters",
                    }
                )
            )
        );
        stack.Add(
            Section(
                "Illustrative, for a whole page",
                """
                new EmptyState
                {
                    Kind = EmptyStateKind.Illustrative,
                    Icon = IconKind.FolderOpen,
                    Text = "Open a folder to start",
                    ActionText = "Open folder",
                }
                """,
                Pane(
                    new EmptyState
                    {
                        Kind = EmptyStateKind.Illustrative,
                        Icon = IconKind.FolderOpen,
                        Text = "Open a folder to start",
                        ActionText = "Open folder",
                    }
                )
            )
        );
        stack.Add(
            Section(
                "Text only",
                """
                new EmptyState { Text = "Nothing scheduled" }
                """,
                Pane(new EmptyState { Text = "Nothing scheduled" })
            )
        );
        return stack;
    }

    private static Control BuildMarquee()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var speeds = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        (string Label, float Speed)[] speedSet = [("Slow (20 px/s)", 20f), ("Default (40 px/s)", 40f), ("Fast (90 px/s)", 90f)];
        foreach (var (label, speed) in speedSet)
        {
            speeds.Add(
                new Label
                {
                    Text = label,
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                }
            );
            speeds.Add(
                new Marquee
                {
                    Text = "Breaking — Win32UI ships 120+ pure Direct2D controls.    ",
                    PixelsPerSecond = speed,
                    Width = 520,
                    Height = 24,
                }
            );
        }
        stack.Add(
            Section(
                "Speeds",
                """
                foreach (var (label, speed) in speedSet)
                {
                    speeds.Add(new Label
                    {
                        Text = label,
                        TextColor = ThemeColor.Muted,
                        FontSizeKind = FontSize.Sm,
                    });
                    speeds.Add(new Marquee
                    {
                        Text = "Breaking — Win32UI ships 120+ pure Direct2D controls.    ",
                        PixelsPerSecond = speed,
                        Width = 520,
                        Height = 24,
                    });
                }
                """,
                speeds
            )
        );

        var widths = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        foreach (var w in new[] { 240, 360, 520 })
            widths.Add(
                new Marquee
                {
                    Text = "Zero-dependency, NativeAOT-compatible UI framework.    ",
                    PixelsPerSecond = 40,
                    Width = w,
                    Height = 24,
                }
            );
        stack.Add(
            Section(
                "Widths",
                """
                foreach (var w in new[] { 240, 360, 520 })
                    widths.Add(new Marquee
                    {
                        Text = "Zero-dependency, NativeAOT-compatible UI framework.    ",
                        PixelsPerSecond = 40,
                        Width = w,
                        Height = 24,
                    });
                """,
                widths
            )
        );

        stack.Add(
            Section(
                "Pause on hover",
                """
                new Marquee
                {
                    Text = "Hover to pause — the strip freezes in place and resumes from the same offset.    ",
                    PixelsPerSecond = 40,
                    PauseOnHover = true,
                    Width = 520,
                    Height = 24,
                }
                """,
                new Marquee
                {
                    Text = "Hover to pause — the strip freezes in place and resumes from the same offset.    ",
                    PixelsPerSecond = 40,
                    PauseOnHover = true,
                    Width = 520,
                    Height = 24,
                }
            )
        );

        stack.Add(
            Section(
                "Custom content",
                """
                // Any control scrolls in place of Text — Content wins when both are set. Rendered as a
                // non-child visual node, so clicks land on the Marquee, never the scrolling content.
                var composite = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
                composite.Add(new Badge { Text = "LIVE", Variant = Badge.BadgeVariant.Destructive });
                composite.Add(new Icon { Kind = IconKind.Radio, IconSize = 16 });
                composite.Add(new Label
                {
                    Text = "Build #4821 deploying to production — 3 checks passing.",
                    FontWeight = 500,
                });
                new Marquee { Content = composite, PixelsPerSecond = 40, Width = 520, Height = 30 }
                """,
                BuildMarqueeContent()
            )
        );

        stack.Add(
            Section(
                "In context — status ticker",
                """
                var region = RegionPanel("Live feed", SurfaceLevel.Surface2, 540);
                region.Add(new Marquee
                {
                    Text =
                        "Deploy succeeded • 4 jobs queued • Cache warmed • "
                        + "All systems nominal.    ",
                    PixelsPerSecond = 50,
                    Width = 500,
                    Height = 24,
                });
                """,
                BuildMarqueeRegion()
            )
        );

        return stack;
    }

    private static Control BuildMarqueeContent()
    {
        var composite = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        composite.Add(new Badge { Text = "LIVE", Variant = Badge.BadgeVariant.Destructive });
        composite.Add(new Icon { Kind = IconKind.Radio, IconSize = 16 });
        composite.Add(new Label { Text = "Build #4821 deploying to production — 3 checks passing.", FontWeight = 500 });
        return new Marquee
        {
            Content = composite,
            PixelsPerSecond = 40,
            Width = 520,
            Height = 30,
        };
    }

    private static Control BuildMarqueeRegion()
    {
        var region = RegionPanel("Live feed", SurfaceLevel.Surface2, 540);
        region.Add(
            new Marquee
            {
                Text = "Deploy succeeded • 4 jobs queued • Cache warmed • All systems nominal.    ",
                PixelsPerSecond = 50,
                Width = 500,
                Height = 24,
            }
        );
        return region;
    }
}
