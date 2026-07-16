namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A live theme switch must re-push an OPEN popup's DWM frame border (SM #17 / commit 6efd1bf:
/// <c>MenuPopup.OnThemeChanged</c> → <c>PopupChrome.SetBorderColor</c>).
///
/// The frame is drawn by DWM in the non-client area, so no in-tree repaint and no HWND-free seam can
/// observe it — reading the composited desktop is the only way to know it actually moved. Without the
/// re-push the popup keeps the OLD theme's border while its rows repaint to the new one, which is
/// exactly what the token assertion below catches.
/// </summary>
internal sealed class PopupFrameThemeRepushCheck : IGuiCheck
{
    public string Name => "popup-frame-theme-repush";

    /// <summary>
    /// Measured tolerance. On this machine the border pixel came back EXACTLY equal to
    /// <c>Tokens.Border</c> in both themes (dark #2E3138, light #D8DCE2) — DWM does not blend the
    /// frame against what is behind it. 8/channel is headroom for other DWM builds, and is still far
    /// tighter than the ~170/channel gap between the two themes' borders, so a missing re-push
    /// cannot slip through.
    /// </summary>
    private const int Tolerance = 8;

    /// <summary>Minimum per-channel movement that counts as "the frame actually changed".</summary>
    private const int MinChange = 24;

    public void Run(GuiCheckContext ctx)
    {
        ThemeManager.SetTheme(AppTheme.Dark);
        ctx.PumpFor(80);
        var darkBorder = ScreenColor.FromToken(ThemeManager.Current.Border);

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Alpha" });
        menu.Items.Add(new MenuItem { Text = "Beta" });
        menu.Items.Add(new MenuItem { Text = "Gamma" });

        var hostRect = GuiCheckContext.WindowRect(ctx.Window.Handle);
        menu.Show(ctx.Window.Handle, hostRect.Left + 200, hostRect.Top + 160);
        try
        {
            var popup = PopupProbe.WaitForPopup(ctx);
            var pr = GuiCheckContext.WindowRect(popup);
            int midY = (pr.Top + pr.Bottom) / 2;

            // Mid-height on the left edge: on the straight run of the frame, clear of the rounded
            // corners, so it is frame border and nothing else.
            var sampledDark = ctx.SamplePixel(pr.Left, midY);

            ThemeManager.SetTheme(AppTheme.Light);
            ctx.PumpFor(PopupProbe.ThemeSettleMs);
            var lightBorder = ScreenColor.FromToken(ThemeManager.Current.Border);
            var sampledLight = ctx.SamplePixel(pr.Left, midY);

            Verify.That(
                sampledDark.MaxChannelDelta(sampledLight) >= MinChange,
                $"the popup frame did not change on theme switch: dark sample {sampledDark}, light sample {sampledLight} "
                    + $"(delta {sampledDark.MaxChannelDelta(sampledLight)} < {MinChange}). Expected it to move from {darkBorder} to {lightBorder}."
            );

            // Relative claims — immune to any DWM blending: each sample must sit nearer its OWN
            // theme's Border token than the other theme's.
            Verify.That(
                sampledDark.MaxChannelDelta(darkBorder) < sampledDark.MaxChannelDelta(lightBorder),
                $"before the switch the frame was not the dark Border: sample {sampledDark} is nearer light {lightBorder} than dark {darkBorder}."
            );
            Verify.That(
                sampledLight.MaxChannelDelta(lightBorder) < sampledLight.MaxChannelDelta(darkBorder),
                $"after the switch the frame did not move to the light Border: sample {sampledLight} is nearer dark {darkBorder} than light {lightBorder} "
                    + "— the DWM frame was not re-pushed (SM #17 regression)."
            );

            // Absolute claims — the frame IS the token, not merely nearer to it.
            Verify.ColorNear(sampledDark, darkBorder, Tolerance, "popup frame border under Dark");
            Verify.ColorNear(sampledLight, lightBorder, Tolerance, "popup frame border under Light after re-push");
        }
        finally
        {
            menu.Close();
            ctx.PumpFor(200);
            ThemeManager.SetTheme(AppTheme.Dark);
            ctx.PumpFor(80);
        }
    }
}
