namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The §3.1/§6 host-relative state-step ladder: hover = one visible surface step above the host
/// surface, press = one further step, and at the top of the ladder (hover already at
/// <c>Surface3</c>) the press step is <c>BorderHover</c> used as a fill (design-system.md:171-172).
/// Controls resolve their host via <see cref="Control.HostSurface"/> and take the steps from
/// here instead of hardcoding one host's recipe.
/// </summary>
/// <remarks>
/// Extension methods on <see cref="ThemeTokens"/> rather than instance members because
/// <see cref="SurfaceLevel"/> lives in the Controls layer — call sites still read
/// <c>Tokens.HoverStepFor(HostSurface)</c>. The rung mapping is structural (mode-independent):
/// an overlay host steps to <c>Surface3</c> in light mode too, per §3.1.
/// </remarks>
public static class SurfaceStepping
{
    /// <summary>
    /// The hover fill for a control resting on <paramref name="host"/>. Controls whose rest state
    /// is already a ladder fill pass it as <paramref name="restFill"/> (e.g. Secondary Button's
    /// <c>Surface1</c>): the step is taken from whichever of host / rest fill is higher, so hover
    /// always clears both.
    /// </summary>
    public static Color HoverStepFor(this ThemeTokens tokens, SurfaceLevel host, SurfaceLevel? restFill = null) =>
        StepColor(tokens, EffectiveRung(host, restFill) + 1);

    /// <summary>The pressed fill — one step past <see cref="HoverStepFor"/> on the same ladder.</summary>
    public static Color PressStepFor(this ThemeTokens tokens, SurfaceLevel host, SurfaceLevel? restFill = null) =>
        StepColor(tokens, EffectiveRung(host, restFill) + 2);

    private static int EffectiveRung(SurfaceLevel host, SurfaceLevel? restFill) =>
        restFill is { } rest ? Math.Max(Rung(host), Rung(rest)) : Rung(host);

    // §3.1's ladder collapsed to rungs: 0 = base family (Sunken/Base/Sidebar/Header — Surface1 is
    // "subtle hover on base"), 1 = raised family (Surface2 is "hover on raised"), 2 = overlay
    // family (Surface3 per the overlay-hover rule; Surface2 rides here because it is itself a
    // host in places like the DataGrid header, where a Surface2 wash would vanish), 3 = top.
    private static int Rung(SurfaceLevel host) =>
        host switch
        {
            SurfaceLevel.Raised or SurfaceLevel.Surface1 => 1,
            SurfaceLevel.Overlay or SurfaceLevel.Surface2 => 2,
            SurfaceLevel.Surface3 => 3,
            _ => 0,
        };

    private static Color StepColor(ThemeTokens tokens, int rung) =>
        rung switch
        {
            <= 1 => tokens.Surface1,
            2 => tokens.Surface2,
            3 => tokens.Surface3,
            // Above the ladder: BorderHover as a fill — capped, the ladder has nothing higher.
            _ => tokens.BorderHover,
        };
}
