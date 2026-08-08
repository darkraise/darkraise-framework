namespace Darkraise.Win32UI.Core;

/// <summary>
/// The OLE <c>DROPEFFECT</c> bitmask (<c>oleidl.h</c>). A drag source proposes the set of effects it
/// permits and the target picks one from that set: the <c>pdwEffect</c> parameter of
/// <c>IDropTarget::DragEnter</c>, <c>DragOver</c> and <c>Drop</c> is <c>[in, out]</c>, so a target that
/// overwrites the proposal instead of narrowing it hands the source back an effect it never allowed.
/// </summary>
[Flags]
public enum DropEffect : uint
{
    /// <summary>Drop rejected — the source shows the "no drop" cursor.</summary>
    None = 0,

    /// <summary>The data is copied to the target.</summary>
    Copy = 1,

    /// <summary>The data is moved out of the source into the target.</summary>
    Move = 2,

    /// <summary>A link to the data is created in the target.</summary>
    Link = 4,

    /// <summary>Modifier bit meaning the target is auto-scrolling; never a drop action on its own.</summary>
    Scroll = 0x80000000,
}
