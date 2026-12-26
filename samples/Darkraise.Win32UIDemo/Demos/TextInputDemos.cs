namespace Darkraise.Win32UIDemo.Demos;

using System.Globalization;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class TextInputDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("TextBox", IconKind.FormInput, () => Page("TextBox", "Single-line text input.", BuildTextBox()));
        yield return new Entry("Textarea", IconKind.AlignLeft, () => Page("Textarea", "Multi-line text input.", BuildTextarea()));
        yield return new Entry(
            "InputGroup",
            IconKind.MessageSquare,
            () => Page("InputGroup", "Text input with an interactive footer.", BuildInputGroup())
        );
        yield return new Entry(
            "NumberInput",
            IconKind.Hash,
            () => Page("NumberInput", "Numeric input with step buttons.", BuildNumberInput())
        );
        yield return new Entry(
            "ScrubField",
            IconKind.MoveHorizontal,
            () =>
                Page(
                    "ScrubField",
                    "A number shown as a filled bar. Drag sideways to scrub (Shift ×10, Alt ÷10), click or press Enter "
                        + "to type, Escape to cancel.",
                    BuildScrubField()
                )
        );
        yield return new Entry(
            "PasswordInput",
            IconKind.KeyRound,
            () => Page("PasswordInput", "Masked text input.", BuildPasswordInput())
        );
        yield return new Entry("TagsInput", IconKind.Tag, () => Page("TagsInput", "Comma to add a tag.", BuildTagsInput()));
        yield return new Entry(
            "InputOTP",
            IconKind.KeyboardMusic,
            () => Page("InputOTP", "Separated character boxes for codes.", BuildInputOtp())
        );
        yield return new Entry(
            "Field",
            IconKind.FormInput,
            () => Page("Field", "Label + Input + Hint/Error scaffold.", BuildField())
        );
        yield return new Entry(
            "HotkeyInput",
            IconKind.Keyboard,
            () =>
                Page(
                    "HotkeyInput",
                    "Records the next key chord as keycaps; while it listens, the app's own shortcuts are recorded instead of run.",
                    BuildHotkeyInput()
                )
        );
    }

    private static Control BuildHotkeyInput()
    {
        var ctrlS = new KeySequence(new KeyChord(0x53, true, false, false));
        var conflict = new Label { TextColor = ThemeColor.Destructive };
        var checkedInput = new HotkeyInput { ConflictCheck = sequence => sequence == ctrlS ? "Save" : null, Width = 240 };
        checkedInput.ValueChanged += () => conflict.Text = checkedInput.ConflictMessage ?? "";
        var withConflict = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        withConflict.Add(checkedInput);
        withConflict.Add(conflict);

        var stack = new HotkeyPage(checkedInput, ctrlS) { Gap = LPC.StackGap.Lg };
        stack.Add(
            Section(
                "Default",
                """
                new HotkeyInput { Value = new KeySequence(new KeyChord(0x53, Ctrl: true, Shift: false, Alt: false)) }
                """,
                Row(new HotkeyInput { Width = 240 }, new HotkeyInput { Value = ctrlS, Width = 240 })
            )
        );
        stack.Add(
            Section(
                "Chord required (Ctrl or Alt)",
                """
                new HotkeyInput { Mode = HotkeyInputMode.ChordRequired }
                """,
                new HotkeyInput { Mode = HotkeyInputMode.ChordRequired, Width = 240 }
            )
        );
        stack.Add(
            Section(
                "Two-chord sequence",
                """
                new HotkeyInput { Mode = HotkeyInputMode.Sequence }
                """,
                new HotkeyInput
                {
                    Mode = HotkeyInputMode.Sequence,
                    Value = new KeySequence(new KeyChord(0x4B, true, false, false), new KeyChord(0x53, true, false, false)),
                    Width = 240,
                }
            )
        );
        stack.Add(
            Section(
                "Conflict check (try Ctrl+S)",
                """
                new HotkeyInput { ConflictCheck = sequence => sequence == ctrlS ? "Save" : null }
                """,
                withConflict
            )
        );
        stack.Add(
            Section(
                "Large and disabled",
                """
                new HotkeyInput { Size = HotkeyInputSize.Lg }
                new HotkeyInput { Enabled = false }
                """,
                Row(
                    new HotkeyInput
                    {
                        Size = HotkeyInputSize.Lg,
                        Value = ctrlS,
                        Width = 240,
                    },
                    new HotkeyInput
                    {
                        Enabled = false,
                        Value = ctrlS,
                        Width = 240,
                    }
                )
            )
        );
        return stack;
    }

    /// <summary>Lets <c>tools/capture.sh --state recording,conflict</c> capture states a static capture cannot reach.</summary>
    private sealed class HotkeyPage(HotkeyInput input, KeySequence conflicting) : LPC.StackPanel, ICaptureStates
    {
        public IReadOnlyList<string> States { get; } = ["recording", "conflict"];

        public Task EnterAsync(string state)
        {
            input.CancelRecording();
            input.Value = null;
            if (state == "recording")
                input.StartRecording();
            else
                input.Value = conflicting;
            return Task.CompletedTask;
        }
    }

    private static Control BuildTextBox()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new TextBox { Width = 240, Placeholder = "name@example.com" }
                new TextBox { Width = 240, Text = "Ada Lovelace" }
                new TextBox
                {
                    Width = 240,
                    Text = "Read-only value",
                    Enabled = false,
                }
                new TextBox
                {
                    Width = 240,
                    Text = "Cannot edit",
                    IsReadOnly = true,
                }
                new TextBox
                {
                    Width = 240,
                    Text = "not-an-email",
                    HasError = true,
                }
                """,
                WrapRow(
                    LabelOver("Placeholder", new TextBox { Width = 240, Placeholder = "name@example.com" }),
                    LabelOver("With value", new TextBox { Width = 240, Text = "Ada Lovelace" }),
                    LabelOver(
                        "Disabled",
                        new TextBox
                        {
                            Width = 240,
                            Text = "Read-only value",
                            Enabled = false,
                        }
                    ),
                    LabelOver(
                        "Read-only",
                        new TextBox
                        {
                            Width = 240,
                            Text = "Cannot edit",
                            IsReadOnly = true,
                        }
                    ),
                    LabelOver(
                        "Error",
                        new TextBox
                        {
                            Width = 240,
                            Text = "not-an-email",
                            HasError = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Placeholder while focused (for a field that opens focused)",
                """
                new TextBox { Width = 240, Placeholder = "Hidden by focus" }
                new TextBox
                {
                    Width = 240,
                    Placeholder = "Stays until you type",
                    PlaceholderWhileFocused = true,
                }
                """,
                WrapRow(
                    LabelOver("Default", new TextBox { Width = 240, Placeholder = "Hidden by focus" }),
                    LabelOver(
                        "PlaceholderWhileFocused",
                        new TextBox
                        {
                            Width = 240,
                            Placeholder = "Stays until you type",
                            PlaceholderWhileFocused = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Widths",
                """
                new TextBox { Width = 120, Placeholder = "120px" }
                new TextBox { Width = 240, Placeholder = "240px" }
                new TextBox { Width = 400, Placeholder = "400px" }
                """,
                WrapRow(
                    LabelOver("Narrow", new TextBox { Width = 120, Placeholder = "120px" }),
                    LabelOver("Medium", new TextBox { Width = 240, Placeholder = "240px" }),
                    LabelOver("Wide", new TextBox { Width = 400, Placeholder = "400px" })
                )
            )
        );

        stack.Add(
            Section(
                "Mono",
                """
                new TextBox { Width = 240, Text = "Ctrl+S Enter", Mono = true }
                new TextBox { Width = 240, Text = @"invoice (\d{4})-(\d+)", Mono = true }
                """,
                WrapRow(
                    LabelOver(
                        "Key string",
                        new TextBox
                        {
                            Width = 240,
                            Text = "Ctrl+S Enter",
                            Mono = true,
                        }
                    ),
                    LabelOver(
                        "Pattern",
                        new TextBox
                        {
                            Width = 240,
                            Text = @"invoice (\d{4})-(\d+)",
                            Mono = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Heights",
                """
                new TextBox { Width = 200, Placeholder = "Auto height" }
                new TextBox
                {
                    Width = 200,
                    Height = 48,
                    Placeholder = "48px tall",
                }
                """,
                WrapRow(
                    LabelOver("Default", new TextBox { Width = 200, Placeholder = "Auto height" }),
                    LabelOver(
                        "Tall",
                        new TextBox
                        {
                            Width = 200,
                            Height = 48,
                            Placeholder = "48px tall",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Constraints",
                """
                new TextBox
                {
                    Width = 200,
                    MaxLength = 10,
                    Placeholder = "10 chars max",
                }
                new TextBox
                {
                    Width = 200,
                    IsPassword = true,
                    PasswordChar = '*',
                    Text = "secret",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Max length 10",
                        new TextBox
                        {
                            Width = 200,
                            MaxLength = 10,
                            Placeholder = "10 chars max",
                        }
                    ),
                    LabelOver(
                        "Custom password char",
                        new TextBox
                        {
                            Width = 200,
                            IsPassword = true,
                            PasswordChar = '*',
                            Text = "secret",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Clear button",
                """
                // An "×" appears while the field has text; clicking it empties the field.
                new TextBox
                {
                    Width = 240,
                    Placeholder = "Search projects",
                    ShowClearButton = true,
                    Text = "report 2026",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Search box",
                        new TextBox
                        {
                            Width = 240,
                            Placeholder = "Search projects",
                            ShowClearButton = true,
                            Text = "report 2026",
                        }
                    ),
                    LabelOver(
                        "Empty (button hidden)",
                        new TextBox
                        {
                            Width = 240,
                            Placeholder = "Type to reveal ×",
                            ShowClearButton = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Busy (async validation)",
                """
                // A 16px spinner occupies the suffix slot and the clear button hides while it
                // shows; typing stays enabled — busy never locks the field.
                new TextBox
                {
                    Width = 240,
                    Text = "ada@example.com",
                    ShowClearButton = true,
                    IsBusy = true,
                }
                """,
                WrapRow(
                    LabelOver(
                        "Checking availability — typing stays enabled",
                        new TextBox
                        {
                            Width = 240,
                            Text = "ada@example.com",
                            ShowClearButton = true,
                            IsBusy = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new Field
                {
                    Label = "Email",
                    Hint = "We'll never share it.",
                    Required = true,
                    Input = new TextBox
                    {
                        Width = 320,
                        Placeholder = "you@example.com",
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Email",
                        Hint = "We'll never share it.",
                        Required = true,
                        Input = new TextBox { Width = 320, Placeholder = "you@example.com" },
                    }
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => new TextBox { Width = 240, Placeholder = "name@example.com" }));

        stack.Add(
            Section(
                "Affixes (fluent builder)",
                """
                // The first Prefix/Suffix/LeadingIcon/TrailingIcon call upgrades the builder chain
                // from TextBoxBuilder to AdornedInputBuilder, wrapping the field in one bordered surface.
                View.TextBox().LeadingIcon(IconKind.Search).Placeholder("Search products").Width(260)
                View.TextBox()
                    .Prefix(View.Icon(IconKind.AtSign))
                    .Suffix(new Button
                    {
                        Icon = IconKind.ArrowRight,
                        Variant = ButtonVariant.Ghost,
                        IconSize = 16f,
                        Width = 32,
                        Height = 32,
                    })
                    .Placeholder("Username")
                    .Width(260)
                """,
                WrapRow(
                    LabelOver(
                        "LeadingIcon",
                        View.TextBox().LeadingIcon(IconKind.Search).Placeholder("Search products").Width(260)
                    ),
                    LabelOver(
                        "Prefix + Suffix",
                        View.TextBox()
                            .Prefix(View.Icon(IconKind.AtSign))
                            .Suffix(
                                new Button
                                {
                                    Icon = IconKind.ArrowRight,
                                    Variant = ButtonVariant.Ghost,
                                    IconSize = 16f,
                                    Width = 32,
                                    Height = 32,
                                }
                            )
                            .Placeholder("Username")
                            .Width(260)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Text affixes",
                """
                // A Label affix (a unit, protocol, or currency string) is centered vertically to sit
                // on the same baseline as the field's own text — AdornedInput applies this automatically.
                View.TextBox().Prefix(View.Label("https://")).Placeholder("example.com").Width(280)
                View.TextBox().Suffix(View.Label(".com")).Placeholder("domain").Width(280)
                View.TextBox().Prefix(View.Label("kg")).Placeholder("Weight").Width(280)
                View.TextBox().Suffix(View.Label("$")).Placeholder("0.00").Width(280)
                """,
                WrapRow(
                    LabelOver("URL prefix", View.TextBox().Prefix(View.Label("https://")).Placeholder("example.com").Width(280)),
                    LabelOver("Domain suffix", View.TextBox().Suffix(View.Label(".com")).Placeholder("domain").Width(280)),
                    LabelOver("Unit prefix", View.TextBox().Prefix(View.Label("kg")).Placeholder("Weight").Width(280)),
                    LabelOver("Currency suffix", View.TextBox().Suffix(View.Label("$")).Placeholder("0.00").Width(280))
                )
            )
        );

        stack.Add(
            Section(
                "Icon affixes",
                """
                View.TextBox().LeadingIcon(IconKind.User).Placeholder("Username").Width(260)
                View.TextBox().TrailingIcon(IconKind.AlertCircle).Placeholder("Check this").Width(260)
                View.TextBox()
                    .Prefix(View.Label("@"))
                    .TrailingIcon(IconKind.Copy)
                    .Placeholder("handle")
                    .Width(260)
                """,
                WrapRow(
                    LabelOver("LeadingIcon", View.TextBox().LeadingIcon(IconKind.User).Placeholder("Username").Width(260)),
                    LabelOver(
                        "TrailingIcon",
                        View.TextBox().TrailingIcon(IconKind.AlertCircle).Placeholder("Check this").Width(260)
                    ),
                    LabelOver(
                        "Prefix + TrailingIcon",
                        View.TextBox().Prefix(View.Label("@")).TrailingIcon(IconKind.Copy).Placeholder("handle").Width(260)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Button suffix (Copy)",
                """
                var field = View.TextBox().Placeholder("Code to copy").Width(280);
                field.Suffix(new Button
                {
                    Text = "Copy",
                    Variant = ButtonVariant.Ghost,
                    Height = 32,
                });
                """,
                WrapRow(
                    LabelOver(
                        "Copy button",
                        View.TextBox()
                            .Placeholder("Code to copy")
                            .Width(280)
                            .Suffix(
                                new Button
                                {
                                    Text = "Copy",
                                    Variant = ButtonVariant.Ghost,
                                    Height = 32,
                                }
                            )
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Affixes + states",
                """
                var input1 = new AdornedInput(new TextBox { Width = 240, Placeholder = "Amount" })
                {
                    Prefix = View.Label("$"),
                };
                var input2 = new AdornedInput(new TextBox { Width = 240, Text = "5" })
                {
                    Suffix = View.Label("kg"),
                    HasError = true,
                };
                var input3 = View.TextBox()
                    .Prefix(View.Label("https://"))
                    .Placeholder("example.com")
                    .ReadOnly()
                    .Width(240);
                var input4 = new AdornedInput(new TextBox { Width = 240, Text = "username", Enabled = false })
                {
                    Prefix = View.Label("@"),
                    Suffix = View.Icon(IconKind.Check),
                };
                """,
                WrapRow(
                    LabelOver(
                        "Normal",
                        new AdornedInput(new TextBox { Width = 240, Placeholder = "Amount" }) { Prefix = View.Label("$") }
                    ),
                    LabelOver(
                        "Error",
                        new AdornedInput(new TextBox { Width = 240, Text = "5" }) { Suffix = View.Label("kg"), HasError = true }
                    ),
                    LabelOver(
                        "Read-only",
                        View.TextBox().Prefix(View.Label("https://")).Placeholder("example.com").ReadOnly().Width(240)
                    ),
                    LabelOver(
                        "Disabled",
                        new AdornedInput(
                            new TextBox
                            {
                                Width = 240,
                                Text = "username",
                                Enabled = false,
                            }
                        )
                        {
                            Prefix = View.Label("@"),
                            Suffix = View.Icon(IconKind.Check),
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Affix + ShowClearButton",
                """
                var input = new AdornedInput(new TextBox
                {
                    Width = 280,
                    Placeholder = "Search",
                    ShowClearButton = true,
                    Text = "results",
                })
                {
                    Prefix = View.Label("🔍"),
                };
                """,
                WrapRow(
                    LabelOver(
                        "Search with clear",
                        new AdornedInput(
                            new TextBox
                            {
                                Width = 280,
                                Placeholder = "Search",
                                ShowClearButton = true,
                                Text = "results",
                            }
                        )
                        {
                            Prefix = View.Label("🔍"),
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "MaxLength counter suffix",
                """
                var field = new AdornedInput(new TextBox
                {
                    Width = 280,
                    Placeholder = "Description",
                    MaxLength = 100,
                });
                var counter = new Label { Text = "0 / 100", TextColor = ThemeColor.Muted };
                field.Suffix = counter;
                field.TextChanged += t => counter.Text = $"{t.Length} / 100";
                """,
                BuildMaxLengthCounter()
            )
        );

        stack.Add(
            Section(
                "Affix in Field wrapper",
                """
                new Field
                {
                    Label = "Website",
                    Hint = "Include the protocol.",
                    Input = View.TextBox()
                        .Prefix(View.Label("https://"))
                        .Placeholder("example.com")
                        .Width(320),
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Website",
                        Hint = "Include the protocol.",
                        Input = View.TextBox().Prefix(View.Label("https://")).Placeholder("example.com").Width(320),
                    }
                )
            )
        );

        return stack;
    }

    private static Control BuildMaxLengthCounter()
    {
        var field = new AdornedInput(
            new TextBox
            {
                Width = 280,
                Placeholder = "Description",
                MaxLength = 100,
            }
        );
        var counter = new Label { Text = "0 / 100", TextColor = ThemeColor.Muted };
        field.Suffix = counter;
        field.TextChanged += t => counter.Text = $"{t.Length} / 100";

        return LabelOver("Max 100 chars", field);
    }

    private static Control BuildTextarea()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Placeholder = "Release notes",
                }
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Text = "The quick brown fox jumps over the lazy dog.",
                }
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Text = "Read-only content.",
                    Enabled = false,
                }
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Text = "Too short.",
                    HasError = true,
                }
                """,
                WrapRow(
                    LabelOver(
                        "Placeholder",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Placeholder = "Release notes",
                        }
                    ),
                    LabelOver(
                        "With value",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Text = "The quick brown fox jumps over the lazy dog.",
                        }
                    ),
                    LabelOver(
                        "Disabled",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Text = "Read-only content.",
                            Enabled = false,
                        }
                    ),
                    LabelOver(
                        "Error",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Text = "Too short.",
                            HasError = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Heights",
                """
                new Textarea { Width = 320, Height = 60, Placeholder = "60px" }
                new Textarea { Width = 320, Height = 96, Placeholder = "96px" }
                new Textarea
                {
                    Width = 320,
                    Height = 160,
                    Placeholder = "160px",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Compact",
                        new Textarea
                        {
                            Width = 320,
                            Height = 60,
                            Placeholder = "60px",
                        }
                    ),
                    LabelOver(
                        "Default",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Placeholder = "96px",
                        }
                    ),
                    LabelOver(
                        "Tall",
                        new Textarea
                        {
                            Width = 320,
                            Height = 160,
                            Placeholder = "160px",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Auto-grow",
                """
                // Grows from MinRows to MaxRows as you type, then scrolls.
                new Textarea
                {
                    Width = 320,
                    AutoGrow = true,
                    MinRows = 2,
                    MaxRows = 8,
                    Placeholder = "Additional details",
                }
                """,
                WrapRow(
                    LabelOver(
                        "2 → 8 rows",
                        new Textarea
                        {
                            Width = 320,
                            AutoGrow = true,
                            MinRows = 2,
                            MaxRows = 8,
                            Placeholder = "Additional details",
                        }
                    ),
                    LabelOver(
                        "Pre-filled",
                        new Textarea
                        {
                            Width = 320,
                            AutoGrow = true,
                            MinRows = 1,
                            MaxRows = 6,
                            Text = "Line one\nLine two\nLine three",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Character counter",
                """
                new Textarea
                {
                    Width = 320,
                    Height = 110,
                    ShowCounter = true,
                    MaxLength = 200,
                    Placeholder = "Short description",
                }
                """,
                WrapRow(
                    LabelOver(
                        "With limit",
                        new Textarea
                        {
                            Width = 320,
                            Height = 110,
                            ShowCounter = true,
                            MaxLength = 200,
                            Placeholder = "Short description",
                        }
                    ),
                    LabelOver(
                        "No limit",
                        new Textarea
                        {
                            Width = 320,
                            Height = 110,
                            ShowCounter = true,
                            Text = "Counts every character you type.",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Resizable",
                """
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Resize = TextareaResize.Vertical,
                    Text = "Drag the bottom-right grip to resize.",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Drag the grip",
                        new Textarea
                        {
                            Width = 320,
                            Height = 96,
                            Resize = TextareaResize.Vertical,
                            Text = "Drag the bottom-right grip to resize this field vertically.",
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Padding",
                """
                new Textarea
                {
                    Width = 320,
                    Height = 120,
                    Padding = new Padding(16, 12, 16, 12),
                    Resize = TextareaResize.Vertical,
                    Text = "Padding insets the text, the caret, the wrap width and the grip.",
                }
                """,
                WrapRow(
                    LabelOver(
                        "Padding 16 x 12",
                        new Textarea
                        {
                            Width = 320,
                            Height = 120,
                            Padding = new Padding(16, 12, 16, 12),
                            Resize = TextareaResize.Vertical,
                            Text =
                                "Padding insets the text, the caret, the wrap width and the grip. Type past the end of this line: the wrap stays inside the padded box.",
                        }
                    )
                )
            )
        );

        stack.Add(Section("Submit (Ctrl+Enter)", SubmitDemoCode, BuildSubmitDemo()));

        stack.Add(
            Section(
                "In context",
                """
                new Field
                {
                    Label = "Bio",
                    Hint = "A short description for your profile.",
                    Input = new Textarea
                    {
                        Width = 440,
                        Height = 96,
                        Placeholder = "A short bio",
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Bio",
                        Hint = "A short description for your profile.",
                        Input = new Textarea
                        {
                            Width = 440,
                            Height = 96,
                            Placeholder = "A short bio",
                        },
                    }
                )
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
                new Textarea
                {
                    Width = 320,
                    Height = 96,
                    Placeholder = "Release notes",
                }
            )
        );

        return stack;
    }

    private const string SubmitDemoCode = """
        var box = new Textarea { Width = 320, Height = 80, Placeholder = "Commit message" };
        var status = new Label { Text = "Enter inserts a newline; Ctrl+Enter submits." };
        box.Submitted += () => status.Text = $"Submitted {box.Text.Length} character(s).";
        """;

    private static Control BuildSubmitDemo()
    {
        var box = new Textarea
        {
            Width = 320,
            Height = 80,
            Placeholder = "Commit message",
        };
        var status = new Label { Text = "Enter inserts a newline; Ctrl+Enter submits." };
        box.Submitted += () => status.Text = $"Submitted {box.Text.Length} character(s).";

        var column = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        column.Add(box);
        column.Add(status);
        return column;
    }

    private static Control BuildInputGroup()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(Section("Chat composer", ChatComposerCode, BuildChatComposer()));
        stack.Add(Section("Comment box", CommentBoxCode, BuildCommentBox()));

        var bare = new InputGroup { Width = 380 };
        bare.Input.Rows = 3;
        bare.Input.Placeholder = "Notes";
        stack.Add(
            Section(
                "No footer",
                """
                var g = new InputGroup { Width = 380 };
                g.Input.Rows = 3;
                g.Input.Placeholder = "Notes"; // No footer: the group is just the bordered input.
                """,
                bare
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var group = new InputGroup { Width = 380 };
                group.Input.Rows = 3;
                group.Input.Placeholder = "A bordered input.";
                return group;
            })
        );
        return stack;
    }

    private const string ChatComposerCode = """
        var composer = new InputGroup { Width = 420 };
        composer.Input.Placeholder = "Message";
        composer.Input.AutoGrow = true;
        composer.Input.MinRows = 1;
        composer.Input.MaxRows = 6;
        composer.Input.MaxLength = 500;

        var counter = new Label { Text = "0 / 500", TextColor = ThemeColor.Muted };
        var send = new Button { Text = "Send", Variant = ButtonVariant.Primary, Enabled = false };
        composer.Input.TextChanged += t =>
        {
            counter.Text = $"{t.Length} / 500";
            send.Enabled = t.Trim().Length > 0;
        };
        composer.Submitted += Send; // Ctrl+Enter submits; Enter inserts a newline
        send.Command = new RelayCommand(Send);

        // footer: icons fill the left, counter + Send pinned right (DockPanel, LastChildFill)
        composer.Footer = footer;
        """;

    private static Control BuildChatComposer()
    {
        var composer = new InputGroup { Width = 420 };
        composer.Input.Placeholder = "Message";
        composer.Input.AutoGrow = true;
        composer.Input.MinRows = 1;
        composer.Input.MaxRows = 6;
        composer.Input.MaxLength = 500;

        var counter = new Label { Text = "0 / 500", TextColor = ThemeColor.Muted };
        var send = new Button
        {
            Text = "Send",
            Variant = ButtonVariant.Primary,
            Enabled = false,
        };
        var attach = new Button
        {
            Icon = IconKind.Paperclip,
            Variant = ButtonVariant.Ghost,
            IconSize = 16f,
            Width = 32,
            Height = 32,
        };
        var emoji = new Button
        {
            Icon = IconKind.Smile,
            Variant = ButtonVariant.Ghost,
            IconSize = 16f,
            Width = 32,
            Height = 32,
        };
        var sent = new Label { Text = "Nothing sent yet — Ctrl+Enter sends.", TextColor = ThemeColor.Subtle };

        void Send()
        {
            var msg = composer.Input.Text.Trim();
            if (msg.Length == 0)
                return;
            sent.Text = "Sent: " + msg;
            composer.Input.Clear();
            counter.Text = "0 / 500";
            send.Enabled = false;
        }

        composer.Input.TextChanged += t =>
        {
            counter.Text = $"{t.Length} / 500";
            send.Enabled = t.Trim().Length > 0;
        };
        composer.Submitted += Send;
        send.Command = new Darkraise.Mvvm.RelayCommand(Send);

        var left = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        left.Add(attach);
        left.Add(emoji);
        var right = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        right.Add(counter);
        right.Add(send);

        var footer = new LPC.DockPanel { Height = 44 };
        footer.Add(right);
        footer.SetDock(right, DockPosition.Right);
        footer.Add(left); // last child fills the remaining (left) space
        composer.Footer = footer;

        var column = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        column.Add(composer);
        column.Add(sent);
        return column;
    }

    private const string CommentBoxCode = """
        var box = new InputGroup { Width = 420 };
        box.Input.Placeholder = "Your comment";
        box.Input.AutoGrow = true;
        box.Input.MinRows = 2;
        box.Input.MaxRows = 6;
        box.Input.MaxLength = 280;

        var counter = new Label { Text = "0 / 280", TextColor = ThemeColor.Muted };
        var post = new Button { Text = "Comment", Variant = ButtonVariant.Primary, Enabled = false };
        box.Input.TextChanged += t => { counter.Text = $"{t.Length} / 280"; post.Enabled = t.Trim().Length > 0; };

        var right = new Inline { Gap = StackGap.Sm, Align = StackAlign.Center };
        right.Add(counter); right.Add(post);
        var footer = new DockPanel { Height = 40 };
        footer.Add(right); footer.SetDock(right, DockPosition.Right);
        footer.Add(new SpacerControl()); // fills the left
        box.Footer = footer;
        """;

    private static Control BuildCommentBox()
    {
        var box = new InputGroup { Width = 420 };
        box.Input.Placeholder = "Your comment";
        box.Input.AutoGrow = true;
        box.Input.MinRows = 2;
        box.Input.MaxRows = 6;
        box.Input.MaxLength = 280;

        var counter = new Label { Text = "0 / 280", TextColor = ThemeColor.Muted };
        var post = new Button
        {
            Text = "Comment",
            Variant = ButtonVariant.Primary,
            Enabled = false,
        };
        box.Input.TextChanged += t =>
        {
            counter.Text = $"{t.Length} / 280";
            post.Enabled = t.Trim().Length > 0;
        };

        var right = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        right.Add(counter);
        right.Add(post);

        var footer = new LPC.DockPanel { Height = 40 };
        footer.Add(right);
        footer.SetDock(right, DockPosition.Right);
        footer.Add(new SpacerControl()); // last child fills the left

        box.Footer = footer;
        return box;
    }

    private static Control BuildNumberInput()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new NumberInput { Width = 160, Value = 10 }
                new NumberInput { Width = 160, Value = 5, Enabled = false }
                new NumberInput { Width = 160, IsBlank = true } // no value until one is set or typed
                """,
                WrapRow(
                    LabelOver("Default", new NumberInput { Width = 160, Value = 10 }),
                    LabelOver(
                        "Disabled",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 5,
                            Enabled = false,
                        }
                    ),
                    LabelOver("Blank", new NumberInput { Width = 160, IsBlank = true })
                )
            )
        );

        stack.Add(
            Section(
                "Units and sign (Format / Parse)",
                """
                new NumberInput
                {
                    Min = 1, Max = 5000, Value = 48,
                    Format = v => v.ToString("0", CultureInfo.InvariantCulture) + " px",
                    Parse = t => double.TryParse(t.Replace("px", "").Trim(), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var v) ? v : null,
                }
                """,
                new NumberInput
                {
                    Min = 1,
                    Max = 5000,
                    Value = 48,
                    Width = 140,
                    Format = v => v.ToString("0", CultureInfo.InvariantCulture) + " px",
                    Parse = t =>
                        double.TryParse(t.Replace("px", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                            ? v
                            : null,
                }
            )
        );

        stack.Add(
            Section(
                "Bounds and step",
                """
                new NumberInput
                {
                    Width = 160,
                    Value = 50,
                    Step1 = 1,
                    Min = 0,
                    Max = 100,
                }
                new NumberInput
                {
                    Width = 160,
                    Value = 2.5,
                    Step1 = 0.5,
                    Min = 0,
                    Max = 10,
                }
                new NumberInput { Width = 160, Value = 100, Step1 = 5 }
                """,
                WrapRow(
                    LabelOver(
                        "0 – 100, step 1",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 50,
                            Step1 = 1,
                            Min = 0,
                            Max = 100,
                        }
                    ),
                    LabelOver(
                        "0 – 10, step 0.5",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 2.5,
                            Step1 = 0.5,
                            Min = 0,
                            Max = 10,
                        }
                    ),
                    LabelOver(
                        "Unbounded, step 5",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 100,
                            Step1 = 5,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Values",
                """
                new NumberInput { Width = 160, Value = 0, Min = 0, Max = 100 }
                new NumberInput { Width = 160, Value = 50, Min = 0, Max = 100 }
                new NumberInput { Width = 160, Value = 100, Min = 0, Max = 100 }
                """,
                WrapRow(
                    LabelOver(
                        "Min",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 0,
                            Min = 0,
                            Max = 100,
                        }
                    ),
                    LabelOver(
                        "Mid",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 50,
                            Min = 0,
                            Max = 100,
                        }
                    ),
                    LabelOver(
                        "Max",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 100,
                            Min = 0,
                            Max = 100,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new Field
                {
                    Label = "Quantity",
                    Hint = "Between 1 and 99.",
                    Input = new NumberInput
                    {
                        Width = 160,
                        Value = 1,
                        Step1 = 1,
                        Min = 1,
                        Max = 99,
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Quantity",
                        Hint = "Between 1 and 99.",
                        Input = new NumberInput
                        {
                            Width = 160,
                            Value = 1,
                            Step1 = 1,
                            Min = 1,
                            Max = 99,
                        },
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Interaction",
                """
                new NumberInput { Width = 160, Value = 5, Min = 0, Max = 10, Step1 = 1 }
                new NumberInput { Width = 160, Value = 12, HasError = true }
                new NumberInput { Width = 160, Value = 4, ShowStepper = false }
                """,
                WrapRow(
                    LabelOver(
                        "Click, arrows, PageUp/Down, wheel",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 5,
                            Min = 0,
                            Max = 10,
                            Step1 = 1,
                        }
                    ),
                    LabelOver(
                        "Invalid",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 12,
                            HasError = true,
                        }
                    ),
                    LabelOver(
                        "Plain (no stepper)",
                        new NumberInput
                        {
                            Width = 160,
                            Value = 4,
                            ShowStepper = false,
                        }
                    )
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => new NumberInput { Width = 160, Value = 10 }));

        return stack;
    }

    private static Control BuildScrubField()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Default",
                """
                new ScrubField
                {
                    Label = "Opacity",
                    Unit = "%",
                    Min = 0,
                    Max = 100,
                    Value = 65,
                    Width = 220,
                }
                """,
                new ScrubField
                {
                    Label = "Opacity",
                    Unit = "%",
                    Min = 0,
                    Max = 100,
                    Value = 65,
                    Width = 220,
                }
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                View.ScrubField("Size").Range(1, 500).Value(48).Unit("px").Size(ScrubFieldSize.Sm).Width(200)
                View.ScrubField("Size").Range(1, 500).Value(48).Unit("px").Size(ScrubFieldSize.Md).Width(200)
                """,
                WrapRow(
                    LabelOver(
                        "Sm (22)",
                        View.ScrubField("Size").Range(1, 500).Value(48).Unit("px").Size(ScrubFieldSize.Sm).Width(200)
                    ),
                    LabelOver(
                        "Md (26)",
                        View.ScrubField("Size").Range(1, 500).Value(48).Unit("px").Size(ScrubFieldSize.Md).Width(200)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Two-sided (FillFrom)",
                """
                View.ScrubField("Exposure").Range(-5, 5).Value(1.5).Step(0.1).Unit("EV").FillFrom(0).Width(220)
                View.ScrubField("Exposure").Range(-5, 5).Value(-2).Step(0.1).Unit("EV").FillFrom(0).Width(220)
                View.ScrubField("Exposure").Range(-5, 5).Value(0).Step(0.1).Unit("EV").FillFrom(0).Width(220)
                """,
                WrapRow(
                    View.ScrubField("Exposure").Range(-5, 5).Value(1.5).Step(0.1).Unit("EV").FillFrom(0).Width(220),
                    View.ScrubField("Exposure").Range(-5, 5).Value(-2).Step(0.1).Unit("EV").FillFrom(0).Width(220),
                    View.ScrubField("Exposure").Range(-5, 5).Value(0).Step(0.1).Unit("EV").FillFrom(0).Width(220)
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                // Disabled
                new ScrubField { Label = "Hardness", Unit = "%", Min = 0, Max = 100, Value = 80, Width = 200, Enabled = false }
                // No bounds: no fill, the value still scrubs
                new ScrubField { Label = "Count", Value = 12, Width = 200 }
                // Error
                new ScrubField { Label = "Angle", Unit = "°", Min = -180, Max = 180, Value = 30, Width = 200, HasError = true }
                // Blank: nothing to show (a curve with no point selected); setting Value ends it
                new ScrubField { Label = "Input", Min = 0, Max = 255, Width = 200, IsBlank = true, Enabled = false }
                """,
                WrapRow(
                    LabelOver(
                        "Disabled",
                        new ScrubField
                        {
                            Label = "Hardness",
                            Unit = "%",
                            Min = 0,
                            Max = 100,
                            Value = 80,
                            Width = 200,
                            Enabled = false,
                        }
                    ),
                    LabelOver(
                        "No bounds",
                        new ScrubField
                        {
                            Label = "Count",
                            Value = 12,
                            Width = 200,
                        }
                    ),
                    LabelOver(
                        "Error",
                        new ScrubField
                        {
                            Label = "Angle",
                            Unit = "°",
                            Min = -180,
                            Max = 180,
                            Value = 30,
                            Width = 200,
                            HasError = true,
                        }
                    )
                ),
                WrapRow(
                    LabelOver(
                        "Blank",
                        new ScrubField
                        {
                            Label = "Input",
                            Min = 0,
                            Max = 255,
                            Width = 200,
                            IsBlank = true,
                            Enabled = false,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Plain (IsPlain)",
                """
                // Reads as text at rest; the box shows on hover, scrub and edit
                new ScrubField { Label = "Exposure", Unit = "EV", IsPlain = true, Value = 0.5, Step1 = 0.1, Width = 200 }
                View.ScrubField("Count").Plain().Value(12).Width(200)
                """,
                WrapRow(
                    new ScrubField
                    {
                        Label = "Exposure",
                        Unit = "EV",
                        IsPlain = true,
                        Value = 0.5,
                        Step1 = 0.1,
                        Width = 200,
                    },
                    View.ScrubField("Count").Plain().Value(12).Width(200)
                )
            )
        );

        return stack;
    }

    private static Control BuildPasswordInput()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new PasswordInput { Width = 280, Placeholder = "••••••••" }
                new PasswordInput { Width = 280, Text = "hunter2password" }
                new PasswordInput
                {
                    Width = 280,
                    Text = "locked",
                    Enabled = false,
                }
                new PasswordInput
                {
                    Width = 280,
                    Text = "short",
                    HasError = true,
                }
                """,
                WrapRow(
                    LabelOver("Placeholder", new PasswordInput { Width = 280, Placeholder = "••••••••" }),
                    LabelOver("With value", new PasswordInput { Width = 280, Text = "hunter2password" }),
                    LabelOver(
                        "Disabled",
                        new PasswordInput
                        {
                            Width = 280,
                            Text = "locked",
                            Enabled = false,
                        }
                    ),
                    LabelOver(
                        "Error",
                        new PasswordInput
                        {
                            Width = 280,
                            Text = "short",
                            HasError = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Mask character",
                """
                new PasswordInput { Width = 200, Text = "password" }
                new PasswordInput
                {
                    Width = 200,
                    Text = "password",
                    PasswordChar = '*',
                }
                """,
                WrapRow(
                    LabelOver("Bullet (default)", new PasswordInput { Width = 200, Text = "password" }),
                    LabelOver(
                        "Asterisk",
                        new PasswordInput
                        {
                            Width = 200,
                            Text = "password",
                            PasswordChar = '*',
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Revealed",
                """
                // The eye toggles visibility; Revealed = true starts the field as plain text
                // (the same flag the eye click flips — click it to re-mask).
                new PasswordInput
                {
                    Width = 280,
                    Text = "hunter2password",
                    Revealed = true,
                }
                """,
                WrapRow(
                    LabelOver("Masked", new PasswordInput { Width = 280, Text = "hunter2password" }),
                    LabelOver(
                        "Revealed",
                        new PasswordInput
                        {
                            Width = 280,
                            Text = "hunter2password",
                            Revealed = true,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new Field
                {
                    Label = "Password",
                    Hint = "At least 8 characters.",
                    Required = true,
                    Input = new PasswordInput
                    {
                        Width = 320,
                        Placeholder = "••••••••",
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Password",
                        Hint = "At least 8 characters.",
                        Required = true,
                        Input = new PasswordInput { Width = 320, Placeholder = "••••••••" },
                    }
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => new PasswordInput { Width = 280, Placeholder = "••••••••" }));

        return stack;
    }

    private static Control BuildTagsInput()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Empty",
                """
                new TagsInput { Width = 480 }
                """,
                FieldRow(new TagsInput { Width = 480 })
            )
        );

        stack.Add(
            Section(
                "Live add / remove",
                """
                var tags = new TagsInput { Width = 480 };
                tags.AddTag("design");
                tags.AddTag("win32");
                tags.AddTag("direct2d");

                var status = new Label { TextColor = ThemeColor.Muted };
                void Refresh() => status.Text = tags.Tags.Count == 0 ? "No tags yet." : string.Join(", ", tags.Tags);
                tags.TagsChanged += _ => Refresh();
                Refresh();

                // Enter / comma commits; Backspace on an empty ghost selects then deletes the last
                // chip; Left/Right navigate; Ctrl+V pastes a comma list as multiple chips.
                var removeLast = new Button { Text = "Remove last" };
                removeLast.Command = new RelayCommand(() =>
                {
                    if (tags.Tags.Count > 0)
                        tags.RemoveTag(tags.Tags[^1]);
                });
                """,
                FieldRow(BuildLiveAddRemove())
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                var tags = new TagsInput { Width = 480, Enabled = false };
                tags.AddTag("locked");
                tags.AddTag("read-only");
                """,
                FieldRow(WithTags(new TagsInput { Width = 480, Enabled = false }, "locked", "read-only"))
            )
        );

        stack.Add(
            Section(
                "Invalid values",
                """
                // A committed value failing TagValidator is kept visible as an invalid chip (never
                // dropped) and excluded from Tags — remove it to clear the derived HasError.
                var tags = new TagsInput { Width = 480, TagValidator = s => s.Length >= 3 };
                tags.AddTag("ok");   // shorter than 3 chars — rejected, shown as an invalid chip
                tags.AddTag("design");
                """,
                FieldRow(BuildInvalidValues())
            )
        );

        stack.Add(
            Section(
                "Single row",
                """
                // Fixed Cell height, no wrap — chips scroll horizontally and the ghost input
                // auto-scrolls into view as more chips are added (toolbars/filters).
                var tags = new TagsInput { Width = 260, SingleRow = true };
                tags.AddTag("alpha");
                tags.AddTag("bravo");
                tags.AddTag("charlie");
                tags.AddTag("delta");
                tags.AddTag("echo");
                """,
                FieldRow(WithTags(new TagsInput { Width = 260, SingleRow = true }, "alpha", "bravo", "charlie", "delta", "echo"))
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var tags = new TagsInput { Width = 440 };
                tags.AddTag("csharp");
                tags.AddTag("win32");

                new Field
                {
                    Label = "Skills",
                    Hint = "Enter or comma to add a tag; paste a comma list to add several.",
                    Input = tags,
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Skills",
                        Hint = "Enter or comma to add a tag; paste a comma list to add several.",
                        Input = WithTags(new TagsInput { Width = 440 }, "csharp", "win32"),
                    }
                )
            )
        );

        stack.Add(BorderOptionsShowcase(() => WithTags(new TagsInput { Width = 480 }, "design", "win32", "direct2d")));

        return stack;
    }

    private static Control BuildLiveAddRemove()
    {
        var tags = WithTags(new TagsInput { Width = 480 }, "design", "win32", "direct2d");

        var status = new Label { TextColor = ThemeColor.Muted };
        void Refresh() => status.Text = tags.Tags.Count == 0 ? "No tags yet." : string.Join(", ", tags.Tags);
        tags.TagsChanged += _ => Refresh();
        Refresh();

        var removeLast = new Button { Text = "Remove last" };
        removeLast.Command = new Darkraise.Mvvm.RelayCommand(() =>
        {
            if (tags.Tags.Count > 0)
                tags.RemoveTag(tags.Tags[^1]);
        });

        var controlsRow = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        controlsRow.Add(status);
        controlsRow.Add(removeLast);

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(tags);
        stack.Add(controlsRow);
        return stack;
    }

    private static Control BuildInvalidValues()
    {
        var tags = new TagsInput { Width = 480, TagValidator = s => s.Length >= 3 };
        tags.AddTag("ok");
        tags.AddTag("design");

        var status = new Label { TextColor = ThemeColor.Muted, Text = "\"ok\" is under 3 characters — kept as an invalid chip." };
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(tags);
        stack.Add(status);
        return stack;
    }

    private static Control BuildInputOtp()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Lengths",
                """
                new InputOTP { Length = 4 }
                new InputOTP { Length = 6 }
                """,
                LabelOver("4 boxes", new InputOTP { Length = 4 }),
                LabelOver("6 boxes", new InputOTP { Length = 6 })
            )
        );

        stack.Add(
            Section(
                "Numeric only",
                """
                new InputOTP { Length = 6, NumericOnly = true }
                """,
                FieldRow(new InputOTP { Length = 6, NumericOnly = true })
            )
        );

        stack.Add(
            Section(
                "Disabled",
                """
                new InputOTP { Length = 6, Enabled = false }
                """,
                FieldRow(new InputOTP { Length = 6, Enabled = false })
            )
        );

        stack.Add(
            Section(
                "Invalid (rejected code)",
                """
                // All slot borders turn Destructive and the value clears — the failure marker
                // must not outlive the rejected code; typing again clears the flag.
                new InputOTP { Length = 6, HasError = true }
                """,
                FieldRow(new InputOTP { Length = 6, HasError = true })
            )
        );

        stack.Add(
            Section(
                "Busy (verifying)",
                """
                // Slots go quiet (no active border, no caret) and ignore input; a 16px spinner
                // plus the BusyText status line ("Verifying…" by default) renders below.
                new InputOTP
                {
                    Length = 6,
                    NumericOnly = true,
                    Value = "492817",
                    IsBusy = true,
                }
                """,
                FieldRow(
                    new InputOTP
                    {
                        Length = 6,
                        NumericOnly = true,
                        Value = "492817",
                        IsBusy = true,
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                new Field
                {
                    Label = "Verification code",
                    Hint = "Enter the 6-digit code we sent you.",
                    Required = true,
                    Input = new InputOTP { Length = 6 },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Verification code",
                        Hint = "Enter the 6-digit code we sent you.",
                        Required = true,
                        Input = new InputOTP { Length = 6 },
                    }
                )
            )
        );

        return stack;
    }

    private static Control BuildField()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new Field
                {
                    Label = "Plain label",
                    Input = new TextBox
                    {
                        Width = 320,
                        Placeholder = "No hint or error",
                    },
                }
                new Field
                {
                    Label = "With hint",
                    Hint = "This text explains the field.",
                    Input = new TextBox
                    {
                        Width = 320,
                        Placeholder = "you@example.com",
                    },
                }
                new Field
                {
                    Label = "Required",
                    Required = true,
                    Hint = "Marked with an asterisk.",
                    Input = new TextBox
                    {
                        Width = 320,
                        Placeholder = "Required value",
                    },
                }
                new Field
                {
                    Label = "With error",
                    Error = "Must be at least 8 characters.",
                    Input = new PasswordInput
                    {
                        Width = 320,
                        HasError = true,
                        Text = "short",
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Plain label",
                        Input = new TextBox { Width = 320, Placeholder = "No hint or error" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "With hint",
                        Hint = "This text explains the field.",
                        Input = new TextBox { Width = 320, Placeholder = "you@example.com" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "Required",
                        Required = true,
                        Hint = "Marked with an asterisk.",
                        Input = new TextBox { Width = 320, Placeholder = "Required value" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "With error",
                        Error = "Must be at least 8 characters.",
                        Input = new PasswordInput
                        {
                            Width = 320,
                            HasError = true,
                            Text = "short",
                        },
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Wrapping different inputs",
                """
                new Field
                {
                    Label = "Text",
                    Input = new TextBox
                    {
                        Width = 320,
                        Placeholder = "Single line",
                    },
                }
                new Field
                {
                    Label = "Password",
                    Input = new PasswordInput
                    {
                        Width = 320,
                        Placeholder = "••••••••",
                    },
                }
                new Field
                {
                    Label = "Textarea",
                    Input = new Textarea
                    {
                        Width = 320,
                        Height = 80,
                        Placeholder = "Multi line",
                    },
                }
                new Field
                {
                    Label = "Select",
                    Hint = "Choose a country.",
                    Input = new ComboBox
                    {
                        Width = 320,
                        Placeholder = "Select a country",
                        Items =
                        {
                            "Vietnam",
                            "United States",
                            "Germany",
                            "Japan",
                        },
                    },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Text",
                        Input = new TextBox { Width = 320, Placeholder = "Single line" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "Password",
                        Input = new PasswordInput { Width = 320, Placeholder = "••••••••" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "Textarea",
                        Input = new Textarea
                        {
                            Width = 320,
                            Height = 80,
                            Placeholder = "Multi line",
                        },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Label = "Select",
                        Hint = "Choose a country.",
                        Input = MakeCombo("Select a country", "Vietnam", "United States", "Germany", "Japan"),
                    }
                )
            )
        );

        stack.Add(
            Section(
                "Orientation",
                """
                // Vertical (default) — label sits in a strip above the input
                new Field
                {
                    Label = "Display name",
                    Hint = "Shown on your profile.",
                    Input = new TextBox { Width = 320, Placeholder = "Ada Lovelace" },
                }

                // Horizontal — label moves into a fixed left column beside the input
                new Field
                {
                    Orientation = Orientation.Horizontal,
                    LabelWidth = 120,
                    Label = "Display name",
                    Hint = "Shown on your profile.",
                    Input = new TextBox { Width = 260, Placeholder = "Ada Lovelace" },
                }

                // Stacked horizontal form — every field shares one 120px label column;
                // Center is Horizontal's default, so LabelAlign.Start is the one worth showing explicitly
                new Field
                {
                    Orientation = Orientation.Horizontal,
                    LabelWidth = 120,
                    LabelAlign = LabelAlign.Start,
                    Label = "Email",
                    Required = true,
                    Input = new TextBox { Width = 260, Placeholder = "you@example.com" },
                }

                // LabelTextAlign — Left/Center/Right within the label column. Needs a fixed
                // LabelWidth wider than the label text: an auto-measured column shrink-wraps to
                // the text plus one small FormLabelGap, so the three alignments would barely
                // differ (a few px of slack) instead of visibly separating.
                new Field
                {
                    Orientation = Orientation.Horizontal,
                    LabelWidth = 100,
                    LabelTextAlign = LabelTextAlign.Left,
                    Label = "Left",
                    Input = new TextBox { Width = 200 },
                }
                new Field
                {
                    Orientation = Orientation.Horizontal,
                    LabelWidth = 100,
                    LabelTextAlign = LabelTextAlign.Center,
                    Label = "Center",
                    Input = new TextBox { Width = 200 },
                }
                new Field
                {
                    Orientation = Orientation.Horizontal,
                    LabelWidth = 100,
                    LabelTextAlign = LabelTextAlign.Right,
                    Label = "Right",
                    Input = new TextBox { Width = 200 },
                }
                """,
                FieldRow(
                    new Field
                    {
                        Label = "Display name",
                        Hint = "Shown on your profile.",
                        Input = new TextBox { Width = 320, Placeholder = "Ada Lovelace" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 120,
                        Label = "Display name",
                        Hint = "Shown on your profile.",
                        Input = new TextBox { Width = 260, Placeholder = "Ada Lovelace" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 120,
                        LabelAlign = LabelAlign.Start,
                        Label = "First name",
                        Input = new TextBox { Width = 260, Placeholder = "Ada" },
                    },
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 120,
                        LabelAlign = LabelAlign.Start,
                        Label = "Last name",
                        Input = new TextBox { Width = 260, Placeholder = "Lovelace" },
                    },
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 120,
                        LabelAlign = LabelAlign.Start,
                        Label = "Email",
                        Required = true,
                        Input = new TextBox { Width = 260, Placeholder = "you@example.com" },
                    }
                ),
                FieldRow(
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 100,
                        LabelTextAlign = LabelTextAlign.Left,
                        Label = "Left",
                        Input = new TextBox { Width = 200 },
                    },
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 100,
                        LabelTextAlign = LabelTextAlign.Center,
                        Label = "Center",
                        Input = new TextBox { Width = 200 },
                    },
                    new Field
                    {
                        Orientation = Orientation.Horizontal,
                        LabelWidth = 100,
                        LabelTextAlign = LabelTextAlign.Right,
                        Label = "Right",
                        Input = new TextBox { Width = 200 },
                    }
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 420 };
                card.Add(new Label
                {
                    Text = "Create account",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 600,
                });
                card.Add(new Field
                {
                    Label = "Email",
                    Required = true,
                    Input = new TextBox { Placeholder = "you@example.com" },
                });
                card.Add(new Field
                {
                    Label = "Password",
                    Hint = "At least 8 characters.",
                    Required = true,
                    Input = new PasswordInput { Placeholder = "••••••••" },
                });
                card.Add(new Button
                {
                    Text = "Sign up",
                    Variant = ButtonVariant.Primary,
                });
                """,
                BuildSignupCard()
            )
        );

        return stack;
    }

    private static Control BuildSignupCard()
    {
        var card = new Card { Width = 420 };
        card.Add(
            new Label
            {
                Text = "Create account",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        card.Add(
            new Field
            {
                Label = "Email",
                Required = true,
                Input = new TextBox { Placeholder = "you@example.com" },
            }
        );
        card.Add(
            new Field
            {
                Label = "Password",
                Hint = "At least 8 characters.",
                Required = true,
                Input = new PasswordInput { Placeholder = "••••••••" },
            }
        );
        card.Add(new Button { Text = "Sign up", Variant = ButtonVariant.Primary });
        return card;
    }

    private static ComboBox MakeCombo(string placeholder, params string[] items)
    {
        var combo = new ComboBox { Width = 320, Placeholder = placeholder };
        foreach (var item in items)
            combo.Items.Add(item);
        return combo;
    }

    private static TagsInput WithTags(TagsInput input, params string[] tags)
    {
        foreach (var tag in tags)
            input.AddTag(tag);
        return input;
    }

    private static Control LabelOver(string caption, Control control)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        stack.Add(
            new Label
            {
                Text = caption,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(control);
        return stack;
    }

    private static Control FieldRow(params Control[] items)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        foreach (var item in items)
            stack.Add(item);
        return stack;
    }
}
