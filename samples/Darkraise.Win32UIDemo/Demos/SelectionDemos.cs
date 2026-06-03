namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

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
                "Indicator sizes",
                new CheckBox
                {
                    Text = "Small (14)",
                    IsChecked = true,
                    IndicatorSize = 14,
                },
                new CheckBox
                {
                    Text = "Default (18)",
                    IsChecked = true,
                },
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
        stack.Add(Section("Option group", group));

        var card = new Card { Width = 320 };
        card.Add(new Label { Text = "Notifications", FontWeight = 700, FontSizeKind = FontSize.Lg });
        card.Add(new Label { Text = "Choose how we contact you.", TextColor = ThemeColor.Muted });
        card.Add(new CheckBox { Text = "Product updates", IsChecked = true });
        card.Add(new CheckBox { Text = "Weekly digest" });
        card.Add(new CheckBox { Text = "Marketing emails", Enabled = false });
        stack.Add(Section("In context", card));

        return stack;
    }

    private static Control BuildRadioButton()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "States",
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
        stack.Add(Section("Group (shared GroupName)", grouped));

        return stack;
    }

    private static Control BuildRadioGroup()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var density = new RadioGroup();
        density.AddOption("Comfortable", "comfortable");
        density.AddOption("Compact", "compact");
        density.AddOption("Default", "default");
        stack.Add(Section("Vertical options", density));

        var plan = new RadioGroup();
        plan.AddOption("Free — $0/mo", "free");
        plan.AddOption("Pro — $12/mo", "pro");
        plan.AddOption("Enterprise — contact us", "enterprise");
        stack.Add(Section("In context (plan picker)", WrapInCard("Choose a plan", plan)));

        return stack;
    }

    private static Control BuildComboBox()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var placeholder = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
        placeholder.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        stack.Add(Section("Placeholder", placeholder));

        var selected = new ComboBox { Width = 220, Placeholder = "Select a fruit…" };
        selected.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates"]);
        selected.SelectedIndex = 1;
        stack.Add(Section("With selection", selected));

        var disabled = new ComboBox
        {
            Width = 220,
            Placeholder = "Disabled",
            Enabled = false,
        };
        disabled.Items.AddRange(["One", "Two"]);
        stack.Add(Section("Disabled", disabled));

        var many = new ComboBox { Width = 220, Placeholder = "Pick a month…" };
        many.Items.AddRange(
            [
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
            ]
        );
        stack.Add(Section("Many items (scrolls)", many));

        var field = new Field
        {
            Label = "Country",
            Hint = "Used for billing.",
            Required = true,
            Input = BuildCountryCombo(),
        };
        stack.Add(Section("In context (field)", field));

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
        stack.Add(Section("Empty (placeholder)", empty));

        var some = new MultiSelect { Width = 320, Placeholder = "Select colors…" };
        some.Items.AddRange(["Red", "Green", "Blue", "Yellow"]);
        some.Select(0);
        some.Select(2);
        stack.Add(Section("Some selected (tags)", some));

        var overflow = new MultiSelect { Width = 280, Placeholder = "Select tags…" };
        overflow.Items.AddRange(["Design", "Engineering", "Marketing", "Sales", "Support", "Finance"]);
        overflow.SelectAll();
        stack.Add(Section("Many selected (overflow badge)", overflow));

        var disabled = new MultiSelect
        {
            Width = 320,
            Placeholder = "Disabled",
            Enabled = false,
        };
        disabled.Items.AddRange(["A", "B", "C"]);
        disabled.Select(0);
        stack.Add(Section("Disabled", disabled));

        return stack;
    }

    private static Control BuildListBox()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var single = new ListBox { Width = 240, Height = 160 };
        single.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
        single.SelectedIndex = 1;
        stack.Add(Section("Single selection (preselected)", single));

        var multi = new ListBox
        {
            Width = 240,
            Height = 160,
            SelectionMode = ListSelectionMode.Multiple,
        };
        multi.Items.AddRange(["Apples", "Bananas", "Cherries", "Dates", "Elderberries"]);
        multi.SelectedIndices.Add(0);
        multi.SelectedIndices.Add(2);
        stack.Add(Section("Multiple selection", multi));

        var borderless = new ListBox
        {
            Width = 240,
            Height = 140,
            ShowBorder = false,
        };
        borderless.Items.AddRange(["Inbox", "Drafts", "Sent", "Spam", "Trash"]);
        borderless.SelectedIndex = 0;
        stack.Add(Section("No border", borderless));

        var tall = new ListBox
        {
            Width = 280,
            Height = 200,
            ItemHeight = 40,
        };
        tall.Items.AddRange(["Profile", "Account", "Appearance", "Notifications", "Privacy", "Security", "Advanced"]);
        stack.Add(Section("Custom item height + scroll", tall));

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
        stack.Add(Section("Filled variant", filled));

        var outlined = new SegmentedControl { Width = 320, Variant = SegmentedVariant.Outlined };
        outlined.Items.Add("Day");
        outlined.Items.Add("Week");
        outlined.Items.Add("Month");
        outlined.Items.Add("Year");
        outlined.SelectedIndex = 1;
        stack.Add(Section("Outlined variant", outlined));

        stack.Add(
            Section(
                "Sizes",
                BuildSizedSegment(FontSize.Sm, 280),
                BuildSizedSegment(FontSize.Md, 280),
                BuildSizedSegment(FontSize.Lg, 280)
            )
        );

        var icons = new SegmentedControl { Width = 240 };
        icons.AddItem("List", IconKind.List);
        icons.AddItem("Grid", IconKind.Grid3x3);
        icons.SelectedIndex = 0;
        stack.Add(Section("With icons", icons));

        var vertical = new SegmentedControl
        {
            Width = 160,
            Orientation = Orientation.Vertical,
        };
        vertical.Items.Add("Overview");
        vertical.Items.Add("Activity");
        vertical.Items.Add("Settings");
        vertical.SelectedIndex = 0;
        stack.Add(Section("Vertical orientation", vertical));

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
        stack.Add(Section("Two levels (country → state)", country));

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
        stack.Add(Section("Three levels (category → type → product)", catalog));

        return stack;
    }

    private static Card WrapInCard(string title, Control body)
    {
        var card = new Card { Width = 320 };
        card.Add(new Label { Text = title, FontWeight = 700, FontSizeKind = FontSize.Lg });
        card.Add(body);
        return card;
    }
}
