namespace Darkraise.Win32UI.Controls;

/// <summary>
/// When a node's connection handles are painted. Hit-testing is unaffected: a handle the user
/// cannot see is still grabbable, which is what lets a drag start from a node that only shows its
/// ports once the pointer is over it.
/// </summary>
public enum GraphHandleVisibility
{
    /// <summary>Only on the hovered or selected node, and on every node while a connection is being dragged.</summary>
    OnHover,

    /// <summary>On every connectable node, always.</summary>
    Always,
}
