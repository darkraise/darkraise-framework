namespace Darkraise.Win32UIDemo.Demos;

using System.Windows.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class OverlayDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Tooltip",
            IconKind.MessageSquare,
            () => Page("Tooltip", "Hover-triggered floating label with placement and open-delay control.", BuildTooltip())
        );
        yield return new Entry(
            "HoverCard",
            IconKind.MessageSquare,
            () => Page("HoverCard", "Hover for rich, composed content instead of plain text.", BuildHoverCard())
        );
        yield return new Entry(
            "Popover",
            IconKind.MessageSquare,
            () => Page("Popover", "Click-anchored floating panel with 12 placements and rich content.", BuildPopover())
        );
        yield return new Entry(
            "DropdownMenu",
            IconKind.ChevronDown,
            () => Page("DropdownMenu", "Click-anchored vertical menu of actions with separators.", BuildDropdownMenu())
        );
        yield return new Entry(
            "ContextMenu",
            IconKind.MoreVertical,
            () => Page("ContextMenu", "Right-click a region to open a menu with icons, shortcuts, and submenus.", BuildContextMenu())
        );
        yield return new Entry(
            "Menu",
            IconKind.Menu,
            () => Page("Menu", "Horizontal menubar with File / Edit / View dropdowns and submenus.", BuildMenu())
        );
        yield return new Entry(
            "VirtualizedDropdownMenu",
            IconKind.ChevronDown,
            () => Page("VirtualizedDropdownMenu", "Click-anchored menu backed by a very large item list.", BuildVirtualizedDropdownMenu())
        );
    }

    private sealed class RelayCommand(Action execute) : ICommand
    {
        private readonly Action _execute = execute;

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => _execute();
    }

    // ── Tooltip ──

    private static Control BuildTooltip()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Basic", AttachTooltip(new Button { Text = "Hover me", Variant = ButtonVariant.Outline }, "I'm a tooltip.", PopoverPlacement.Bottom)));

        stack.Add(
            Section(
                "Placements",
                WrapRow(
                    AttachTooltip(new Button { Text = "Top", Variant = ButtonVariant.Secondary }, "Top tooltip", PopoverPlacement.Top),
                    AttachTooltip(new Button { Text = "Bottom", Variant = ButtonVariant.Secondary }, "Bottom tooltip", PopoverPlacement.Bottom),
                    AttachTooltip(new Button { Text = "Left", Variant = ButtonVariant.Secondary }, "Left tooltip", PopoverPlacement.Left),
                    AttachTooltip(new Button { Text = "Right", Variant = ButtonVariant.Secondary }, "Right tooltip", PopoverPlacement.Right)
                )
            )
        );

        stack.Add(
            Section(
                "Open delay",
                WrapRow(
                    AttachTooltip(new Button { Text = "Instant", Variant = ButtonVariant.Outline }, "Opens immediately.", PopoverPlacement.Top, System.TimeSpan.Zero),
                    AttachTooltip(new Button { Text = "Default (500ms)", Variant = ButtonVariant.Outline }, "Default dwell delay.", PopoverPlacement.Top),
                    AttachTooltip(new Button { Text = "Slow (1s)", Variant = ButtonVariant.Outline }, "Opens after a full second.", PopoverPlacement.Top, System.TimeSpan.FromSeconds(1))
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                AttachTooltip(new Button { Text = "Save", Variant = ButtonVariant.Primary }, "Save changes (Ctrl+S)", PopoverPlacement.Bottom)
            )
        );

        return stack;
    }

    private static Control AttachTooltip(Control target, string text, PopoverPlacement placement, System.TimeSpan? delay = null)
    {
        var tip = new Tooltip { Target = target, Text = text, Placement = placement };
        if (delay is { } d)
            tip.OpenDelay = d;
        return target;
    }

    // ── HoverCard ──

    private static Control BuildHoverCard()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Plain text", BuildHoverCardTrigger("@octocat", BuildHoverProfile())));

        stack.Add(
            Section(
                "Rich content",
                BuildHoverCardTrigger(
                    "Hover for details",
                    BuildHoverDetailCard()
                )
            )
        );

        stack.Add(
            Section(
                "Placement",
                Row(
                    BuildHoverCardTrigger("Above", BuildHoverProfile(), PopoverPlacement.Top),
                    BuildHoverCardTrigger("Right", BuildHoverProfile(), PopoverPlacement.Right)
                )
            )
        );

        return stack;
    }

    private static Control BuildHoverCardTrigger(string triggerText, Control content, PopoverPlacement placement = PopoverPlacement.Bottom)
    {
        var label = new Label { Text = triggerText, TextColor = ThemeColor.Primary };
        var card = new HoverCard
        {
            Target = label,
            Content = content,
            Placement = placement,
            MaxWidth = 280,
        };
        _ = card;
        return label;
    }

    private static Control BuildHoverProfile()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Xs };
        stack.Add(new Avatar { Initials = "OC", Size = Avatar.AvatarSize.Lg });
        stack.Add(new Label { Text = "The Octocat", FontWeight = 600 });
        stack.Add(new Label { Text = "GitHub mascot", TextColor = ThemeColor.Muted });
        return stack;
    }

    private static Control BuildHoverDetailCard()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm, Width = 240 };
        stack.Add(
            new Label
            {
                Text = "Darkraise.Win32UI",
                FontWeight = 700,
                FontSizeKind = FontSize.Lg,
            }
        );
        stack.Add(
            new Label
            {
                Text = "Pure Win32/Direct2D desktop UI framework with zero WPF dependencies.",
                Wrap = true,
                Width = 240,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(new Divider());
        stack.Add(new Label { Text = "Updated 2 hours ago", TextColor = ThemeColor.Subtle });
        return stack;
    }

    // ── Popover ──

    private static Control BuildPopover()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Text popover",
                AttachTextPopover(new Button { Text = "Open popover", Variant = ButtonVariant.Outline }, "Anchored popover content.", PopoverPlacement.Bottom)
            )
        );

        stack.Add(
            Section(
                "Placements",
                WrapRow(
                    AttachTextPopover(new Button { Text = "Top", Variant = ButtonVariant.Secondary }, "Top placement.", PopoverPlacement.Top),
                    AttachTextPopover(new Button { Text = "Top start", Variant = ButtonVariant.Secondary }, "Top start.", PopoverPlacement.TopStart),
                    AttachTextPopover(new Button { Text = "Top end", Variant = ButtonVariant.Secondary }, "Top end.", PopoverPlacement.TopEnd),
                    AttachTextPopover(new Button { Text = "Bottom", Variant = ButtonVariant.Secondary }, "Bottom placement.", PopoverPlacement.Bottom),
                    AttachTextPopover(new Button { Text = "Bottom start", Variant = ButtonVariant.Secondary }, "Bottom start.", PopoverPlacement.BottomStart),
                    AttachTextPopover(new Button { Text = "Bottom end", Variant = ButtonVariant.Secondary }, "Bottom end.", PopoverPlacement.BottomEnd),
                    AttachTextPopover(new Button { Text = "Left", Variant = ButtonVariant.Secondary }, "Left placement.", PopoverPlacement.Left),
                    AttachTextPopover(new Button { Text = "Right", Variant = ButtonVariant.Secondary }, "Right placement.", PopoverPlacement.Right)
                )
            )
        );

        stack.Add(
            Section(
                "Rich content",
                AttachRichPopover(new Button { Text = "Edit profile", Variant = ButtonVariant.Primary })
            )
        );

        return stack;
    }

    private static Control AttachTextPopover(Control target, string text, PopoverPlacement placement)
    {
        var pop = new Popover { Target = target, Text = text, Placement = placement };
        _ = pop;
        return target;
    }

    private static Control AttachRichPopover(Control target)
    {
        var content = new LPC.Stack { Gap = LPC.StackGap.Sm, Width = 240 };
        content.Add(new Label { Text = "Dimensions", FontWeight = 600 });
        content.Add(
            new Label
            {
                Text = "Set the dimensions for the layer. Drag the handles to resize.",
                Wrap = true,
                Width = 240,
                TextColor = ThemeColor.Muted,
            }
        );
        content.Add(new TextBox { Width = 220 });
        content.Add(new Button { Text = "Apply", Variant = ButtonVariant.Primary });

        var pop = new Popover
        {
            Target = target,
            Content = content,
            Placement = PopoverPlacement.Bottom,
            MaxWidth = 300,
        };
        _ = pop;
        return target;
    }

    // ── DropdownMenu ──

    private static Control BuildDropdownMenu()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(Section("Basic", BuildAccountDropdown(new Button { Text = "Open menu ▾", Variant = ButtonVariant.Secondary })));

        stack.Add(
            Section(
                "On different triggers",
                Row(
                    BuildAccountDropdown(new Button { Text = "Outline", Variant = ButtonVariant.Outline }),
                    BuildAccountDropdown(new Button { Text = "Ghost", Variant = ButtonVariant.Ghost })
                )
            )
        );

        stack.Add(
            Section(
                "In context",
                BuildAccountDropdown(new Button { Text = "Account ▾", Variant = ButtonVariant.Primary })
            )
        );

        return stack;
    }

    private static Control BuildAccountDropdown(Control target)
    {
        var dm = new DropdownMenu { Target = target };
        dm.AddItem("Profile", () => { });
        dm.AddItem("Billing", () => { });
        dm.AddItem("Settings", () => { });
        dm.AddSeparator();
        dm.AddItem("Sign out", () => { });
        return target;
    }

    // ── ContextMenu ──

    private static Control BuildContextMenu()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Right-click region",
                BuildContextRegion("Right-click anywhere inside this region.", SurfaceLevel.Surface1)
            )
        );

        stack.Add(
            Section(
                "In context (canvas)",
                BuildContextRegion("Right-click this canvas to open editing actions.", SurfaceLevel.Surface2)
            )
        );

        return stack;
    }

    private static Control BuildContextRegion(string text, SurfaceLevel surface)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Cut", Icon = IconKind.Scissors, ShortcutText = "Ctrl+X", Command = new RelayCommand(() => { }) });
        menu.Items.Add(new MenuItem { Text = "Copy", Icon = IconKind.Copy, ShortcutText = "Ctrl+C", Command = new RelayCommand(() => { }) });
        menu.Items.Add(new MenuItem { Text = "Paste", Icon = IconKind.Clipboard, ShortcutText = "Ctrl+V", IsEnabled = false });
        menu.Items.Add(MenuItem.Separator());

        var shareItem = new MenuItem { Text = "Share", Icon = IconKind.Share2 };
        shareItem.Children.Add(new MenuItem { Text = "Copy link", Icon = IconKind.Copy, Command = new RelayCommand(() => { }) });
        shareItem.Children.Add(new MenuItem { Text = "Email", Icon = IconKind.Mail, Command = new RelayCommand(() => { }) });
        menu.Items.Add(shareItem);

        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(new MenuItem { Text = "Delete", Icon = IconKind.Trash2, ShortcutText = "Del", Command = new RelayCommand(() => { }) });

        var region = new ContextRegion(menu)
        {
            Surface = surface,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(24),
            Width = 360,
            Height = 140,
        };
        region.Add(new Label { Text = text, TextColor = ThemeColor.Muted, Wrap = true, Width = 300 });
        return region;
    }

    private sealed class ContextRegion(ContextMenu menu) : Panel
    {
        private readonly ContextMenu _menu = menu;

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button == MouseButton.Right)
                _menu.Show(System.IntPtr.Zero);
        }
    }

    // ── Menu ──

    private static Control BuildMenu()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
        stack.Add(Section("Menubar", BuildMenuBar()));
        return stack;
    }

    private static Control BuildMenuBar()
    {
        var m = new Menu { Width = 320 };

        var file = new MenuItem { Text = "File" };
        file.Children.Add(new MenuItem { Text = "New", Icon = IconKind.Plus, ShortcutText = "Ctrl+N", Command = new RelayCommand(() => { }) });
        file.Children.Add(new MenuItem { Text = "Open", Icon = IconKind.Folder, ShortcutText = "Ctrl+O", Command = new RelayCommand(() => { }) });
        file.Children.Add(new MenuItem { Text = "Save", Icon = IconKind.Save, ShortcutText = "Ctrl+S", Command = new RelayCommand(() => { }) });
        file.Children.Add(MenuItem.Separator());

        var openRecent = new MenuItem { Text = "Open Recent", Icon = IconKind.FileText };
        openRecent.Children.Add(new MenuItem { Text = "project-one.sln", Command = new RelayCommand(() => { }) });
        openRecent.Children.Add(new MenuItem { Text = "project-two.sln", Command = new RelayCommand(() => { }) });
        file.Children.Add(openRecent);

        file.Children.Add(MenuItem.Separator());
        file.Children.Add(new MenuItem { Text = "Exit", Icon = IconKind.LogOut, ShortcutText = "Alt+F4", Command = new RelayCommand(() => { }) });

        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(new MenuItem { Text = "Undo", ShortcutText = "Ctrl+Z", Command = new RelayCommand(() => { }) });
        edit.Children.Add(new MenuItem { Text = "Redo", ShortcutText = "Ctrl+Y", IsEnabled = false });
        edit.Children.Add(MenuItem.Separator());
        edit.Children.Add(new MenuItem { Text = "Cut", Icon = IconKind.Scissors, ShortcutText = "Ctrl+X", Command = new RelayCommand(() => { }) });
        edit.Children.Add(new MenuItem { Text = "Copy", Icon = IconKind.Copy, ShortcutText = "Ctrl+C", Command = new RelayCommand(() => { }) });
        edit.Children.Add(new MenuItem { Text = "Paste", Icon = IconKind.Clipboard, ShortcutText = "Ctrl+V", Command = new RelayCommand(() => { }) });

        var view = new MenuItem { Text = "View" };
        view.Children.Add(new MenuItem { Text = "Zoom In", ShortcutText = "Ctrl++", Command = new RelayCommand(() => { }) });
        view.Children.Add(new MenuItem { Text = "Zoom Out", ShortcutText = "Ctrl+-", Command = new RelayCommand(() => { }) });
        view.Children.Add(MenuItem.Separator());
        view.Children.Add(new MenuItem { Text = "Toggle Sidebar", Icon = IconKind.Menu, Command = new RelayCommand(() => { }) });

        m.Items.Add(file);
        m.Items.Add(edit);
        m.Items.Add(view);
        return m;
    }

    // ── VirtualizedDropdownMenu ──

    private static Control BuildVirtualizedDropdownMenu()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        stack.Add(
            Section(
                "Large list (2,000 items)",
                BuildVirtualizedTrigger(new Button { Text = "Pick an item ▾", Variant = ButtonVariant.Secondary }, 2000)
            )
        );

        stack.Add(
            Section(
                "Very large list (5,000 items)",
                BuildVirtualizedTrigger(new Button { Text = "Pick from 5,000 ▾", Variant = ButtonVariant.Outline }, 5000)
            )
        );

        return stack;
    }

    private static Control BuildVirtualizedTrigger(Control target, int count)
    {
        var vm = new VirtualizedDropdownMenu { Target = target, MaxHeight = 320 };
        for (int i = 1; i <= count; i++)
            vm.AddItem($"Item {i}", () => { });
        return target;
    }
}
