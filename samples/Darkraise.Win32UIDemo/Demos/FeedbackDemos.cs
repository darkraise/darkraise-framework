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
            () => Page("Toast", "Transient corner notification — auto-dismisses after a delay.", BuildToast())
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
    }

    private static Control BuildAlert()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var variants = new LPC.Stack { Gap = LPC.StackGap.Sm };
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
                var body = new LPC.Stack { Gap = LPC.StackGap.Sm };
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

        return stack;
    }

    private static Control BuildAlertCard()
    {
        var card = new Card { Width = 540 };
        var body = new LPC.Stack { Gap = LPC.StackGap.Sm };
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var variants = new LPC.Stack { Gap = LPC.StackGap.Sm };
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

        var dismissibles = new LPC.Stack { Gap = LPC.StackGap.Sm };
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

        return stack;
    }

    private static Control BuildToast()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var triggers = new List<Control>();
        foreach (var (label, variant) in Variants)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
            var captured = variant;
            btn.Click += () => Toast.Show($"{label} notification.", captured);
            triggers.Add(btn);
        }
        stack.Add(
            Section(
                "Variants",
                """
                foreach (var (label, variant) in variants)
                {
                    var btn = new Button { Text = label, Variant = ButtonVariant.Outline };
                    btn.Click += () => Toast.Show($"{label} notification.", variant);
                    triggers.Add(btn);
                }
                """,
                WrapRow([.. triggers])
            )
        );

        var durations = new List<Control>();
        (string Label, double Seconds)[] timings = [("Quick (1s)", 1), ("Default (3s)", 3), ("Long (6s)", 6)];
        foreach (var (label, seconds) in timings)
        {
            var btn = new Button { Text = label, Variant = ButtonVariant.Secondary };
            var captured = seconds;
            var captionLabel = label;
            btn.Click += () => Toast.Show($"{captionLabel} toast.", SemanticVariant.Info, TimeSpan.FromSeconds(captured));
            durations.Add(btn);
        }
        stack.Add(
            Section(
                "Duration",
                """
                foreach (var (label, seconds) in timings)
                {
                    var btn = new Button { Text = label, Variant = ButtonVariant.Secondary };
                    btn.Click += () => Toast.Show(
                        $"{label} toast.",
                        SemanticVariant.Info,
                        TimeSpan.FromSeconds(seconds));
                    durations.Add(btn);
                }
                """,
                WrapRow([.. durations])
            )
        );

        return stack;
    }

    private static Control BuildHighlight()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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

        var results = new LPC.Stack { Gap = LPC.StackGap.Xs };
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

    private static Control BuildMarquee()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var speeds = new LPC.Stack { Gap = LPC.StackGap.Sm };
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

        var widths = new LPC.Stack { Gap = LPC.StackGap.Sm };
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
