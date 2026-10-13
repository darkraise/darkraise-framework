namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class WindowDialogDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "WindowDialog",
            IconKind.AppWindow,
            () =>
                Page(
                    "WindowDialog",
                    "Modal, themed top-level dialog window. While open it blocks its owner; dialogs stack so only "
                        + "the topmost is active. Semantic tint, button presets, size presets, and a tinted title bar.",
                    BuildPage()
                )
        );
    }

    private static Window? HostOf(Control c)
    {
        for (Control? cursor = c; cursor is not null; cursor = cursor.Parent)
            if (cursor is Window w)
                return w;
        return null;
    }

    private static WindowDialog Msg(
        string title,
        string message,
        SemanticVariant variant,
        DialogButtons? buttons = DialogButtons.OK,
        DialogSize size = DialogSize.Medium
    ) =>
        new()
        {
            Title = title,
            Message = message,
            Variant = variant,
            Buttons = buttons,
            Size = size,
        };

    private static Control BuildPage()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        var result = new Label { Text = "Result: —" };

        Button Trigger(string text, System.Func<WindowDialog> create)
        {
            var btn = new Button { Text = text, Variant = ButtonVariant.Primary };
            btn.Click += () =>
            {
                var host = HostOf(btn);
                if (host is null)
                    return;
                var dialog = create();
                dialog.Closed += r => result.Text = $"Result: {r}";
                dialog.Show(host);
            };
            return btn;
        }

        stack.Add(
            Section(
                "Semantic variants",
                Row(
                    Trigger("Default", () => Msg("Notice", "A plain themed dialog window.", SemanticVariant.Default)),
                    Trigger("Accent", () => Msg("Heads up", "An accent-tinted title bar.", SemanticVariant.Accent)),
                    Trigger("Success", () => Msg("Saved", "Your changes were saved.", SemanticVariant.Success)),
                    Trigger("Warning", () => Msg("Careful", "This action needs your attention.", SemanticVariant.Warning)),
                    Trigger("Info", () => Msg("Info", "Just so you know.", SemanticVariant.Info)),
                    // Destructive confirmation itself belongs to AlertDialog (modals.md), so the
                    // destructive WindowDialog example is an error notice, not a delete confirm.
                    Trigger(
                        "Destructive",
                        () =>
                            Msg(
                                "Delete failed",
                                "The item is locked by another process. Close it and try again.",
                                SemanticVariant.Destructive
                            )
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Button presets",
                Row(
                    Trigger(
                        "OK",
                        () => Msg("Backup complete", "Single acknowledge button.", SemanticVariant.Default, DialogButtons.OK)
                    ),
                    Trigger(
                        "OK / Cancel",
                        () =>
                            Msg(
                                "Rebuild search index?",
                                "The app stays usable while the index rebuilds.",
                                SemanticVariant.Accent,
                                DialogButtons.OKCancel
                            )
                    ),
                    Trigger(
                        "Yes / No",
                        () =>
                            Msg(
                                "Apply update now?",
                                "The app restarts after updating.",
                                SemanticVariant.Info,
                                DialogButtons.YesNo
                            )
                    ),
                    Trigger(
                        "Yes / No / Cancel",
                        () =>
                            Msg("Save changes?", "You have unsaved changes.", SemanticVariant.Warning, DialogButtons.YesNoCancel)
                    )
                ),
                result
            )
        );

        stack.Add(
            Section(
                "Sizes",
                Row(
                    Trigger(
                        "Small",
                        () => Msg("Small", "360px wide.", SemanticVariant.Default, DialogButtons.OK, DialogSize.Small)
                    ),
                    Trigger(
                        "Medium",
                        () => Msg("Medium", "480px wide.", SemanticVariant.Default, DialogButtons.OK, DialogSize.Medium)
                    ),
                    Trigger(
                        "Large",
                        () => Msg("Large", "640px wide.", SemanticVariant.Default, DialogButtons.OK, DialogSize.Large)
                    ),
                    Trigger(
                        "Auto",
                        () =>
                            Msg(
                                "Auto-sized",
                                "Width sized to content.",
                                SemanticVariant.Default,
                                DialogButtons.OK,
                                DialogSize.Auto
                            )
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Body sizing (a short message fits exactly, with no scrollbar; longer ones wrap and the window "
                    + "grows; only past the 480px body cap does the body scroll)",
                Row(
                    Trigger(
                        "Short message",
                        () => Msg("Notice", "One line, and the body stops right here — no scrollbar.", SemanticVariant.Default)
                    ),
                    Trigger(
                        "Wrapping message",
                        () =>
                            Msg(
                                "Release notes",
                                "This release reworks the dialog body so a long message wraps across as many lines as it "
                                    + "needs instead of clipping to a single line. The window grows to fit the wrapped text, "
                                    + "up to a sensible maximum, keeping the reading width comfortable at the medium preset.",
                                SemanticVariant.Info
                            )
                    ),
                    Trigger(
                        "Scrolling message",
                        () =>
                            Msg(
                                "License",
                                string.Concat(
                                    System.Linq.Enumerable.Repeat(
                                        "Permission is hereby granted, free of charge, to any person obtaining a copy of this "
                                            + "software and associated documentation files, to deal in the software without "
                                            + "restriction, including the rights to use, copy, modify, merge, publish, and "
                                            + "distribute it, subject to the following conditions. ",
                                        8
                                    )
                                ),
                                SemanticVariant.Default
                            )
                    )
                )
            )
        );

        // Modal proof: while a dialog is open the whole page is blocked (owner disabled).
        var counter = 0;
        var counterLabel = new Label { Text = "Clicks: 0" };
        var counterBtn = new Button { Text = "Counter — blocked while a dialog is open", Variant = ButtonVariant.Secondary };
        counterBtn.Click += () => counterLabel.Text = $"Clicks: {++counter}";
        stack.Add(
            Section(
                "Modal behavior (the page behind also blurs — Window.DisabledBackdropBlur, on by default; a "
                    + "cross-window effect, so only visible in the running app, not in a screenshot of this page)",
                Row(
                    Trigger(
                        "Open dialog",
                        () =>
                            Msg(
                                "Modal",
                                "The page behind me is blocked and blurred — try the counter button; nothing happens "
                                    + "until you close me.",
                                SemanticVariant.Accent
                            )
                    ),
                    counterBtn,
                    counterLabel
                )
            )
        );

        // Blocked-owner attention flash: clicking the disabled page behind an open dialog pulses an
        // accent card-ring on the dialog (FrameScheduler) and flashes its taskbar button (FlashWindowEx).
        // A cross-window / OS-level effect, so it only shows in the running app, never in a screenshot.
        stack.Add(
            Section(
                "Blocked-owner attention flash (open the dialog, then click the dimmed page behind it — the "
                    + "dialog pulses an accent ring and flashes its taskbar button to pull your eye back; a "
                    + "cross-window / OS effect, only visible in the running app)",
                Row(
                    Trigger(
                        "Open dialog, then click the page",
                        () =>
                            Msg(
                                "I'm over here",
                                "The page behind me is blocked. Click it and I flash for attention — an accent "
                                    + "card-ring pulse plus a taskbar flash — instead of nothing happening.",
                                SemanticVariant.Accent
                            )
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Tinted caption (explicit opt-in — reserve it for errors that must be unmissable)",
                Row(
                    Trigger(
                        "Untinted (default)",
                        () =>
                            Msg(
                                "Delete failed",
                                "The item is locked by another process. Close it and try again.",
                                SemanticVariant.Destructive
                            )
                    ),
                    Trigger(
                        "TintedCaption = true",
                        () =>
                        {
                            var dialog = Msg(
                                "Delete failed",
                                "The item is locked by another process. Close it and try again.",
                                SemanticVariant.Destructive
                            );
                            // Never implied by Variant — tinting the caption is a separate opt-in
                            // (modals.md: "Don't tint every informational dialog's caption").
                            dialog.TintedCaption = true;
                            return dialog;
                        }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Title bar Content slot (free-form content between the title and the system buttons)",
                Row(TitleBarContentTrigger())
            )
        );

        stack.Add(
            Section(
                "Custom content padding (default is tighter — SpacingLg / 16px — for density; custom ContentPadding "
                    + "overrides it)",
                Row(NestedTrigger(), Trigger("Custom content", BuildCustomDialog))
            )
        );

        stack.Add(
            Section(
                "Body/footer divider (a 1px hairline separates the footer from the body by default; it is skipped "
                    + "automatically when the dialog has no footer)",
                Row(
                    Trigger(
                        "With footer (divider shown)",
                        () =>
                            Msg(
                                "Body/footer divider",
                                "ShowFooterDivider defaults to true, so a 1px hairline separates this message from "
                                    + "the button row below.",
                                SemanticVariant.Default
                            )
                    ),
                    Trigger(
                        "No footer (divider hidden)",
                        () =>
                            new WindowDialog
                            {
                                Title = "No footer",
                                Message =
                                    "This dialog has no footer, so no divider is drawn even though "
                                    + "ShowFooterDivider is still true — the flag only matters once a footer exists.",
                                Buttons = null,
                            }
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Default and cancel buttons (a custom footer nominates the button Enter clicks and the one Esc clicks)",
                """
                var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
                var discard = new Button { Text = "Discard", Variant = ButtonVariant.Secondary };
                var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
                footer.Add(discard);
                footer.Add(save);
                var dialog = new WindowDialog
                {
                    Title = "Rename project",
                    Content = new TextBox { Text = "Untitled", Width = 320 },
                    Buttons = null,
                    Footer = footer,
                    DefaultButton = save,
                    CancelButton = discard,
                };
                save.Click += () => dialog.RequestClose(DialogResult.OK);
                discard.Click += () => dialog.RequestClose(DialogResult.Cancel);
                dialog.Show(owner);
                """,
                Row(Trigger("Custom footer with default and cancel", BuildDefaultCancelDialog))
            )
        );

        return stack;
    }

    private static WindowDialog BuildDefaultCancelDialog()
    {
        var save = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        var discard = new Button { Text = "Discard", Variant = ButtonVariant.Secondary };
        var footer = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.End };
        footer.Add(discard);
        footer.Add(save);
        var dialog = new WindowDialog
        {
            Title = "Rename project",
            Content = new TextBox { Text = "Untitled", Width = 320 },
            Buttons = null,
            Footer = footer,
            DefaultButton = save,
            CancelButton = discard,
        };
        save.Click += () => dialog.RequestClose(DialogResult.OK);
        discard.Click += () => dialog.RequestClose(DialogResult.Cancel);
        return dialog;
    }

    private static Button TitleBarContentTrigger()
    {
        var btn = new Button { Text = "Title-bar search field", Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            var host = HostOf(btn);
            if (host is null)
                return;
            var dialog = new WindowDialog
            {
                Title = "Settings",
                Buttons = DialogButtons.OK,
                Size = DialogSize.Large,
            };
            var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            body.Add(
                new Label
                {
                    Text =
                        "WindowTitleBar.Content fills the space between the title and the system buttons — "
                        + "typical hosts: a menu strip, a tab strip, a breadcrumb, or the search field above.",
                    Wrap = true,
                }
            );
            dialog.Content = body;

            // The dialog's caption is a WindowTitleBar; dock the field right so it sits
            // beside the close button, padded to center within the 36px strip.
            var slot = new Panel { Padding = new Padding(8, 5) };
            var slotLayout = new DockLayout();
            slot.Layout = slotLayout;
            var search = new TextBox { Placeholder = "Search settings", Width = 220 };
            slotLayout.SetDockPosition(search, DockPosition.Right);
            slot.Add(search);
            dialog.TitleBar!.Content = slot;

            dialog.Show(host);
        };
        return btn;
    }

    private static Button NestedTrigger()
    {
        var btn = new Button { Text = "Open nested dialog", Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            var host = HostOf(btn);
            if (host is null)
                return;
            var parent = new WindowDialog
            {
                Title = "Parent dialog",
                Variant = SemanticVariant.Accent,
                Buttons = DialogButtons.OK,
            };
            var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
            body.Add(
                new Label { Text = "I block the main window. Open another dialog from here — it blocks me in turn.", Wrap = true }
            );
            var nestBtn = new Button { Text = "Open a dialog from this dialog", Variant = ButtonVariant.Secondary };
            nestBtn.Click += () =>
                new WindowDialog
                {
                    Title = "Nested dialog",
                    Message = "Only I am active now — the main window and the parent dialog are both blocked.",
                    Variant = SemanticVariant.Info,
                    Buttons = DialogButtons.OK, // explicit: a message dialog needs its acknowledge button
                }.Show(parent);
            body.Add(nestBtn);
            parent.Content = body;
            parent.Show(host);
        };
        return btn;
    }

    private static WindowDialog BuildCustomDialog()
    {
        var body = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        body.Add(new Label { Text = "Custom content with your own controls:", Wrap = true });
        body.Add(new TextBox { Placeholder = "Type something" });
        return new WindowDialog
        {
            Title = "Custom",
            TitleIcon = IconKind.Pencil,
            Content = body,
            Buttons = DialogButtons.OKCancel,
            Variant = SemanticVariant.Accent,
        };
    }
}
