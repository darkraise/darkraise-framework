namespace Darkraise.Win32UI.Core;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// The drag session behind an OLE drop target, with no COM and no window in it. <see cref="OleDropTarget"/>
/// binds the four <c>IDropTarget</c> callbacks to this; registering the target against an HWND is a
/// separate concern again. Keeping the session pure is what lets the sequencing rules below be driven
/// and asserted without a desktop.
/// </summary>
/// <remarks>
/// The OS is allowed to send sequences an in-order reading of <c>IDropTarget</c> would not predict — a
/// <c>DragOver</c> with no preceding <c>DragEnter</c>, or a <c>DragLeave</c> after a completed
/// <c>Drop</c>. Each of those is absorbed here rather than treated as a fault.
/// </remarks>
/// <param name="canAccept">
/// Decides whether a set of dragged paths is droppable at all. <see langword="null"/> accepts any
/// non-empty list. A rejected list narrows the effect to <see cref="DropEffect.None"/>, which is what
/// gives the user a "no drop" cursor instead of silent nothing on release.
/// </param>
public sealed class DropTargetStateMachine(Func<IReadOnlyList<string>, bool>? canAccept = null)
{
    private const uint MkShift = NativeConstants.MK_SHIFT;
    private const uint MkControl = NativeConstants.MK_CONTROL;
    private const uint MkAlt = NativeConstants.MK_ALT;

    private string[] _files = [];

    /// <summary>
    /// Whether a dragged link or text counts too: without files the list then holds one entry, the link's address, or else the
    /// text up to its first line break. <c>canAccept</c> tells them apart. Off by default.
    /// </summary>
    public bool AcceptsLinks { get; init; }

    /// <summary>Raised when a drag carrying acceptable files enters the target.</summary>
    public event EventHandler<FileDragEventArgs>? DragEntered;

    /// <summary>Raised for every pointer move inside an accepted drag session.</summary>
    public event EventHandler<FileDragEventArgs>? DragMoved;

    /// <summary>Raised when an accepted drag session leaves without dropping.</summary>
    public event EventHandler? DragLeft;

    /// <summary>Raised once per completed drop, with the paths that arrived with the drop.</summary>
    public event EventHandler<FileDragEventArgs>? FilesDropped;

    /// <summary>True between an accepted <see cref="DragEnter"/> and the <see cref="Drop"/> or
    /// <see cref="DragLeave"/> that ends it.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>The paths carried by the live session; empty when idle.</summary>
    public IReadOnlyList<string> Files => _files;

    /// <summary>Handles <c>IDropTarget::DragEnter</c>. Returns the effect narrowed from
    /// <paramref name="allowed"/>.</summary>
    public DropEffect DragEnter(IReadOnlyList<string>? files, uint keyState, int x, int y, DropEffect allowed)
    {
        Reset();
        if (!IsAcceptable(files))
            return DropEffect.None;

        _files = [.. files];
        IsDragging = true;
        var effect = Negotiate(keyState, allowed);
        DragEntered?.Invoke(this, new FileDragEventArgs(_files, keyState, x, y, effect));
        return effect;
    }

    /// <summary>Handles <c>IDropTarget::DragOver</c>. A move with no live session is ignored.</summary>
    public DropEffect DragOver(uint keyState, int x, int y, DropEffect allowed)
    {
        if (!IsDragging)
            return DropEffect.None;

        var effect = Negotiate(keyState, allowed);
        DragMoved?.Invoke(this, new FileDragEventArgs(_files, keyState, x, y, effect));
        return effect;
    }

    /// <summary>Handles <c>IDropTarget::DragLeave</c>. A leave with no live session is ignored.</summary>
    public void DragLeave()
    {
        if (!IsDragging)
            return;

        Reset();
        DragLeft?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Handles <c>IDropTarget::Drop</c>. Ends the session either way; emits only when the drop
    /// carries acceptable files and the source allows an effect.</summary>
    public DropEffect Drop(IReadOnlyList<string>? files, uint keyState, int x, int y, DropEffect allowed)
    {
        if (!IsDragging)
            return DropEffect.None;

        Reset();
        if (!IsAcceptable(files))
            return DropEffect.None;

        var effect = Negotiate(keyState, allowed);
        if (effect == DropEffect.None)
            return DropEffect.None;

        FilesDropped?.Invoke(this, new FileDragEventArgs([.. files], keyState, x, y, effect));
        return effect;
    }

    private bool IsAcceptable([NotNullWhen(true)] IReadOnlyList<string>? files) =>
        files is { Count: > 0 } && (canAccept is null || canAccept(files));

    private void Reset()
    {
        IsDragging = false;
        _files = [];
    }

    /// <summary>
    /// Intersects what the user is asking for with what the source permits. The result is always a subset
    /// of <paramref name="allowed"/>; when the preferred action is not on offer the source's own
    /// preference order decides, which is why a Shift-drag onto a copy-only source still copies.
    /// </summary>
    private static DropEffect Negotiate(uint keyState, DropEffect allowed)
    {
        var candidates = allowed & (DropEffect.Copy | DropEffect.Move | DropEffect.Link);
        if (candidates == DropEffect.None)
            return DropEffect.None;

        var preferred = Preferred(keyState);
        if ((candidates & preferred) != 0)
            return preferred;
        if ((candidates & DropEffect.Copy) != 0)
            return DropEffect.Copy;
        if ((candidates & DropEffect.Move) != 0)
            return DropEffect.Move;
        return DropEffect.Link;
    }

    private static DropEffect Preferred(uint keyState)
    {
        var shift = (keyState & MkShift) != 0;
        var control = (keyState & MkControl) != 0;
        var alt = (keyState & MkAlt) != 0;

        if (alt || (shift && control))
            return DropEffect.Link;
        if (shift)
            return DropEffect.Move;
        return DropEffect.Copy;
    }
}
