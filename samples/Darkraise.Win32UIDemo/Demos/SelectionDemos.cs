namespace Darkraise.Win32UIDemo.Demos;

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
    }

    private static Control BuildCheckBox()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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

        var group = new LPC.Stack { Gap = LPC.StackGap.Sm };
        group.Add(new CheckBox { Text = "Email", IsChecked = true });
        group.Add(new CheckBox { Text = "SMS" });
        group.Add(new CheckBox { Text = "Push notifications", IsChecked = true });
        stack.Add(
            Section(
                "Option group",
                """
                var group = new Stack { Gap = StackGap.Sm };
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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

        var grouped = new LPC.Stack { Gap = LPC.StackGap.Sm };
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

        return stack;
    }

    private static Control BuildRadioGroup()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var placeholder = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
        placeholder.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        stack.Add(
            Section(
                "Placeholder",
                """
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                """,
                placeholder
            )
        );

        var selected = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
        selected.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        selected.SelectedIndex = 1;
        stack.Add(
            Section(
                "With selection",
                """
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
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

        var many = new ComboBox { Width = 220, Placeholder = "Pick a month…" };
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
                var combo = new ComboBox { Width = 220, Placeholder = "Pick a month…" };
                combo.Items.AddRange(["January", "February", "March", /* … */ "December"]);
                """,
                many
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
                var combo = new ComboBox { Width = 320, Placeholder = "Select a country…" };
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
                var combo = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
                combo.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
                return combo;
            })
        );

        return stack;
    }

    private static ComboBox BuildCountryCombo()
    {
        var cb = new ComboBox { Width = 320, Placeholder = "Select a country…" };
        cb.Items.AddRange(["United States", "Canada", "Mexico", "United Kingdom"]);
        return cb;
    }

    private static Control BuildMultiSelect()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var empty = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
        empty.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        stack.Add(
            Section(
                "Empty (placeholder)",
                """
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                """,
                empty
            )
        );

        var some = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
        some.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        some.Select(0);
        some.Select(2);
        stack.Add(
            Section(
                "Some selected (tags)",
                """
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
                select.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
                select.Select(0);
                select.Select(2);
                """,
                some
            )
        );

        var overflow = new MultiSelect { Width = 280, Placeholder = "Select tags…" };
        overflow.Items.AddRange(["Design", "Engineering", "Marketing", "Sales", "Support", "Finance"]);
        overflow.SelectAll();
        stack.Add(
            Section(
                "Many selected (overflow badge)",
                """
                var select = new MultiSelect { Width = 280, Placeholder = "Select tags…" };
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

        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var select = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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

        stack.Add(
            BorderOptionsShowcase(() =>
            {
                var list = new ListBox { Width = 240, Height = 160 };
                list.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
                list.SelectedIndex = 1;
                return list;
            })
        );

        return stack;
    }

    private static Control BuildSegmented()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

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
                "Vertical orientation",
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

    private static Control BuildCascade()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var country = new CascadeSelect();
        country.SetLevels(
            _ => ["United States", "Canada", "Mexico"],
            path =>
                path.Length == 0
                    ? []
                    : path[0] switch
                    {
                        "United States" => ["California", "Texas", "New York"],
                        "Canada" => ["Ontario", "Quebec", "British Columbia"],
                        _ => [],
                    }
        );
        stack.Add(
            Section(
                "Two levels (country → state)",
                """
                var cascade = new CascadeSelect();
                cascade.SetLevels(
                    _ => ["United States", "Canada", "Mexico"],
                    path => path.Length == 0 ? [] : path[0] switch
                    {
                        "United States" => ["California", "Texas", "New York"],
                        "Canada" => ["Ontario", "Quebec", "British Columbia"],
                        _ => [],
                    }
                );
                """,
                country
            )
        );

        var catalog = new CascadeSelect();
        catalog.SetLevels(
            _ => ["Electronics", "Clothing"],
            path =>
                path.Length == 0
                    ? []
                    : path[0] switch
                    {
                        "Electronics" => ["Phones", "Laptops"],
                        "Clothing" => ["Tops", "Shoes"],
                        _ => [],
                    },
            path =>
                path.Length < 2
                    ? []
                    : path[1] switch
                    {
                        "Phones" => ["iPhone", "Pixel", "Galaxy"],
                        "Laptops" => ["MacBook", "ThinkPad", "XPS"],
                        "Tops" => ["T-Shirt", "Hoodie"],
                        "Shoes" => ["Sneakers", "Boots"],
                        _ => [],
                    }
        );
        stack.Add(
            Section(
                "Three levels (category → type → product)",
                """
                var cascade = new CascadeSelect();
                cascade.SetLevels(
                    _ => ["Electronics", "Clothing"],
                    path => path.Length == 0 ? [] : path[0] switch
                    {
                        "Electronics" => ["Phones", "Laptops"],
                        "Clothing" => ["Tops", "Shoes"],
                        _ => [],
                    },
                    path => path.Length < 2 ? [] : path[1] switch
                    {
                        "Phones" => ["iPhone", "Pixel", "Galaxy"],
                        "Laptops" => ["MacBook", "ThinkPad", "XPS"],
                        "Tops" => ["T-Shirt", "Hoodie"],
                        "Shoes" => ["Sneakers", "Boots"],
                        _ => [],
                    }
                );
                """,
                catalog
            )
        );

        return stack;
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
