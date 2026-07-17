namespace Darkraise.Win32UIShowcase.DataManager.Views;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;

public sealed partial class DataManagerView
{
    // ── Title-bar menu (spec §5: File / Edit / View / Help) ──

    private Menu BuildMenu()
    {
        var menu = new Menu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "File",
                Children =
                {
                    Wired("Add user…", OpenAddDialog, "Ctrl+N"),
                    Wired("Export CSV", ExportUsers),
                    MenuItem.Separator(),
                    Wired("Close window", CloseWindow, "Ctrl+W"),
                },
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Edit",
                Children =
                {
                    Disabled("Undo", "Ctrl+Z"),
                    Disabled("Redo", "Ctrl+Y"),
                    MenuItem.Separator(),
                    Disabled("Cut", "Ctrl+X"),
                    Disabled("Copy", "Ctrl+C"),
                    Disabled("Paste", "Ctrl+V"),
                },
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "View",
                Children =
                {
                    Wired("Light", () => ThemeManager.SetMode(ThemeMode.Light)),
                    Wired("Dark", () => ThemeManager.SetMode(ThemeMode.Dark)),
                    Wired("Follow system", () => ThemeManager.SetMode(ThemeMode.System)),
                },
            }
        );
        menu.Items.Add(
            new MenuItem
            {
                Text = "Help",
                Children = { Disabled("Documentation"), MenuItem.Separator(), Wired("About Northwind admin", ShowAbout) },
            }
        );
        return menu;
    }

    private static MenuItem Wired(string text, Action action, string? shortcut = null) =>
        new()
        {
            Text = text,
            ShortcutText = shortcut,
            Command = new RelayCommand(action),
        };

    private static MenuItem Disabled(string text, string? shortcut = null) =>
        new()
        {
            Text = text,
            ShortcutText = shortcut,
            IsEnabled = false,
        };

    private void CloseWindow() => _window?.Close();

    // ── Row kebab menu (spec §3/§5) ──

    private void OpenRowMenu(DataGridCellMouseContext c)
    {
        if (c.RowItem is not User user)
            return;
        c.Handled = true;
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        var menu = new ContextMenu();
        menu.Items.Add(
            new MenuItem
            {
                Text = "Edit…",
                Icon = IconKind.Pencil,
                Command = new RelayCommand(() => OpenEditDialog(user)),
            }
        );
        var assign = new MenuItem { Text = "Assign role", Icon = IconKind.Shield };
        foreach (var role in DataManagerSeed.Roles)
            assign.Children.Add(
                new MenuItem { Text = DataManagerSeed.RoleLabel(role), Command = new RelayCommand(() => AssignRole(user, role)) }
            );
        menu.Items.Add(assign);
        menu.Items.Add(
            new MenuItem
            {
                Text = "Deactivate",
                Icon = IconKind.UserMinus,
                Command = new RelayCommand(() => _vm.DeactivateUser(user)),
            }
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = "Delete",
                Icon = IconKind.Trash2,
                Variant = SemanticVariant.Destructive,
                Command = new RelayCommand(() => ConfirmDelete([user])),
            }
        );
        menu.Show(window.Handle, c.Grid);
    }

    private void AssignRole(User user, UserRole role) => _vm.SaveUser(user, user.Name, user.Email, role, user.Status);

    // ── Bulk assign-role menu (spec §5) ──

    private void OpenBulkAssignRoleMenu()
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;
        var menu = new ContextMenu();
        foreach (var role in DataManagerSeed.Roles)
            menu.Items.Add(
                new MenuItem
                {
                    Text = DataManagerSeed.RoleLabel(role),
                    Command = new RelayCommand(() => _vm.BulkAssignRole(role)),
                }
            );
        menu.Show(window.Handle);
    }

    // ── Destructive delete (spec §3/§5: AlertDialog) ──

    private void ConfirmDelete(IReadOnlyList<User> users)
    {
        if (users.Count == 0)
            return;
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        string noun = users.Count == 1 ? "user" : $"{users.Count} users";
        var dialog = new AlertDialog
        {
            Variant = SemanticVariant.Destructive,
            BadgeIcon = IconKind.TriangleAlert,
            Title = $"Delete {noun}",
            Message =
                $"This permanently removes {DataManagerViewModel.DescribeUsers(users)} from the directory. "
                + "This cannot be undone.",
            ConfirmText = $"Delete {noun}",
        };
        dialog.Confirmed += () => _vm.DeleteUsers(users);
        dialog.Closed += () => window.Remove(dialog);
        window.Add(dialog);
        dialog.IsOpen = true;
    }

    // ── Edit / Add dialog (spec §3/§5: ModalDialog with Field rows + a switch row) ──

    private void OpenEditDialog(User user) =>
        ShowUserDialog(
            "Edit user",
            user.Name,
            user.Email,
            user.Role,
            user.Status == UserStatus.Active,
            (name, email, role, active) =>
                _vm.SaveUser(user, name, email, role, active ? UserStatus.Active : UserStatus.Deactivated)
        );

    private void OpenAddDialog() =>
        ShowUserDialog(
            "Add user",
            "",
            "",
            UserRole.Editor,
            active: true,
            (name, email, role, active) => _vm.AddUser(name, email, role, active ? UserStatus.Active : UserStatus.Invited)
        );

    private void ShowUserDialog(
        string title,
        string name,
        string email,
        UserRole role,
        bool active,
        Action<string, string, UserRole, bool> onSave
    )
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        var nameBox = new TextBox { Text = name };
        var emailBox = new TextBox { Text = email };
        var roleCombo = new ComboBox();
        roleCombo.Items.AddRange(DataManagerSeed.Roles.Select(DataManagerSeed.RoleLabel));
        roleCombo.SelectedIndex = (int)role;
        var toggle = View.ToggleSwitch().IsOn(active).Build();

        var form = View.VStack(
                View.Field("Full name", nameBox),
                View.Field("Email", emailBox, "first.last@northwind.dev"),
                View.Field("Role", roleCombo, "Editors can create and edit records but can't manage users."),
                BuildSwitchRow(toggle)
            )
            .Gap(StackGap.Md)
            .Build();

        var dialog = new ModalDialog
        {
            Title = title,
            CardWidth = 400,
            Dismissible = true,
            Content = form,
        };

        var cancel = View.Button("Cancel").Variant(ButtonVariant.Ghost).OnClick(() => dialog.IsOpen = false).Build();
        var save = View.Button("Save")
            .Variant(ButtonVariant.Primary)
            .OnClick(() =>
            {
                var picked = DataManagerSeed.Roles[Math.Clamp(roleCombo.SelectedIndex, 0, DataManagerSeed.Roles.Count - 1)];
                onSave(nameBox.Text.Trim(), emailBox.Text.Trim(), picked, toggle.IsOn);
                dialog.IsOpen = false;
            })
            .Build();
        dialog.Footer = View.HStack(cancel, save).Gap(StackGap.Sm).Justify(StackJustify.End).Build();
        dialog.Closed += () => window.Remove(dialog);
        window.Add(dialog);
        dialog.IsOpen = true;
    }

    private static Control BuildSwitchRow(ToggleSwitch toggle)
    {
        var heading = View.Label("Account active").FontSize(FontSize.Body).Build();
        heading.FontWeight = 600;
        var subtitle = View.Label("Deactivated users keep their data but can't sign in.")
            .FontSize(FontSize.Small)
            .Muted()
            .Wrap()
            .Build();
        var text = View.VStack(heading, subtitle).Gap(StackGap.None).Build();

        var card = new Card();
        card.Add(View.DockPanel().Dock(toggle, DockPosition.Right).Fill(text).Build());
        return card;
    }

    // ── About (spec §5: info dialog; AlertDialog is destructive-only, so a ModalDialog) ──

    private void ShowAbout()
    {
        if (_window is not { } window || window.Handle == IntPtr.Zero)
            return;

        var body = View.VStack(
                View.Label("Northwind admin").FontSize(FontSize.Emphasis).Bold().Build(),
                View.Label("A full CRUD directory showcasing the Darkraise.Win32UI DataGrid:")
                    .FontSize(FontSize.Small)
                    .Muted()
                    .Build(),
                View.Label("checkbox selection, sorting, inline editing, bulk actions, and pagination.")
                    .FontSize(FontSize.Small)
                    .Muted()
                    .Build()
            )
            .Gap(StackGap.Sm)
            .Build();

        ModalDialog dialog = null!;
        var ok = View.Button("OK").Variant(ButtonVariant.Primary).OnClick(() => dialog.IsOpen = false).Build();
        dialog = View.ModalDialog("About Northwind admin", body, ok);
        dialog.Closed += () => window.Remove(dialog);
        window.Add(dialog);
        dialog.IsOpen = true;
    }
}
