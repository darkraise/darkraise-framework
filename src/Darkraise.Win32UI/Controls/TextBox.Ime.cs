namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

// The EDIT owns text input, so the IME talks to it, and the EDIT anchors the IME's composition and candidate windows at
// its own caret on every caret move. That caret sits offscreen with the EDIT (-9999, -9999), so the windows are
// re-anchored at the caret Direct2D painted: after every composition message, and again when a repaint moves the caret
// while a composition is open. An InlineHost EDIT is visible in place and keeps its own placement.
public partial class TextBox
{
    private const uint WmImeStartComposition = 0x010D;
    private const uint WmImeEndComposition = 0x010E;
    private const uint WmImeComposition = 0x010F;
    private const uint CfsPoint = 0x0002;
    private const uint CfsExclude = 0x0080;

    private RectangleF? _imeCaret;
    private bool _imeComposing;

    // The caret as last painted while focused, control-local and logical; null before the first focused paint.
    internal RectangleF? ImeCaretForTest => _imeCaret;

    // Lets a test drive the paint path with an EDIT it created under a message-only window (no visible window, no
    // subclassing); pass IntPtr.Zero to detach before the test destroys it.
    internal void AttachEditForTest(IntPtr edit) => _editHandle = edit;

    private protected void UpdateImeCaret(RectangleF caret)
    {
        if (_imeCaret == caret)
            return;
        _imeCaret = caret;
        if (_imeComposing)
            PlaceImeWindows();
    }

    private static bool IsImeMessage(uint msg) => msg is WmImeStartComposition or WmImeComposition or WmImeEndComposition;

    private void OnImeMessage(uint msg)
    {
        _imeComposing = msg != WmImeEndComposition;
        if (_imeComposing)
            PlaceImeWindows();
    }

    private void PlaceImeWindows()
    {
        if (_editHandle == IntPtr.Zero || InlineHost || _imeCaret is not { } caret)
            return;
        var (host, x, y, scaleX, scaleY) = CoordinateMapper.ToHwndClient(this);
        if (host == IntPtr.Zero)
            return;

        // COMPOSITIONFORM and CANDIDATEFORM are in the client pixels of the EDIT, which owns the input context.
        var hostOrigin = new POINT();
        var editOrigin = new POINT();
        if (!NativeMethods.ClientToScreen(host, ref hostOrigin) || !NativeMethods.ClientToScreen(_editHandle, ref editOrigin))
            return;
        var (position, area) = ImeAnchor(
            caret,
            x,
            y,
            scaleX,
            scaleY,
            DpiUtil.ScaleFor(host),
            hostOrigin.X - editOrigin.X,
            hostOrigin.Y - editOrigin.Y
        );

        var context = NativeMethods.ImmGetContext(_editHandle);
        if (context == IntPtr.Zero)
            return;
        try
        {
            var composition = new COMPOSITIONFORM { style = CfsPoint, position = position };
            var candidate = new CANDIDATEFORM
            {
                style = CfsExclude,
                position = new POINT { X = area.Left, Y = area.Bottom },
                area = area,
            };
            NativeMethods.ImmSetCompositionWindow(context, in composition);
            NativeMethods.ImmSetCandidateWindow(context, in candidate);
        }
        finally
        {
            NativeMethods.ImmReleaseContext(_editHandle, context);
        }
    }

    // The painted caret (control-local, logical) in the EDIT's client pixels: through the render scale and offset to
    // the HWND host's client area, to physical pixels at the host's DPI scale, then by the host-to-EDIT origin offset.
    internal static (POINT Position, RECT Area) ImeAnchor(
        RectangleF caret,
        float hostX,
        float hostY,
        float scaleX,
        float scaleY,
        float dpiScale,
        int offsetX,
        int offsetY
    )
    {
        var left = DpiUtil.ToPhysical(hostX + caret.X * scaleX, dpiScale) + offsetX;
        var top = DpiUtil.ToPhysical(hostY + caret.Y * scaleY, dpiScale) + offsetY;
        var right = DpiUtil.ToPhysical(hostX + (caret.X + caret.Width) * scaleX, dpiScale) + offsetX;
        var bottom = DpiUtil.ToPhysical(hostY + (caret.Y + caret.Height) * scaleY, dpiScale) + offsetY;
        return (
            new POINT { X = left, Y = top },
            new RECT
            {
                Left = left,
                Top = top,
                Right = right,
                Bottom = bottom,
            }
        );
    }
}
