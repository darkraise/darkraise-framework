namespace Darkraise.Win32UIGuiVerify;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;

/// <summary>
/// What a check gets: the real host window, content mounting, real message pumping, and pixel
/// reads off the composited desktop.
/// </summary>
internal sealed class GuiCheckContext(Window window)
{
    private Control? _mounted;

    public Window Window { get; } = window;

    // ── Content ──────────────────────────────────────────────────────────

    /// <summary>
    /// Swap the host window's content, lay it out, and pump until it has painted. The previous
    /// mount is removed (and disposed by <c>ContainerControl.Remove</c>) so checks never leak
    /// content into one another.
    /// </summary>
    public void Mount(Control content)
    {
        Unmount();
        Window.Add(content);
        _mounted = content;
        Window.PerformLayout();
        Window.Invalidate();
        // Two settle passes: the first drains layout/paint, the second lets any frame-driven
        // control (ProgressBar is IFrameTickable) reach a steady state before we read pixels.
        PumpFor(150);
    }

    public void Unmount()
    {
        if (_mounted is null)
            return;
        Window.Remove(_mounted);
        _mounted = null;
        Window.PerformLayout();
        Window.Invalidate();
        PumpFor(50);
    }

    // ── Pumping ──────────────────────────────────────────────────────────

    /// <summary>
    /// Drain every pending message once. A nested pump: the outer <c>MessageLoop.Run</c> is what
    /// dispatched this check, so WM_QUIT must be re-posted rather than swallowed here — otherwise
    /// the watchdog's shutdown would be eaten by a check that happened to be pumping.
    /// </summary>
    public void PumpOnce()
    {
        while (Native.PeekMessage(out var msg, IntPtr.Zero, 0, 0, Native.PM_REMOVE))
        {
            if (msg.Message == Native.WM_QUIT)
            {
                Native.PostQuitMessage((int)msg.WParam);
                return;
            }
            Native.TranslateMessage(in msg);
            Native.DispatchMessage(in msg);
        }
    }

