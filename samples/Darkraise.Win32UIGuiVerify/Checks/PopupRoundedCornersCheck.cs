namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The popup's corners are actually rounded on screen (DWM <c>DWMWA_WINDOW_CORNER_PREFERENCE</c> via
/// <c>PopupChrome.RoundCorners</c>, plus 8.5a's geometry clip).
///
/// The proof is a contrast at a CONSTANT 0px inset from the window rect: at the extreme corner the
/// popup is not painted at all (whatever is behind shows through), while at the same inset halfway
/// down the edge the frame border is solidly present. Only a rounded corner produces that.
/// </summary>
internal sealed class PopupRoundedCornersCheck : IGuiCheck
{
    public string Name => "popup-rounded-corners";

    private const int Tolerance = 8;

    public void Run(GuiCheckContext ctx)
    {
        ThemeManager.SetTheme(AppTheme.Dark);
        ctx.PumpFor(80);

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

            var fill = ScreenColor.FromToken(ThemeManager.Current.SurfaceOverlay);
            var border = ScreenColor.FromToken(ThemeManager.Current.Border);
            int midY = (pr.Top + pr.Bottom) / 2;

            // Reference: the host window's background, sampled where the popup is not.
            var behind = ctx.SamplePixel(pr.Left - 12, midY);

            // The dark theme's overlay sits only ~18/channel off the background, so state up front
            // that these references really are separable at the tolerance used below.
            Verify.Discriminable(behind, fill, Tolerance, "host background vs popup fill");
            Verify.Discriminable(behind, border, Tolerance, "host background vs popup frame border");

            // (a) The popup IS painted along the straight edge — border on the edge, fill 1px in.
            var edge = ctx.SamplePixel(pr.Left, midY);
            Verify.ColorNear(edge, border, Tolerance, "popup left edge at mid-height should be the DWM frame border");

            var inside = ctx.SamplePixel(pr.Left + 1, midY);
            Verify.ColorNear(inside, fill, Tolerance, "popup interior 1px inside the left edge should be SurfaceOverlay");

            // (b) The corners are NOT painted — the rounding clips them away.
            foreach (
                var (name, x, y) in new (string, int, int)[]
                {
                    ("top-left", pr.Left, pr.Top),
                    ("top-right", pr.Right - 1, pr.Top),
                    ("bottom-left", pr.Left, pr.Bottom - 1),
                    ("bottom-right", pr.Right - 1, pr.Bottom - 1),
                }
            )
            {
                var corner = ctx.SamplePixel(x, y);
                Verify.Nearer(corner, behind, fill, $"popup {name} corner should be clipped by the rounding, not the popup fill");
                Verify.Nearer(
                    corner,
                    behind,
                    border,
                    $"popup {name} corner should be clipped by the rounding, not the frame border"
                );
                Verify.ColorNear(corner, behind, Tolerance, $"popup {name} corner should show the host window behind it");
            }
        }
        finally
        {
            menu.Close();
            ctx.PumpFor(200);
        }
    }
}
