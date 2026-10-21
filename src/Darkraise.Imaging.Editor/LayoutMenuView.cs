using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The layout button at the right end of the options strip and what it opens (spec §5.4): the layouts, the active one
/// checked and the built-ins with their chords; then Save current layout…, Reset for an active built-in, and Manage
/// layouts…, a small dialog that renames and deletes the person's own.
/// </summary>
public static class LayoutMenuView
{
    public const string StripItemName = "layout-menu-group";
    public const string ButtonName = "layout-menu";
    public const string SaveText = "Save current layout…";
    public const string ManageText = "Manage layouts…";
    public const string NoLayoutsText = "No saved layouts yet.";

    private static readonly CommandId[] LayoutCommands =
    [
        CommandId.ApplyLayout1,
        CommandId.ApplyLayout2,
        CommandId.ApplyLayout3,
        CommandId.ApplyLayout4,
    ];

    public static string ResetText(string name) => "Reset " + name;

    public static string RenameButtonName(string name) => "rename:" + name;

    public static string DeleteButtonName(string name) => "delete:" + name;

    /// <summary>A layout as the menu names it; Compact says what it does.</summary>
    public static string LabelFor(string name) => name == LayoutLibrary.Compact ? "Compact (panels as icons)" : name;

    /// <summary>
    /// The button, in a group of its own: a right dock hands its child the band's full height, which would stretch a
    /// bare button, whereas the group centres it.
    /// </summary>
    public static Control BuildStripItem(ImageEditorWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var group = new Inline { Name = StripItemName, Padding = Padding.Zero with { Left = ThemeManager.Current.SpacingSm } };
        var button = new Button
        {
            Name = ButtonName,
            Icon = IconKind.LayoutDashboard,
            IconSize = EditorMetrics.Glyph,
            Width = EditorMetrics.IconButton,
            Height = EditorMetrics.IconButton,
            Variant = ButtonVariant.Ghost,
        };
        EditorTooltips.Rich(
            button,
            "Panel layouts",
            null,
            "Switches, saves and resets panel layouts; Alt+1 to Alt+4 apply the built-ins."
        );
        button.Click += () => BuildMenu(workspace).ShowAtControl(button);
        group.Add(button);
        return group;
    }

    /// <summary>The menu as it stands now: built on every click so its check and chords are never stale.</summary>
    public static ContextMenu BuildMenu(ImageEditorWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var library = workspace.Layouts;
        string active = library.Active;
        var menu = new ContextMenu();
        foreach (string name in library.Names)
        {
            string target = name;
            menu.Items.Add(
                new MenuItem
                {
                    Text = LabelFor(name),
                    IsChecked = name == active,
                    ShortcutText = ChordFor(workspace, name),
                    Command = new RelayCommand(() => workspace.ApplyLayout(target)),
                }
            );
        }
        menu.Items.Add(MenuItem.Separator());
        // Save and Manage are discarded, as a menu command has nothing to await them with: Save's prompt checks the name
        // with NameError before SaveLayoutAs runs, and Manage's task only completes when its dialog closes.
        menu.Items.Add(new MenuItem { Text = SaveText, Command = new RelayCommand(() => _ = SaveCurrentAsync(workspace)) });
        if (LayoutLibrary.IsBuiltIn(active))
            menu.Items.Add(
                new MenuItem { Text = ResetText(active), Command = new RelayCommand(() => workspace.ResetLayout(active)) }
            );
        menu.Items.Add(
            new MenuItem
            {
                Text = ManageText,
                IsEnabled = !library.UserNames.IsEmpty,
                Command = new RelayCommand(() => _ = ManageAsync(workspace)),
            }
        );
        return menu;
    }

