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
        yield return new Entry(
            "ThemeModeToggle",
            IconKind.SunMoon,
            () =>
                Page(
                    "ThemeModeToggle",
                    "Sun/moon icon toggle wired directly to ThemeManager — a thin composition over Swap.",
                    BuildThemeModeToggle()
                )
        );
    }

    private static Control BuildTheme()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Live panel",
                new ThemeSettings { Size = ThemeSettingsSize.Lg },
                Muted("Every control below wires directly to ThemeManager — changing an axis re-skins the whole app instantly."),
                Muted(
                    "Set Radius to Sharp and this demo window's OWN outer frame squares off too, live, same as the "
                        + "popovers and context menus elsewhere in this app — the app window is no longer the odd one "
                        + "out. DWM only offers four corner shapes, so it's a coarse four-step match to the axis, and "
                        + "Rounded and Pill look identical since DWM has no fifth, larger corner to give Pill."
                )
            )
        );

        stack.Add(
            Section(
                "Selection tint",
                """
                // Accent (the default) tints the selected row with the accent; Neutral greys it.
                ThemeManager.SetSelectionTint(SelectionTint.Neutral);
                // From the start of an app: new ApplicationConfiguration { SelectionTint = SelectionTint.Neutral }
                """,
                SelectionTintSample(),
                Muted(
                    "Neutral greys SelectionFill, the selected row's fill, a step above the hover fill. Text selection, "
                        + "focus rings and the accent keep their colour."
                )
            )
        );

        stack.Add(
            Section(
                "Control border contrast",
                """
                // Standard (the default) outlines inputs with Border; High holds the outline at 3:1, and 4:1 under the pointer.
                ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
                // From the start of an app: new ApplicationConfiguration { ControlBorderContrast = ControlBorderContrast.High }
                """,
                new ControlBorderContrastSample(),
                Muted(
                    "High strengthens the outline an input paints around itself. Cards, popups, switches and the lines inside "
                        + "a control keep Border, and focus and error keep their own colours."
                )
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
                StateRow("Accent title bar", ThemeManager.AccentTitleBar.ToString()),
                StateRow("Selection tint", ThemeManager.SelectionTint.ToString()),
                StateRow("Control border contrast", ThemeManager.ControlBorderContrast.ToString())
            )
        );

        return stack;
    }

    private static Control BuildThemeSettings()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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

        stack.Add(
            Section(
                "Embedded in a settings page",
                """
                // Chromeless: no card surface/border/radius/padding — the host styles it, and the
                // width releases to auto/stretch so the form fills the host's content width.
                var field = new Field { Label = "Appearance" };
                field.Add(new ThemeSettings { Chromeless = true });

                // Individual live editors in a fully custom form. The source panel owns the sync
                // wiring, so it rides (hidden) in the same tree — widgets must not outlive it.
                var source = new ThemeSettings { Chromeless = true, VisibleAxes = ThemeAxis.None, Visible = false };
                form.Add(source);
                var mode = new Field { Label = "Color mode" };
                mode.Add(source.CreateAxisEditor(ThemeAxis.Mode));
                """,
                EmbeddedSettingsPage(),
                Muted(
                    "Chromeless strips the card chrome so the form inherits the host container's styling; "
                        + "CreateAxisEditor hands out single live-synced widgets for fully custom layouts."
                )
            )
        );

        return stack;
    }

    private static Control EmbeddedSettingsPage()
    {
        // A Chromeless panel inside a consumer-styled Field: the host card and field provide all
        // the chrome, the bare form stretches to their content width.
        var appearance = new Field { Label = "Appearance" };
        appearance.Add(
            new ThemeSettings { Chromeless = true, VisibleAxes = ThemeAxis.Mode | ThemeAxis.Accent | ThemeAxis.Radius }
        );
        var hosted = CardBox("Settings", "A Chromeless ThemeSettings inside this card's own Field layout.", appearance);

        // Individual CreateAxisEditor widgets in a custom Field form. The hidden source panel owns
        // the live-sync wiring and must outlive its handed-out widgets, so it rides in the card.
        var source = new ThemeSettings
        {
            Chromeless = true,
            VisibleAxes = ThemeAxis.None,
            Visible = false,
        };
        var form = CardBox("Custom form", "Individual CreateAxisEditor widgets placed in consumer Fields.", source);
        form.Add(FieldFor("Color mode", source.CreateAxisEditor(ThemeAxis.Mode)));
        form.Add(FieldFor("Accent", source.CreateAxisEditor(ThemeAxis.Accent)));
        form.Add(FieldFor("Accent title bar", source.CreateAxisEditor(ThemeAxis.AccentTitleBar)));

        var wrap = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        wrap.Add(hosted);
        wrap.Add(form);
        return wrap;
    }

    private static Field FieldFor(string label, Control editor)
    {
        var field = new Field { Label = label };
        field.Add(editor);
        return field;
    }

    private static Control BuildThemeSwitcher()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Trigger",
                Row(new ThemeSwitcher()),
                Muted("Click the palette glyph — the popover drops the full ThemeSettings form."),
                Muted(
                    "Set Radius to Sharp inside the popover and its OWN corners square off live, without "
                        + "reopening it; Subtle rounds them slightly. DWM only offers four corner shapes, so "
                        + "this is a coarse four-step match to the axis, not a per-pixel radius — and Rounded "
                        + "and Pill will look identical to each other, since DWM has no fifth, larger corner "
                        + "to give Pill. That's expected, not a bug."
                )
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

    private static Control BuildThemeModeToggle()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        // Exercises the View.ThemeModeToggle(...) fluent factory (the code sample below shows it).
        static ThemeModeToggle RecipeToggle()
        {
            var toggle = View.ThemeModeToggle(SwapVariant.Outlined);
            toggle.Width = 40;
            toggle.Height = 40;
            return toggle;
        }

        static ThemeModeToggle VariantToggle(SwapVariant v) =>
            new()
            {
                Variant = v,
                Width = 40,
                Height = 40,
            };

        stack.Add(
            Section(
                "Variants",
                """
                View.ThemeModeToggle(SwapVariant.Outlined) // Default / Outlined / Filled
                """,
                WrapRow(
                    VariantToggle(SwapVariant.Default),
                    VariantToggle(SwapVariant.Outlined),
                    VariantToggle(SwapVariant.Filled)
                ),
                Muted("Click any toggle — it flips ThemeManager.Theme (and re-skins the whole page), not a local IsOn flag.")
            )
        );

        static ThemeModeToggle ColorToggle(SwapVariant v, ThemeColor c) =>
            new()
            {
                Variant = v,
                Color = c,
                Width = 40,
                Height = 40,
            };

        stack.Add(
            Section(
                "Color (Swap's ThemeColor axis — inherited, not re-resolved)",
                """
                View.ThemeModeToggle(SwapVariant.Filled, ThemeColor.Primary)
                """,
                WrapRow(
                    ColorToggle(SwapVariant.Default, ThemeColor.Primary),
                    ColorToggle(SwapVariant.Outlined, ThemeColor.Primary),
                    ColorToggle(SwapVariant.Filled, ThemeColor.Primary),
                    ColorToggle(SwapVariant.Default, ThemeColor.Destructive),
                    ColorToggle(SwapVariant.Outlined, ThemeColor.Destructive),
                    ColorToggle(SwapVariant.Filled, ThemeColor.Destructive)
                ),
                Muted(
                    "ThemeModeToggle adds no colour logic of its own — Color tints the glyph/chrome exactly as on a plain Swap."
                )
            )
        );

        stack.Add(
            Section(
                "Swap-recipe comparison",
                """
                // ThemeModeToggle — a thin composition; wires the swap to ThemeManager for you:
                var toggle = View.ThemeModeToggle(SwapVariant.Outlined);

                // ...is equivalent to hand-wiring the underlying Swap recipe yourself:
                var swap = new Swap
                {
                    Variant = SwapVariant.Outlined,
                    OnContent = new Icon { Kind = IconKind.Moon },
                    OffContent = new Icon { Kind = IconKind.Sun },
                    Animation = SwapAnimation.Rotate,
                };
                swap.IsOn = ThemeManager.Theme == AppTheme.Dark;
                swap.IsOnChanged += isOn => ThemeManager.SetTheme(isOn ? AppTheme.Dark : AppTheme.Light);
                // ...plus subscribing ThemeManager.TokensChanged yourself to resync when the theme
                // changes elsewhere, and remembering to unhook it again on disposal.
                """,
                Row(RecipeToggle()),
                Muted("ThemeModeToggle is exactly this recipe, plus the TokensChanged resync/unhook lifecycle built in.")
            )
        );

        return stack;
    }

    private static Control SelectionTintSample()
    {
        var neutral = new ToggleSwitch { IsOn = ThemeManager.SelectionTint == SelectionTint.Neutral };
        neutral.IsOnChanged += isOn => ThemeManager.SetSelectionTint(isOn ? SelectionTint.Neutral : SelectionTint.Accent);
        var list = new ListBox { Width = 240, Height = 120 };
        list.Items.AddRange(["main", "feature/selection-tint", "release/1.4", "hotfix/crash"]);
        list.SelectedIndex = 1;
        return Row(new Label { Text = "Neutral selection" }, neutral, list);
    }

    /// <summary>The inputs whose outline <see cref="ControlBorderContrast"/> changes, with a switch for the axis.
    /// <c>tools/capture.sh --state high Theme</c> captures them under High.</summary>
    private sealed class ControlBorderContrastSample : LPC.StackPanel, ICaptureStates
    {
        private readonly ToggleSwitch _high = new() { IsOn = ThemeManager.ControlBorderContrast == ControlBorderContrast.High };
        private readonly ControlBorderContrast _before = ThemeManager.ControlBorderContrast;

        public ControlBorderContrastSample()
        {
            _high.IsOnChanged += Apply;
            var combo = new ComboBox { Width = 180 };
            combo.Items.AddRange(["main", "release/1.4"]);
            combo.SelectedIndex = 0;

            Gap = LPC.StackGap.Sm;
            Add(Row(new Label { Text = "High contrast" }, _high));
            Add(
                Row(
                    new CheckBox { Text = "Unchecked" },
                    new RadioButton { Text = "Unselected" },
                    new TextBox { Width = 180, Placeholder = "Text field" },
                    combo
                )
            );
        }

        public IReadOnlyList<string> States { get; } = ["standard", "high"];

        public Task EnterAsync(string state)
        {
            _high.IsOn = state == "high";
            Apply(_high.IsOn); // the switch may already be there while the axis is not: see LeaveAsync
            return Task.CompletedTask;
        }

        // The axis alone: the page is about to leave the window, which would stop the switch halfway through its slide.
        public Task LeaveAsync()
        {
            ThemeManager.SetControlBorderContrast(_before);
            return Task.CompletedTask;
        }

        private static void Apply(bool high) =>
            ThemeManager.SetControlBorderContrast(high ? ControlBorderContrast.High : ControlBorderContrast.Standard);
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
