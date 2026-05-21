using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class OverlaysView : ViewBase<OverlaysViewModel>
{
    private Dialog? _dialog;
    private AlertDialog? _alertDialog;
    private Drawer? _drawer;
    private Sheet? _sheet;
    private DropdownMenu? _dropdown;
    private Command? _palette;

    protected override Control BuildView(OverlaysViewModel vm)
    {
        // The modal controls have to be attached to the OwnerWindow's visual tree
        // so they can overlay everything when opened. We add them as siblings
        // of the showcase content via a host Panel.
        var openDialog = new Button { Text = "Open Dialog", Variant = ButtonVariant.Primary };
        var openAlert = new Button { Text = "Open AlertDialog", Variant = ButtonVariant.Destructive };
        var openDrawer = new Button { Text = "Open Drawer (right)", Variant = ButtonVariant.Outline };
        var openSheet = new Button { Text = "Open Sheet (bottom)", Variant = ButtonVariant.Outline };
        var openDropdownTarget = new Button { Text = "Open DropdownMenu ▾", Variant = ButtonVariant.Secondary };
        var openCommand = new Button { Text = "Open Command palette (Cmd-K)", Variant = ButtonVariant.Outline };

        _dialog = new Dialog
        {
            Title = "Confirm action",
            Content = new Label { Text = "Are you sure you want to proceed?", Wrap = true, Width = 360 },
        };
        _alertDialog = new AlertDialog
        {
            Title = "Delete this item?",
            Content = new Label { Text = "This action cannot be undone.", Wrap = true, Width = 360 },
        };
        _drawer = new Drawer
        {
            Side = Drawer.DrawerSide.Right,
            Extent = 320,
            Content = new Label { Text = "Drawer content goes here.", Wrap = true, Width = 280 },
        };
        _sheet = new Sheet
        {
            Content = new Label { Text = "Bottom sheet — typically a form or filter panel.", Wrap = true, Width = 480 },
        };
        _dropdown = new DropdownMenu { Target = openDropdownTarget };
        _dropdown.AddItem("Profile", () => { });
        _dropdown.AddItem("Settings", () => { });
        _dropdown.AddSeparator();
        _dropdown.AddItem("Sign out", () => { });

        _palette = new Command { Items = ["Go to Dashboard", "New Document", "Search Files", "Switch Theme"] };

        openDialog.Click += () => { _dialog.IsOpen = true; };
        openAlert.Click += () => { _alertDialog.IsOpen = true; };
        openDrawer.Click += () => { _drawer.IsOpen = true; };
        openSheet.Click += () => { _sheet.IsOpen = true; };
        openCommand.Click += () => { _palette.IsOpen = true; };

        var content = View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Overlays").FontSize(FontSize.Xl).Bold(),
                View.Label("Modal dialogs, side drawers, bottom sheets, dropdown menus, and the Cmd-K command palette.").Muted(),
                View.Divider(),

                View.Label("Dialog & AlertDialog").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Horizontal, 8, openDialog, openAlert),

                View.Divider(),
                View.Label("Drawer & Sheet").FontSize(FontSize.Lg).Bold(),
                View.Stack(Orientation.Horizontal, 8, openDrawer, openSheet),

                View.Divider(),
                View.Label("DropdownMenu").FontSize(FontSize.Lg).Bold(),
                openDropdownTarget,

                View.Divider(),
                View.Label("Command palette").FontSize(FontSize.Lg).Bold(),
                openCommand,

                View.Spacer(16)
            ).Padding(24)
        );

        // Compose the showcase content with the modal hosts so they live in the tree.
        var root = new Panel();
        root.Add(content);
        root.Add(_dialog);
        root.Add(_alertDialog);
        root.Add(_drawer);
        root.Add(_sheet);
        root.Add(_palette);
        return root;
    }
}
