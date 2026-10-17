namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class LayoutPrimitiveDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Box",
            IconKind.Box,
            () => Page("Box", "Padded surface block with spacing, surface, radius, and border knobs.", BuildBox())
        );
        yield return new Entry(
            "Stack",
            IconKind.Layers,
            () => Page("Stack", "Vertical layout primitive with gap, align, and justify.", BuildStack())
        );
        yield return new Entry(
            "Inline",
            IconKind.AlignHorizontalDistributeCenter,
            () => Page("Inline", "Horizontal counterpart of Stack with gap, align, and justify.", BuildInline())
        );
        yield return new Entry(
            "Center",
            IconKind.AlignCenter,
            () => Page("Center", "Centres a single child inside a fixed host.", BuildCenter())
        );
        yield return new Entry(
            "Grid",
            IconKind.LayoutGrid,
            () => Page("Grid", "Equal-column grid with configurable columns and gap.", BuildGrid())
        );
        yield return new Entry(
            "Spacer",
            IconKind.Minus,
            () => Page("Spacer", "Fixed-size blank gap inserted into a Stack or Inline to split groups.", BuildSpacer())
        );
        yield return new Entry(
            "Label",
            IconKind.Type,
            () =>
                Page(
                    "Label",
                    "Static text primitive: font-size kind, weight, theme colour, wrapping, and horizontal alignment.",
                    BuildLabel()
                )
        );
        yield return new Entry(
            "Margins & padding",
            IconKind.SquareDashed,
            () =>
                Page(
                    "Margins & padding",
                    "Child margins in every layout, and a content-sized control's own padding and border in its measure.",
                    BuildMarginsAndPadding()
                )
        );
    }

    private static Control BuildLabel()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Font size (FontSizeKind)",
                """
                new Label { Text = "Small — FontSize.Sm", FontSizeKind = FontSize.Sm }
                new Label { Text = "Medium — FontSize.Md", FontSizeKind = FontSize.Md }
                new Label { Text = "Large — FontSize.Lg", FontSizeKind = FontSize.Lg }
                new Label { Text = "Extra large — FontSize.Xl", FontSizeKind = FontSize.Xl }
                """,
                new Label { Text = "Small — FontSize.Sm", FontSizeKind = FontSize.Sm },
                new Label { Text = "Medium — FontSize.Md", FontSizeKind = FontSize.Md },
                new Label { Text = "Large — FontSize.Lg", FontSizeKind = FontSize.Lg },
                new Label { Text = "Extra large — FontSize.Xl", FontSizeKind = FontSize.Xl }
            )
        );

        stack.Add(
            Section(
                "Font weight",
                """
                new Label { Text = "Regular — 400", FontWeight = 400 }
                new Label { Text = "Medium — 500", FontWeight = 500 }
                new Label { Text = "Semibold — 600", FontWeight = 600 }
                new Label { Text = "Bold — 700", FontWeight = 700 }
                """,
                new Label { Text = "Regular — 400", FontWeight = 400 },
                new Label { Text = "Medium — 500", FontWeight = 500 },
                new Label { Text = "Semibold — 600", FontWeight = 600 },
                new Label { Text = "Bold — 700", FontWeight = 700 }
            )
        );

        stack.Add(
            Section(
                "Theme colour (TextColor)",
                """
                new Label { Text = "Default", TextColor = ThemeColor.Default }
                new Label { Text = "Primary", TextColor = ThemeColor.Primary, FontWeight = 600 }
                new Label { Text = "Muted", TextColor = ThemeColor.Muted }
                new Label { Text = "Subtle", TextColor = ThemeColor.Subtle }
                new Label { Text = "Destructive", TextColor = ThemeColor.Destructive }
                new Label { Text = "Success", TextColor = ThemeColor.Success }
                new Label { Text = "Warning", TextColor = ThemeColor.Warning }
                """,
                new Label { Text = "Default", TextColor = ThemeColor.Default },
                new Label
                {
                    Text = "Primary",
                    TextColor = ThemeColor.Primary,
                    FontWeight = 600,
                },
                new Label { Text = "Muted", TextColor = ThemeColor.Muted },
                new Label { Text = "Subtle", TextColor = ThemeColor.Subtle },
                new Label { Text = "Destructive", TextColor = ThemeColor.Destructive },
                new Label { Text = "Success", TextColor = ThemeColor.Success },
                new Label { Text = "Warning", TextColor = ThemeColor.Warning }
            )
        );

        stack.Add(
            Section(
                "Wrapping",
                """
                new Label
                {
                    Text = "Wrap = true lets a label flow across multiple lines once it reaches its width.",
                    Wrap = true,
                    Width = 460,
                    TextColor = ThemeColor.Muted,
                }
                """,
                new Label
                {
                    Text =
                        "Wrap = true lets a label flow across multiple lines once it reaches its width. This paragraph keeps going to demonstrate the soft-wrap behaviour over several lines of body copy, while a non-wrapping label stays on a single line.",
                    Wrap = true,
                    Width = 460,
                    TextColor = ThemeColor.Muted,
                }
            )
        );

        stack.Add(
            Section(
                "Horizontal alignment (HAlign)",
                """
                var host = new Panel
                {
                    Surface = SurfaceLevel.Surface1,
                    ShowBorder = true,
                    Padding = new Padding(8),
                    Width = 360,
                };
                host.Add(new Label { Text = "HAlign = 1 (center)", HAlign = 1, Width = 340 }); // 0 left / 1 center / 2 right
                """,
                AlignedLabel("HAlign = 0 (left)", 0),
                AlignedLabel("HAlign = 1 (center)", 1),
                AlignedLabel("HAlign = 2 (right)", 2)
            )
        );

        stack.Add(
            Section(
                "Vertical alignment (VAlign)",
                """
                var host = new Panel
                {
                    Surface = SurfaceLevel.Surface1,
                    ShowBorder = true,
                    Padding = new Padding(8),
                    Width = 200,
                    Height = 80,
                };
                host.Add(new Label { Text = "VAlign = 1 (center)", VAlign = 1, Width = 184, Height = 64 }); // 0 top / 1 center / 2 bottom
                // AdornedInput sets this automatically on a Label prefix/suffix (VCenter() below is the
                // equivalent builder call) so a text affix lands on the same line as the field's text.
                View.Label("VCenter()").VCenter()
                """,
                VAlignedLabel("VAlign = 0 (top)", 0),
                VAlignedLabel("VAlign = 1 (center)", 1),
                VAlignedLabel("VAlign = 2 (bottom)", 2),
                VCenterBuilderLabel()
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 320 };
                var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
                col.Add(new Label { Text = "Monthly revenue", TextColor = ThemeColor.Muted, FontSizeKind = FontSize.Sm });
                col.Add(new Label { Text = "$48,290", FontSizeKind = FontSize.Xl, FontWeight = 700 });
                col.Add(new Label { Text = "+12.5% from last month", TextColor = ThemeColor.Success, FontSizeKind = FontSize.Sm });
                card.Add(col);
                """,
                BuildLabelContext()
            )
        );

        return stack;
    }

    private static Control AlignedLabel(string text, int hAlign)
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
            Width = 360,
        };
        host.Add(
            new Label
            {
                Text = text,
                HAlign = hAlign,
                Width = 340,
            }
        );
        return host;
    }

    private static Control VAlignedLabel(string text, int vAlign)
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
            Width = 200,
            Height = 80,
        };
        host.Add(
            new Label
            {
                Text = text,
                VAlign = vAlign,
                Width = 184,
                Height = 64,
            }
        );
        return host;
    }

    private static Control VCenterBuilderLabel()
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Padding = new Padding(8),
            Width = 200,
            Height = 80,
        };
        host.Add(View.Label("VCenter()").VCenter().Width(184).Height(64));
        return host;
    }

    private static Control BuildLabelContext()
    {
        var card = new Card { Width = 320 };
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(
            new Label
            {
                Text = "Monthly revenue",
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Sm,
            }
        );
        col.Add(
            new Label
            {
                Text = "$48,290",
                FontSizeKind = FontSize.Xl,
                FontWeight = 700,
            }
        );
        col.Add(
            new Label
            {
                Text = "+12.5% from last month",
                TextColor = ThemeColor.Success,
                FontSizeKind = FontSize.Sm,
            }
        );
        card.Add(col);
        return card;
    }

    private static LPC.Box Swatch(string text, LPC.Box.BoxSurfaceVariant variant = LPC.Box.BoxSurfaceVariant.Card, int width = 0)
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Sm,
            Variant = variant,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
        };
        if (width > 0)
            box.Width = width;
        box.Add(new Label { Text = text });
        return box;
    }

    private static LPC.Box Tile(string text, int height = 56)
    {
        // Centre the label with horizontal-only padding so a short fixed height never clips it:
        // Box.Spacing.Sm (8px uniform) would leave a 28px tile only ~12px of content box for a
        // ~20px label, top-aligned, so the bottom was cut off.
        var box = new LPC.Box
        {
            Variant = LPC.Box.BoxSurfaceVariant.Muted,
            Rounded = LPC.Box.BoxRounded.Md,
            Height = height,
            Padding = new Padding(8, 0),
            Layout = new StackLayout(Orientation.Vertical) { Justify = StackJustify.Center, Align = StackAlign.Center },
        };
        box.Add(new Label { Text = text, TextColor = ThemeColor.Muted });
        return box;
    }

    private static Control BuildBox()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Padding (BoxPadding)",
                """
                var box = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Md, // None / Sm / Md / Lg / Xl / Density
                    Variant = LPC.Box.BoxSurfaceVariant.Muted,
                    Rounded = LPC.Box.BoxRounded.Md,
                    Bordered = true,
                    Width = 130,
                };
                box.Add(new Label { Text = "Md" });
                """,
                WrapRow(
                    LabelledBox("None", LPC.Box.BoxPadding.None),
                    LabelledBox("Sm", LPC.Box.BoxPadding.Sm),
                    LabelledBox("Md", LPC.Box.BoxPadding.Md),
                    LabelledBox("Lg", LPC.Box.BoxPadding.Lg),
                    LabelledBox("Xl", LPC.Box.BoxPadding.Xl),
                    LabelledBox("Density", LPC.Box.BoxPadding.Density)
                )
            )
        );

        stack.Add(
            Section(
                "Surface variant (BoxSurfaceVariant)",
                """
                var box = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Md,
                    Variant = LPC.Box.BoxSurfaceVariant.Card, // None / Muted / Card / Accent
                    Rounded = LPC.Box.BoxRounded.Md,
                    Bordered = true,
                    Width = 140,
                };
                box.Add(new Label { Text = "Card" });
                """,
                WrapRow(
                    SurfaceBox("None", LPC.Box.BoxSurfaceVariant.None),
                    SurfaceBox("Muted", LPC.Box.BoxSurfaceVariant.Muted),
                    SurfaceBox("Card", LPC.Box.BoxSurfaceVariant.Card),
                    SurfaceBox("Accent", LPC.Box.BoxSurfaceVariant.Accent)
                )
            )
        );

        stack.Add(
            Section(
                "Rounded (BoxRounded)",
                """
                var box = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Md,
                    Variant = LPC.Box.BoxSurfaceVariant.Card,
                    Rounded = LPC.Box.BoxRounded.Md, // None / Sm / Md / Lg / Full
                    Bordered = true,
                    Width = 120,
                    Height = 72,
                };
                box.Add(new Label { Text = "Md" });
                """,
                WrapRow(
                    RoundedBox("None", LPC.Box.BoxRounded.None),
                    RoundedBox("Sm", LPC.Box.BoxRounded.Sm),
                    RoundedBox("Md", LPC.Box.BoxRounded.Md),
                    RoundedBox("Lg", LPC.Box.BoxRounded.Lg),
                    RoundedBox("Full", LPC.Box.BoxRounded.Full)
                )
            )
        );

        stack.Add(
            Section(
                "Bordered",
                """
                var box = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Md,
                    Variant = LPC.Box.BoxSurfaceVariant.Muted,
                    Rounded = LPC.Box.BoxRounded.Md,
                    Bordered = true, // or false
                    Width = 180,
                };
                box.Add(new Label { Text = "Bordered = true" });
                """,
                WrapRow(BorderedBox("Bordered = false", false), BorderedBox("Bordered = true", true))
            )
        );

        stack.Add(
            Section(
                "Widths",
                """
                var box = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Md,
                    Variant = LPC.Box.BoxSurfaceVariant.Card,
                    Rounded = LPC.Box.BoxRounded.Md,
                    Bordered = true,
                    Width = 320, // 200 / 320 / 440
                };
                box.Add(new Label { Text = "Width = 320" });
                """,
                Width200(),
                Width320(),
                Width440()
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new LPC.Box
                {
                    Spacing = LPC.Box.BoxPadding.Lg,
                    Variant = LPC.Box.BoxSurfaceVariant.Card,
                    Rounded = LPC.Box.BoxRounded.Lg,
                    Bordered = true,
                    Width = 360,
                };
                var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                inner.Add(new Label { Text = "Account", FontSizeKind = FontSize.Lg, FontWeight = 600 });
                inner.Add(new Label { Text = "Manage your profile and preferences.", TextColor = ThemeColor.Muted, Wrap = true });
                inner.Add(new Divider());
                inner.Add(new Button { Text = "Edit profile", Variant = ButtonVariant.Primary });
                card.Add(inner);
                """,
                BuildBoxContext()
            )
        );

        stack.Add(
            Section(
                "Border variant (BorderVariant)",
                """
                // Recolours the border (distinct from Variant, which sets the surface).
                // A coloured border shows even without Bordered.
                new LPC.Box { BorderVariant = SemanticVariant.Success, ... };

                // Custom: one of the 18 theme accent swatches, or any colour.
                new LPC.Box { BorderVariant = SemanticVariant.Custom, CustomBorderColor = AccentColor.GetBaseColor(AccentPreset.Teal), ... };
                new LPC.Box { BorderVariant = SemanticVariant.Custom, CustomBorderColor = new Color(0xE1, 0x1D, 0x9B), ... };
                """,
                WrapRow(
                    BorderVariantBox("Default", SemanticVariant.Default, null),
                    BorderVariantBox("Accent", SemanticVariant.Accent, null),
                    BorderVariantBox("Success", SemanticVariant.Success, null),
                    BorderVariantBox("Info", SemanticVariant.Info, null),
                    BorderVariantBox("Warning", SemanticVariant.Warning, null),
                    BorderVariantBox("Destructive", SemanticVariant.Destructive, null),
                    BorderVariantBox("Custom · Teal", SemanticVariant.Custom, AccentColor.GetBaseColor(AccentPreset.Teal)),
                    BorderVariantBox("Custom · #E11D9B", SemanticVariant.Custom, new Color(0xE1, 0x1D, 0x9B))
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => NewBorderShowcaseBox()));

        return stack;
    }

    private static LPC.Box NewBorderShowcaseBox()
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 180,
        };
        box.Add(new Label { Text = "Border options" });
        return box;
    }

    private static Control BorderVariantBox(string label, SemanticVariant variant, Color? custom)
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Rounded = LPC.Box.BoxRounded.Md,
            Width = 150,
            BorderVariant = variant,
        };
        if (custom is { } c)
            box.CustomBorderColor = c;
        box.Add(new Label { Text = label });
        return box;
    }

    private static Control LabelledBox(string label, LPC.Box.BoxPadding padding)
    {
        var box = new LPC.Box
        {
            Spacing = padding,
            Variant = LPC.Box.BoxSurfaceVariant.Muted,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 130,
        };
        box.Add(new Label { Text = label });
        return box;
    }

    private static Control SurfaceBox(string label, LPC.Box.BoxSurfaceVariant variant)
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = variant,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 140,
        };
        box.Add(new Label { Text = label });
        return box;
    }

    private static Control RoundedBox(string label, LPC.Box.BoxRounded rounded)
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = rounded,
            Bordered = true,
            Width = 120,
            Height = 72,
        };
        box.Add(new Label { Text = label });
        return box;
    }

    private static Control BorderedBox(string label, bool bordered)
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Muted,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = bordered,
            Width = 180,
        };
        box.Add(new Label { Text = label });
        return box;
    }

    private static Control Width200()
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 200,
        };
        box.Add(new Label { Text = "Width = 200" });
        return box;
    }

    private static Control Width320()
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 320,
        };
        box.Add(new Label { Text = "Width = 320" });
        return box;
    }

    private static Control Width440()
    {
        var box = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Md,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Md,
            Bordered = true,
            Width = 440,
        };
        box.Add(new Label { Text = "Width = 440" });
        return box;
    }

    private static Control BuildBoxContext()
    {
        var card = new LPC.Box
        {
            Spacing = LPC.Box.BoxPadding.Lg,
            Variant = LPC.Box.BoxSurfaceVariant.Card,
            Rounded = LPC.Box.BoxRounded.Lg,
            Bordered = true,
            Width = 360,
        };
        var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        inner.Add(
            new Label
            {
                Text = "Account",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        inner.Add(
            new Label
            {
                Text = "Manage your profile and preferences.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        inner.Add(new Divider());
        inner.Add(new Button { Text = "Edit profile", Variant = ButtonVariant.Primary });
        card.Add(inner);
        return card;
    }

    private static Control BuildStack()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Gap (StackGap)",
                """
                var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md }; // None / Xs / Sm / Md / Lg / Xl / Density
                stack.Add(Tile("A", 28));
                stack.Add(Tile("B", 28));
                stack.Add(Tile("C", 28));
                """,
                WrapRow(
                    GapStack("None", LPC.StackGap.None),
                    GapStack("Xs", LPC.StackGap.Xs),
                    GapStack("Sm", LPC.StackGap.Sm),
                    GapStack("Md", LPC.StackGap.Md),
                    GapStack("Lg", LPC.StackGap.Lg),
                    GapStack("Xl", LPC.StackGap.Xl),
                    GapStack("Density", LPC.StackGap.Density)
                )
            )
        );

        stack.Add(
            Section(
                "Align (cross-axis)",
                """
                var stack = new LPC.StackPanel
                {
                    Gap = LPC.StackGap.Sm,
                    Align = StackAlign.Center, // Start / Center / End / Stretch
                };
                stack.Add(new Button { Text = "Short", Variant = ButtonVariant.Outline });
                stack.Add(new Button { Text = "A longer label", Variant = ButtonVariant.Outline });
                """,
                WrapRow(
                    AlignStack("Start", StackAlign.Start),
                    AlignStack("Center", StackAlign.Center),
                    AlignStack("End", StackAlign.End),
                    AlignStack("Stretch", StackAlign.Stretch)
                )
            )
        );

        stack.Add(
            Section(
                "Justify (main-axis)",
                """
                var stack = new LPC.StackPanel
                {
                    Gap = LPC.StackGap.Sm,
                    Justify = StackJustify.Between, // Start / Center / End / Between / Around
                    Align = StackAlign.Stretch,
                    Height = 160,
                };
                stack.Add(Tile("One", 28));
                stack.Add(Tile("Two", 28));
                """,
                WrapRow(
                    JustifyStack("Start", StackJustify.Start),
                    JustifyStack("Center", StackJustify.Center),
                    JustifyStack("End", StackJustify.End),
                    JustifyStack("Between", StackJustify.Between),
                    JustifyStack("Around", StackJustify.Around)
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 320 };
                var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
                form.Add(new Label { Text = "Sign in", FontSizeKind = FontSize.Lg, FontWeight = 600 });
                form.Add(new TextBox { Placeholder = "Email" });
                form.Add(new TextBox { Placeholder = "Password" });
                form.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
                card.Add(form);
                """,
                BuildStackContext()
            )
        );

        return stack;
    }

    private static Control GapStack(string label, LPC.StackGap gap)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Width = 150 };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var inner = new LPC.StackPanel { Gap = gap };
        inner.Add(Tile("A", 28));
        inner.Add(Tile("B", 28));
        inner.Add(Tile("C", 28));
        col.Add(inner);
        return col;
    }

    private static Control AlignStack(string label, StackAlign align)
    {
        var region = RegionPanel(label, SurfaceLevel.Surface1, 180);
        var inner = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = align };
        inner.Add(new Button { Text = "Short", Variant = ButtonVariant.Outline });
        inner.Add(new Button { Text = "A longer label", Variant = ButtonVariant.Outline });
        region.Add(inner);
        return region;
    }

    private static Control JustifyStack(string label, StackJustify justify)
    {
        var region = RegionPanel(label, SurfaceLevel.Surface1, 160);
        region.Height = 200;
        var inner = new LPC.StackPanel
        {
            Gap = LPC.StackGap.Sm,
            Justify = justify,
            Align = StackAlign.Stretch,
            Height = 160,
        };
        inner.Add(Tile("One", 28));
        inner.Add(Tile("Two", 28));
        region.Add(inner);
        return region;
    }

    private static Control BuildStackContext()
    {
        var card = new Card { Width = 320 };
        var form = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        form.Add(
            new Label
            {
                Text = "Sign in",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        form.Add(new TextBox { Placeholder = "Email" });
        form.Add(new TextBox { Placeholder = "Password" });
        form.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
        card.Add(form);
        return card;
    }

    private static Control BuildInline()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Gap (StackGap)",
                """
                var inline = new LPC.Inline { Gap = LPC.StackGap.Md }; // None / Xs / Sm / Md / Lg / Xl / Density
                inline.Add(new Badge { Text = "one", Variant = Badge.BadgeVariant.Secondary });
                inline.Add(new Badge { Text = "two", Variant = Badge.BadgeVariant.Secondary });
                inline.Add(new Badge { Text = "three", Variant = Badge.BadgeVariant.Secondary });
                """,
                GapInline("None", LPC.StackGap.None),
                GapInline("Xs", LPC.StackGap.Xs),
                GapInline("Sm", LPC.StackGap.Sm),
                GapInline("Md", LPC.StackGap.Md),
                GapInline("Lg", LPC.StackGap.Lg),
                GapInline("Xl", LPC.StackGap.Xl),
                GapInline("Density", LPC.StackGap.Density)
            )
        );

        stack.Add(
            Section(
                "Align (cross-axis)",
                """
                var inline = new LPC.Inline
                {
                    Gap = LPC.StackGap.Sm,
                    Align = StackAlign.Center, // Start / Center / End / Stretch
                };
                inline.Add(Tile("Tall", 56));
                inline.Add(Tile("Short", 28));
                inline.Add(Tile("Mid", 40));
                """,
                AlignInline("Start", StackAlign.Start),
                AlignInline("Center", StackAlign.Center),
                AlignInline("End", StackAlign.End),
                AlignInline("Stretch", StackAlign.Stretch)
            )
        );

        stack.Add(
            Section(
                "Justify (main-axis)",
                """
                var inline = new LPC.Inline
                {
                    Gap = LPC.StackGap.Sm,
                    Justify = StackJustify.Between, // Start / Center / End / Between / Around
                    Width = 396,
                };
                inline.Add(new Badge { Text = "alpha", Variant = Badge.BadgeVariant.Secondary });
                inline.Add(new Badge { Text = "beta", Variant = Badge.BadgeVariant.Secondary });
                inline.Add(new Badge { Text = "gamma", Variant = Badge.BadgeVariant.Secondary });
                """,
                JustifyInline("Start", StackJustify.Start),
                JustifyInline("Center", StackJustify.Center),
                JustifyInline("End", StackJustify.End),
                JustifyInline("Between", StackJustify.Between),
                JustifyInline("Around", StackJustify.Around)
            )
        );

        stack.Add(
            Section(
                "Wrap (not implemented — use WrapPanel)",
                """
                var inline = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 296 };
                for (int i = 1; i <= 12; i++)
                    inline.Add(new Badge { Text = $"tag-{i}", Variant = Badge.BadgeVariant.Outline });
                // Inline/Stack have no wrap support (Inline.Wrap is an [Obsolete] no-op) — the row
                // just overflows its width. Use LPC.WrapPanel for children that should flow to new lines.
                """,
                BuildInlineWrap()
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var bar = new LPC.Inline
                {
                    Gap = LPC.StackGap.Sm,
                    Justify = StackJustify.Between,
                    Width = 408,
                };
                bar.Add(new Label { Text = "Unsaved changes", TextColor = ThemeColor.Muted });
                var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
                actions.Add(new Button { Text = "Discard", Variant = ButtonVariant.Ghost });
                actions.Add(new Button { Text = "Save", Variant = ButtonVariant.Primary });
                bar.Add(actions);
                """,
                BuildInlineContext()
            )
        );

        return stack;
    }

    private static Control GapInline(string label, LPC.StackGap gap)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var inner = new LPC.Inline { Gap = gap };
        inner.Add(new Badge { Text = "one", Variant = Badge.BadgeVariant.Secondary });
        inner.Add(new Badge { Text = "two", Variant = Badge.BadgeVariant.Secondary });
        inner.Add(new Badge { Text = "three", Variant = Badge.BadgeVariant.Secondary });
        col.Add(inner);
        return col;
    }

    private static Control AlignInline(string label, StackAlign align)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var region = RegionPanel(string.Empty, SurfaceLevel.Surface1, 360);
        region.Height = 88;
        var inner = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = align };
        inner.Add(Tile("Tall", 56));
        inner.Add(Tile("Short", 28));
        inner.Add(Tile("Mid", 40));
        region.Add(inner);
        col.Add(region);
        return col;
    }

    private static Control JustifyInline(string label, StackJustify justify)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var region = RegionPanel(string.Empty, SurfaceLevel.Surface1, 420);
        var inner = new LPC.Inline
        {
            Gap = LPC.StackGap.Sm,
            Justify = justify,
            Width = 396,
        };
        inner.Add(new Badge { Text = "alpha", Variant = Badge.BadgeVariant.Secondary });
        inner.Add(new Badge { Text = "beta", Variant = Badge.BadgeVariant.Secondary });
        inner.Add(new Badge { Text = "gamma", Variant = Badge.BadgeVariant.Secondary });
        region.Add(inner);
        col.Add(region);
        return col;
    }

    private static Control BuildInlineWrap()
    {
        var region = RegionPanel(string.Empty, SurfaceLevel.Surface1, 320);
        var inner = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 296 };
        for (int i = 1; i <= 12; i++)
            inner.Add(new Badge { Text = $"tag-{i}", Variant = Badge.BadgeVariant.Outline });
        region.Add(inner);
        return region;
    }

    private static Control BuildInlineContext()
    {
        var card = new Card { Width = 440 };
        var bar = new LPC.Inline
        {
            Gap = LPC.StackGap.Sm,
            Justify = StackJustify.Between,
            Width = 408,
        };
        bar.Add(new Label { Text = "Unsaved changes", TextColor = ThemeColor.Muted });
        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm };
        actions.Add(new Button { Text = "Discard", Variant = ButtonVariant.Ghost });
        actions.Add(new Button { Text = "Save", Variant = ButtonVariant.Primary });
        bar.Add(actions);
        card.Add(bar);
        return card;
    }

    private static Control BuildCenter()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Default (vertical centering)",
                """
                var center = new LPC.Center { Width = 360, Height = 140 };
                center.Add(new Button { Text = "Centered" });
                """,
                CenterHost(c =>
                {
                    c.Add(new Button { Text = "Centered" });
                })
            )
        );

        stack.Add(
            Section(
                "Inline = true (horizontal)",
                """
                var center = new LPC.Center
                {
                    Inline = true,
                    Width = 360,
                    Height = 140,
                };
                center.Add(new Badge { Text = "Inline centered", Variant = Badge.BadgeVariant.Secondary });
                """,
                CenterHost(c =>
                {
                    c.Inline = true;
                    c.Add(new Badge { Text = "Inline centered", Variant = Badge.BadgeVariant.Secondary });
                })
            )
        );

        stack.Add(
            Section(
                "MinHeight (base Control.MinHeight)",
                """
                var center = new LPC.Center
                {
                    MinHeight = 200, // base Control.MinHeight — an actual pixel floor, 0 = unset
                    Width = 360,
                };
                center.Add(new Button { Text = "Content", Variant = ButtonVariant.Outline });
                """,
                MinHeightCenter("0 (unset)", 0),
                MinHeightCenter("200", 200)
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var center = new LPC.Center { Width = 420, Height = 200 };
                var empty = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
                empty.Add(new Icon { Kind = IconKind.Inbox, IconSize = 32 });
                empty.Add(new Label { Text = "No items yet", FontWeight = 600 });
                empty.Add(new Button { Text = "Add item", Variant = ButtonVariant.Primary });
                center.Add(empty);
                """,
                BuildCenterContext()
            )
        );

        return stack;
    }

    private static Control CenterHost(System.Action<LPC.Center> configure)
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Width = 360,
            Height = 140,
        };
        var center = new LPC.Center { Width = 360, Height = 140 };
        configure(center);
        host.Add(center);
        return host;
    }

    private static Control MinHeightCenter(string label, int minHeight)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var host = new Panel
        {
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Width = 360,
            Height = 120,
        };
        var center = new LPC.Center { MinHeight = minHeight, Width = 360 };
        center.Add(new Button { Text = "Content", Variant = ButtonVariant.Outline });
        host.Add(center);
        col.Add(host);
        return col;
    }

    private static Control BuildCenterContext()
    {
        var host = new Panel
        {
            Surface = SurfaceLevel.Sunken,
            ShowBorder = true,
            Width = 420,
            Height = 200,
        };
        var center = new LPC.Center { Width = 420, Height = 200 };
        var empty = new LPC.StackPanel { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        empty.Add(new Icon { Kind = IconKind.Inbox, IconSize = 32 });
        empty.Add(new Label { Text = "No items yet", FontWeight = 600 });
        empty.Add(new Button { Text = "Add item", Variant = ButtonVariant.Primary });
        center.Add(empty);
        host.Add(center);
        return host;
    }

    private static Control BuildGrid()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Columns (GridCols)",
                """
                var grid = new LPC.Grid
                {
                    Cols = LPC.Grid.GridCols.Cols3, // Cols1 / Cols2 / Cols3 / Cols4 / Cols6 / Cols12
                    Gap = LPC.Grid.GridGap.Sm,
                    Width = 480,
                };
                for (int i = 1; i <= 6; i++)
                    grid.Add(Tile($"{i}", 48));
                """,
                ColsGrid("Cols1", LPC.Grid.GridCols.Cols1, 4),
                ColsGrid("Cols2", LPC.Grid.GridCols.Cols2, 4),
                ColsGrid("Cols3", LPC.Grid.GridCols.Cols3, 6),
                ColsGrid("Cols4", LPC.Grid.GridCols.Cols4, 8),
                ColsGrid("Cols6", LPC.Grid.GridCols.Cols6, 6),
                ColsGrid("Cols12", LPC.Grid.GridCols.Cols12, 12)
            )
        );

        stack.Add(
            Section(
                "Gap (GridGap)",
                """
                var grid = new LPC.Grid
                {
                    Cols = LPC.Grid.GridCols.Cols3,
                    Gap = LPC.Grid.GridGap.Md, // None / Xs / Sm / Md / Lg / Xl
                    Width = 480,
                };
                for (int i = 1; i <= 6; i++)
                    grid.Add(Tile($"{i}", 48));
                """,
                GapGrid("None", LPC.Grid.GridGap.None),
                GapGrid("Xs", LPC.Grid.GridGap.Xs),
                GapGrid("Sm", LPC.Grid.GridGap.Sm),
                GapGrid("Md", LPC.Grid.GridGap.Md),
                GapGrid("Lg", LPC.Grid.GridGap.Lg),
                GapGrid("Xl", LPC.Grid.GridGap.Xl)
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var grid = new LPC.Grid
                {
                    Cols = LPC.Grid.GridCols.Cols2,
                    Gap = LPC.Grid.GridGap.Md,
                    Width = 480,
                };
                grid.Add(StatCard("Revenue", "$12.4k"));
                grid.Add(StatCard("Users", "1,284"));
                grid.Add(StatCard("Sessions", "8,902"));
                grid.Add(StatCard("Bounce", "32%"));
                """,
                BuildGridContext()
            )
        );

        return stack;
    }

    private static Control ColsGrid(string label, LPC.Grid.GridCols cols, int cellCount)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var grid = new LPC.Grid
        {
            Cols = cols,
            Gap = LPC.Grid.GridGap.Sm,
            Width = 480,
        };
        for (int i = 1; i <= cellCount; i++)
            grid.Add(Tile($"{i}", 48));
        col.Add(grid);
        return col;
    }

    private static Control GapGrid(string label, LPC.Grid.GridGap gap)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var grid = new LPC.Grid
        {
            Cols = LPC.Grid.GridCols.Cols3,
            Gap = gap,
            Width = 480,
        };
        for (int i = 1; i <= 6; i++)
            grid.Add(Tile($"{i}", 48));
        col.Add(grid);
        return col;
    }

    private static Control BuildGridContext()
    {
        var grid = new LPC.Grid
        {
            Cols = LPC.Grid.GridCols.Cols2,
            Gap = LPC.Grid.GridGap.Md,
            Width = 480,
        };
        grid.Add(StatCard("Revenue", "$12.4k"));
        grid.Add(StatCard("Users", "1,284"));
        grid.Add(StatCard("Sessions", "8,902"));
        grid.Add(StatCard("Bounce", "32%"));
        return grid;
    }

    private static Control StatCard(string title, string value)
    {
        var card = new Card();
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = title, TextColor = ThemeColor.Muted });
        col.Add(
            new Label
            {
                Text = value,
                FontSizeKind = FontSize.Lg,
                FontWeight = 700,
            }
        );
        card.Add(col);
        return card;
    }

    private static Control BuildSpacer()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Push apart in a row",
                """
                var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 480 };
                row.Add(new Button { Text = "Left", Variant = ButtonVariant.Outline });
                row.Add(new Button { Text = "Middle", Variant = ButtonVariant.Outline });
                row.Add(new SpacerControl(120));
                row.Add(new Button { Text = "Right", Variant = ButtonVariant.Outline });
                """,
                SpacerRow(120)
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
                row.Add(new Badge { Text = "start", Variant = Badge.BadgeVariant.Secondary });
                row.Add(new SpacerControl(120)); // 40 / 120 / 220
                row.Add(new Badge { Text = "end", Variant = Badge.BadgeVariant.Secondary });
                """,
                SizedSpacerRow("Size = 40", 40),
                SizedSpacerRow("Size = 120", 120),
                SizedSpacerRow("Size = 220", 220)
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var bar = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 408 };
                bar.Add(new Icon { Kind = IconKind.FileText, IconSize = 18 });
                bar.Add(new Label { Text = "report.pdf", FontWeight = 600 });
                bar.Add(new SpacerControl(160));
                bar.Add(new Button { Text = "Download", Variant = ButtonVariant.Primary });
                """,
                BuildSpacerContext()
            )
        );

        return stack;
    }

    private static Control SpacerRow(int size)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 480 };
        row.Add(new Button { Text = "Left", Variant = ButtonVariant.Outline });
        row.Add(new Button { Text = "Middle", Variant = ButtonVariant.Outline });
        row.Add(new SpacerControl(size));
        row.Add(new Button { Text = "Right", Variant = ButtonVariant.Outline });
        return row;
    }

    private static Control SizedSpacerRow(string label, int size)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        col.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
        row.Add(new Badge { Text = "start", Variant = Badge.BadgeVariant.Secondary });
        row.Add(new SpacerControl(size));
        row.Add(new Badge { Text = "end", Variant = Badge.BadgeVariant.Secondary });
        col.Add(row);
        return col;
    }

    private static Control BuildSpacerContext()
    {
        var card = new Card { Width = 440 };
        var bar = new LPC.Inline { Gap = LPC.StackGap.Sm, Width = 408 };
        bar.Add(new Icon { Kind = IconKind.FileText, IconSize = 18 });
        bar.Add(new Label { Text = "report.pdf", FontWeight = 600 });
        bar.Add(new SpacerControl(160));
        bar.Add(new Button { Text = "Download", Variant = ButtonVariant.Primary });
        card.Add(bar);
        return card;
    }

    private static Control BuildMarginsAndPadding()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "DockPanel — docked and fill children with margins",
                """
                var dp = new DockPanel { Width = 520, Height = 180, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                top.Margin = new Margin(8);             dp.Add(top);  dp.SetDock(top, DockPosition.Top);
                left.Margin = new Margin(8, 0, 8, 8);   dp.Add(left); dp.SetDock(left, DockPosition.Left);
                fill.Margin = new Margin(0, 0, 8, 8);   dp.Add(fill); // the last child fills
                """,
                BuildMarginDock()
            )
        );
        stack.Add(
            Section(
                "GridPanel — cell children with margins",
                """
                var g = new GridPanel { Width = 520, Height = 110, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                g.AddColumn(GridDefinition.Star()); g.AddColumn(GridDefinition.Star()); g.AddRow(GridDefinition.Star());
                a.Margin = new Margin(8);      g.Add(a); g.SetCell(a, 0, 0);
                b.Margin = new Margin(16, 8);  g.Add(b); g.SetCell(b, 0, 1);
                """,
                BuildMarginGrid()
            )
        );
        stack.Add(
            Section(
                "CanvasLayout — anchored children with margins",
                """
                var canvas = new CanvasLayout();
                var host = new Panel { Width = 520, Height = 130, Layout = canvas };
                pinned.Margin = new Margin(12); host.Add(pinned); canvas.SetPosition(pinned, left: 0, top: 0);
                corner.Margin = new Margin(12); host.Add(corner); canvas.SetPosition(corner, right: 0, bottom: 0);
                """,
                BuildMarginCanvas()
            )
        );
        stack.Add(
            Section(
                "Panel without a layout — the filling child's margin",
                """
                var host = new Panel { Width = 520, Height = 76, Surface = SurfaceLevel.Surface1, ShowBorder = true };
                filled.Margin = new Margin(12);
                host.Add(filled); // no Layout: the child fills the host, inside its margin
                """,
                BuildMarginFill()
            )
        );
        stack.Add(
            Section(
                "Label — padding and border",
                """
                new Label { Text = "Padding 12, 6", Padding = new Padding(12, 6), BorderThickness = new BorderThickness(1) }
                new Label { Text = "Padding 4, semibold", Padding = new Padding(4), FontWeight = 600, BorderThickness = new BorderThickness(1) }
                new Label { Text = "...", Wrap = true, Width = 200, Padding = new Padding(12), BorderThickness = new BorderThickness(1) }
                """,
                BuildPaddedLabels()
            )
        );

        return stack;
    }

    private static Control BuildMarginDock()
    {
        var dp = new LPC.DockPanel
        {
            Width = 520,
            Height = 180,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        var top = RegionPanel("Top — Margin 8", SurfaceLevel.Surface3);
        top.Height = 48;
        top.Margin = new Margin(8);
        var left = RegionPanel("Left — Margin 8, 0, 8, 8", SurfaceLevel.Surface2, 170);
        left.Margin = new Margin(8, 0, 8, 8);
        var fill = RegionPanel("Fill — Margin 0, 0, 8, 8", SurfaceLevel.Surface2);
        fill.Margin = new Margin(0, 0, 8, 8);

        dp.Add(top);
        dp.SetDock(top, DockPosition.Top);
        dp.Add(left);
        dp.SetDock(left, DockPosition.Left);
        dp.Add(fill);
        return dp;
    }

    private static Control BuildMarginGrid()
    {
        var g = new LPC.GridPanel
        {
            Width = 520,
            Height = 110,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        g.AddColumn(GridDefinition.Star());
        g.AddColumn(GridDefinition.Star());
        g.AddRow(GridDefinition.Star());
        var a = RegionPanel("Margin 8", SurfaceLevel.Surface2);
        a.Margin = new Margin(8);
        var b = RegionPanel("Margin 16, 8", SurfaceLevel.Surface3);
        b.Margin = new Margin(16, 8);

        g.Add(a);
        g.SetCell(a, 0, 0);
        g.Add(b);
        g.SetCell(b, 0, 1);
        return g;
    }

    private static Control BuildMarginCanvas()
    {
        var canvas = new CanvasLayout();
        var host = new Panel
        {
            Width = 520,
            Height = 130,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
            Layout = canvas,
        };
        var pinned = RegionPanel("Left 0, Top 0 — Margin 12", SurfaceLevel.Surface2, 230);
        pinned.Margin = new Margin(12);
        var corner = RegionPanel("Right 0, Bottom 0 — Margin 12", SurfaceLevel.Surface3, 250);
        corner.Margin = new Margin(12);

        host.Add(pinned);
        canvas.SetPosition(pinned, left: 0, top: 0);
        host.Add(corner);
        canvas.SetPosition(corner, right: 0, bottom: 0);
        return host;
    }

    private static Control BuildMarginFill()
    {
        var host = new Panel
        {
            Width = 520,
            Height = 76,
            Surface = SurfaceLevel.Surface1,
            ShowBorder = true,
        };
        var filled = RegionPanel("Fills its host — Margin 12", SurfaceLevel.Surface2);
        filled.Margin = new Margin(12);
        host.Add(filled);
        return host;
    }

    private static Control BuildPaddedLabels()
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Start };
        row.Add(
            new Label
            {
                Text = "Padding 12, 6",
                Padding = new Padding(12, 6),
                BorderThickness = new BorderThickness(1),
            }
        );
        row.Add(
            new Label
            {
                Text = "Padding 4, semibold",
                Padding = new Padding(4),
                FontWeight = 600,
                BorderThickness = new BorderThickness(1),
            }
        );
        row.Add(
            new Label
            {
                Text = "A wrapped label keeps every line inside its padding.",
                Wrap = true,
                Width = 200,
                Padding = new Padding(12),
                BorderThickness = new BorderThickness(1),
            }
        );
        return row;
    }
}
