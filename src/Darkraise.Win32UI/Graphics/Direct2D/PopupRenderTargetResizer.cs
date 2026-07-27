namespace Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// The <c>WM_SIZE</c> half of a popup HWND's Direct2D lifecycle, shared by every control that owns its
/// own <see cref="D2DRenderTargetManager"/> rather than drawing into the window's.
/// </summary>
/// <remarks>
/// An <c>ID2D1HwndRenderTarget</c> whose pixel size disagrees with its window is PRESENTED SCALED, not
/// clipped. A popup that changes size while open therefore stretches its entire surface as it grows and
/// compresses it as it shrinks — both directions are the same defect, and a resize path that only
/// followed growth would fix half of it.
///
/// It also records what it was asked to do. The real Direct2D call needs a live HWND, which the test
/// suite forbids creating, so the recorded request is the only part of this path a headless test can
/// observe.
/// </remarks>
internal sealed class PopupRenderTargetResizer
{
    /// <summary>How many resize requests have been seen.</summary>
    public int Count { get; private set; }

    /// <summary>The physical pixel extent of the most recent request.</summary>
    public (int Width, int Height) Last { get; private set; }

    /// <summary>
    /// Handle a <c>WM_SIZE</c> whose <paramref name="lParam"/> carries the new client extent, resizing
    /// <paramref name="manager"/>'s target and rebinding <paramref name="context"/> if device loss
    /// intervened. A null <paramref name="manager"/> (popup not shown, or an HWND-free test seam) still
    /// records the request.
    /// </summary>
    public void OnWmSize(D2DRenderTargetManager? manager, ref Direct2DDrawingContext? context, IntPtr lParam)
    {
        // LOWORD/HIWORD of a WM_SIZE lParam are UNSIGNED client dimensions; masking rather than
        // sign-extending keeps a wide window from arriving here as a negative that casts to a
        // nonsensical uint.
        int width = (int)((long)lParam & 0xFFFF);
        int height = (int)(((long)lParam >> 16) & 0xFFFF);

        Count++;
        Last = (width, height);

        manager?.ResizeAndRebind(ref context, (uint)width, (uint)height);
    }
}
