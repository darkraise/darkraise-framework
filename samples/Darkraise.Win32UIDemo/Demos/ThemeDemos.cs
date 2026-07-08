namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ThemeDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Theme",
            IconKind.Palette,
            () => Page("Theme", "Live theme axis controls (Mode, Preset, Background, Accent, Radius).", BuildTheme())
        );
        yield return new Entry(
            "ThemeSettings",
            IconKind.Palette,
            () =>
                Page(
                    "ThemeSettings",
                    "Reusable theme-axis form. Drop into a Popover, Dialog, or settings page without re-implementing the axis wiring.",
                    BuildThemeSettings()
                )
        );
        yield return new Entry(
            "ThemeSwitcher",
            IconKind.Palette,
            () =>
                Page(
                    "ThemeSwitcher",
                    "Icon button that opens a popover hosting a ThemeSettings panel. Click the palette glyph to open.",
                    BuildThemeSwitcher()
                )
        );
    }

    private static Control BuildTheme()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Live panel",
                new ThemeSettings { Size = ThemeSettingsSize.Lg },
                Muted("Every control below wires directly to ThemeManager — changing an axis re-skins the whole app instantly.")
            )
        );

        stack.Add(
            Section(
                "Axes",
                AxisLine("Mode", "Light / Dark / System — System follows the OS Apps-use-light-theme preference."),
                AxisLine("Background", "Solid / Gradient — paints the page canvas."),
                AxisLine("Accent Color", "Nine-swatch grid driving the Primary color set plus derived chart colors."),
                AxisLine("Radius", "Sharp / Subtle / Rounded / Pill — global corner-radius scale on a discrete slider."),
                AxisLine("Border intensity", "Accent tint on the window's DWM edge border (0/33/66/100%)."),
                AxisLine("Accent title bar", "Toggles painting the caption strip in the accent color.")
            )
        );

        stack.Add(
            Section(
                "Current state",
                StateRow("Mode", ThemeManager.Mode.ToString()),
                StateRow("Theme", ThemeManager.Theme.ToString()),
                StateRow("Preset", ThemeManager.Preset.ToString()),
                StateRow("Background", ThemeManager.BackgroundStyle.ToString()),
                StateRow("Accent", ThemeManager.Accent.ToString()),
                StateRow("Surface", ThemeManager.Surface.ToString()),
                StateRow("Radius", ThemeManager.RadiusAxis.ToString()),
                StateRow("Border intensity", ThemeManager.WindowBorderIntensity.ToString()),
                StateRow("Accent title bar", ThemeManager.AccentTitleBar.ToString())
            )
        );

        return stack;
    }

    private static Control BuildThemeSettings()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Small (Sm — 280px)",
                "new ThemeSettings { Size = ThemeSettingsSize.Sm }",
                new ThemeSettings { Size = ThemeSettingsSize.Sm }
            )
        );

        stack.Add(
            Section(
                "Medium (Md — default, 340px)",
                "new ThemeSettings { Size = ThemeSettingsSize.Md }",
                new ThemeSettings { Size = ThemeSettingsSize.Md }
            )
        );

        stack.Add(
            Section(
                "Large (Lg — 420px)",
                "new ThemeSettings { Size = ThemeSettingsSize.Lg }",
                new ThemeSettings { Size = ThemeSettingsSize.Lg }
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                // Embed the axis form directly in a settings page — no popover required.
                var card = new Card();
                card.Add(new Label { Text = "Appearance", FontSizeKind = FontSize.Lg, FontWeight = 600 });
                card.Add(new ThemeSettings { Size = ThemeSettingsSize.Md });
                """,
                CardBox(
                    "Appearance",
                    "Embed the axis form directly in a settings page — no popover required.",
                    new ThemeSettings { Size = ThemeSettingsSize.Md }
                )
            )
        );

        stack.Add(
            Section(
                "Discrete editor — segmented",
                """
                View.ThemeSettings()
                    .Size(ThemeSettingsSize.Lg)
                    .DiscreteEditor(AxisEditor.Segmented)
                    .Build()
                """,
                View.ThemeSettings().Size(ThemeSettingsSize.Lg).DiscreteEditor(AxisEditor.Segmented).Build(),
                Muted("DiscreteEditor(AxisEditor.Segmented) swaps Radius and Density from sliders to segmented button groups.")
            )
        );

        stack.Add(
            Section(
                "Segmented variant",
                """
                View.ThemeSettings()
                    .Size(ThemeSettingsSize.Md)
                    .DiscreteEditor(AxisEditor.Segmented)
                    .SegmentedVariant(SegmentedVariant.Filled)
                    .Build()
                """,
                View.ThemeSettings()
                    .Size(ThemeSettingsSize.Md)
                    .DiscreteEditor(AxisEditor.Segmented)
                    .SegmentedVariant(SegmentedVariant.Filled)
                    .Build(),
                Muted(
                    "SegmentedVariant(...) restyles every segmented control in the form (Mode, Background, "
                        + "and the segmented axes). Each group is sized to cover its labels even in a narrow panel."
                )
            )
        );

        stack.Add(
            Section(
                "Axis reference",
                AxisLine("Mode", "Segmented control, three options (Light / Dark / System)."),
                AxisLine("Background", "Segmented control, two options (Solid / Gradient)."),
                AxisLine("Accent Color", "Two-row circular-swatch grid; active swatch carries a foreground ring."),
                AxisLine("Radius", "Discrete slider with a right-aligned value label.")
            )
        );

        stack.Add(
            Section(
                "Builder — hide axes",
                """
                View.ThemeSettings()
                    .HideAxis(ThemeAxis.Radius, ThemeAxis.Background)
                    .Size(ThemeSettingsSize.Md)
                    .Build()
                """,
                View.ThemeSettings().HideAxis(ThemeAxis.Radius, ThemeAxis.Background).Size(ThemeSettingsSize.Md).Build(),
                Muted("View.ThemeSettings().HideAxis(ThemeAxis.Radius, ThemeAxis.Background) — those two rows are omitted.")
            )
        );

        return stack;
    }

    private static Control BuildThemeSwitcher()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Trigger",
                Row(new ThemeSwitcher()),
                Muted("Click the palette glyph — the popover drops the full ThemeSettings form.")
            )
        );

        stack.Add(Section("In a header row", MockHeader()));

        stack.Add(
            Section(
                "In a card",
                CardBox(
                    "Quick theme",
                    "Pin the switcher anywhere — toolbars, settings panels, dialogs.",
                    Row(new Label { Text = "Appearance", FontWeight = 500 }, new ThemeSwitcher())
                )
            )
        );

        return stack;
    }

    private static Card CardBox(string title, string description, params Control[] body)
    {
        var card = new Card { Width = 460 };
        card.Add(
            new Label
            {
                Text = title,
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        card.Add(
            new Label
            {
                Text = description,
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        card.Add(new Divider());
        foreach (var c in body)
            card.Add(c);
        return card;
    }

    private static Panel MockHeader()
    {
        var header = new Panel
        {
            Surface = SurfaceLevel.Header,
            ShowBorder = true,
            Padding = new Padding(12),
            Width = 460,
            Layout = new StackLayout(Orientation.Horizontal, 12) { Align = StackAlign.Center, Justify = StackJustify.Between },
        };
        header.Add(new Label { Text = "Darkraise", FontWeight = 600 });
        header.Add(new ThemeSwitcher());
        return header;
    }

    private static Control AxisLine(string name, string detail)
    {
        var row = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Horizontal, 12) { Align = StackAlign.Start },
        };
        row.Add(
            new Label
            {
                Text = name,
                FontWeight = 600,
                Width = 110,
            }
        );
        row.Add(
            new Label
            {
                Text = detail,
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 360,
            }
        );
        return row;
    }

    private static Control StateRow(string name, string value)
    {
        var row = new Panel
        {
            Surface = SurfaceLevel.None,
            Padding = new Padding(0),
            Layout = new StackLayout(Orientation.Horizontal, 12) { Align = StackAlign.Center },
        };
        row.Add(
            new Label
            {
                Text = name,
                TextColor = ThemeColor.Muted,
                Width = 110,
            }
        );
        row.Add(new Label { Text = value, FontWeight = 500 });
        return row;
    }

    private static Label Muted(string text) =>
        new()
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            Wrap = true,
            Width = 460,
        };
}
