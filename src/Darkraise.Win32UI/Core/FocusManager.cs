namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Simple tab chain traversal via depth-first document order.
/// </summary>
internal static class FocusManager
{
    /// <summary>
    /// Get the next focusable control in document order (DFS).
    /// </summary>
    public static Control? GetNextFocusable(Control root, Control? current, bool reverse = false)
    {
        var all = GetFocusableControls(root);
        if (all.Count == 0)
            return null;

        if (current is null)
            return all[0];

        int idx = all.IndexOf(current);
        if (idx < 0)
            return all[0];

        if (reverse)
            return all[(idx - 1 + all.Count) % all.Count];
        else
            return all[(idx + 1) % all.Count];
    }

    internal static List<Control> GetFocusableControls(Control root)
    {
        var result = new List<Control>();
        CollectFocusable(root, result);
        return result;
    }

    private static void CollectFocusable(Control node, List<Control> result)
    {
        if (!node.Visible || !node.Enabled)
            return;

        if (node.Focusable && node.IsVisualNode)
            result.Add(node);

        if (node is ContainerControl container)
        {
            foreach (var child in container.Children)
                CollectFocusable(child, result);
        }
    }
}