    /// <summary>The chord a built-in is on now, a rebinding included; null for the person's own and for an unbound one.</summary>
    public static string? ChordFor(ImageEditorWorkspace workspace, string name)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        int index = LayoutLibrary.BuiltInNames.IndexOf(name);
        // A built-in past the four Alt+1 to Alt+4 commands has no chord to show.
        if (index < 0 || index >= LayoutCommands.Length)
            return null;
        foreach (var shortcut in workspace.Shortcuts.Effective)
            if (shortcut.Binding.Command == LayoutCommands[index])
                return KeyChordText.Format(shortcut.Binding.Chord);
        return null;
    }

    /// <summary>Asks for a name and saves the column under it. Without a window to ask over, it does nothing.</summary>
    public static async Task SaveCurrentAsync(ImageEditorWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (workspace.Session.Host.DialogHost() is not Window owner)
            return;
        var prompt = new TextPromptDialogViewModel("Save Layout", "Name", "", workspace.Layouts.NameError);
        if (await TextPromptDialog.ShowAsync(owner, prompt).ConfigureAwait(true))
            workspace.SaveLayoutAs(prompt.Text);
    }

    /// <summary>The Manage layouts dialog over the host's window, completing when it closes.</summary>
    public static Task ManageAsync(ImageEditorWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (workspace.Session.Host.DialogHost() is not Window owner)
            return Task.CompletedTask;

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new ModalDialog
        {
            Title = "Manage Layouts",
            Dismissible = true,
            ShowCloseButton = true,
            Content = BuildManageList(workspace, prompt => TextPromptDialog.ShowAsync(owner, prompt)),
        };
        var close = new Button { Text = "Close", Variant = ButtonVariant.Primary };
        close.Click += () => dialog.IsOpen = false;
        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        footer.Add(close);
        dialog.Footer = footer;
        dialog.Closed += () =>
        {
            owner.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            done.TrySetResult();
        };
        owner.Add(dialog);
        dialog.IsOpen = true;
        return done.Task;
    }

    /// <summary>
    /// One row per layout of the person's own — its name, Rename… and Delete — rebuilt after each change, or a line
    /// saying there are none. Built-ins are not listed: they cannot be renamed or deleted. <paramref name="ask"/> shows
    /// the rename prompt and answers whether it was accepted. It is a function rather than the owner window so a test
    /// can answer the prompt, which a never-shown window's text box cannot: without an EDIT it raises no TextChanged.
    /// Without it, Rename… does nothing.
    /// </summary>
    internal static Panel BuildManageList(ImageEditorWorkspace workspace, Func<TextPromptDialogViewModel, Task<bool>>? ask)
    {
        var tokens = ThemeManager.Current;
        var list = new Panel { Layout = new StackLayout(Orientation.Vertical, tokens.SpacingSm) };

        void Rebuild()
        {
            foreach (var child in list.Children.ToArray())
                list.Remove(child);
            var names = workspace.Layouts.UserNames;
            if (names.IsEmpty)
            {
                list.Add(new Label { Text = NoLayoutsText, TextColor = ThemeColor.Muted });
                return;
            }
            foreach (string name in names)
                list.Add(Row(name));
        }

        Panel Row(string name)
        {
            var row = new Panel
            {
                Layout = new StackLayout(Orientation.Horizontal, tokens.SpacingSm) { Align = StackAlign.Center },
            };
            row.Add(new Label { Text = name });
            var rename = new Button { Name = RenameButtonName(name), Text = "Rename…" };
            // Discarded, as a click handler cannot await it: the prompt checks the new name with NameError, so Rename
            // throws only if the name were taken between that check and the call, which the modal prompt rules out.
            rename.Click += () => _ = RenameAsync(name);
            var delete = new Button
            {
                Name = DeleteButtonName(name),
                Text = "Delete",
                Variant = ButtonVariant.Destructive,
            };
            delete.Click += () =>
            {
                workspace.DeleteLayout(name);
                Rebuild();
            };
            row.Add(rename);
            row.Add(delete);
            return row;
        }

        async Task RenameAsync(string name)
        {
            if (ask is null)
                return;
            var prompt = new TextPromptDialogViewModel(
                "Rename Layout",
                "Name",
                name,
                text => workspace.Layouts.NameError(text, renaming: name)
            );
            if (!await ask(prompt).ConfigureAwait(true))
                return;
            workspace.Layouts.Rename(name, prompt.Text);
            workspace.RefreshAvailability();
            Rebuild();
        }

        Rebuild();
        return list;
    }
}
