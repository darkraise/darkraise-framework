namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ContainerDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Card",
            IconKind.Square,
            () => Page("Card", "Raised surface container with border + shadow.", BuildCard())
        );
        yield return new Entry(
            "Collapsible",
            IconKind.ChevronDown,
            () =>
                Page(
                    "Collapsible",
                    "Header click to expand a single pane. Hover a header: the highlight band stays full-bleed "
                        + "edge-to-edge and rounds at RadiusSm, while the label and chevron inset SpacingSm off the row's edges.",
                    BuildCollapsible()
                )
        );
        yield return new Entry(
            "Accordion",
            IconKind.ChevronsDownUp,
            () =>
                Page(
                    "Accordion",
                    "Multiple Collapsibles — single vs multi expansion, standalone and nested in a Card. Same "
                        + "hover-band recipe as Collapsible: full-bleed rounded fill, inset label/chevron.",
                    BuildAccordionDemo()
                )
        );
        yield return new Entry("Steps", IconKind.ListOrdered, () => Page("Steps", "Numbered progress indicator.", BuildSteps()));
        yield return new Entry(
            "Resizable",
            IconKind.MoveHorizontal,
            () =>
                Page(
                    "Resizable",
                    "Drag a divider to resize the panes. Grip handle, multi-pane splits, and per-pane min sizes.",
                    BuildResizable()
                )
        );
        yield return new Entry(
            "Carousel",
            IconKind.Images,
            () => Page("Carousel", "Single-slide show with prev / next controls.", BuildCarousel())
        );
        yield return new Entry(
            "Divider",
            IconKind.Minus,
            () => Page("Divider", "Horizontal and vertical separators.", BuildDivider())
        );
        yield return new Entry(
            "Panel",
            IconKind.Box,
            () => Page("Panel", "Generic container — surfaces, borders, corner radius, padding, and a Layout slot.", BuildPanel())
        );
        yield return new Entry(
            "ScrollViewer",
            IconKind.ScrollText,
            () => Page("ScrollViewer", "Clips and scrolls overflowing content within a fixed viewport.", BuildScrollViewer())
        );
    }

    // ─── Card ────────────────────────────────────────────────────────────────

    private static Control BuildCard()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Basic",
                """
                var card = new Card { Width = 320 };
                card.Add(new Label
                {
                    Text = "Card Title",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(new Label
                {
                    Text = "Padded surface with border + shadow.",
                    Wrap = true,
                    Width = 280,
                });
                """,
                BasicCard()
            )
        );
        stack.Add(
            Section(
                "With header + footer",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Notifications",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(new Label
                {
                    Text = "Choose how you want to be notified.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });
                card.Add(new Divider());
                card.Add(new CheckBox { Text = "Email", IsChecked = true });
                card.Add(new CheckBox { Text = "Push" });
                card.Add(new Divider());
                card.Add(new Label
                {
                    Text = "Updated just now.",
                    TextColor = ThemeColor.Muted,
                });
                """,
                HeaderFooterCard()
            )
        );
        stack.Add(
            Section(
                "With actions",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Delete project",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(new Label
                {
                    Text = "Once deleted, this cannot be undone.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });
                var actions = new LPC.Inline
                {
                    Gap = LPC.StackGap.Sm,
                    Justify = StackJustify.End,
                };
                actions.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
                actions.Add(new Button
                {
                    Text = "Delete",
                    Variant = ButtonVariant.Destructive,
                });
                card.Add(actions);
                """,
                ActionsCard()
            )
        );

        var widths = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        widths.Add(SizedCard(220, "Narrow", "Width = 220."));
        widths.Add(SizedCard(320, "Medium", "Width = 320."));
        stack.Add(
            Section(
                "Widths",
                """
                var card = new Card { Width = width };
                card.Add(new Label { Text = title, FontWeight = 600 });
                card.Add(new Label { Text = body, Wrap = true, Width = width - 40 });
                """,
                widths
            )
        );

        stack.Add(
            Section(
                "Stat in context",
                """
                var card = new Card { Width = 280 };
                card.Add(new Stat
                {
                    Label = "Active users",
                    Value = "12,431",
                    Trend = "+8.2%",
                    TrendIsPositive = true,
                });
                card.Add(new ProgressBar { Value = 72, Width = 240 });
                """,
                StatCard()
            )
        );

        var variantsRow1 = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        variantsRow1.Add(VariantCard(SemanticVariant.Default, "Default"));
        variantsRow1.Add(VariantCard(SemanticVariant.Accent, "Accent"));
        variantsRow1.Add(VariantCard(SemanticVariant.Success, "Success"));
        variantsRow1.Add(VariantCard(SemanticVariant.Info, "Info"));
        var variantsRow2 = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        variantsRow2.Add(VariantCard(SemanticVariant.Warning, "Warning"));
        variantsRow2.Add(VariantCard(SemanticVariant.Destructive, "Destructive"));
        variantsRow2.Add(CustomCard("Custom · Teal", AccentColor.GetBaseColor(AccentPreset.Teal)));
        variantsRow2.Add(CustomCard("Custom · #E11D9B", new Color(0xE1, 0x1D, 0x9B)));
        var variants = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        variants.Add(variantsRow1);
        variants.Add(variantsRow2);
        stack.Add(
            Section(
                "Border variants",
                """
                // Semantic variants recolour the border to the matching token set.
                new Card { BorderVariant = SemanticVariant.Success };

                // Custom: any colour — one of the 18 theme accent swatches…
                new Card
                {
                    CustomBorderColor = AccentColor.GetBaseColor(AccentPreset.Teal),
                    BorderVariant = SemanticVariant.Custom,
                };
                // …or an arbitrary colour.
                new Card { CustomBorderColor = new Color(0xE1, 0x1D, 0x9B), BorderVariant = SemanticVariant.Custom };
                """,
                variants
            )
        );
        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var card = new Card { Width = 320 };
                card.Add(
                    new Label
                    {
                        Text = "Card Title",
                        FontSizeKind = FontSize.Lg,
                        FontWeight = 700,
                    }
                );
                card.Add(
                    new Label
                    {
                        Text = "Padded surface with border + shadow.",
                        Wrap = true,
                        Width = 280,
                    }
                );
                return card;
            })
        );
        stack.Add(
            Section(
                "Settings card — CardHead and SettingRow",
                """
                var card = new Card { Width = 520 };
                card.Add(new CardHead { Icon = IconKind.Bell, Title = "Notifications" });
                card.Add(new SettingRow { Title = "Desktop notifications", Description = "Show banners in the corner.", Content = new ToggleSwitch() });
                """,
                BuildSettingsCard()
            )
        );
        return stack;
    }

    private static Control BuildSettingsCard()
    {
        var card = new Card { Width = 520 };
        card.Add(new CardHead { Icon = IconKind.Bell, Title = "Notifications" });
        card.Add(
            new SettingRow
            {
                Title = "Desktop notifications",
                Description = "Show banners in the corner.",
                Content = new ToggleSwitch(),
            }
        );
        return card;
    }

    private static Card VariantCard(SemanticVariant variant, string label)
    {
        var card = new Card { Width = 168, BorderVariant = variant };
        card.Add(new Label { Text = label, FontWeight = 600 });
        return card;
    }

    private static Card CustomCard(string label, Color color)
    {
        var card = new Card
        {
            Width = 168,
            CustomBorderColor = color,
            BorderVariant = SemanticVariant.Custom,
        };
        card.Add(new Label { Text = label, FontWeight = 600 });
        return card;
    }

    private static Card BasicCard()
    {
        var card = new Card { Width = 320 };
        card.Add(
            new Label
            {
                Text = "Card Title",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(
            new Label
            {
                Text = "Padded surface with border + shadow.",
                Wrap = true,
                Width = 280,
            }
        );
        return card;
    }

    private static Card SizedCard(int width, string title, string body)
    {
        var card = new Card { Width = width };
        card.Add(new Label { Text = title, FontWeight = 600 });
        card.Add(
            new Label
            {
                Text = body,
                Wrap = true,
                Width = width - 40,
            }
        );
        return card;
    }

    private static Card HeaderFooterCard()
    {
        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Notifications",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(
            new Label
            {
                Text = "Choose how you want to be notified.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 320,
            }
        );
        card.Add(new Divider());
        card.Add(new CheckBox { Text = "Email", IsChecked = true });
        card.Add(new CheckBox { Text = "Push" });
        card.Add(new Divider());
        card.Add(new Label { Text = "Updated just now.", TextColor = ThemeColor.Muted });
        return card;
    }

    private static Card ActionsCard()
    {
        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Delete project",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(
            new Label
            {
                Text = "Once deleted, this cannot be undone.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 320,
            }
        );
        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        actions.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
        actions.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
        card.Add(actions);
        return card;
    }

    private static Card StatCard()
    {
        var card = new Card { Width = 280 };
        card.Add(
            new Stat
            {
                Label = "Active users",
                Value = "12,431",
                Trend = "+8.2%",
                TrendIsPositive = true,
            }
        );
        card.Add(new ProgressBar { Value = 72, Width = 240 });
        return card;
    }

    // ─── Collapsible ──────────────────────────────────────────────────────────

    private static Control BuildCollapsible()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Open (default)",
                """
                new Collapsible
                {
                    Title = "Click to collapse",
                    Content = new Label
                    {
                        Text = "Visible content. Click the header to slide it closed.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    Height = 100,
                    IsOpen = true,
                }
                """,
                new Collapsible
                {
                    Title = "Click to collapse",
                    Content = new Label
                    {
                        Text = "Visible content. Click the header to slide it closed.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    Height = 100,
                    IsOpen = true,
                }
            )
        );

        stack.Add(
            Section(
                "Closed",
                """
                new Collapsible
                {
                    Title = "Click to expand",
                    Content = new Label
                    {
                        Text = "Hidden until the header is clicked.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    Height = 100,
                    IsOpen = false,
                }
                """,
                new Collapsible
                {
                    Title = "Click to expand",
                    Content = new Label
                    {
                        Text = "Hidden until the header is clicked.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    Height = 100,
                    IsOpen = false,
                }
            )
        );

        stack.Add(
            Section(
                "Rich content",
                """
                var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 480 };
                body.Add(new Label
                {
                    Text = "A pane can host any control tree:",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                });
                body.Add(new Field
                {
                    Label = "Display name",
                    Input = new TextBox { Placeholder = "Ada Lovelace", Width = 320 },
                });
                var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
                row.Add(new Badge { Text = "Owner" });
                row.Add(new Badge { Text = "Editor", Variant = Badge.BadgeVariant.Secondary });
                body.Add(row);
                new Collapsible
                {
                    Title = "Profile details",
                    Content = body,
                    Width = 520,
                    Height = 160,
                    IsOpen = true,
                };
                """,
                RichCollapsible()
            )
        );
        stack.Add(
            Section(
                "Leading chevron — the sidebar-section look",
                """
                new Collapsible
                {
                    Title = "EXPLORER",
                    ChevronPlacement = ChevronPlacement.Leading,
                    HeaderSize = CollapsibleHeaderSize.Compact,
                    Content = new Label { Text = "The chevron leads the row.", Wrap = true, Width = 480 },
                    Width = 520,
                    IsOpen = true,
                }
                """,
                new Collapsible
                {
                    Title = "EXPLORER",
                    ChevronPlacement = ChevronPlacement.Leading,
                    HeaderSize = CollapsibleHeaderSize.Compact,
                    Content = new Label
                    {
                        Text = "The chevron leads the row.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    IsOpen = true,
                }
            )
        );

        stack.Add(
            Section(
                "Caps header and summary",
                """
                new Collapsible
                {
                    Title = "Layers",
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                    HeaderSummary = "3 layers · Sky",
                    Content = new Label { Text = "Open the pane and the summary goes away.", Wrap = true, Width = 480 },
                    Width = 520,
                    IsOpen = false,
                }
                // A control instead of text, shown only while collapsed:
                new Collapsible
                {
                    Title = "Color",
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                    HeaderSummaryContent = new Kbd { Text = "#3B82F6", Size = Kbd.KbdSize.Sm },
                    Content = new Label { Text = "The swatch row would live here.", Wrap = true, Width = 480 },
                    Width = 520,
                    IsOpen = false,
                }
                """,
                new Collapsible
                {
                    Title = "Layers",
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                    HeaderSummary = "3 layers · Sky",
                    Content = new Label
                    {
                        Text = "Open the pane and the summary goes away.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    IsOpen = false,
                },
                new Collapsible
                {
                    Title = "Color",
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                    HeaderSummaryContent = new Kbd { Text = "#3B82F6", Size = Kbd.KbdSize.Sm },
                    Content = new Label
                    {
                        Text = "The swatch row would live here.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    IsOpen = false,
                },
                new Collapsible
                {
                    Title = "Properties",
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                    HeaderSummary = "Curves · Adjustment",
                    Content = new Label
                    {
                        Text = "Open: caps title, no summary.",
                        Wrap = true,
                        Width = 480,
                    },
                    Width = 520,
                    IsOpen = true,
                }
            )
        );
        return stack;
    }

    private static Collapsible RichCollapsible()
    {
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 480 };
        body.Add(
            new Label
            {
                Text = "A pane can host any control tree:",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 460,
            }
        );
        body.Add(
            new Field
            {
                Label = "Display name",
                Input = new TextBox { Placeholder = "Ada Lovelace", Width = 320 },
            }
        );
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
        row.Add(new Badge { Text = "Owner" });
        row.Add(new Badge { Text = "Editor", Variant = Badge.BadgeVariant.Secondary });
        body.Add(row);
        return new Collapsible
        {
            Title = "Profile details",
            Content = body,
            Width = 520,
            Height = 160,
            IsOpen = true,
        };
    }

    // ─── Accordion ────────────────────────────────────────────────────────────

    private static Control BuildAccordionDemo()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Single expansion — opening a pane closes the others",
                """
                var a = new Accordion { SingleExpansion = true, Width = 540 };
                a.AddPane(
                    "General",
                    new Label { Text = "App-wide preferences.", Wrap = true, Width = 480 },
                    startOpen: true
                );
                a.AddPane(
                    "Notifications",
                    new Label { Text = "Email and push toggles.", Wrap = true, Width = 480 }
                );
                a.AddPane(
                    "Security",
                    new Label { Text = "Two-factor auth.", Wrap = true, Width = 480 }
                );
                """,
                BuildAccordion()
            )
        );
        stack.Add(
            Section(
                "Multi expansion — multiple panes open at once",
                """
                var a = new Accordion { SingleExpansion = false, Width = 540 };
                a.AddPane(
                    "Shipping",
                    new Label { Text = "Free over $50.", Wrap = true, Width = 480 },
                    startOpen: true
                );
                a.AddPane(
                    "Returns",
                    new Label { Text = "30-day window.", Wrap = true, Width = 480 },
                    startOpen: true
                );
                a.AddPane(
                    "Warranty",
                    new Label { Text = "One year limited.", Wrap = true, Width = 480 }
                );
                """,
                BuildMultiAccordion()
            )
        );
        stack.Add(
            Section(
                "Nested in a Card — an FAQ panel",
                """
                var card = new Card { Width = 540 };
                card.Add(new Label
                {
                    Text = "Frequently asked",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                var a = new Accordion { SingleExpansion = true };
                a.AddPane(
                    "What is Darkraise.Win32UI?",
                    new Label { Text = "A pure Win32/Direct2D UI framework.", Wrap = true },
                    startOpen: true
                );
                a.AddPane(
                    "Is it NativeAOT compatible?",
                    new Label { Text = "Yes — trim- and AOT-friendly.", Wrap = true }
                );
                a.AddPane(
                    "Can I theme it?",
                    new Label
                    {
                        Text = "Light and dark plus accent and radius axes.",
                        Wrap = true,
                    }
                );
                card.Add(a);
                """,
                BuildCardAccordion()
            )
        );
        stack.Add(
            Section(
                "Filling pane — collapse it and it slides down to its header",
                """
                var a = new Accordion { SingleExpansion = false, Width = 540, Height = 260 };
                a.AddPane("Open editors", new Label { Text = "Two files." }, startOpen: true);
                a.AddPane("Folder", new Label { Text = "Takes the rest of the height." }, startOpen: true, fill: true);
                """,
                BuildFillingAccordion()
            )
        );
        return stack;
    }

    private static Control BuildFillingAccordion()
    {
        var a = new Accordion
        {
            SingleExpansion = false,
            Width = 540,
            Height = 260,
        };
        a.AddPane("Open editors", new Label { Text = "Two files." }, startOpen: true);
        a.AddPane("Folder", new Label { Text = "Takes the rest of the height." }, startOpen: true, fill: true);
        return a;
    }

    private static Accordion BuildAccordion()
    {
        var a = new Accordion { SingleExpansion = true, Width = 540 };
        a.AddPane(
            "General",
            new Label
            {
                Text = "App-wide preferences.",
                Wrap = true,
                Width = 480,
            },
            startOpen: true
        );
        a.AddPane(
            "Notifications",
            new Label
            {
                Text = "Email and push toggles.",
                Wrap = true,
                Width = 480,
            }
        );
        a.AddPane(
            "Security",
            new Label
            {
                Text = "Two-factor auth.",
                Wrap = true,
                Width = 480,
            }
        );
        return a;
    }

    private static Accordion BuildMultiAccordion()
    {
        var a = new Accordion { SingleExpansion = false, Width = 540 };
        a.AddPane(
            "Shipping",
            new Label
            {
                Text = "Free over $50.",
                Wrap = true,
                Width = 480,
            },
            startOpen: true
        );
        a.AddPane(
            "Returns",
            new Label
            {
                Text = "30-day window.",
                Wrap = true,
                Width = 480,
            },
            startOpen: true
        );
        a.AddPane(
            "Warranty",
            new Label
            {
                Text = "One year limited.",
                Wrap = true,
                Width = 480,
            }
        );
        return a;
    }

    private static Card BuildCardAccordion()
    {
        var card = new Card { Width = 540 };
        card.Add(
            new Label
            {
                Text = "Frequently asked",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );

        var a = new Accordion { SingleExpansion = true };
        a.AddPane(
            "What is Darkraise.Win32UI?",
            new Label
            {
                Text = "A pure Win32/Direct2D UI framework with zero third-party dependencies.",
                Wrap = true,
                Width = 460,
            },
            startOpen: true
        );
        a.AddPane(
            "Is it NativeAOT compatible?",
            new Label
            {
                Text = "Yes — the framework is trim- and AOT-friendly out of the box.",
                Wrap = true,
                Width = 460,
            }
        );
        a.AddPane(
            "Can I theme it?",
            new Label
            {
                Text = "Light and dark modes plus accent, radius, and background-style axes.",
                Wrap = true,
                Width = 460,
            }
        );
        card.Add(a);
        return card;
    }

    // ─── Steps ────────────────────────────────────────────────────────────────

    private static Control BuildSteps()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        string[] labels = ["Account", "Profile", "Plan", "Done"];

        stack.Add(
            Section(
                "First step",
                """
                string[] labels = ["Account", "Profile", "Plan", "Done"];
                new Steps { Labels = labels, CurrentStep = 0, Width = 540, Height = 60 }
                """,
                new Steps
                {
                    Labels = labels,
                    CurrentStep = 0,
                    Width = 540,
                    Height = 60,
                }
            )
        );
        stack.Add(
            Section(
                "In progress",
                """
                new Steps { Labels = labels, CurrentStep = 1, Width = 540, Height = 60 }
                """,
                new Steps
                {
                    Labels = labels,
                    CurrentStep = 1,
                    Width = 540,
                    Height = 60,
                }
            )
        );
        stack.Add(
            Section(
                "Almost done",
                """
                new Steps { Labels = labels, CurrentStep = 2, Width = 540, Height = 60 }
                """,
                new Steps
                {
                    Labels = labels,
                    CurrentStep = 2,
                    Width = 540,
                    Height = 60,
                }
            )
        );
        stack.Add(
            Section(
                "Completed",
                """
                new Steps { Labels = labels, CurrentStep = 4, Width = 540, Height = 60 }
                """,
                new Steps
                {
                    Labels = labels,
                    CurrentStep = 4,
                    Width = 540,
                    Height = 60,
                }
            )
        );

        stack.Add(
            Section(
                "Widths",
                """
                new Steps
                {
                    Labels = ["One", "Two", "Three"],
                    CurrentStep = 1,
                    Width = 360,
                    Height = 60,
                }
                new Steps
                {
                    Labels = ["One", "Two", "Three"],
                    CurrentStep = 1,
                    Width = 600,
                    Height = 60,
                }
                """,
                new Steps
                {
                    Labels = ["One", "Two", "Three"],
                    CurrentStep = 1,
                    Width = 360,
                    Height = 60,
                },
                new Steps
                {
                    Labels = ["One", "Two", "Three"],
                    CurrentStep = 1,
                    Width = 600,
                    Height = 60,
                }
            )
        );

        stack.Add(
            Section(
                "In context — checkout wizard",
                """
                var card = new Card { Width = 600 };
                card.Add(new Label
                {
                    Text = "Checkout",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 700,
                });
                card.Add(new Steps
                {
                    Labels = ["Cart", "Shipping", "Payment", "Review"],
                    CurrentStep = 2,
                    Width = 560,
                    Height = 60,
                });
                var actions = new LPC.Inline
                {
                    Gap = LPC.StackGap.Sm,
                    Justify = StackJustify.End,
                };
                actions.Add(new Button { Text = "Back", Variant = ButtonVariant.Outline });
                actions.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
                card.Add(actions);
                """,
                StepsCard()
            )
        );
        return stack;
    }

    private static Card StepsCard()
    {
        var card = new Card { Width = 600 };
        card.Add(
            new Label
            {
                Text = "Checkout",
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(
            new Steps
            {
                Labels = ["Cart", "Shipping", "Payment", "Review"],
                CurrentStep = 2,
                Width = 560,
                Height = 60,
            }
        );
        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        actions.Add(new Button { Text = "Back", Variant = ButtonVariant.Outline });
        actions.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
        card.Add(actions);
        return card;
    }

    // ─── Resizable ────────────────────────────────────────────────────────────

    private static Control BuildResizable()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            new Label
            {
                Text =
                    "Hover a divider to tint the hairline and grip dots toward the accent color — a hint, "
                    + "not the full color. Press and drag and they snap to the full, solid accent instead, "
                    + "so the drag state always reads visibly stronger than a mere hover.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 520,
            }
        );

        stack.Add(
            Section(
                "Horizontal split (50 / 50)",
                """
                new Resizable
                {
                    Left = SplitPane("Left", SurfaceLevel.Surface1),
                    Right = SplitPane("Right", SurfaceLevel.Surface2),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.5f,
                }
                """,
                new Resizable
                {
                    Left = SplitPane("Left", SurfaceLevel.Surface1),
                    Right = SplitPane("Right", SurfaceLevel.Surface2),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.5f,
                }
            )
        );

        stack.Add(
            Section(
                "Horizontal split (30 / 70)",
                """
                new Resizable
                {
                    Left = SplitPane("Sidebar", SurfaceLevel.Surface2),
                    Right = SplitPane("Content", SurfaceLevel.Surface1),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.3f,
                }
                """,
                new Resizable
                {
                    Left = SplitPane("Sidebar", SurfaceLevel.Surface2),
                    Right = SplitPane("Content", SurfaceLevel.Surface1),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.3f,
                }
            )
        );

        stack.Add(
            Section(
                "Preferred left width — 160 DIP, at most 30% (wide, then narrow)",
                """
                new Resizable
                {
                    Left = SplitPane("Sidebar", SurfaceLevel.Surface2),
                    Right = SplitPane("Content", SurfaceLevel.Surface1),
                    Width = 560, // 360 for the narrow one: 30% of it is under 160
                    Height = 120,
                    LeftPreferredWidth = 160, // held across resizes until a drag moves the divider
                    LeftPreferredMaxFraction = 0.3f,
                }
                """,
                BuildPreferredWidthSplits()
            )
        );

        stack.Add(
            Section(
                "Vertical split (40 / 60)",
                """
                new Resizable
                {
                    Orientation = Orientation.Vertical,
                    Left = SplitPane("Top", SurfaceLevel.Surface1),
                    Right = SplitPane("Bottom", SurfaceLevel.Surface2),
                    Width = 360,
                    Height = 220,
                    LeftFraction = 0.4f,
                }
                """,
                new Resizable
                {
                    Orientation = Orientation.Vertical,
                    Left = SplitPane("Top", SurfaceLevel.Surface1),
                    Right = SplitPane("Bottom", SurfaceLevel.Surface2),
                    Width = 360,
                    Height = 220,
                    LeftFraction = 0.4f,
                }
            )
        );

        stack.Add(
            Section(
                "Three panes",
                """
                var r = new Resizable { Width = 520, Height = 120 };
                r.AddPanel(SplitPane("A", SurfaceLevel.Surface1), size: 30);
                r.AddPanel(SplitPane("B", SurfaceLevel.Surface2), size: 40);
                r.AddPanel(SplitPane("C", SurfaceLevel.Surface1), size: 30);
                """,
                BuildThreePane()
            )
        );

        stack.Add(
            Section(
                "Min-size constraint (left ≥ 25%)",
                """
                var r = new Resizable { Width = 520, Height = 120 };
                r.AddPanel(SplitPane("Min 25%", SurfaceLevel.Surface2), size: 50, minSize: 25);
                r.AddPanel(SplitPane("Content", SurfaceLevel.Surface1), size: 50);
                """,
                BuildMinSizePane()
            )
        );

        stack.Add(
            Section(
                "Gap handle — panes as islands, the band tints on hover and drag",
                """
                new Resizable
                {
                    HandleStyle = ResizeHandleStyle.Gap,
                    HandleSize = 6,
                    Left = SplitPane("Left", SurfaceLevel.Surface1),
                    Right = SplitPane("Right", SurfaceLevel.Surface1),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.4f,
                }
                """,
                new Resizable
                {
                    HandleStyle = ResizeHandleStyle.Gap,
                    HandleSize = 6,
                    Left = SplitPane("Left", SurfaceLevel.Surface1),
                    Right = SplitPane("Right", SurfaceLevel.Surface1),
                    Width = 520,
                    Height = 120,
                    LeftFraction = 0.4f,
                }
            )
        );

        return stack;
    }

    private static Resizable BuildThreePane()
    {
        var r = new Resizable { Width = 520, Height = 120 };
        r.AddPanel(SplitPane("A", SurfaceLevel.Surface1), size: 30);
        r.AddPanel(SplitPane("B", SurfaceLevel.Surface2), size: 40);
        r.AddPanel(SplitPane("C", SurfaceLevel.Surface1), size: 30);
        return r;
    }

    private static Control BuildPreferredWidthSplits()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        foreach (int width in (int[])[560, 360])
            stack.Add(
                new Resizable
                {
                    Left = SplitPane("Sidebar", SurfaceLevel.Surface2),
                    Right = SplitPane($"Content (split {width} px wide)", SurfaceLevel.Surface1),
                    Width = width,
                    Height = 120,
                    LeftPreferredWidth = 160,
                    LeftPreferredMaxFraction = 0.3f,
                }
            );
        return stack;
    }

    private static Resizable BuildMinSizePane()
    {
        var r = new Resizable { Width = 520, Height = 120 };
        r.AddPanel(SplitPane("Min 25%", SurfaceLevel.Surface2), size: 50, minSize: 25);
        r.AddPanel(SplitPane("Content", SurfaceLevel.Surface1), size: 50);
        return r;
    }

    private static Panel SplitPane(string text, SurfaceLevel surface)
    {
        var p = new Panel
        {
            Surface = surface,
            Padding = new Padding(12),
            Layout = new StackLayout(Orientation.Vertical, 0),
        };
        p.Add(new Label { Text = text, TextColor = ThemeColor.Muted });
        return p;
    }

    // ─── Carousel ─────────────────────────────────────────────────────────────

    private static Control BuildCarousel()
    {
        var page = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var c = new Carousel { Width = 520, Height = 180 };
        c.Add(CarouselSlide("Slide 1", SurfaceLevel.Surface2));
        c.Add(CarouselSlide("Slide 2", SurfaceLevel.Surface1));
        c.Add(CarouselSlide("Slide 3", SurfaceLevel.Surface3));
        c.ActiveIndex = 0;

        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm };
        controls.Add(prev);
        controls.Add(next);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        stack.Add(c);
        stack.Add(controls);
        page.Add(
            Section(
                // The carousel's own rounded border already frames the strip, so the SpacingMd gap
                // above AND below the dot row reads directly against that edge — no extra wrapper needed.
                "Single-slide show — page with the buttons or dot indicators",
                """
                // Edge chevron buttons are built in (ShowArrows, default true).
                var c = new Carousel { Width = 520, Height = 180 };
                c.Add(CarouselSlide("Slide 1", SurfaceLevel.Surface2));
                c.Add(CarouselSlide("Slide 2", SurfaceLevel.Surface1));
                c.Add(CarouselSlide("Slide 3", SurfaceLevel.Surface3));
                c.ActiveIndex = 0;

                var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline };
                var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
                prev.Click += () => c.Prev();
                next.Click += () => c.Next();
                """,
                stack
            )
        );

        page.Add(Section("Loop disabled — Next/Prev clamp at the ends", NoLoopSnippet, BuildNoLoopCarousel()));

        page.Add(
            Section(
                "Active dot grows in place",
                DotGrowSnippet,
                new Label
                {
                    // The grow is a fixed 90ms micro fade (ThemeTokens.MotionMicroMs) — independent of
                    // TransitionDuration below — so a slower slide gives the eye time to catch the
                    // dot's own transition without also slowing the grow itself.
                    Text =
                        "Slide transition is slowed to 900ms here; the dot's own circle→pill grow always "
                        + "takes a fixed 90ms, so click Next/Prev a few times and watch the dots, not the slide.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                    Width = 520,
                },
                BuildDotGrowCarousel()
            )
        );

        page.Add(
            Section(
                "Dot placement — Below (default) vs Overlay over media",
                DotPlacementSnippet,
                new Label
                {
                    Text =
                        "Below reserves a band beneath the viewport and paints the dots on the control's background. "
                        + "Overlay lets the slides fill the whole box and paints the dots inside the viewport over the "
                        + "media, behind the same scrim the arrows use, so contrast stays owned.",
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                    Width = 520,
                },
                BuildPlacementComparison()
            )
        );

        return page;
    }

    private const string DotPlacementSnippet = """
        // Default is Below. Overlay lets the media fill the whole box and paints the dots inside the
        // viewport over a shared media scrim (the arrows' recipe), so contrast is owned, not left to the media.
        var overlay = new Carousel { Width = 240, Height = 160, DotPlacement = DotPlacement.Overlay };
        overlay.Add(new Panel { BackgroundColor = AccentColor.GetBaseColor(AccentPreset.Teal) });
        overlay.Add(new Panel { BackgroundColor = AccentColor.GetBaseColor(AccentPreset.Violet) });
        overlay.Add(new Panel { BackgroundColor = AccentColor.GetBaseColor(AccentPreset.Rose) });
        """;

    private static Control BuildPlacementComparison()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Lg, Align = StackAlign.Start };
        row.Add(PlacementCarousel("Below (default)", DotPlacement.Below));
        row.Add(PlacementCarousel("Overlay", DotPlacement.Overlay));
        return row;
    }

    private static Control PlacementCarousel(string title, DotPlacement placement)
    {
        var c = new Carousel
        {
            Width = 240,
            Height = 160,
            DotPlacement = placement,
        };
        c.Add(MediaSlide(AccentColor.GetBaseColor(AccentPreset.Teal)));
        c.Add(MediaSlide(AccentColor.GetBaseColor(AccentPreset.Violet)));
        c.Add(MediaSlide(AccentColor.GetBaseColor(AccentPreset.Rose)));
        c.ActiveIndex = 0;

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Start };
        stack.Add(
            new Label
            {
                Text = title,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(c);
        return stack;
    }

    // A saturated fill stands in for image media, so the overlay dots have real content to sit over.
    private static Panel MediaSlide(Color color) => new() { BackgroundColor = color };

    private const string DotGrowSnippet = """
        // The active dot's circle widens into the pill (and the outgoing pill narrows back to a
        // circle) over the same 90ms micro fade that already cross-fades its colour — never a pill
        // sliding between dots. TransitionDuration only paces the slide; the dot grow is fixed.
        var c = new Carousel { Width = 520, Height = 180, TransitionDuration = TimeSpan.FromMilliseconds(900) };
        """;

    private static Control BuildDotGrowCarousel()
    {
        var c = new Carousel
        {
            Width = 520,
            Height = 180,
            TransitionDuration = System.TimeSpan.FromMilliseconds(900),
        };
        c.Add(CarouselSlide("Slide 1", SurfaceLevel.Surface2));
        c.Add(CarouselSlide("Slide 2", SurfaceLevel.Surface1));
        c.Add(CarouselSlide("Slide 3", SurfaceLevel.Surface3));
        c.ActiveIndex = 0;
        return c;
    }

    private const string NoLoopSnippet = """
        var c = new Carousel { Width = 520, Height = 180, Loop = false };
        // ... add slides ...

        var prev = new Button { Text = "Prev", Variant = ButtonVariant.Outline, Enabled = false };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();

        // Reflect the clamped range on the buttons.
        c.ActiveIndexChanged += i =>
        {
            prev.Enabled = i > 0;
            next.Enabled = i < c.Children.Count - 1;
        };
        """;

    private static Control BuildNoLoopCarousel()
    {
        var c = new Carousel
        {
            Width = 520,
            Height = 180,
            Loop = false,
        };
        c.Add(CarouselSlide("First", SurfaceLevel.Surface2));
        c.Add(CarouselSlide("Middle", SurfaceLevel.Surface1));
        c.Add(CarouselSlide("Last", SurfaceLevel.Surface3));
        c.ActiveIndex = 0;

        var prev = new Button
        {
            Text = "Prev",
            Variant = ButtonVariant.Outline,
            Enabled = false,
        };
        var next = new Button { Text = "Next", Variant = ButtonVariant.Outline };
        prev.Click += () => c.Prev();
        next.Click += () => c.Next();

        c.ActiveIndexChanged += i =>
        {
            prev.Enabled = i > 0;
            next.Enabled = i < c.Children.Count - 1;
        };

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm };
        controls.Add(prev);
        controls.Add(next);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        stack.Add(c);
        stack.Add(controls);
        return stack;
    }

    private static Panel CarouselSlide(string text, SurfaceLevel surface)
    {
        var p = new Panel
        {
            Surface = surface,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 6),
        };
        p.Add(
            new Label
            {
                Text = text,
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        p.Add(new Label { Text = "Carousel slide content.", TextColor = ThemeColor.Muted });
        return p;
    }

    // ─── Divider ──────────────────────────────────────────────────────────────

    private static Control BuildDivider()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var horiz = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 360 };
        horiz.Add(new Label { Text = "Above the divider" });
        horiz.Add(new Divider());
        horiz.Add(new Label { Text = "Below the divider" });
        stack.Add(
            Section(
                "Horizontal",
                """
                var horiz = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 360 };
                horiz.Add(new Label { Text = "Above the divider" });
                horiz.Add(new Divider());
                horiz.Add(new Label { Text = "Below the divider" });
                """,
                horiz
            )
        );

        var vert = new LPC.Inline
        {
            Gap = LPC.StackGap.Md,
            Align = StackAlign.Center,
            Height = 32,
        };
        vert.Add(new Label { Text = "Left" });
        vert.Add(
            new Divider
            {
                Orientation = Orientation.Vertical,
                Width = 1,
                Height = 24,
            }
        );
        vert.Add(new Label { Text = "Middle" });
        vert.Add(
            new Divider
            {
                Orientation = Orientation.Vertical,
                Width = 1,
                Height = 24,
            }
        );
        vert.Add(new Label { Text = "Right" });
        stack.Add(
            Section(
                "Vertical — between inline items",
                """
                var vert = new LPC.Inline
                {
                    Gap = LPC.StackGap.Md,
                    Align = StackAlign.Center,
                    Height = 32,
                };
                vert.Add(new Label { Text = "Left" });
                vert.Add(new Divider
                {
                    Orientation = Orientation.Vertical,
                    Width = 1,
                    Height = 24,
                });
                vert.Add(new Label { Text = "Middle" });
                vert.Add(new Divider
                {
                    Orientation = Orientation.Vertical,
                    Width = 1,
                    Height = 24,
                });
                vert.Add(new Label { Text = "Right" });
                """,
                vert
            )
        );

        return stack;
    }

    // ─── Panel ────────────────────────────────────────────────────────────────

    private static Control BuildPanel()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Surface levels",
                """
                var p = new Panel
                {
                    Surface = SurfaceLevel.Surface2,
                    ShowBorder = true,
                    CornerRadius = 8,
                    Padding = new Padding(16),
                    Layout = new StackLayout(Orientation.Vertical, 4),
                    Width = 320,
                };
                p.Add(new Label { Text = "Surface2", FontWeight = 600 });
                p.Add(new Label { Text = "Surface = Surface2.", TextColor = ThemeColor.Muted });
                """,
                SurfacePanel("Raised", SurfaceLevel.Raised),
                SurfacePanel("Sunken", SurfaceLevel.Sunken),
                SurfacePanel("Surface1", SurfaceLevel.Surface1),
                SurfacePanel("Surface2", SurfaceLevel.Surface2),
                SurfacePanel("Surface3", SurfaceLevel.Surface3)
            )
        );

        stack.Add(
            Section(
                "Border",
                """
                new Panel
                {
                    Surface = SurfaceLevel.Surface1,
                    ShowBorder = true,
                    CornerRadius = 8,
                    Padding = new Padding(14),
                    Layout = new StackLayout(Orientation.Vertical, 0),
                    Width = 320,
                }
                """,
                BorderedPanel("ShowBorder = true", true),
                BorderedPanel("No border (default)", false)
            )
        );

        stack.Add(
            Section(
                "Corner radius",
                """
                new Panel
                {
                    Surface = SurfaceLevel.Surface2,
                    ShowBorder = true,
                    CornerRadius = 20,
                    Padding = new Padding(14),
                    Layout = new StackLayout(Orientation.Vertical, 0),
                    Width = 320,
                }
                """,
                RadiusPanel("CornerRadius = 0", 0),
                RadiusPanel("CornerRadius = 8", 8),
                RadiusPanel("CornerRadius = 20", 20)
            )
        );

        stack.Add(
            Section(
                "Padding",
                """
                new Panel
                {
                    Surface = SurfaceLevel.Surface1,
                    ShowBorder = true,
                    CornerRadius = 8,
                    Padding = new Padding(16),
                    Layout = new StackLayout(Orientation.Vertical, 0),
                    Width = 320,
                }
                """,
                PaddingPanel("Padding = 4", 4),
                PaddingPanel("Padding = 16", 16),
                PaddingPanel("Padding = 32", 32)
            )
        );

        stack.Add(
            Section(
                "Layout slot — horizontal StackLayout",
                """
                var p = new Panel
                {
                    Surface = SurfaceLevel.Surface1,
                    ShowBorder = true,
                    CornerRadius = 8,
                    Padding = new Padding(12),
                    Layout = new StackLayout(Orientation.Horizontal, 8),
                    Width = 360,
                };
                p.Add(new Button { Text = "One", Variant = ButtonVariant.Outline });
                p.Add(new Button { Text = "Two", Variant = ButtonVariant.Outline });
                p.Add(new Button { Text = "Three", Variant = ButtonVariant.Outline });
                """,
                LayoutPanel()
            )
        );
        return stack;
    }

    private static Panel SurfacePanel(string label, SurfaceLevel surface)
    {
        var p = new Panel
        {
            Surface = surface,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(16),
            Layout = new StackLayout(Orientation.Vertical, 4),
            Width = 320,
        };
        p.Add(new Label { Text = label, FontWeight = 600 });
        p.Add(new Label { Text = $"Surface = {surface}.", TextColor = ThemeColor.Muted });
        return p;
    }

    private static Panel BorderedPanel(string label, bool border)
    {
        var p = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = border,
            CornerRadius = 8,
            Padding = new Padding(14),
            Layout = new StackLayout(Orientation.Vertical, 0),
            Width = 320,
        };
        p.Add(new Label { Text = label });
        return p;
    }

    private static Panel RadiusPanel(string label, int radius)
    {
        var p = new Panel
        {
            Surface = SurfaceLevel.Surface2,
            ShowBorder = true,
            CornerRadius = radius,
            Padding = new Padding(14),
            Layout = new StackLayout(Orientation.Vertical, 0),
            Width = 320,
        };
        p.Add(new Label { Text = label });
        return p;
    }

    private static Panel PaddingPanel(string label, int pad)
    {
        var p = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(pad),
            Layout = new StackLayout(Orientation.Vertical, 0),
            Width = 320,
        };
        p.Add(new Label { Text = label });
        return p;
    }

    private static Panel LayoutPanel()
    {
        var p = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(12),
            Layout = new StackLayout(Orientation.Horizontal, 8),
            Width = 360,
        };
        p.Add(new Button { Text = "One", Variant = ButtonVariant.Outline });
        p.Add(new Button { Text = "Two", Variant = ButtonVariant.Outline });
        p.Add(new Button { Text = "Three", Variant = ButtonVariant.Outline });
        return p;
    }

    // ─── ScrollViewer ─────────────────────────────────────────────────────────

    private static Control BuildScrollViewer()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Long vertical content (fixed 200px height)",
                """
                var inner = new Panel
                {
                    Padding = new Padding(0),
                    Layout = new StackLayout(Orientation.Vertical, 8),
                    Width = 480,
                };
                for (int i = 0; i < 30; i++)
                    inner.Add(new Label { Text = $"Line {i + 1}" });
                var sv = new ScrollViewer { Width = 520, Height = 200 };
                sv.Add(inner);
                """,
                LongScroller()
            )
        );
        stack.Add(
            Section(
                "Scroll inside a Card",
                """
                var card = new Card { Width = 420, Height = 220 };
                var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 360 };
                for (int i = 1; i <= 20; i++)
                    inner.Add(new Label
                    {
                        Text = $"{i}. Scrollable row inside a fixed-height Card.",
                        Wrap = true,
                        Width = 340,
                    });
                var sv = new ScrollViewer();
                sv.Add(inner);
                card.Add(sv);
                """,
                CardScroller()
            )
        );
        stack.Add(
            Section(
                "Overflow modes — Hidden / Vertical / Horizontal / Both",
                """
                // ScrollOverflow picks which axes scroll (content is always clipped to the viewport):
                var sv = new ScrollViewer { Overflow = ScrollOverflow.Both };
                sv.Add(content); // content is larger than the viewport on both axes
                // Hidden = clip with no scrollbars; Vertical/Horizontal = one axis; Both = both.
                """,
                WrapRow(
                    OverflowModeDemo("Hidden", ScrollOverflow.Hidden),
                    OverflowModeDemo("Vertical", ScrollOverflow.Vertical),
                    OverflowModeDemo("Horizontal", ScrollOverflow.Horizontal),
                    OverflowModeDemo("Both", ScrollOverflow.Both)
                )
            )
        );
        stack.Add(
            Section(
                "Horizontal scroll — a wide row of cards",
                """
                var row = new LPC.Inline { Gap = LPC.StackGap.Md };
                for (int i = 1; i <= 8; i++)
                    row.Add(new Card { Width = 160, Height = 100 });
                var sv = new ScrollViewer { Overflow = ScrollOverflow.Horizontal, Width = 520, Height = 130 };
                sv.Add(row);
                """,
                WideRowScroller()
            )
        );
        return stack;
    }

    private static Control OverflowBlock()
    {
        // A block larger than the mini-viewport on BOTH axes so every overflow mode is visible.
        var block = new Panel
        {
            Width = 360,
            Surface = SurfaceLevel.Surface2,
            ShowBorder = true,
            CornerRadius = 6,
            Padding = new Padding(12),
            Layout = new StackLayout(Orientation.Vertical, 6),
        };
        block.Add(new Label { Text = "360-wide content", FontWeight = 700 });
        for (int i = 1; i <= 8; i++)
            block.Add(
                new Label
                {
                    Text = $"Row {i}: scroll to read the end of this wide line →",
                    Wrap = false,
                    Width = 330,
                }
            );
        return block;
    }

    private static Control OverflowModeDemo(string title, ScrollOverflow mode)
    {
        var card = new Card
        {
            Width = 220,
            Height = 130,
            Padding = new Padding(0),
        };
        var sv = new ScrollViewer { Overflow = mode };
        sv.Add(OverflowBlock());
        card.Add(sv);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(
            new Label
            {
                Text = title,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(card);
        return stack;
    }

    private static ScrollViewer WideRowScroller()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md };
        for (int i = 1; i <= 8; i++)
        {
            var card = new Card
            {
                Width = 160,
                Height = 100,
                Padding = new Padding(12),
            };
            card.Add(new Label { Text = $"Card {i}", FontWeight = 600 });
            row.Add(card);
        }
        var sv = new ScrollViewer
        {
            Overflow = ScrollOverflow.Horizontal,
            Width = 520,
            Height = 130,
        };
        sv.Add(row);
        return sv;
    }

    private static ScrollViewer LongScroller()
    {
        var inner = new Panel
        {
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Vertical, 8),
            Width = 480,
        };
        for (int i = 0; i < 30; i++)
            inner.Add(new Label { Text = $"Line {i + 1}" });
        var sv = new ScrollViewer { Width = 520, Height = 200 };
        sv.Add(inner);
        return sv;
    }

    private static Card CardScroller()
    {
        var card = new Card { Width = 420, Height = 220 };
        var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Width = 360 };
        for (int i = 1; i <= 20; i++)
            inner.Add(
                new Label
                {
                    Text = $"{i}. Scrollable row inside a fixed-height Card.",
                    Wrap = true,
                    Width = 340,
                }
            );
        var sv = new ScrollViewer();
        sv.Add(inner);
        card.Add(sv);
        return card;
    }
}
