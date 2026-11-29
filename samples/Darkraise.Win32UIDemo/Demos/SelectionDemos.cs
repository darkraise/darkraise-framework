namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class SelectionDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("CheckBox", IconKind.CheckSquare, () => Page("CheckBox", "Toggleable checkbox.", BuildCheckBox()));
        yield return new Entry(
            "RadioButton",
            IconKind.CircleDot,
            () => Page("RadioButton", "Single radio choice.", BuildRadioButton())
        );
        yield return new Entry(
            "RadioGroup",
            IconKind.CircleDot,
            () => Page("RadioGroup", "Mutually-exclusive options.", BuildRadioGroup())
        );
        yield return new Entry(
            "ComboBox",
            IconKind.ChevronDown,
            () => Page("ComboBox", "Single-select dropdown.", BuildComboBox())
        );
        yield return new Entry(
            "MultiSelect",
            IconKind.ListChecks,
            () => Page("MultiSelect", "Multi-option dropdown.", BuildMultiSelect())
        );
        yield return new Entry("ListBox", IconKind.List, () => Page("ListBox", "Vertical scrollable list.", BuildListBox()));
        yield return new Entry(
            "SegmentedControl",
            IconKind.Columns3,
            () => Page("SegmentedControl", "Connected pill of options.", BuildSegmented())
        );
        yield return new Entry(
            "CascadeSelect",
            IconKind.ChevronsRight,
            () => Page("CascadeSelect", "Multi-level dropdowns.", BuildCascade())
        );
        yield return new Entry(
            "FilterChip",
            IconKind.Funnel,
            () =>
                Page(
                    "FilterChip",
                    "Standalone pills that toggle, remove or open filter facets in a filter bar.",
                    BuildFilterChip()
                )
        );
    }

    private static Control BuildCheckBox()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new CheckBox { Text = "Unchecked" }
                new CheckBox { Text = "Checked", IsChecked = true }
                new CheckBox { Text = "Indeterminate", IsIndeterminate = true }
                new CheckBox { Text = "Disabled", Enabled = false }
                new CheckBox { Text = "Disabled checked", IsChecked = true, Enabled = false }
                """,
                new CheckBox { Text = "Unchecked" },
                new CheckBox { Text = "Checked", IsChecked = true },
                new CheckBox { Text = "Indeterminate", IsIndeterminate = true },
                new CheckBox { Text = "Disabled", Enabled = false },
                new CheckBox
                {
                    Text = "Disabled checked",
                    IsChecked = true,
                    Enabled = false,
                }
            )
        );

        stack.Add(
            Section(
                "Invalid",
                """
                // The indicator stroke turns Destructive; the error message belongs to a
                // wrapping Field, never inside the control.
                new CheckBox { Text = "Accept the terms to continue", HasError = true }
                """,
                new CheckBox { Text = "Accept the terms to continue", HasError = true }
            )
        );

        stack.Add(
            Section(
                "Busy",
                """
                // The indicator swaps to a 16px spinner in the same footprint; clicks and Space
                // are ignored, and the row does not dim — busy is distinct from disabled.
                new CheckBox { Text = "Enable sync", IsChecked = true, IsBusy = true }
                """,
                new CheckBox
                {
                    Text = "Enable sync",
                    IsChecked = true,
                    IsBusy = true,
                }
            )
        );

        stack.Add(
            Section(
                "ReadOnly (vs Enabled / Disabled)",
                """
                // ReadOnly never toggles — click and Space are both suppressed — but stays focusable
                // and tab-reachable, unlike Disabled. It dims through the same D8 opacity layer as
                // Disabled, at a lighter constant: calmer than Enabled, stronger than Disabled. The
                // indicator's hover/press ladder freezes at rest colors even under the pointer.
                new CheckBox { Text = "Subscribed", IsChecked = true }
                new CheckBox { Text = "Subscribed", IsChecked = true, IsReadOnly = true }
                new CheckBox { Text = "Subscribed", IsChecked = true, Enabled = false }
                """,
                WrapRow(
                    Labeled("Enabled", new CheckBox { Text = "Subscribed", IsChecked = true }),
                    Labeled(
                        "Read-only",
                        new CheckBox
                        {
                            Text = "Subscribed",
                            IsChecked = true,
                            IsReadOnly = true,
                        }
                    ),
                    Labeled(
                        "Disabled",
                        new CheckBox
                        {
                            Text = "Subscribed",
                            IsChecked = true,
                            Enabled = false,
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Three-state (click to cycle)",
                """
                // IsThreeState makes a click cycle unchecked → checked → indeterminate → unchecked.
                new CheckBox { Text = "Cycle me", IsThreeState = true }
                // (Without IsThreeState a click only toggles checked/unchecked; indeterminate stays programmatic.)
                """,
                new CheckBox { Text = "Cycle me (unchecked → checked → indeterminate)", IsThreeState = true }
            )
        );

        stack.Add(
            Section(
                "Indicator sizes",
                """
                new CheckBox { Text = "Small (14)", IsChecked = true, IndicatorSize = 14 }
                new CheckBox { Text = "Default (18)", IsChecked = true }
                new CheckBox { Text = "Large (24)", IsChecked = true, IndicatorSize = 24 }
                """,
                new CheckBox
                {
                    Text = "Small (14)",
                    IsChecked = true,
                    IndicatorSize = 14,
                },
                new CheckBox { Text = "Default (18)", IsChecked = true },
                new CheckBox
                {
                    Text = "Large (24)",
                    IsChecked = true,
                    IndicatorSize = 24,
                }
            )
        );

        stack.Add(
            Section(
                "Size ramp",
                """
                new CheckBox { Text = "Small", IsChecked = true, Size = ControlSize.Sm }
                new CheckBox { Text = "Medium", IsChecked = true, Size = ControlSize.Md }
                new CheckBox { Text = "Large", IsChecked = true, Size = ControlSize.Lg }
                // A manual IndicatorSize always beats the ramp, regardless of Size.
                new CheckBox
                {
                    Text = "Large + manual 30px override",
                    IsChecked = true,
                    Size = ControlSize.Lg,
                    IndicatorSize = 30,
                }
                """,
                new CheckBox
                {
                    Text = "Small",
                    IsChecked = true,
                    Size = ControlSize.Sm,
                },
                new CheckBox
                {
                    Text = "Medium",
                    IsChecked = true,
                    Size = ControlSize.Md,
                },
                new CheckBox
                {
                    Text = "Large",
                    IsChecked = true,
                    Size = ControlSize.Lg,
                },
                new CheckBox
                {
                    Text = "Large + manual 30px override",
                    IsChecked = true,
                    Size = ControlSize.Lg,
                    IndicatorSize = 30,
                }
            )
        );

        var group = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        group.Add(new CheckBox { Text = "Email", IsChecked = true });
        group.Add(new CheckBox { Text = "SMS" });
        group.Add(new CheckBox { Text = "Push notifications", IsChecked = true });
        stack.Add(
            Section(
                "Option group",
                """
                var group = new StackPanel { Gap = StackGap.Sm };
                group.Add(new CheckBox { Text = "Email", IsChecked = true });
                group.Add(new CheckBox { Text = "SMS" });
                group.Add(new CheckBox { Text = "Push notifications", IsChecked = true });
                """,
                group
            )
        );

        var card = new Card { Width = 320 };
        card.Add(
            new Label
            {
                Text = "Notifications",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(new Label { Text = "Choose how we contact you.", TextColor = ThemeColor.Muted });
        card.Add(new CheckBox { Text = "Product updates", IsChecked = true });
        card.Add(new CheckBox { Text = "Weekly digest" });
        card.Add(new CheckBox { Text = "Marketing emails", Enabled = false });
        stack.Add(
            Section(
                "In context",
                """
                var card = new Card { Width = 320 };
                card.Add(new Label
                {
                    Text = "Notifications",
                    FontWeight = 700,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(new Label
                {
                    Text = "Choose how we contact you.",
                    TextColor = ThemeColor.Muted,
                });
                card.Add(new CheckBox { Text = "Product updates", IsChecked = true });
                card.Add(new CheckBox { Text = "Weekly digest" });
                card.Add(new CheckBox { Text = "Marketing emails", Enabled = false });
                """,
                card
            )
        );

        return stack;
    }

    private static Control BuildRadioButton()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
                """
                new RadioButton { Text = "Selected", IsSelected = true }
                new RadioButton { Text = "Unselected" }
                new RadioButton { Text = "Disabled", Enabled = false }
                new RadioButton
                {
                    Text = "Disabled selected",
                    IsSelected = true,
                    Enabled = false,
                }
                """,
                new RadioButton { Text = "Selected", IsSelected = true },
                new RadioButton { Text = "Unselected" },
                new RadioButton { Text = "Disabled", Enabled = false },
                new RadioButton
                {
                    Text = "Disabled selected",
                    IsSelected = true,
                    Enabled = false,
                }
            )
        );

        var grouped = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        grouped.Add(
            new RadioButton
            {
                Text = "Standard shipping",
                GroupName = "shipping",
                IsSelected = true,
            }
        );
        grouped.Add(new RadioButton { Text = "Express shipping", GroupName = "shipping" });
        grouped.Add(new RadioButton { Text = "Overnight shipping", GroupName = "shipping" });
        stack.Add(
            Section(
                "Group (shared GroupName)",
                """
                grouped.Add(new RadioButton
                {
                    Text = "Standard shipping",
                    GroupName = "shipping",
                    IsSelected = true,
                });
                grouped.Add(new RadioButton
                {
                    Text = "Express shipping",
                    GroupName = "shipping",
                });
                grouped.Add(new RadioButton
                {
                    Text = "Overnight shipping",
                    GroupName = "shipping",
                });
                """,
                grouped
            )
        );

        stack.Add(
            Section(
                "Size ramp",
                """
                new RadioButton { Text = "Small", IsSelected = true, Size = ControlSize.Sm }
                new RadioButton { Text = "Medium", IsSelected = true, Size = ControlSize.Md }
                new RadioButton { Text = "Large", IsSelected = true, Size = ControlSize.Lg }
                // A manual IndicatorSize always beats the ramp, regardless of Size — per-option,
                // not group-propagated (a RadioGroup does not push Size to its options).
                new RadioButton
                {
                    Text = "Large + manual 30px override",
                    IsSelected = true,
                    Size = ControlSize.Lg,
                    IndicatorSize = 30,
                }
                """,
                new RadioButton
                {
                    Text = "Small",
                    IsSelected = true,
                    Size = ControlSize.Sm,
                },
                new RadioButton
                {
                    Text = "Medium",
                    IsSelected = true,
                    Size = ControlSize.Md,
                },
                new RadioButton
                {
                    Text = "Large",
                    IsSelected = true,
                    Size = ControlSize.Lg,
                },
                new RadioButton
                {
                    Text = "Large + manual 30px override",
                    IsSelected = true,
                    Size = ControlSize.Lg,
                    IndicatorSize = 30,
                }
            )
        );

        return stack;
    }

    private static Control BuildRadioGroup()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var density = new RadioGroup();
        density.AddOption("Comfortable", "comfortable");
        density.AddOption("Compact", "compact");
        density.AddOption("Default", "default");
        stack.Add(
            Section(
                "Vertical options",
                """
                var density = new RadioGroup();
                density.AddOption("Comfortable", "comfortable");
                density.AddOption("Compact", "compact");
                density.AddOption("Default", "default");
                """,
                density
            )
        );

        var invalidGroup = new RadioGroup { HasError = true };
        invalidGroup.AddOption("Standard shipping", "standard");
        invalidGroup.AddOption("Express shipping", "express");
        stack.Add(
            Section(
                "Invalid (interactive — selecting clears it)",
                """
                // Unselected indicators take a Destructive stroke; the flag clears the moment a
                // selection is made. The message belongs to a wrapping Field, never inside.
                var shipping = new RadioGroup { HasError = true };
                shipping.AddOption("Standard shipping", "standard");
                shipping.AddOption("Express shipping", "express");
                """,
                invalidGroup
            )
        );

        var plan = new RadioGroup();
        plan.AddOption("Free — $0/mo", "free");
        plan.AddOption("Pro — $12/mo", "pro");
        plan.AddOption("Enterprise — contact us", "enterprise");
        stack.Add(
            Section(
                "In context (plan picker)",
                """
                var plan = new RadioGroup();
                plan.AddOption("Free — $0/mo", "free");
                plan.AddOption("Pro — $12/mo", "pro");
                plan.AddOption("Enterprise — contact us", "enterprise");

                var card = new Card { Width = 320 };
                card.Add(new Label
                {
                    Text = "Choose a plan",
                    FontWeight = 700,
                    FontSizeKind = FontSize.Lg,
                });
                card.Add(plan);
                """,
                WrapInCard("Choose a plan", plan)
            )
        );

        return stack;
    }

    private static Control BuildComboBox()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var placeholder = new ComboBox { Width = 220, Placeholder = "Select a fruit" };
        placeholder.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        stack.Add(
            Section(
                "Placeholder",
                """
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit" };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                """,
                placeholder
            )
        );

        var selected = new ComboBox { Width = 220, Placeholder = "Select a fruit" };
        selected.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        selected.SelectedIndex = 1;
        stack.Add(
            Section(
                "With selection",
                """
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit" };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                combo.SelectedIndex = 1;
                """,
                selected
            )
        );

        var disabled = new ComboBox
        {
            Width = 220,
            Placeholder = "Disabled",
            Enabled = false,
        };
        disabled.Items.AddRange(["One", "Two"]);
        stack.Add(
            Section(
                "Disabled",
                """
                var combo = new ComboBox
                {
                    Width = 220,
                    Placeholder = "Disabled",
                    Enabled = false,
                };
                combo.Items.AddRange(["One", "Two"]);
                """,
                disabled
            )
        );

        var invalidCombo = new ComboBox
        {
            Width = 220,
            Placeholder = "Select a fruit",
            HasError = true,
        };
        invalidCombo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        stack.Add(
            Section(
                "Invalid",
                """
                // Destructive 1px border (outranking focus/hover) + a destructive keyboard halo;
                // the error message belongs to a wrapping Field, never inside the trigger.
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit", HasError = true };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                """,
                invalidCombo
            )
        );

        var busyCombo = new ComboBox
        {
            Width = 220,
            Placeholder = "Select a fruit",
            IsBusy = true,
        };
        stack.Add(
            Section(
                "Busy",
                """
                // The chevron swaps to a 16px spinner and the trigger ignores input while the
                // options load (an already-open dropdown shows 3 static skeleton rows). The
                // trigger does not dim — busy is distinct from disabled.
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit", IsBusy = true };
                """,
                busyCombo
            )
        );

        var readOnlyEnabled = new ComboBox { Width = 200, Placeholder = "Select a fruit" };
        readOnlyEnabled.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        readOnlyEnabled.SelectedIndex = 1;

        var readOnlyCombo = new ComboBox
        {
            Width = 200,
            Placeholder = "Select a fruit",
            IsReadOnly = true,
        };
        readOnlyCombo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        readOnlyCombo.SelectedIndex = 1;

        var readOnlyDisabled = new ComboBox
        {
            Width = 200,
            Placeholder = "Select a fruit",
            Enabled = false,
        };
        readOnlyDisabled.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        readOnlyDisabled.SelectedIndex = 1;

        stack.Add(
            Section(
                "ReadOnly (vs Enabled / Disabled)",
                """
                // ReadOnly never opens — click, Enter, Space, and the arrow keys are all suppressed —
                // but stays focusable and tab-reachable, unlike Disabled. It dims through the same D8
                // opacity layer as Disabled, at a lighter constant: calmer than Enabled, stronger than
                // Disabled.
                var combo = new ComboBox { Width = 200, Placeholder = "Select a fruit", IsReadOnly = true };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                combo.SelectedIndex = 1;
                """,
                WrapRow(
                    Labeled("Enabled", readOnlyEnabled),
                    Labeled("Read-only", readOnlyCombo),
                    Labeled("Disabled", readOnlyDisabled)
                )
            )
        );

        var many = new ComboBox { Width = 220, Placeholder = "Select a month" };
        many.Items.AddRange([
            "January",
            "February",
            "March",
            "April",
            "May",
            "June",
            "July",
            "August",
            "September",
            "October",
            "November",
            "December",
        ]);
        stack.Add(
            Section(
                "Many items (scrolls)",
                """
                var combo = new ComboBox { Width = 220, Placeholder = "Select a month" };
                combo.Items.AddRange(["January", "February", "March", /* … */ "December"]);
                """,
                many
            )
        );

        var huge = new ComboBox
        {
            Width = 220,
            Placeholder = "Select an item",
            MaxVisibleItems = 8,
        };
        for (int i = 0; i < 2000; i++)
            huge.Items.Add($"Option {i:D4}");
        stack.Add(
            Section(
                "Large list (2,000 items — windowed paint)",
                """
                var combo = new ComboBox
                {
                    Width = 220,
                    Placeholder = "Select an item",
                    MaxVisibleItems = 8,
                };
                for (int i = 0; i < 2000; i++)
                    combo.Items.Add($"Option {i:D4}");
                // Windowed paint renders only the visible 8 rows; scrolling remains instant
                // even with thousands of items. MaxVisibleItems caps the dropdown height.
                """,
                huge
            )
        );

        var field = new Field
        {
            Label = "Country",
            Hint = "Used for billing.",
            Required = true,
            Input = BuildCountryCombo(),
        };
        stack.Add(
            Section(
                "In context (field)",
                """
                var combo = new ComboBox { Width = 320, Placeholder = "Select a country" };
                combo.Items.AddRange(["United States", "Canada", "Mexico", "United Kingdom"]);

                var field = new Field
                {
                    Label = "Country",
                    Hint = "Used for billing.",
                    Required = true,
                    Input = combo,
                };
                """,
                field
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit" };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                return combo;
            })
        );

        return stack;
    }

    private static ComboBox BuildCountryCombo()
    {
        var cb = new ComboBox { Width = 320, Placeholder = "Select a country" };
        cb.Items.AddRange(["United States", "Canada", "Mexico", "United Kingdom"]);
        return cb;
    }

    // A small muted caption above a control, used to label each swatch in a side-by-side comparison row.
    private static Control Labeled(string label, Control content)
    {
        var s = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        s.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        s.Add(content);
        return s;
    }

    private static Control BuildMultiSelect()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var empty = new MultiSelect { Width = 320, Placeholder = "Select colors" };
        empty.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        stack.Add(
            Section(
                "Empty (placeholder)",
                """
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors" };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                """,
                empty
            )
        );

        var some = new MultiSelect { Width = 320, Placeholder = "Select colors" };
        some.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        some.Select(0);
        some.Select(2);
        stack.Add(
            Section(
                "Some selected (tags)",
                """
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors" };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                select.Select(0);
                select.Select(2);
                """,
                some
            )
        );

        var overflow = new MultiSelect { Width = 280, Placeholder = "Select tags" };
        overflow.Items.AddRange(["Design", "Engineering", "Marketing", "Sales", "Support", "Finance"]);
        overflow.SelectAll();
        stack.Add(
            Section(
                "Many selected (overflow badge)",
                """
                var select = new MultiSelect { Width = 280, Placeholder = "Select tags" };
                select.Items.AddRange([
                    "Design", "Engineering", "Marketing",
                    "Sales", "Support", "Finance",
                ]);
                select.SelectAll();
                """,
                overflow
            )
        );

        var disabled = new MultiSelect
        {
            Width = 320,
            Placeholder = "Disabled",
            Enabled = false,
        };
        disabled.Items.AddRange(["A", "B", "C"]);
        disabled.Select(0);
        stack.Add(
            Section(
                "Disabled",
                """
                var select = new MultiSelect
                {
                    Width = 320,
                    Placeholder = "Disabled",
                    Enabled = false,
                };
                select.Items.AddRange(["A", "B", "C"]);
                select.Select(0);
                """,
                disabled
            )
        );

        var invalidSelect = new MultiSelect
        {
            Width = 320,
            Placeholder = "Select colors",
            HasError = true,
        };
        invalidSelect.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        stack.Add(
            Section(
                "Invalid",
                """
                // As ComboBox: Destructive 1px border (outranking focus/hover) + destructive
                // keyboard halo; the message belongs to a wrapping Field, never the trigger.
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors", HasError = true };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                """,
                invalidSelect
            )
        );

        var busySelect = new MultiSelect { Width = 320, IsBusy = true };
        busySelect.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        busySelect.Select(0);
        busySelect.Select(2);
        stack.Add(
            Section(
                "Busy",
                """
                // The chevron swaps to a 16px spinner; open keys, chip keys, and chip-remove
                // clicks are all ignored while the trigger keeps focus. No dim — busy is
                // distinct from disabled.
                var select = new MultiSelect { Width = 320, IsBusy = true };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                select.Select(0);
                select.Select(2);
                """,
                busySelect
            )
        );

        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors" };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                select.Select(0);
                select.Select(2);
                return select;
            })
        );

        return stack;
    }

    private static Control BuildListBox()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var single = new ListBox { Width = 240, Height = 160 };
        single.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
        single.SelectedIndex = 1;
        stack.Add(
            Section(
                "Single selection (preselected)",
                """
                var list = new ListBox { Width = 240, Height = 160 };
                list.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
                list.SelectedIndex = 1;
                """,
                single
            )
        );

        var multi = new ListBox
        {
            Width = 240,
            Height = 160,
            SelectionMode = ListSelectionMode.Multiple,
        };
        multi.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
        multi.SelectedIndices.Add(0);
        multi.SelectedIndices.Add(2);
        stack.Add(
            Section(
                "Multiple selection",
                """
                var list = new ListBox
                {
                    Width = 240,
                    Height = 160,
                    SelectionMode = ListSelectionMode.Multiple,
                };
                list.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
                list.SelectedIndices.Add(0);
                list.SelectedIndices.Add(2);
                """,
                multi
            )
        );

        var typeAhead = new ListBox
        {
            Width = 240,
            Height = 160,
            TypeAhead = true,
        };
        typeAhead.Items.AddRange(["Apricot", "Banana", "Blackberry", "Blueberry", "Cherry", "Cranberry", "Date", "Fig"]);
        typeAhead.SelectedIndex = 0;
        stack.Add(
            Section(
                "Type-ahead (focus the list, then type \"bl\" or press B repeatedly)",
                """
                var list = new ListBox
                {
                    Width = 240,
                    Height = 160,
                    TypeAhead = true,
                };
                list.Items.AddRange(["Apricot", "Banana", "Blackberry", "Blueberry", "Cherry", "Cranberry", "Date", "Fig"]);
                list.SelectedIndex = 0;
                """,
                typeAhead
            )
        );

        var borderless = new ListBox
        {
            Width = 240,
            Height = 140,
            ShowBorder = false,
        };
        borderless.Items.AddRange(["Inbox", "Drafts", "Sent", "Spam", "Trash"]);
        borderless.SelectedIndex = 0;
        stack.Add(
            Section(
                "No border",
                """
                var list = new ListBox { Width = 240, Height = 140, ShowBorder = false };
                list.Items.AddRange(["Inbox", "Drafts", "Sent", "Spam", "Trash"]);
                list.SelectedIndex = 0;
                """,
                borderless
            )
        );

        var grouped = new ListBox
        {
            Width = 240,
            Height = 160,
            IsItemHoverable = index => index is not (0 or 3),
        };
        grouped.Items.AddRange(["Fruit", "Apple", "Pear", "Vegetables", "Leek", "Onion"]);
        grouped.SelectedIndex = 1;
        stack.Add(
            Section(
                "Rows the pointer skips (group headers)",
                """
                var list = new ListBox { Width = 240, Height = 160, IsItemHoverable = index => index is not (0 or 3) };
                list.Items.AddRange(["Fruit", "Apple", "Pear", "Vegetables", "Leek", "Onion"]);
                list.SelectedIndex = 1;
                """,
                grouped
            )
        );

        var tall = new ListBox
        {
            Width = 280,
            Height = 200,
            ItemHeight = 40,
        };
        tall.Items.AddRange([
            "Profile",
            "Account",
            "Appearance",
            "Notifications",
            "Privacy",
            "Security",
            "Advanced",
            "Billing",
            "Integrations",
            "API Keys",
            "Team Members",
            "Audit Log",
            "Webhooks",
            "Localization",
            "Accessibility",
            "Keyboard Shortcuts",
            "Backups",
            "Danger Zone",
            "About",
        ]);
        stack.Add(
            Section(
                "Custom item height + scroll",
                """
                var list = new ListBox { Width = 280, Height = 200, ItemHeight = 40 };
                list.Items.AddRange([
                    "Profile", "Account", "Appearance", "Notifications", "Privacy",
                    "Security", "Advanced", "Billing", "Integrations", "API Keys",
                    "Team Members", "Audit Log", "Webhooks", "Localization",
                    "Accessibility", "Keyboard Shortcuts", "Backups", "Danger Zone",
                    "About",
                ]);
                // 19 items in a 200px box → wheel-scrolls ~600px.
                """,
                tall
            )
        );

        var large = new ListBox { Width = 320, Height = 240 };
        for (int i = 0; i < 5000; i++)
            large.Items.Add($"Item {i:D4}");
        stack.Add(
            Section(
                "Large list (5,000 items — windowed paint)",
                """
                var list = new ListBox { Width = 320, Height = 240 };
                for (int i = 0; i < 5000; i++)
                    list.Items.Add($"Item {i:D4}");
                // Windowed paint renders only visible rows; scrolling remains instant
                // even with thousands of items — no virtualization overhead.
                """,
                large
            )
        );

        var invalidList = new ListBox
        {
            Width = 240,
            Height = 120,
            HasError = true,
        };
        invalidList.Items.AddRange(["Apples", "Bananas", "Cherries"]);
        stack.Add(
            Section(
                "Invalid",
                """
                // The container border turns Destructive (outranking the focus border); the
                // message belongs to a wrapping Field, never inside the frame.
                var list = new ListBox { Width = 240, Height = 120, HasError = true };
                list.Items.AddRange(["Apples", "Bananas", "Cherries"]);
                """,
                invalidList
            )
        );

        var busyList = new ListBox
        {
            Width = 240,
            Height = 120,
            IsBusy = true,
        };
        busyList.Items.AddRange(["Apples", "Bananas", "Cherries"]);
        stack.Add(
            Section(
                "Busy",
                """
                // Rows are replaced by static skeleton rows in the same frame and footprint;
                // selection keys, clicks, and scroll are ignored while the data loads.
                var list = new ListBox { Width = 240, Height = 120, IsBusy = true };
                list.Items.AddRange(["Apples", "Bananas", "Cherries"]);
                """,
                busyList
            )
        );

        stack.Add(BuildHostedItemControls());

        stack.Add(
            BorderOptionsShowcase(
                () =>
                {
                    var list = new ListBox { Width = 240, Height = 160 };
                    list.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
                    list.SelectedIndex = 1;
                    return list;
                },
                null
            )
        );

        return stack;
    }

    private static Control BuildFilterChip()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Filter (toggle, several at once)",
                """
                View.FilterChipGroup(false,
                    new FilterChip { Text = "Images", Count = 12 },
                    new FilterChip { Text = "Audio", Count = 3 },
                    new FilterChip { Text = "Video", IsSelected = true })
                """,
                View.FilterChipGroup(
                    false,
                    new FilterChip { Text = "Images", Count = 12 },
                    new FilterChip { Text = "Audio", Count = 3 },
                    new FilterChip { Text = "Video", IsSelected = true }
                )
            )
        );

        stack.Add(
            Section(
                "Choice (one selected, arrows move)",
                """
                View.FilterChipGroup(true,
                    new FilterChip { Text = "All", Mode = FilterChipMode.Choice, IsSelected = true, Count = 15 },
                    new FilterChip { Text = "Images", Mode = FilterChipMode.Choice, Count = 12 },
                    new FilterChip { Text = "Audio", Mode = FilterChipMode.Choice, Count = 3 })
                """,
                View.FilterChipGroup(
                    true,
                    new FilterChip
                    {
                        Text = "All",
                        Mode = FilterChipMode.Choice,
                        IsSelected = true,
                        Count = 15,
                    },
                    new FilterChip
                    {
                        Text = "Images",
                        Mode = FilterChipMode.Choice,
                        Count = 12,
                    },
                    new FilterChip
                    {
                        Text = "Audio",
                        Mode = FilterChipMode.Choice,
                        Count = 3,
                    }
                )
            )
        );

        var active = new FilterChipGroup();
        string[] filters = ["Owner: Alice", "Type: PNG", "Size: Large"];
        void RestoreFilters()
        {
            foreach (var label in filters.Where(label => active.Chips.All(chip => chip.Text != label)))
            {
                var chip = new FilterChip { Text = label, Mode = FilterChipMode.Removable };
                chip.RemoveRequested += () => active.RemoveChip(chip);
                active.AddChip(chip);
            }
        }
        RestoreFilters();
        var restore = new Button
        {
            Text = "Restore filters",
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Sm,
        };
        restore.Click += RestoreFilters;
        stack.Add(
            Section(
                "Removable (active filters)",
                """
                var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
                chip.RemoveRequested += () => group.RemoveChip(chip);
                group.AddChip(chip);
                """,
                active,
                restore
            )
        );

        var owner = new FilterChip
        {
            Text = "Owner: Alice",
            Mode = FilterChipMode.Dropdown,
            Menu = new DropdownMenu(),
        };
        owner.Menu!.AddItem("Alice", null, () => owner.Text = "Owner: Alice");
        owner.Menu.AddItem("Bob", null, () => owner.Text = "Owner: Bob");
        stack.Add(
            Section(
                "Assist and dropdown",
                """
                new FilterChip { Text = "Add filter", Mode = FilterChipMode.Assist, Icon = IconKind.Funnel }
                new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Dropdown, Menu = menu }
                """,
                WrapRow(
                    new FilterChip
                    {
                        Text = "Add filter",
                        Mode = FilterChipMode.Assist,
                        Icon = IconKind.Funnel,
                    },
                    owner
                )
            )
        );

        stack.Add(
            Section(
                "States",
                """
                new FilterChip { Text = "Disabled", Enabled = false }
                new FilterChip { Text = "Disabled, selected", IsSelected = true, Enabled = false }
                new FilterChip { Text = "Loading", IsBusy = true }
                """,
                WrapRow(
                    new FilterChip { Text = "Disabled", Enabled = false },
                    new FilterChip
                    {
                        Text = "Disabled, selected",
                        IsSelected = true,
                        Enabled = false,
                    },
                    new FilterChip { Text = "Loading", IsBusy = true }
                )
            )
        );

        stack.Add(
            Section(
                "Dense (toolbar rows)",
                """
                new FilterChip { Text = "Mine", Dense = true, IsSelected = true }
                """,
                WrapRow(
                    new FilterChip
                    {
                        Text = "Mine",
                        Dense = true,
                        IsSelected = true,
                    },
                    new FilterChip { Text = "Starred", Dense = true },
                    new FilterChip { Text = "Shared", Dense = true }
                )
            )
        );
        return stack;
    }

    private static Control BuildHostedItemControls()
    {
        (string Name, int Progress, string State)[] tasks =
        [
            ("Export data", 82, "Running"),
            ("Sync mailbox", 45, "Running"),
            ("Reindex search", 100, "Done"),
            ("Backup volume", 12, "Queued"),
            ("Purge cache", 67, "Running"),
            ("Rotate keys", 30, "Queued"),
        ];

        var runStatus = new Label { Text = "Click Run on any row.", TextColor = ThemeColor.Muted };
        var insetNote = new Label
        {
            Text =
                "Hosted content is inset from the row edge by SpacingSm/SpacingXs — switch density in Theme Settings to see it move live.",
            TextColor = ThemeColor.Muted,
        };

        var list = new ListBox
        {
            Width = 380,
            Height = 200,
            ItemHeight = 44,
        };
        foreach (var task in tasks)
            list.Items.Add(task.Name);

        list.ItemControl = index =>
        {
            var task = tasks[index];
            var row = new LPC.Inline { Gap = LPC.StackGap.Sm };
            row.Add(new Label { Text = task.Name, Width = 120 });
            row.Add(
                new ProgressBar
                {
                    Value = task.Progress,
                    Width = 90,
                    Height = 8,
                }
            );
            row.Add(
                new Badge
                {
                    Text = task.State,
                    Variant = task.State switch
                    {
                        "Done" => Badge.BadgeVariant.Green,
                        "Running" => Badge.BadgeVariant.Amber,
                        _ => Badge.BadgeVariant.Secondary,
                    },
                    Size = Badge.BadgeSize.Sm,
                }
            );
            var run = new Button
            {
                Text = "Run",
                Width = 60,
                Height = 28,
            };
            run.Command = new Darkraise.Mvvm.RelayCommand(() => runStatus.Text = $"Ran: {task.Name}");
            row.Add(run);
            return row;
        };

        return Section(
            "Hosted item controls (live, clickable rows)",
            """
            // ItemControl hosts a LIVE control per row — realized lazily per visible row,
            // keyed by INDEX, pruned on paint, and disposed on clear/dispose. It wins over
            // ItemTemplate. Clicks route straight to the hosted control: the Run button fires
            // its Command exactly where it is drawn. Both hosted paths (ItemControl and
            // ItemTemplate) are inset from the row edge by the density-tracked SpacingSm
            // (horizontal) / SpacingXs (vertical) tokens — switching density moves the inset
            // live, the same as every other density-tracked spacing in the framework.
            var list = new ListBox { Width = 380, Height = 200, ItemHeight = 44 };
            list.Items.AddRange(taskNames);
            list.ItemControl = index =>
            {
                var task = tasks[index];
                var row = new Inline { Gap = StackGap.Sm };
                row.Add(new Label { Text = task.Name, Width = 120 });
                row.Add(new ProgressBar { Value = task.Progress, Width = 90, Height = 8 });
                row.Add(new Badge { Text = task.State, Variant = /* by state */, Size = BadgeSize.Sm });
                var run = new Button { Text = "Run", Width = 60, Height = 28 };
                run.Command = new RelayCommand(() => status.Text = $"Ran: {task.Name}");
                row.Add(run);
                return row;
            };
            """,
            runStatus,
            insetNote,
            list
        );
    }

    private static Control BuildSegmented()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var filled = new SegmentedControl { Width = 320, Variant = SegmentedVariant.Filled };
        filled.Items.Add("Day");
        filled.Items.Add("Week");
        filled.Items.Add("Month");
        filled.Items.Add("Year");
        filled.SelectedIndex = 1;
        stack.Add(
            Section(
                "Filled variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 320,
                    Variant = SegmentedVariant.Filled,
                };
                segmented.Items.Add("Day");
                segmented.Items.Add("Week");
                segmented.Items.Add("Month");
                segmented.Items.Add("Year");
                segmented.SelectedIndex = 1;
                """,
                filled
            )
        );

        var outlined = new SegmentedControl { Width = 320, Variant = SegmentedVariant.Outlined };
        outlined.Items.Add("Day");
        outlined.Items.Add("Week");
        outlined.Items.Add("Month");
        outlined.Items.Add("Year");
        outlined.SelectedIndex = 1;
        stack.Add(
            Section(
                "Outlined variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 320,
                    Variant = SegmentedVariant.Outlined,
                };
                segmented.Items.Add("Day");
                segmented.Items.Add("Week");
                segmented.Items.Add("Month");
                segmented.Items.Add("Year");
                segmented.SelectedIndex = 1;
                """,
                outlined
            )
        );

        var elevated = new SegmentedControl { Width = 320, Variant = SegmentedVariant.Elevated };
        elevated.Items.Add("Compact");
        elevated.Items.Add("Comfortable");
        elevated.Items.Add("Spacious");
        elevated.SelectedIndex = 1;
        stack.Add(
            Section(
                "Elevated variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 320,
                    Variant = SegmentedVariant.Elevated,
                };
                segmented.Items.Add("Compact");
                segmented.Items.Add("Comfortable");
                segmented.Items.Add("Spacious");
                segmented.SelectedIndex = 1;
                """,
                elevated
            )
        );

        var elevatedOutline = new SegmentedControl { Width = 320, Variant = SegmentedVariant.ElevatedOutline };
        elevatedOutline.Items.Add("Compact");
        elevatedOutline.Items.Add("Comfortable");
        elevatedOutline.Items.Add("Spacious");
        elevatedOutline.SelectedIndex = 1;
        stack.Add(
            Section(
                "ElevatedOutline variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 320,
                    Variant = SegmentedVariant.ElevatedOutline,
                };
                segmented.Items.Add("Compact");
                segmented.Items.Add("Comfortable");
                segmented.Items.Add("Spacious");
                segmented.SelectedIndex = 1;
                """,
                elevatedOutline
            )
        );

        stack.Add(
            Section(
                "Sizes",
                """
                SegmentedControl Sized(FontSize size, int width)
                {
                    var s = new SegmentedControl { Width = width, SizeVariant = size };
                    s.Items.Add("Left");
                    s.Items.Add("Center");
                    s.Items.Add("Right");
                    s.SelectedIndex = 0;
                    return s;
                }

                Sized(FontSize.Sm, 280);
                Sized(FontSize.Md, 280);
                Sized(FontSize.Lg, 280);
                """,
                BuildSizedSegment(FontSize.Sm, 280),
                BuildSizedSegment(FontSize.Md, 280),
                BuildSizedSegment(FontSize.Lg, 280)
            )
        );

        var icons = new SegmentedControl { Width = 240 };
        icons.AddItem("List", IconKind.List);
        icons.AddItem("Grid", IconKind.Grid3x3);
        icons.SelectedIndex = 0;
        stack.Add(
            Section(
                "With icons",
                """
                var segmented = new SegmentedControl { Width = 240 };
                segmented.AddItem("List", IconKind.List);
                segmented.AddItem("Grid", IconKind.Grid3x3);
                segmented.SelectedIndex = 0;
                """,
                icons
            )
        );

        var vertical = new SegmentedControl { Width = 160, Orientation = Orientation.Vertical };
        vertical.Items.Add("Overview");
        vertical.Items.Add("Activity");
        vertical.Items.Add("Settings");
        vertical.SelectedIndex = 0;
        stack.Add(
            Section(
                "Vertical Filled variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 160,
                    Orientation = Orientation.Vertical,
                };
                segmented.Items.Add("Overview");
                segmented.Items.Add("Activity");
                segmented.Items.Add("Settings");
                segmented.SelectedIndex = 0;
                """,
                vertical
            )
        );

        var verticalOutlined = new SegmentedControl
        {
            Width = 160,
            Orientation = Orientation.Vertical,
            Variant = SegmentedVariant.Outlined,
        };
        verticalOutlined.Items.Add("Overview");
        verticalOutlined.Items.Add("Activity");
        verticalOutlined.Items.Add("Settings");
        verticalOutlined.SelectedIndex = 0;
        stack.Add(
            Section(
                "Vertical Outlined variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 160,
                    Orientation = Orientation.Vertical,
                    Variant = SegmentedVariant.Outlined,
                };
                segmented.Items.Add("Overview");
                segmented.Items.Add("Activity");
                segmented.Items.Add("Settings");
                segmented.SelectedIndex = 0;
                """,
                verticalOutlined
            )
        );

        var verticalElevated = new SegmentedControl
        {
            Width = 160,
            Orientation = Orientation.Vertical,
            Variant = SegmentedVariant.Elevated,
        };
        verticalElevated.Items.Add("Compact");
        verticalElevated.Items.Add("Comfortable");
        verticalElevated.Items.Add("Spacious");
        verticalElevated.SelectedIndex = 1;
        stack.Add(
            Section(
                "Vertical Elevated variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 160,
                    Orientation = Orientation.Vertical,
                    Variant = SegmentedVariant.Elevated,
                };
                segmented.Items.Add("Compact");
                segmented.Items.Add("Comfortable");
                segmented.Items.Add("Spacious");
                segmented.SelectedIndex = 1;
                """,
                verticalElevated
            )
        );

        var verticalElevatedOutline = new SegmentedControl
        {
            Width = 160,
            Orientation = Orientation.Vertical,
            Variant = SegmentedVariant.ElevatedOutline,
        };
        verticalElevatedOutline.Items.Add("Compact");
        verticalElevatedOutline.Items.Add("Comfortable");
        verticalElevatedOutline.Items.Add("Spacious");
        verticalElevatedOutline.SelectedIndex = 1;
        stack.Add(
            Section(
                "Vertical ElevatedOutline variant",
                """
                var segmented = new SegmentedControl
                {
                    Width = 160,
                    Orientation = Orientation.Vertical,
                    Variant = SegmentedVariant.ElevatedOutline,
                };
                segmented.Items.Add("Compact");
                segmented.Items.Add("Comfortable");
                segmented.Items.Add("Spacious");
                segmented.SelectedIndex = 1;
                """,
                verticalElevatedOutline
            )
        );

        stack.Add(
            Section(
                "Vertical Sizes",
                """
                SegmentedControl VerticalSized(FontSize size)
                {
                    var s = new SegmentedControl
                    {
                        Width = 160,
                        Orientation = Orientation.Vertical,
                        SizeVariant = size,
                    };
                    s.Items.Add("Small");
                    s.Items.Add("Medium");
                    s.Items.Add("Large");
                    s.SelectedIndex = 0;
                    return s;
                }

                VerticalSized(FontSize.Sm);
                VerticalSized(FontSize.Md);
                VerticalSized(FontSize.Lg);
                """,
                BuildVerticalSizedSegment(FontSize.Sm),
                BuildVerticalSizedSegment(FontSize.Md),
                BuildVerticalSizedSegment(FontSize.Lg)
            )
        );

        var verticalIcons = new SegmentedControl { Width = 160, Orientation = Orientation.Vertical };
        verticalIcons.AddItem("List", IconKind.List);
        verticalIcons.AddItem("Grid", IconKind.Grid3x3);
        verticalIcons.AddItem("Kanban", IconKind.LayoutGrid);
        verticalIcons.SelectedIndex = 0;
        stack.Add(
            Section(
                "Vertical With icons",
                """
                var segmented = new SegmentedControl { Width = 160, Orientation = Orientation.Vertical };
                segmented.AddItem("List", IconKind.List);
                segmented.AddItem("Grid", IconKind.Grid3x3);
                segmented.AddItem("Kanban", IconKind.LayoutGrid);
                segmented.SelectedIndex = 0;
                """,
                verticalIcons
            )
        );

        return stack;
    }

    private static SegmentedControl BuildSizedSegment(FontSize size, int width)
    {
        var s = new SegmentedControl { Width = width, SizeVariant = size };
        s.Items.Add("Left");
        s.Items.Add("Center");
        s.Items.Add("Right");
        s.SelectedIndex = 0;
        return s;
    }

    private static SegmentedControl BuildVerticalSizedSegment(FontSize size)
    {
        var s = new SegmentedControl
        {
            Width = 160,
            Orientation = Orientation.Vertical,
            SizeVariant = size,
        };
        s.Items.Add("Small");
        s.Items.Add("Medium");
        s.Items.Add("Large");
        s.SelectedIndex = 0;
        return s;
    }

    private static Control BuildCascade()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var region = BuildRegionCityDistrict();
        stack.Add(
            Section(
                "Region → city → district",
                """
                var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a location" };

                var downtown = new CascadeNode("Downtown");
                var uptown = new CascadeNode("Uptown");
                var newYork = new CascadeNode("New York");
                newYork.Children.AddRange([downtown, uptown]);
                var losAngeles = new CascadeNode("Los Angeles");
                losAngeles.Children.Add(new CascadeNode("Hollywood"));
                var unitedStates = new CascadeNode("United States");
                unitedStates.Children.AddRange([newYork, losAngeles]);

                var toronto = new CascadeNode("Toronto");
                var canada = new CascadeNode("Canada");
                canada.Children.Add(toronto);

                cascade.Roots.AddRange([unitedStates, canada]);
                cascade.SelectedNode = downtown; // deep-opens to New York's level on reopen
                // Back out a level (or two): "New York" and "United States" are on-path
                // ancestors of Downtown — each reads with the selection fill, a check glyph
                // left of its chevron, and Primary text, never color alone.
                """,
                region
            )
        );

        var catalog = BuildLazyCatalog();
        stack.Add(
            Section(
                "Lazy branch (LoadChildren, invoked once and cached)",
                """
                var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a product" };
                var electronics = new CascadeNode("Electronics") { HasLazyChildren = true };
                var clothing = new CascadeNode("Clothing") { HasLazyChildren = true };
                cascade.Roots.AddRange([electronics, clothing]);

                // Invoked once per branch, the first time the user drills into it — the
                // returned children are cached onto CascadeNode.Children.
                cascade.LoadChildren = branch => branch.Text switch
                {
                    "Electronics" => [new CascadeNode("Phones"), new CascadeNode("Laptops")],
                    "Clothing" => [new CascadeNode("Tops"), new CascadeNode("Shoes")],
                    _ => [],
                };
                """,
                catalog
            )
        );

        var priority = BuildAllowBranchSelection();
        stack.Add(
            Section(
                "AllowBranchSelection (branch rows commit; chevron zone still drills)",
                """
                var cascade = new CascadeSelect
                {
                    Width = 320,
                    Placeholder = "Select a priority scope",
                    AllowBranchSelection = true,
                };

                var allEngineering = new CascadeNode("All of Engineering"); // the "prefer an explicit leaf" pattern
                var engineering = new CascadeNode("Engineering");
                engineering.Children.AddRange([allEngineering, new CascadeNode("Frontend"), new CascadeNode("Backend")]);

                cascade.Roots.AddRange([engineering, new CascadeNode("Design"), new CascadeNode("Marketing")]);
                // Enter (or a click outside the chevron) on "Engineering" itself now commits it;
                // clicking its chevron, or pressing Right, still drills into Frontend/Backend.
                """,
                priority
            )
        );

        var drillStability = BuildDrillStability();
        stack.Add(
            Section(
                "Drill stability (row height stays constant while the panel resizes)",
                """
                // Widest row-count swing on this page: a 2-row level next to a 9-row one, so the
                // Unfold easing sweeps the popup's height across a large range in both directions.
                // Drill in and back out repeatedly and watch a single row: its height, its text
                // baseline and the text's sharpness must not change. They used to — the popup's
                // Direct2D surface was created once at the opening size and never resized with the
                // window, and a mismatched surface is PRESENTED SCALED rather than clipped, so the
                // whole panel stretched on the way in and squashed on the way back.
                var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a floor" };

                var tower = new CascadeNode("Tower"); // 9 rows
                tower.Children.AddRange(Enumerable.Range(1, 9).Select(i => new CascadeNode($"Floor {i}")));

                var annex = new CascadeNode("Annex"); // 2 rows — the other end of the swing
                annex.Children.AddRange([new CascadeNode("Ground"), new CascadeNode("Mezzanine")]);

                cascade.Roots.AddRange([tower, annex]);
                """,
                drillStability
            )
        );

        var autoFlip = BuildDeepAutoFlip();
        stack.Add(
            Section(
                "Auto-flip above the trigger (open near the window bottom, then drill)",
                """
                // Placed last so its trigger sits near the window bottom: with no room below, the
                // positioner flips the dropdown ABOVE the trigger (ResolvedPlacement TopStart). The
                // panel height eases (Unfold) between the 2-row root level and the 7-row aisle level;
                // the settle now keeps the BOTTOM edge pinned and grows upward — no post-drill jump.
                // This is also the flipped-placement half of the drill-stability walkthrough above:
                // an above-trigger popup moves its top edge on every resize frame as well as its
                // height, so it is the harder case for keeping the render surface in step. Rows must
                // stay exactly as tall here as they do mid-screen.
                var cascade = new CascadeSelect { Width = 320, Placeholder = "Select an aisle" };
                var warehouseA = new CascadeNode("Warehouse A");
                warehouseA.Children.AddRange(Enumerable.Range(1, 7).Select(i => new CascadeNode($"Aisle {i}")));
                var warehouseB = new CascadeNode("Warehouse B");
                warehouseB.Children.AddRange([new CascadeNode("Aisle 1"), new CascadeNode("Aisle 2")]);
                cascade.Roots.AddRange([warehouseA, warehouseB]);
                """,
                autoFlip
            )
        );

        return stack;
    }

    /// <summary>
    /// A cascade whose adjacent levels differ as widely as possible in row count (2 against 9), so the
    /// Unfold easing drives the popup window — and with it the popup's own Direct2D surface — across a
    /// large height range in both directions on a single drill.
    /// </summary>
    private static CascadeSelect BuildDrillStability()
    {
        var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a floor" };

        var tower = new CascadeNode("Tower");
        tower.Children.AddRange(Enumerable.Range(1, 9).Select(i => new CascadeNode($"Floor {i}")));

        var annex = new CascadeNode("Annex");
        annex.Children.AddRange([new CascadeNode("Ground"), new CascadeNode("Mezzanine")]);

        cascade.Roots.AddRange([tower, annex]);
        return cascade;
    }

    private static CascadeSelect BuildDeepAutoFlip()
    {
        var cascade = new CascadeSelect { Width = 320, Placeholder = "Select an aisle" };
        var warehouseA = new CascadeNode("Warehouse A");
        warehouseA.Children.AddRange(Enumerable.Range(1, 7).Select(i => new CascadeNode($"Aisle {i}")));
        var warehouseB = new CascadeNode("Warehouse B");
        warehouseB.Children.AddRange([new CascadeNode("Aisle 1"), new CascadeNode("Aisle 2")]);
        cascade.Roots.AddRange([warehouseA, warehouseB]);
        return cascade;
    }

    private static CascadeSelect BuildRegionCityDistrict()
    {
        var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a location" };

        var downtown = new CascadeNode("Downtown");
        var uptown = new CascadeNode("Uptown");
        var newYork = new CascadeNode("New York");
        newYork.Children.AddRange([downtown, uptown]);
        var losAngeles = new CascadeNode("Los Angeles");
        losAngeles.Children.Add(new CascadeNode("Hollywood"));
        var unitedStates = new CascadeNode("United States");
        unitedStates.Children.AddRange([newYork, losAngeles]);

        var toronto = new CascadeNode("Toronto");
        var canada = new CascadeNode("Canada");
        canada.Children.Add(toronto);

        cascade.Roots.AddRange([unitedStates, canada]);
        cascade.SelectedNode = downtown;
        return cascade;
    }

    private static CascadeSelect BuildLazyCatalog()
    {
        var cascade = new CascadeSelect { Width = 320, Placeholder = "Select a product" };
        var electronics = new CascadeNode("Electronics") { HasLazyChildren = true };
        var clothing = new CascadeNode("Clothing") { HasLazyChildren = true };
        cascade.Roots.AddRange([electronics, clothing]);

        cascade.LoadChildren = branch =>
            branch.Text switch
            {
                "Electronics" => [new CascadeNode("Phones"), new CascadeNode("Laptops")],
                "Clothing" => [new CascadeNode("Tops"), new CascadeNode("Shoes")],
                _ => [],
            };
        return cascade;
    }

    private static CascadeSelect BuildAllowBranchSelection()
    {
        var cascade = new CascadeSelect
        {
            Width = 320,
            Placeholder = "Select a priority scope",
            AllowBranchSelection = true,
        };

        var allEngineering = new CascadeNode("All of Engineering");
        var engineering = new CascadeNode("Engineering");
        engineering.Children.AddRange([allEngineering, new CascadeNode("Frontend"), new CascadeNode("Backend")]);

        cascade.Roots.AddRange([engineering, new CascadeNode("Design"), new CascadeNode("Marketing")]);
        return cascade;
    }

    private static Card WrapInCard(string title, Control body)
    {
        var card = new Card { Width = 320 };
        card.Add(
            new Label
            {
                Text = title,
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        card.Add(body);
        return card;
    }
}
