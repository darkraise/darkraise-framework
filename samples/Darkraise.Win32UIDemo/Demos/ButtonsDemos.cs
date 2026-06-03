namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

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
        yield return new Entry("Swap", IconKind.ArrowLeftRight, () => Page("Swap", "Click to swap between two states.", BuildSwap()));
    }

    private static Control BuildButton()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Variants",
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
                "Disabled",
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
                "Custom width",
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

        stack.Add(Section("Full width", FullWidthButton()));

        stack.Add(
            Section(
                "Icon + label",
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
                WrapRow(
                    new Button { Icon = IconKind.Plus, Variant = ButtonVariant.Primary },
                    new Button { Icon = IconKind.Settings, Variant = ButtonVariant.Outline },
                    new Button { Icon = IconKind.Heart, Variant = ButtonVariant.Ghost }
                )
            )
        );

        stack.Add(Section("In context", ConfirmCard()));

        return stack;
    }

    private static Control FullWidthButton()
    {
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm, Width = 360 };
        col.Add(new Button { Text = "Continue", Variant = ButtonVariant.Primary });
        col.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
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
        card.Add(new Label { Text = "This action cannot be undone.", TextColor = ThemeColor.Muted, Wrap = true });
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(new Button { Text = "Cancel", Variant = ButtonVariant.Outline });
        footer.Add(new Button { Text = "Delete", Variant = ButtonVariant.Destructive });
        card.Add(footer);
        return card;
    }

    private static Control BuildButtonGroup()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var formatting = new ButtonGroup();
        formatting.Add(new Button { Text = "Bold", Variant = ButtonVariant.Outline });
        formatting.Add(new Button { Text = "Italic", Variant = ButtonVariant.Outline });
        formatting.Add(new Button { Text = "Underline", Variant = ButtonVariant.Outline });
        stack.Add(Section("Joined row", formatting));

        var mixed = new ButtonGroup();
        mixed.Add(new Button { Text = "Save", Variant = ButtonVariant.Primary });
        mixed.Add(new Button { Text = "Save as", Variant = ButtonVariant.Secondary });
        mixed.Add(new Button { Text = "Discard", Variant = ButtonVariant.Outline });
        stack.Add(Section("Mixed variants", mixed));

        var vertical = new ButtonGroup
        {
            Layout = new StackLayout(Orientation.Vertical, spacing: 0) { Align = StackAlign.Stretch },
            Width = 160,
        };
        vertical.Add(new Button { Text = "Top", Variant = ButtonVariant.Outline });
        vertical.Add(new Button { Text = "Middle", Variant = ButtonVariant.Outline });
        vertical.Add(new Button { Text = "Bottom", Variant = ButtonVariant.Outline });
        stack.Add(Section("Vertical", vertical));

        var pager = new ButtonGroup();
        pager.Add(new Button { Text = "Prev", Variant = ButtonVariant.Outline });
        pager.Add(new Button { Text = "1", Variant = ButtonVariant.Primary });
        pager.Add(new Button { Text = "2", Variant = ButtonVariant.Outline });
        pager.Add(new Button { Text = "3", Variant = ButtonVariant.Outline });
        pager.Add(new Button { Text = "Next", Variant = ButtonVariant.Outline });
        stack.Add(Section("Toolbar / pager", pager));

        return stack;
    }

    private static Control BuildToggle()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("States", WrapRow(new Toggle { Text = "Off" }, new Toggle { Text = "On", IsOn = true })));

        stack.Add(
            Section(
                "Disabled",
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
        stack.Add(Section("Formatting bar", formatting));

        var alignment = new LPC.Inline { Gap = LPC.StackGap.Xs };
        alignment.Add(new Toggle { Text = "Left", IsOn = true });
        alignment.Add(new Toggle { Text = "Center" });
        alignment.Add(new Toggle { Text = "Right" });
        alignment.Add(new Toggle { Text = "Justify" });
        stack.Add(Section("In context", alignment));

        return stack;
    }

    private static Control BuildToggleSwitch()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("States", WrapRow(new ToggleSwitch(), new ToggleSwitch { IsOn = true })));

        stack.Add(
            Section(
                "Disabled",
                WrapRow(new ToggleSwitch { Enabled = false }, new ToggleSwitch { IsOn = true, Enabled = false })
            )
        );

        stack.Add(
            Section(
                "With label",
                new ToggleSwitch { Label = "Enable notifications" },
                new ToggleSwitch { Label = "Dark mode", IsOn = true }
            )
        );

        stack.Add(Section("In context", SettingsCard()));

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
        var text = new LPC.Stack { Gap = LPC.StackGap.Xs };
        text.Add(new Label { Text = title, FontWeight = 500 });
        text.Add(new Label { Text = subtitle, TextColor = ThemeColor.Muted });
        row.Add(text);
        row.Add(new ToggleSwitch { IsOn = on, Enabled = enabled });
        return row;
    }

    private static Control BuildSwap()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Text labels",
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
                new Swap
                {
                    IsOn = true,
                    OnContent = new Icon { Kind = IconKind.Pause, IconSize = 22, Color = ThemeColor.Primary },
                    OffContent = new Icon { Kind = IconKind.Play, IconSize = 22, Color = ThemeColor.Primary },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        stack.Add(
            Section(
                "In context",
                new Swap
                {
                    OnContent = new Icon { Kind = IconKind.Volume, IconSize = 22 },
                    OffContent = new Icon { Kind = IconKind.VolumeX, IconSize = 22, Color = ThemeColor.Muted },
                    Width = 40,
                    Height = 40,
                }
            )
        );

        return stack;
    }
}
