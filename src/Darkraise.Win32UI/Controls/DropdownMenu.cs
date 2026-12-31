namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Click-anchored dropdown menu. Mirrors the web template's
/// <c>&lt;DropdownMenu&gt;</c>. Composed as a <see cref="Popover"/> whose
/// content is a <see cref="MenuItemsView"/> — the same row renderer used by
/// <see cref="ContextMenu"/>, so a dropdown and a context menu look identical
/// (icon area, hover, shortcut column, separators, sub-arrows).
/// </summary>
/// <remarks>
/// Differs from <see cref="Menu"/> which renders a horizontal menubar, and from
/// <see cref="ContextMenu"/> which opens on right-click anywhere inside its host.
/// DropdownMenu opens when its <see cref="Popover.Target"/> trigger is clicked.
/// </remarks>
public class DropdownMenu : Popover
{
    private readonly System.Collections.Generic.List<MenuItem> _items = [];

    internal IReadOnlyList<MenuItem> ItemsForTest => _items;
    private readonly MenuItemsView _view;

    public DropdownMenu()
    {
        // No extra padding: the menu rows span the popup edge-to-edge and carry
        // their own inset hover, exactly like the context menu.
        ContentPadding = NoContentPadding;
        _view = new MenuItemsView(_items) { Dismiss = () => IsOpen = false };
        Content = _view;
        Opened += () => RaiseTriggerState(1);
        Closed += () => RaiseTriggerState(0);
    }

    // The menu's open state is the ExpandCollapseState of the trigger UI Automation expands it through.
    private void RaiseTriggerState(int state)
    {
        if (Target is { } trigger && ReferenceEquals(trigger.AutomationExpandTarget, this))
            Automation.Providers.AutomationEvents.PropertyChanged(
                trigger,
                Automation.Providers.UiaProviderIds.ExpandCollapseStateProperty,
                state
            );
    }

    protected override void AttachTrigger(Control target)
    {
        base.AttachTrigger(target);
        target.AutomationExpandTarget = this;
    }

    protected override void DetachTrigger(Control target)
    {
        base.DetachTrigger(target);
        if (ReferenceEquals(target.AutomationExpandTarget, this))
            target.AutomationExpandTarget = null;
    }

    /// <summary>
    /// Rows shown before the menu caps its height and scrolls (mouse wheel, scrollbar drag).
    /// Long menus only paint their visible rows. Defaults to 10.
    /// </summary>
    public int MaxVisibleItems
    {
        get => _view.MaxVisibleItems;
        set => _view.MaxVisibleItems = value;
    }

    /// <summary>
    /// Add a menu item with a click handler. The handler runs when the user
    /// clicks the item; the dropdown auto-dismisses afterwards.
    /// </summary>
    public DropdownMenu AddItem(string text, System.Action onClick) => AddItem(text, null, onClick);

    /// <summary>Add a menu item with a leading icon and a click handler.</summary>
    public DropdownMenu AddItem(string text, IconKind? icon, System.Action onClick, bool enabled = true)
    {
        _items.Add(
            new MenuItem
            {
                Text = text,
                Icon = icon,
                IsEnabled = enabled,
                Command = new Darkraise.Mvvm.RelayCommand(onClick),
            }
        );
        return this;
    }

    /// <summary>Add a menu item with a leading icon, a click handler, and a semantic color (e.g. Destructive for Delete).</summary>
    public DropdownMenu AddItem(string text, IconKind? icon, System.Action onClick, SemanticVariant variant, bool enabled = true)
    {
        _items.Add(
            new MenuItem
            {
                Text = text,
                Icon = icon,
                Variant = variant,
                IsEnabled = enabled,
                Command = new Darkraise.Mvvm.RelayCommand(onClick),
            }
        );
        return this;
    }

    /// <summary>Add a pre-built <see cref="MenuItem"/> (e.g. with a shortcut or command).</summary>
    public DropdownMenu AddItem(MenuItem item)
    {
        _items.Add(item);
        return this;
    }

    /// <summary>Add a thin theme-border separator between groups of items.</summary>
    public DropdownMenu AddSeparator()
    {
        _items.Add(MenuItem.Separator());
        return this;
    }
}
