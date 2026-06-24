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
                    "Non-modal, themed top-level dialog window. The app stays interactive while it is open. "
                        + "Semantic tint, button presets, size presets, and a tinted title bar.",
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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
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
                    Trigger(
                        "Destructive",
                        () => Msg("Delete item?", "This cannot be undone.", SemanticVariant.Destructive, DialogButtons.OKCancel)
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Button presets",
                Row(
                    Trigger("OK", () => Msg("OK", "Single acknowledge button.", SemanticVariant.Default, DialogButtons.OK)),
                    Trigger(
                        "OK / Cancel",
                        () => Msg("Confirm", "Proceed with the operation?", SemanticVariant.Accent, DialogButtons.OKCancel)
                    ),
                    Trigger(
                        "Yes / No",
                        () => Msg("Question", "Do you want to continue?", SemanticVariant.Info, DialogButtons.YesNo)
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

        // Non-modal proof: a counter that keeps working while a dialog is open.
        var counter = 0;
        var counterLabel = new Label { Text = "Clicks: 0" };
        var counterBtn = new Button { Text = "Click me — works while a dialog is open", Variant = ButtonVariant.Secondary };
        counterBtn.Click += () => counterLabel.Text = $"Clicks: {++counter}";
        stack.Add(
            Section(
                "Non-modal proof",
                Row(
                    Trigger(
                        "Open dialog",
                        () =>
                            Msg(
                                "Still interactive",
                                "Click the counter button behind me — it still works.",
                                SemanticVariant.Accent
                            )
                    ),
                    counterBtn,
                    counterLabel
                )
            )
        );

        stack.Add(Section("Multiple + custom", Row(MultiTrigger(), Trigger("Custom content", BuildCustomDialog))));

        return stack;
    }

    private static Button MultiTrigger()
    {
        var btn = new Button { Text = "Open two at once", Variant = ButtonVariant.Primary };
        btn.Click += () =>
        {
            var host = HostOf(btn);
            if (host is null)
                return;
            new WindowDialog
            {
                Title = "First",
                Message = "I am the first dialog.",
                Variant = SemanticVariant.Info,
                StartPosition = DialogStartPosition.CenterScreen,
            }.Show(host);
            new WindowDialog
            {
                Title = "Second",
                Message = "And I am the second — both open, the app stays live.",
                Variant = SemanticVariant.Success,
            }.Show(host);
        };
        return btn;
    }

    private static WindowDialog BuildCustomDialog()
    {
        var body = new LPC.Stack { Gap = LPC.StackGap.Sm };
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