    /// <summary>Pump the real loop for at least <paramref name="ms"/> of wall clock.</summary>
    public void PumpFor(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            PumpOnce();
            Thread.Sleep(1);
        }
    }

    /// <summary>
    /// Pump until <paramref name="condition"/> holds. Returns false on timeout — callers decide
    /// whether that is a failure.
    /// </summary>
    public bool PumpUntil(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            PumpOnce();
            if (condition())
                return true;
            Thread.Sleep(1);
        }
        PumpOnce();
        return condition();
    }

    // ── Screen reads ─────────────────────────────────────────────────────

    /// <summary>
    /// Read one pixel off the composited desktop, in PHYSICAL screen coordinates. The process is
    /// per-monitor-DPI-aware (<c>MessageLoop.Initialize</c> sets V2), so these coordinates line up
    /// with <c>GetWindowRect</c> without any further scaling.
    /// </summary>
    public ScreenColor SamplePixel(int screenX, int screenY)
    {
        IntPtr dc = Native.GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
            throw new GuiCheckFailedException("GetDC(NULL) failed — cannot read the screen.");
        try
        {
            uint c = Native.GetPixel(dc, screenX, screenY);
            if (c == Native.CLR_INVALID)
                throw new GuiCheckFailedException(
                    $"GetPixel({screenX},{screenY}) returned CLR_INVALID. This means EITHER the point is "
                        + "genuinely off-screen, OR there is no composited desktop surface to read — as happens "
                        + "when this process's session has no attached display (e.g. a disconnected RDP session). "
                        + "Run `qwinsta` (or `query session`): if this session shows state 'Disc' rather than "
                        + "'Active'/'Conn', that is the cause, not an off-screen point — reconnect the session "
                        + "before trusting a failure here as a real regression."
                );
            return ScreenColor.FromColorRef(c);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, dc);
        }
    }

    /// <summary>Physical screen rect of an HWND. On a resizable window this INCLUDES the invisible
    /// resize-border padding WM_NCCALCSIZE trims from the client rect — see <see cref="VisibleFrameRect"/>
    /// for the rect DWM actually paints and clips corners against.</summary>
    public static RECT WindowRect(IntPtr hwnd)
    {
        Native.GetWindowRect(hwnd, out var r);
        return r;
    }

    /// <summary>
    /// DWM's own visible frame rect for an HWND (<c>DWMWA_EXTENDED_FRAME_BOUNDS</c>) — unlike
    /// <see cref="WindowRect"/>, this excludes the invisible resize-border padding a
    /// <c>WS_THICKFRAME</c> window's custom WM_NCCALCSIZE handler trims from client but
    /// <c>GetWindowRect</c> still reports. Measured on this machine for the harness's own 900×620
    /// resizable root window: <c>GetWindowRect</c> reports left/right/bottom inset ~7px from this
    /// rect (top is untouched, matching <c>Window.HandleNcCalcSize</c>'s "leaving the top untouched"
    /// comment) — a corner sample against the raw window rect would land in that invisible margin,
    /// not on painted content. Use this whenever a check needs the ACTUAL painted/DWM-clipped corner
    /// of the root window's own outer frame.
    ///
    /// <para>
    /// Only a check sampling that outer frame directly needs this. The four checks that predate it
    /// are immune, but for two DIFFERENT reasons — know which one applies before adding a new check:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <c>PopupFrameThemeRepushCheck</c> / <c>PopupRoundedCornersCheck</c> sample a POPUP HWND
    /// (<c>Popover</c>/<c>MenuPopup</c>), which is <c>WS_POPUP</c>, not <c>WS_THICKFRAME</c> — it has
    /// no resize border and no custom WM_NCCALCSIZE trimming at all, so its raw <see cref="WindowRect"/>
    /// already IS its visible frame. The invisible-padding problem this method solves does not exist
    /// for a popup.
    /// </description></item>
    /// <item><description>
    /// <c>ProgressBarRoundedEndsCheck</c> / <c>DataGridBottomCornersCheck</c> sample a CONTROL mounted
    /// inside the root window via <see cref="ControlScreenRect"/>, whose host IS the same
    /// <c>WS_THICKFRAME</c> root window this method exists for — but <see cref="ControlScreenRect"/>
    /// maps through <c>Native.ClientToScreen</c> on the CLIENT rect, and by the time that call runs,
    /// WM_NCCALCSIZE has already trimmed the invisible padding out of the client rect (that trimming
    /// is precisely what makes it the client rect). So the client origin — and therefore anything
    /// <see cref="ControlScreenRect"/> reports — is inside the visible frame by construction, immune
    /// for a reason that has nothing to do with the window not being resizable.
    /// </description></item>
    /// </list>
    /// </summary>
    public static RECT VisibleFrameRect(IntPtr hwnd)
    {
        int hr = Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>());
        if (hr != 0)
            throw new GuiCheckFailedException($"DwmGetWindowAttribute(EXTENDED_FRAME_BOUNDS) failed: hr=0x{hr:X8}");
        return r;
    }

    /// <summary>
    /// Physical screen rect of a control in the retained visual tree. Mirrors the framework's own
    /// anchoring math (<c>Popover.GetControlScreenRect</c>): walk to the nearest HWND-owning
    /// ancestor accumulating parent-relative offsets, scale by that window's DPI, then map to
    /// screen. Rebuilt here on public API only.
    /// </summary>
    public static RECT ControlScreenRect(Control control)
    {
        var (host, ax, ay) = FindHwndHost(control);
        if (host == IntPtr.Zero)
            throw new GuiCheckFailedException($"{control.GetType().Name} has no HWND ancestor — it is not on screen.");

        float scale = Native.GetDpiForWindow(host) / 96f;
        var pt = new POINT { X = ToPhysical(ax, scale), Y = ToPhysical(ay, scale) };
        Native.ClientToScreen(host, ref pt);
        return new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X + ToPhysical(control.Width, scale),
            Bottom = pt.Y + ToPhysical(control.Height, scale),
        };
    }

    private static int ToPhysical(int logical, float scale) => (int)MathF.Round(logical * scale);

    private static (IntPtr Host, int X, int Y) FindHwndHost(Control control)
    {
        int ax = 0,
            ay = 0;
        Control? c = control;
        while (c is not null)
        {
            if (c.Handle != IntPtr.Zero)
                return (c.Handle, ax, ay);
            ax += c.X;
            ay += c.Y;
            c = c.Parent;
        }
        return (IntPtr.Zero, ax, ay);
    }
}
