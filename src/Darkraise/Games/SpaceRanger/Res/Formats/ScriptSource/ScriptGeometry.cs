namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using System.Collections.Generic;

/// <summary>
/// Parent-relative positions resolved to canvas coordinates. The file stores every object's position
/// as an offset from its <see cref="ScriptObject.Parent"/> chain; a canvas needs the sum.
/// <para/>
/// <see cref="ScriptObject.Parent"/> is VISUAL ATTACHMENT, not containment — the corpus attaches a
/// star to a ship and an if-node to a dialog message. Nothing here implies ownership, and a consumer
/// that reads the chain as a tree of belonging is wrong about both.
/// </summary>
public static class ScriptGeometry
{
    /// <summary>
    /// The object's position on the canvas: its own offset plus every ancestor's. A parent id naming
    /// an object that is not in the document ends the chain rather than throwing — a partially
    /// loaded or hand-edited file is readable, and refusing to place the node would hide it.
    /// </summary>
    public static (int X, int Y) WorldPosition(ScriptSourceDocument document, ScriptObject node)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);

        int x = 0;
        int y = 0;
        var visited = new HashSet<int>();
        var current = node;

        // Cycle-safe: nothing in the format forbids a loop, and a walk that trusted the chain would
        // never return. Stopping on a repeat sums each node once, which is the only defensible answer
        // for a file that is already malformed.
        while (current is not null && visited.Add(current.Id))
        {
            x += current.PosX;
            y += current.PosY;
            current = current.Parent >= 0 ? document.FindById(current.Parent) : null;
        }

        return (x, y);
    }

    /// <summary>
    /// Place the object at a canvas position, storing the result as the parent-relative offset the
    /// format requires. Writing a resolved world value into <see cref="ScriptObject.PosX"/> would
    /// corrupt the file on the next save, and silently — the document would still be well-formed.
    /// <para/>
    /// Descendants are not touched: their own offsets are relative to this object, so they follow it
    /// automatically. That is the same contract <c>GraphNode.ParentId</c> carries on the canvas side.
    /// </summary>
    public static void SetWorldPosition(ScriptSourceDocument document, ScriptObject node, int worldX, int worldY)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);

        var parentWorld = (X: 0, Y: 0);
        if (node.Parent >= 0 && document.FindById(node.Parent) is { } parent)
            parentWorld = WorldPosition(document, parent);

        node.PosX = worldX - parentWorld.X;
        node.PosY = worldY - parentWorld.Y;
    }
}
