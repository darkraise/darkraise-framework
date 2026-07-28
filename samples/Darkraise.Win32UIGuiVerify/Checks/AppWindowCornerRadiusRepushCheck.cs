namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Theming;

/// <summary>
/// T-3.13: the application window's own DWM frame corner must follow the theme Radius axis, the same
/// as popups already do (<c>Window.ApplyWindowTheme</c> previously hardcoded <c>DWMWCP_ROUND</c>
/// unconditionally).
///
/// The corner shape is a DWM compositor clip in the non-client area — no in-tree repaint and no
/// HWND-free seam can observe it, so reading the composited desktop is the only way to know it
/// actually changed. Mirrors <see cref="PopupFrameThemeRepushCheck"/>'s differential pattern: sample
/// the SAME screen point before and after a live Radius switch and prove it moved, rather than
/// asserting an absolute expected colour — unlike that check's popup frame border (a value this
/// harness's author hand-measured against a known theme token), the exact pixel painted at the app
/// window's native/DWM-composited corner is not something this check can predict in advance, so it
/// proves the corner geometry changed without claiming to know what it changes TO.
///
/// Samples against <see cref="GuiCheckContext.VisibleFrameRect"/>, not <see cref="GuiCheckContext.WindowRect"/>:
/// the harness's root window is resizable (<c>WS_THICKFRAME</c>), and <c>Window.HandleNcCalcSize</c>
/// trims the invisible resize-border padding from the CLIENT rect on left/right/bottom while leaving
/// the raw <c>GetWindowRect</c> reporting the larger, padded rect — a corner sample against that raw
/// rect risks landing in the invisible margin rather than on the actually-painted, DWM-clipped frame.
/// </summary>
internal sealed class AppWindowCornerRadiusRepushCheck : IGuiCheck
{
    public string Name => "app-window-corner-radius-repush";

    /// <summary>Minimum per-channel movement that counts as "the corner actually changed".</summary>
    private const int MinChange = 24;

    /// <summary>
    /// Maximum per-channel movement a reference point well inside the window body may show. Proves
    /// an observed corner delta is localized DWM clipping, not an unrelated full-window
    /// repaint/flicker artifact that would move every sampled pixel, not just the corner.
    /// </summary>
    private const int MaxControlChange = 8;

    public void Run(GuiCheckContext ctx)
    {
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            ctx.PumpFor(150);
            var frame = GuiCheckContext.VisibleFrameRect(ctx.Window.Handle);

            var cornerSharp = ctx.SamplePixel(frame.Left, frame.Top);
            var controlSharp = ctx.SamplePixel(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);

            ThemeManager.SetRadius(Radius.Rounded);
            ctx.PumpFor(150);

            var cornerRounded = ctx.SamplePixel(frame.Left, frame.Top);
            var controlRounded = ctx.SamplePixel(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);

            Verify.That(
                cornerSharp.MaxChannelDelta(cornerRounded) >= MinChange,
                $"the app window's own top-left corner did not change between Sharp and Rounded: sharp {cornerSharp}, "
                    + $"rounded {cornerRounded} (delta {cornerSharp.MaxChannelDelta(cornerRounded)} < {MinChange}) — "
                    + "Window.ApplyWindowTheme may still be pushing a fixed DWM corner preference."
            );

            Verify.That(
                controlSharp.MaxChannelDelta(controlRounded) < MaxControlChange,
                $"a reference point well inside the window body moved too (sharp {controlSharp}, rounded {controlRounded}) "
                    + "— the corner delta above may be a full-window repaint/flicker artifact rather than localized DWM "
                    + "corner clipping."
            );
        }
        finally
        {
            ThemeManager.SetRadius(Radius.Rounded);
            ctx.PumpFor(80);
        }
    }
}
