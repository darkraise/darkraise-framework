namespace Darkraise.Win32UI.Controls;

public partial class ContainerControl
{
    /// <summary>
    /// Whether this container is a container-query subject — that is, whether its descendants'
    /// responsive rules resolve against ITS content width.
    /// </summary>
    /// <remarks>
    /// A container returning true MUST call <see cref="ResolveResponsive(int)"/> from its own layout.
    /// The two are a pair: the flag stops an ancestor's recursion at this node on the promise that
    /// this node resolves its own subtree, so a container that claims the flag and never resolves
    /// silently disables every rule beneath it.
    /// </remarks>
    protected internal virtual bool IsQueryContainer => false;

    /// <summary>
    /// Resolves the responsive rules of this container's whole subtree against
    /// <paramref name="contentWidth"/>, its own content-box width in LOGICAL pixels.
    /// </summary>
    /// <remarks>
    /// Descends through descendants that are not themselves query containers, so a rule declared on
    /// a control nested inside plain wrappers still resolves — CSS resolves a container query
    /// against the nearest ancestor CONTAINER, not the nearest ancestor box.
    /// </remarks>
    protected void ResolveResponsive(int contentWidth)
    {
        if (contentWidth <= 0)
            return;

        Control.BeginResponsiveResolve();
        try
        {
            ResolveSubtree(this, contentWidth);
        }
        finally
        {
            Control.EndResponsiveResolve();
        }
    }

    private static void ResolveSubtree(ContainerControl container, int contentWidth)
    {
        var children = container.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];

            // Invisible children are resolved too — a rule that hides a control must be able to bring
            // it back, and every layout manager skips invisible children before Measure.
            child.ApplyResponsive(contentWidth);

            if (child is ContainerControl nested && !nested.IsQueryContainer)
                ResolveSubtree(nested, contentWidth);
        }
    }
}
