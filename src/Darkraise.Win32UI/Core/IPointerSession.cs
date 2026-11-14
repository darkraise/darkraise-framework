namespace Darkraise.Win32UI.Core;

/// <summary>
/// A gesture that owns a window's pointer from <see cref="InputRouter.BeginPointerSession"/> to
/// <see cref="InputRouter.EndPointerSession"/>, ahead of hit testing: the router hands it every pointer event in
/// window coordinates instead of routing to the control under the pointer, and tells it when Ctrl, Shift or Alt
/// changes. It is also on the window's overlay stack, so Escape reaches it as
/// <see cref="IDismissibleOverlay.DismissForEscape"/>. The cross-control drag (<c>Input.DragSession</c>) is one.
/// </summary>
internal interface IPointerSession : IDismissibleOverlay
{
    void PointerMoved(int windowX, int windowY);

    /// <summary>The button that started the gesture came up.</summary>
    void PointerReleased(int windowX, int windowY);

    /// <summary>The gesture cannot finish: a second button went down, or the window lost the capture.</summary>
    void Cancel();

    /// <summary>Ctrl, Shift or Alt went down or up while the pointer stood still.</summary>
    void ModifiersChanged();
}
