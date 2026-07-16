namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The ProgressBar's filled end is a rounded cap, not a square block (8.5a, live).
///
/// Sampled at the bar's own rect corners: those lie outside a cap of radius height/2, so they must
/// still show the host background. The bar's centre is sampled in the same pass to prove the bar was
/// actually rendered — otherwise "corner shows background" would pass for a bar that never painted.
/// </summary>
internal sealed class ProgressBarRoundedEndsCheck : IGuiCheck
{
    public string Name => "progressbar-rounded-ends";

    private const int Tolerance = 8;

    public void Run(GuiCheckContext ctx)
    {
        ThemeManager.SetTheme(AppTheme.Dark);
        ctx.PumpFor(80);

        // Value well above zero so the LEFT end is the FILL's cap (a zero-value bar would only cap
        // the track, which is a different assertion).
        var bar = new ProgressBar
        {
            Value = 70,
            Width = 320,
            Height = 8,
        };
        var host = new Panel { Padding = new Padding(40), Layout = new StackLayout(Orientation.Vertical, 24) };
        host.Add(bar);
        ctx.Mount(host);
        ctx.PumpFor(300);

        var br = GuiCheckContext.ControlScreenRect(bar);
        var fill = ScreenColor.FromToken(ThemeManager.Current.Primary.Base);

        // Reference background, read from bare host surface well clear of the bar.
        var background = ctx.SamplePixel(br.Left + 40, br.Top - 20);
        Verify.Discriminable(background, fill, Tolerance, "host background vs ProgressBar fill");

        // The bar really is on screen: its centre is the accent fill.
        var centre = ctx.SamplePixel((br.Left + br.Right) / 2, (br.Top + br.Bottom) / 2);
        Verify.ColorNear(centre, fill, Tolerance, "ProgressBar centre should be the Primary fill (is the bar rendered?)");

        // A few px inside the left end is still solid fill — the cap starts, then fills.
        var inFromEnd = ctx.SamplePixel(br.Left + 4, (br.Top + br.Bottom) / 2);
        Verify.ColorNear(inFromEnd, fill, Tolerance, "ProgressBar 4px inside the left end should be solid fill");

        // The corners of the bar's rect sit outside the rounded cap.
        foreach (
            var (name, x, y) in new (string, int, int)[]
            {
                ("top-left", br.Left, br.Top),
                ("bottom-left", br.Left, br.Bottom - 1),
            }
        )
        {
            var corner = ctx.SamplePixel(x, y);
            Verify.Nearer(corner, background, fill, $"ProgressBar {name} corner should be outside the rounded cap, not bar fill");
            Verify.ColorNear(corner, background, Tolerance, $"ProgressBar {name} corner should show the host background");
        }
    }
}
