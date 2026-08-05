namespace Darkraise.Win32UI.Controls;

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
        // Inline is the HORIZONTAL layout primitive (Stack is vertical, and its orientation is not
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

            Add(
                new Button
                {
                    Text = item.Text,
                    Icon = item.Icon,
                    // MenuItem calls it IsEnabled; Control calls it Enabled. Easy to conflate.
                    Enabled = item.IsEnabled,
                    Variant = ToButtonVariant(item.Variant),
                    Command = item.Command,
                    CommandParameter = commandParameter,
                }
            );
        }
    }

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
