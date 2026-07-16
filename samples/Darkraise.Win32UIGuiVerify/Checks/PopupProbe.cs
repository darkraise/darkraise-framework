namespace Darkraise.Win32UIGuiVerify.Checks;

/// <summary>Shared popup plumbing for the two popup checks.</summary>
internal static class PopupProbe
{
    /// <summary>The window class <c>MenuPopup</c> registers. Found by class name so the harness stays
    /// on the framework's PUBLIC API (<c>ContextMenu</c>) — the popup itself is internal.</summary>
    internal const string PopupClass = "DarkraiseMenuPopup";

    /// <summary>
    /// Long enough for the popup's enter animation (a Popover-style zoom driven by its own WM_TIMER)
    /// to finish. Sampling mid-animation would read a scaled frame.
    /// </summary>
    internal const int EnterSettleMs = 700;

    /// <summary>Long enough for TokensChanged → OnThemeChanged → DWM re-push → recomposite.</summary>
    internal const int ThemeSettleMs = 700;

    /// <summary>Wait for the popup HWND to exist, then for its enter animation to settle.</summary>
    internal static IntPtr WaitForPopup(GuiCheckContext ctx)
    {
        IntPtr popup = IntPtr.Zero;
        ctx.PumpUntil(() => (popup = Native.FindWindowW(PopupClass, null)) != IntPtr.Zero, 3000);
        Verify.That(popup != IntPtr.Zero, $"no '{PopupClass}' HWND appeared — the popup never opened.");
        ctx.PumpFor(EnterSettleMs);
        return popup;
    }
}
