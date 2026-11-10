using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

// Inside Darkraise.Imaging.* the bare name binds to the Darkraise.Imaging.Color namespace first.
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The menu a right-click on the canvas surround opens (spec §7.1): the surround choices with a check, Custom Color…,
/// then Pixel Grid and Rulers as checked toggles. Built fresh at each right-click, so its checks are never stale.
/// </summary>
public static class CanvasSurroundMenu
{
    public const string CustomText = "Custom Color…";
    public const string PixelGridText = "Pixel Grid";
    public const string RulersText = "Rulers";

    private static readonly CanvasSurround[] FixedChoices =
    [
        CanvasSurround.FollowTheme,
        CanvasSurround.Black,
        CanvasSurround.DarkGrey,
        CanvasSurround.MediumGrey,
        CanvasSurround.LightGrey,
    ];

    public static string LabelFor(CanvasSurround surround) =>
        surround switch
        {
            CanvasSurround.FollowTheme => "Follow Theme",
            CanvasSurround.Black => "Black",
            CanvasSurround.DarkGrey => "Dark Gray",
            CanvasSurround.MediumGrey => "Medium Gray",
            CanvasSurround.LightGrey => "Light Gray",
            _ => CustomText,
        };

    /// <param name="view">The settings the checks show.</param>
    /// <param name="change">Writes a change to the view settings.</param>
    /// <param name="pickCustom">Asks for the custom color.</param>
    /// <param name="toggleRulers">Shows or hides the rulers; null leaves the row out, for a host without rulers.</param>
    public static ContextMenu Build(
        ViewSettings view,
        Action<Func<ViewSettings, ViewSettings>> change,
        Action pickCustom,
        Action? toggleRulers
    )
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(pickCustom);

        var menu = new ContextMenu();
        foreach (var surround in FixedChoices)
        {
            var choice = surround;
            menu.Items.Add(
                new MenuItem
                {
                    Text = LabelFor(surround),
                    IsChecked = view.Surround == surround,
                    Command = new RelayCommand(() => change(v => v with { Surround = choice })),
                }
            );
        }
        menu.Items.Add(
            new MenuItem
            {
                Text = CustomText,
                IsChecked = view.Surround == CanvasSurround.Custom,
                Command = new RelayCommand(pickCustom),
            }
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(
            new MenuItem
            {
                Text = PixelGridText,
                IsChecked = view.PixelGrid,
                Command = new RelayCommand(() => change(v => v with { PixelGrid = !v.PixelGrid })),
            }
        );
        if (toggleRulers is not null)
            menu.Items.Add(
                new MenuItem
                {
                    Text = RulersText,
                    IsChecked = view.RulersVisible,
                    Command = new RelayCommand(toggleRulers),
                }
            );
        return menu;
    }

    /// <summary>Opens <paramref name="menu"/> at the pointer, over <paramref name="trigger"/>'s window; outside a window it does nothing.</summary>
    public static void ShowAtPointer(ContextMenu menu, Control trigger)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(trigger);
        for (Control? node = trigger; node is not null; node = node.Parent)
            if (node is Window window)
            {
                menu.Show(window.Handle, trigger);
                return;
            }
    }

    /// <summary>Asks for the custom surround color over <paramref name="owner"/>; null when the person cancels.</summary>
    public static Task<Color?> PickCustomAsync(Window owner, Color initial)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var done = new TaskCompletionSource<Color?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Color? picked = null;

        var dialog = new ModalDialog
        {
            Title = "Surround Color",
            Dismissible = true,
            ScrimCloses = () => false,
            ShowCloseButton = true,
        };
        var picker = new ColorPicker
        {
            Embedded = true,
            ShowArea = true,
            ShowHexInput = true,
            ShowPresets = false,
            Value = initial,
        };
        dialog.Content = picker;

        var cancel = new Button { Text = "Cancel" };
        var ok = new Button { Text = "OK", Variant = ButtonVariant.Primary };
        cancel.Click += () => dialog.IsOpen = false;
        ok.Click += () =>
        {
            picked = picker.Value;
            dialog.IsOpen = false;
        };
        var footer = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm)
            {
                Justify = StackJustify.End,
                Align = StackAlign.Center,
            },
        };
        footer.Add(cancel);
        footer.Add(ok);
        dialog.Footer = footer;

        dialog.Closed += () =>
        {
            owner.Remove(dialog); // one-shot: drop the overlay from the host's tree, disposing its subtree.
            done.TrySetResult(picked);
        };
        owner.Add(dialog);
        dialog.IsOpen = true;
        return done.Task;
    }
}
