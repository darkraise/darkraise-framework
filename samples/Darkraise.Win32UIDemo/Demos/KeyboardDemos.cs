namespace Darkraise.Win32UIDemo.Demos;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

// A hands-on tour of the §10 keyboard-operability contract that Phase 4 built. Every control on the
// page is real and interactive so the contract can be walked by hand (and captured) with the keyboard
// alone — Tab order, arrow roving, Space/Enter activation, value keys, the menu family, text-field
// Tab-out, and the Esc dismissal stack.
internal static class KeyboardDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Keyboard Walk",
            IconKind.Keyboard,
            () =>
                Page(
                    "Keyboard Walk",
                    "Drive every control on this page with the keyboard alone — a walkable tour of the §10 operability "
                        + "contract. Tab through each section; the heading names the keys it responds to.",
                    BuildKeyboardWalk()
                )
        );
    }

    private static Control BuildKeyboardWalk()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(BuildIntro());
        stack.Add(BuildActivation());
        stack.Add(BuildRovingGroups());
        stack.Add(BuildValueControls());
        stack.Add(BuildMenus());
        stack.Add(BuildTextFieldTabOut());
        stack.Add(BuildEscDismissal());
        return stack;
    }

    // ── 1. Intro ──────────────────────────────────────────────────────────────

    private static Control BuildIntro()
    {
        var card = new Card { Width = 680 };
        card.Add(
            new Label
            {
                Text = "The §10 keyboard contract",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        foreach (
            var line in new[]
            {
                "Tab moves focus in visual order; Shift+Tab reverses.",
                "Space or Enter activates buttons, toggles, and switches; a CheckBox toggles with Space.",
                "Arrow keys rove within a composite control (radio group, segmented control, button group, menu) — the whole group is one Tab stop.",
                "On a slider or rating, arrows step the value and Home/End jump to the minimum/maximum; hold Shift for a large step.",
                "Esc dismisses the nearest overlay (popover, dropdown, dialog), one layer per press, and focus returns to the trigger.",
                "A menubar opens with Alt or F10; a context menu opens with Shift+F10 or the Menu key. Inside a menu, arrows move, Left/Right cross submenus, and typing jumps to a matching item.",
                "Tab moves focus out of a text box or textarea (they no longer swallow Tab); only the code editor keeps Tab for indentation.",
            }
        )
            card.Add(
                new Label
                {
                    Text = "•  " + line,
                    Wrap = true,
                    TextColor = ThemeColor.Muted,
                }
            );

        return Section("Read me first — what the keyboard does everywhere", card);
    }

    // ── 2. Buttons & toggles (Space / Enter) ─────────────────────────────────

    private static Control BuildActivation()
    {
        var status = new Label { Text = "Tab to a control, then press Space or Enter.", TextColor = ThemeColor.Muted };

        var button = new Button { Text = "Activate", Variant = ButtonVariant.Primary };
        button.Click += () => status.Text = "Button activated.";

        var toggle = new Toggle { Text = "Bold" };
        toggle.IsOnChanged += on => status.Text = $"Toggle is now {(on ? "on" : "off")}.";

        var toggleSwitch = new ToggleSwitch { Label = "Notifications" };
        toggleSwitch.IsOnChanged += on => status.Text = $"Switch is now {(on ? "on" : "off")}.";

        var checkBox = new CheckBox { Text = "I agree (Space only)" };
        checkBox.CheckedChanged += on => status.Text = $"CheckBox is now {(on ? "checked" : "unchecked")}.";

        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        row.Add(button);
        row.Add(toggle);
        row.Add(toggleSwitch);
        row.Add(checkBox);

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        col.Add(row);
        col.Add(status);

        return Section(
            "Buttons & toggles — Space or Enter activates (a CheckBox toggles with Space)",
            """
            var button = new Button { Text = "Activate", Variant = ButtonVariant.Primary };
            button.Click += () => status.Text = "Button activated.";
            var toggle = new Toggle { Text = "Bold" };
            toggle.IsOnChanged += on => status.Text = $"Toggle is now {(on ? "on" : "off")}.";
            var toggleSwitch = new ToggleSwitch { Label = "Notifications" };
            var checkBox = new CheckBox { Text = "I agree (Space only)" };
            // Tab to each control, then press Space (or Enter, except the CheckBox) to activate it.
            """,
            col
        );
    }

    // ── 3. Roving groups (arrows) ─────────────────────────────────────────────

    private static Control BuildRovingGroups()
    {
        var status = new Label
        {
            Text = "Tab to a group, then use the arrow keys to move within it.",
            TextColor = ThemeColor.Muted,
        };

        var radio = new RadioGroup();
        radio.AddOption("Comfortable", "comfortable");
        radio.AddOption("Compact", "compact");
        radio.AddOption("Default", "default");
        radio.SelectionChanged += v => status.Text = $"Radio selected: {v}.";

        var segmented = new SegmentedControl { Width = 320 };
        segmented.Items.Add("Day");
        segmented.Items.Add("Week");
        segmented.Items.Add("Month");
        segmented.SelectedIndex = 0;
        segmented.SelectionChanged += i => status.Text = $"Segment {i + 1} selected.";

        var group = new ButtonGroup();
        foreach (var label in new[] { "Left", "Center", "Right" })
        {
            var b = new Button { Text = label, Variant = ButtonVariant.Outline };
            b.Click += () => status.Text = $"Button '{label}' activated.";
            group.Add(b);
        }

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        col.Add(Labelled("RadioGroup (Up/Down)", radio));
        col.Add(Labelled("SegmentedControl (Left/Right)", segmented));
        col.Add(Labelled("ButtonGroup (Left/Right move focus; Space/Enter activates)", group));
        col.Add(status);

        return Section(
            "Roving groups — one Tab stop each; arrows move within",
            """
            var radio = new RadioGroup();
            radio.AddOption("Comfortable", "comfortable");
            radio.AddOption("Compact", "compact");
            // A SegmentedControl and a ButtonGroup rove the same way — the whole group is one Tab stop,
            // and the arrow keys move the selection (or focus) between the items inside it.
            var segmented = new SegmentedControl { Width = 320 };
            segmented.Items.Add("Day");
            segmented.Items.Add("Week");
            """,
            col
        );
    }

    // ── 4. Value controls (arrows / Home / End) ───────────────────────────────

    private static Control BuildValueControls()
    {
        var sliderValue = new Label { Text = "Slider: 40", FontWeight = 600 };
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
        };
        slider.ValueChanged += v => sliderValue.Text = $"Slider: {v:0}";

        var ratingValue = new Label { Text = "Rating: 3", FontWeight = 600 };
        var rating = new RatingGroup { Max = 5, Value = 3 };
        rating.ValueChanged += v => ratingValue.Text = $"Rating: {v:0}";

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        col.Add(Labelled("Slider", slider));
        col.Add(sliderValue);
        col.Add(Labelled("RatingGroup", rating));
        col.Add(ratingValue);

        return Section(
            "Sliders & ratings — arrows step, Home/End jump to min/max, Shift = large step",
            """
            var slider = new Slider { Min = 0, Max = 100, Value = 40, Width = 320 };
            slider.ValueChanged += v => sliderValue.Text = $"Slider: {v:0}";
            // Left/Down decrease, Right/Up increase; Home = minimum, End = maximum; hold Shift for a
            // large step. A RatingGroup responds to the same keys.
            var rating = new RatingGroup { Max = 5, Value = 3 };
            """,
            col
        );
    }

    // ── 5. Menus (arrows / type-ahead / Esc) ──────────────────────────────────

    private static Control BuildMenus()
    {
        var status = new Label
        {
            Text = "Alt/F10 opens the menubar; a button opens a dropdown; Shift+F10 (or right-click) opens the context menu.",
            TextColor = ThemeColor.Muted,
        };

        var menubar = BuildMenuBar(status);

        var dropdownButton = new Button { Text = "Open menu ▾", Variant = ButtonVariant.Secondary };
        var dropdown = new DropdownMenu { Target = dropdownButton };
        dropdown.AddItem("Profile", () => status.Text = "Dropdown: Profile.");
        dropdown.AddItem("Billing", () => status.Text = "Dropdown: Billing.");
        dropdown.AddItem("Settings", () => status.Text = "Dropdown: Settings.");
        dropdown.AddSeparator();
        dropdown.AddItem("Sign out", () => status.Text = "Dropdown: Sign out.");

        var region = BuildContextRegion(status);

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        col.Add(Labelled("Menu — Alt/F10, then Left/Right and Down", menubar));
        col.Add(Labelled("DropdownMenu — Enter opens; arrows/type-ahead navigate", dropdownButton));
        col.Add(Labelled("ContextMenu — focus it and press Shift+F10, or right-click", region));
        col.Add(status);

        return Section(
            "Menus — Alt/F10 menubar, Shift+F10 context, arrows / Left-Right / type-ahead, Esc closes",
            """
            var menubar = new Menu { Width = 320 };
            var file = new MenuItem { Text = "File" };
            file.Children.Add(new MenuItem { Text = "New", ShortcutText = "Ctrl+N", Command = newCommand });
            file.Children.Add(MenuItem.Separator());
            file.Children.Add(recentSubmenu); // Left/Right cross into a submenu
            menubar.Items.Add(file);

            // A context menu is attached to a focusable control; Shift+F10 opens it, and typing a
            // letter jumps to the matching item.
            region.ContextMenu = contextMenu;
            """,
            col
        );
    }

    private static Menu BuildMenuBar(Label status)
    {
        var menu = new Menu { Width = 320 };

        var file = new MenuItem { Text = "File" };
        file.Children.Add(
            new MenuItem
            {
                Text = "New",
                Icon = IconKind.Plus,
                ShortcutText = "Ctrl+N",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "File ▸ New."),
            }
        );
        file.Children.Add(
            new MenuItem
            {
                Text = "Open",
                Icon = IconKind.Folder,
                ShortcutText = "Ctrl+O",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "File ▸ Open."),
            }
        );
        file.Children.Add(MenuItem.Separator());
        var recent = new MenuItem { Text = "Open Recent", Icon = IconKind.FileText };
        recent.Children.Add(
            new MenuItem
            {
                Text = "project-one.sln",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Recent: one."),
            }
        );
        recent.Children.Add(
            new MenuItem
            {
                Text = "project-two.sln",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Recent: two."),
            }
        );
        file.Children.Add(recent);
        file.Children.Add(MenuItem.Separator());
        file.Children.Add(
            new MenuItem
            {
                Text = "Exit",
                Icon = IconKind.LogOut,
                ShortcutText = "Alt+F4",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "File ▸ Exit."),
            }
        );

        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(
            new MenuItem
            {
                Text = "Undo",
                ShortcutText = "Ctrl+Z",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Edit ▸ Undo."),
            }
        );
        edit.Children.Add(
            new MenuItem
            {
                Text = "Redo",
                ShortcutText = "Ctrl+Y",
                IsEnabled = false,
            }
        );
        edit.Children.Add(MenuItem.Separator());
        edit.Children.Add(
            new MenuItem
            {
                Text = "Copy",
                Icon = IconKind.Copy,
                ShortcutText = "Ctrl+C",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Edit ▸ Copy."),
            }
        );

        var view = new MenuItem { Text = "View" };
        view.Children.Add(
            new MenuItem
            {
                Text = "Zoom In",
                ShortcutText = "Ctrl++",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "View ▸ Zoom In."),
            }
        );
        view.Children.Add(
            new MenuItem
            {
                Text = "Zoom Out",
                ShortcutText = "Ctrl+-",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "View ▸ Zoom Out."),
            }
        );

        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(view);
        return menu;
    }

    private static Control BuildContextRegion(Label status)
    {
        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Cut",
                Icon = IconKind.Scissors,
                ShortcutText = "Ctrl+X",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Context: Cut."),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Copy",
                Icon = IconKind.Copy,
                ShortcutText = "Ctrl+C",
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Context: Copy."),
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Paste",
                Icon = IconKind.Clipboard,
                ShortcutText = "Ctrl+V",
                IsEnabled = false,
            }
        );
        menu.Items.Add(MenuItem.Separator());

        var share = new MenuItem { Text = "Share", Icon = IconKind.Share2 };
        share.Children.Add(
            new MenuItem
            {
                Text = "Copy link",
                Icon = IconKind.Copy,
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Context: Copy link."),
            }
        );
        share.Children.Add(
            new MenuItem
            {
                Text = "Email",
                Icon = IconKind.Mail,
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Context: Email."),
            }
        );
        menu.Items.Add(share);
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Delete",
                Icon = IconKind.Trash2,
                ShortcutText = "Del",
                Variant = SemanticVariant.Destructive,
                Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = "Context: Delete."),
            }
        );

        // Focusable so Tab lands here and Shift+F10 opens the control's ContextMenu; the right-click
        // handler covers the mouse path.
        var region = new ContextRegion(menu)
        {
            Focusable = true,
            ContextMenu = menu,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(24),
            Width = 360,
            Height = 96,
        };
        region.Add(
            new Label
            {
                Text = "Focus this region and press Shift+F10 — or right-click it.",
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 300,
                // The label fills the region; without this it absorbs the right-click (hit-testing
                // returns the deepest control and does not bubble), so the menu never opens.
                IsHitTestVisible = false,
            }
        );
        return region;
    }

    private sealed class ContextRegion(ContextMenu menu) : Panel
    {
        private readonly ContextMenu _menu = menu;

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button == MouseButton.Right)
                _menu.Show(IntPtr.Zero);
        }
    }

    // ── 6. Text field Tab-out ─────────────────────────────────────────────────

    private static Control BuildTextFieldTabOut()
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        col.Add(new Button { Text = "Before (Tab into the fields)", Variant = ButtonVariant.Outline });
        col.Add(new TextBox { Width = 360, Placeholder = "Single-line — Tab exits to the textarea" });
        col.Add(
            new Textarea
            {
                Width = 360,
                Height = 80,
                Placeholder = "Multi-line — Tab exits (it no longer inserts a tab)",
            }
        );
        col.Add(new Button { Text = "After (Tab reaches me)", Variant = ButtonVariant.Outline });

        return Section(
            "Text fields — Tab moves focus OUT (the code editor keeps Tab for indentation)",
            """
            col.Add(new Button { Text = "Before", Variant = ButtonVariant.Outline });
            col.Add(new TextBox { Width = 360, Placeholder = "Single-line — Tab exits" });
            col.Add(new Textarea { Width = 360, Height = 80, Placeholder = "Multi-line — Tab exits" });
            col.Add(new Button { Text = "After", Variant = ButtonVariant.Outline });
            // Tab walks Before → TextBox → Textarea → After; the fields no longer swallow Tab. Only
            // the CodeDisplay editor keeps Tab for indentation, by design.
            """,
            col
        );
    }

    // ── 7. Esc dismissal ──────────────────────────────────────────────────────

    private static Control BuildEscDismissal()
    {
        // Single-layer: Enter opens the popover, Esc closes it and returns focus to the button.
        var popoverButton = new Button { Text = "Open popover", Variant = ButtonVariant.Outline };
        _ = new Popover
        {
            Target = popoverButton,
            Text = "Press Esc to close this popover. Focus returns to the button.",
            Placement = PopoverPlacement.Bottom,
        };

        // Nested: a dialog whose body opens its own popover — one Esc closes the popover, a second Esc
        // closes the dialog (the Esc dismissal stack unwinds one layer per press).
        var nestedButton = OpenModalOnClick("Open dialog (with a nested popover)", BuildNestedEscDialog);

        var row = new LPC.Inline { Gap = LPC.StackGap.Md, Align = StackAlign.Center };
        row.Add(popoverButton);
        row.Add(nestedButton);

        return Section(
            "Esc dismissal — Esc closes the nearest overlay, one layer per press",
            """
            var popoverButton = new Button { Text = "Open popover", Variant = ButtonVariant.Outline };
            new Popover { Target = popoverButton, Text = "Press Esc to close.", Placement = PopoverPlacement.Bottom };

            // Nested: open the dialog, open the popover inside it, then press Esc twice — the first Esc
            // closes the popover, the second closes the dialog.
            var dialog = new ModalDialog { Title = "Nested overlays", TitleIcon = IconKind.Layers };
            """,
            row
        );
    }

    private static ModalDialog BuildNestedEscDialog()
    {
        var dialog = new ModalDialog { Title = "Nested overlays", TitleIcon = IconKind.Layers };

        var innerButton = new Button { Text = "Open a popover in here", Variant = ButtonVariant.Secondary };
        _ = new Popover
        {
            Target = innerButton,
            Text = "First Esc closes this popover; the second Esc closes the dialog.",
            Placement = PopoverPlacement.Bottom,
        };

        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        body.Add(
            new Label
            {
                Text = "Open the popover, then press Esc twice — one layer unwinds per press.",
                Wrap = true,
                Width = 420,
                TextColor = ThemeColor.Muted,
            }
        );
        body.Add(innerButton);
        dialog.Content = body;

        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        var close = new Button { Text = "Close", Variant = ButtonVariant.Primary };
        close.Click += () => dialog.IsOpen = false;
        footer.Add(close);
        dialog.Footer = footer;

        return dialog;
    }

    // ── Shared helpers ────────────────────────────────────────────────────────

    private static Control Labelled(string caption, Control control)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Align = StackAlign.Start };
        col.Add(new Label { Text = caption, TextColor = ThemeColor.Muted });
        col.Add(control);
        return col;
    }

    // Open a modal (dialog) from a button: attach it to the host Window on first click, then open it.
    private static Button OpenModalOnClick(string text, Func<ModalDialog> create)
    {
        ModalDialog? modal = null;
        bool attached = false;
        var btn = new Button { Text = text, Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            modal ??= create();
            if (!attached)
            {
                Control? cursor = btn;
                Window? host = null;
                while (cursor is not null)
                {
                    if (cursor is Window win)
                    {
                        host = win;
                        break;
                    }
                    cursor = cursor.Parent;
                }
                if (host is not null)
                {
                    host.Add(modal);
                    attached = true;
                }
            }
            modal.IsOpen = true;
        };
        return btn;
    }
}
