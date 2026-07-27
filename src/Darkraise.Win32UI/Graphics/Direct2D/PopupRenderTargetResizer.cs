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
/// The resize is a delegate rather than a direct call on the manager so that the last link in the chain
/// stays reachable from a test. The real Direct2D call needs a live HWND, which the test suite forbids
/// creating; a seam that only recorded what it was asked to do would report a deleted resize and a
/// working one identically.
/// </remarks>
/// <param name="resize">
/// Applies a new physical pixel extent to the owner's render target. Invoked on every
/// <see cref="OnWmSize"/>, and expected to tolerate the popup having no live target yet.
/// </param>
internal sealed class PopupRenderTargetResizer(Action<uint, uint> resize)
{
    private readonly Action<uint, uint> _resize = resize;

    /// <summary>Resize requests seen since the last <see cref="Reset"/>.</summary>
    public int Count { get; private set; }

    /// <summary>The physical pixel extent of the most recent request.</summary>
    public (int Width, int Height) Last { get; private set; }

    /// <summary>
    /// Handle a <c>WM_SIZE</c> whose <paramref name="lParam"/> carries the window's new client extent.
    /// </summary>
    public void OnWmSize(IntPtr lParam)
    {
        // LOWORD/HIWORD of a WM_SIZE lParam are UNSIGNED client dimensions; masking rather than
        // sign-extending keeps a wide window from arriving here as a negative that casts to a
        // nonsensical uint.
        int width = (int)((long)lParam & 0xFFFF);
        int height = (int)(((long)lParam >> 16) & 0xFFFF);

        Count++;
        Last = (width, height);

        _resize((uint)width, (uint)height);
    }

    /// <summary>
    /// Forget the recorded requests. Called when a popup tears its window down: the resizer outlives
    /// the HWND, so without this the counts would accumulate across a reopen and describe two windows
    /// at once.
    /// </summary>
    public void Reset()
    {
        Count = 0;
        Last = default;
    }
}
