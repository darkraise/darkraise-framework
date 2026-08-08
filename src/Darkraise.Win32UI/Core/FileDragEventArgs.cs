namespace Darkraise.Win32UI.Core;

/// <summary>
/// One notification from a file drag: the paths in flight, the mouse/modifier state, the screen point,
/// and the effect the target negotiated for that point.
/// </summary>
public sealed class FileDragEventArgs(IReadOnlyList<string> files, uint keyState, int x, int y, DropEffect effect) : EventArgs
{
    /// <summary>The dragged file paths.</summary>
    public IReadOnlyList<string> Files { get; } = files;

    /// <summary>The <c>MK_*</c> mouse-button and modifier bits reported by OLE.</summary>
    public uint KeyState { get; } = keyState;

    /// <summary>Screen x coordinate of the pointer.</summary>
    public int X { get; } = x;

    /// <summary>Screen y coordinate of the pointer.</summary>
    public int Y { get; } = y;

    /// <summary>The effect negotiated for this point, always a subset of what the source allowed.</summary>
    public DropEffect Effect { get; } = effect;
}
