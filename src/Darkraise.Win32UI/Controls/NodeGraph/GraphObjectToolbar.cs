namespace Darkraise.Win32UI.Controls;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A horizontal strip of buttons built from the MenuItem array a node or edge carries. The graph
/// object is supplied as every button's CommandParameter, so one shared item array serves every
/// object in the graph and a RelayCommand&lt;GraphNode&gt; still knows what it acted on.
/// </summary>
internal sealed class GraphObjectToolbar : Inline
{
    internal GraphObjectToolbar(IReadOnlyList<MenuItem> items, object commandParameter)
    {
        ArgumentNullException.ThrowIfNull(items);
        // Inline is the HORIZONTAL layout primitive (StackPanel is vertical, and its orientation is not
        // an assignable property). Inline defaults to Gap = Sm; tighten it for a toolbar.
        Gap = StackGap.Xs;
        IsVisualNode = true;

        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                Add(new Divider { Orientation = Orientation.Vertical });
                continue;
            }

            var button = new Button
            {
                Text = item.Text,
                Icon = item.Icon,
                // MenuItem calls it IsEnabled; Control calls it Enabled. Easy to conflate.
                Enabled = item.IsEnabled,
                Variant = ToButtonVariant(item.Variant),
            };

            // spec 7.4: Children opens the existing ContextMenu rather than inventing a submenu.
            // A child-bearing item's own Command (if any) is superseded by opening its children —
            // otherwise a typical submenu-parent item (no Command of its own) would render an inert
            // button with no way to reach its children.
            button.Command = item.HasChildren
                ? new RelayCommand(() => OpenChildMenu(item, commandParameter, button))
                : item.Command;
            button.CommandParameter = item.HasChildren ? null : commandParameter;

            Add(button);
        }

        _items = items;
    }

    private readonly IReadOnlyList<MenuItem> _items;

    /// <summary>
    /// Re-read the presentation state of the items this toolbar was built from. A selected object's
    /// toolbar can live for as long as the selection does, so a consumer toggling IsEnabled on the
    /// shared array would otherwise see nothing until the toolbar happened to be rebuilt — while the
    /// ContextMenu path, fed by per-open copies, picked the change up immediately. Only the four
    /// display properties are refreshed: the commands and their parameters are wired once, and
    /// rebuilding them here would drop the child-menu closures.
    /// </summary>
    internal void RefreshItemState()
    {
        int index = 0;
        foreach (var item in _items)
        {
            if (index >= Children.Count)
                break;

            if (item.IsSeparator)
            {
                index++;
                continue;
            }

            if (Children[index] is Button button)
            {
                button.Text = item.Text;
                button.Icon = item.Icon;
                button.Enabled = item.IsEnabled;
                button.Variant = ToButtonVariant(item.Variant);
            }

            index++;
        }
    }

    /// <summary>
    /// MenuPopup invokes a row via <c>item.Command.Execute(item.CommandParameter)</c> — it reads the
    /// item's OWN CommandParameter, not one supplied by the caller. The children living on a shared
    /// MenuItem[] (one array serving every node) all carry a null CommandParameter, so handing them
    /// to the ContextMenu unmodified would fire every handler with no idea which graph object it
    /// acted on. Mutating <c>child.CommandParameter</c> in place would "fix" that by leaking one
    /// node's identity into the shared array, breaking it for every other node. Instead, build
    /// per-open shallow copies with CommandParameter set to this toolbar's graph object, leaving the
    /// originals — and the shared array — untouched.
    /// </summary>
    private static void OpenChildMenu(MenuItem parent, object commandParameter, Button anchor)
    {
        var menu = new ContextMenu();
        foreach (var child in parent.Children)
            menu.Items.Add(CopyWithParameter(child, commandParameter));
        menu.ShowAtControl(anchor);
    }

    /// <summary>
    /// Copies the fields a ContextMenu row actually reads/paints, substituting CommandParameter for
    /// the graph object. Grandchildren are intentionally NOT copied — one level of submenu is enough
    /// for now (a child-of-a-child would need its own CommandParameter substitution at open time too,
    /// which nothing here currently needs); this is a deliberate depth cap, not a silent truncation bug.
    /// </summary>
    private static MenuItem CopyWithParameter(MenuItem source, object commandParameter) =>
        new()
        {
            Text = source.Text,
            Icon = source.Icon,
            ShortcutText = source.ShortcutText,
            Command = source.Command,
            CommandParameter = commandParameter,
            IsSeparator = source.IsSeparator,
            IsEnabled = source.IsEnabled,
            Variant = source.Variant,
        };

    /// <summary>
    /// MenuItem speaks SemanticVariant, Button speaks ButtonVariant, and they are not the same
    /// enum. Success has no button equivalent, so it falls back to the neutral chrome style rather
    /// than silently borrowing a colour that means something else.
    /// </summary>
    private static ButtonVariant ToButtonVariant(SemanticVariant variant) =>
        variant switch
        {
            SemanticVariant.Accent => ButtonVariant.Primary,
            SemanticVariant.Destructive => ButtonVariant.Destructive,
            SemanticVariant.Warning => ButtonVariant.Warning,
            _ => ButtonVariant.Ghost,
        };
}
