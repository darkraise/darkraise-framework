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

    /// <summary>
    /// True when <paramref name="host"/> sits on the overlay rungs (≥ 2) — where §10's hairline
    /// floor forces decorative strokes to escalate from <c>Border</c> to <c>ForegroundSubtle</c>
    /// (Divider's overlay stroke rule).
    /// </summary>
    public static bool IsOverlayFamily(this SurfaceLevel host) => Rung(host) >= 2;

    // §3.1's ladder collapsed to rungs. The mapping is structural (mode-independent) by design —
    // a level's rung must not depend on light/dark, or every consumer needs a mode check.
    //
    // 0 = the page itself (Base/Background/None): Surface1 is §3.1's "subtle hover on base".
    // 1 = raised family (Surface2 = "hover on raised") — AND the recessed roles Sunken/Sidebar.
    //     Those two sit here, not at rung 0, because in LIGHT mode they are derived toward
    //     Surface1 by construction: SurfaceStyles.DeriveSunken lerps Background→Surface1 at 0.75
    //     and DeriveSidebar at 0.40, so a Surface1 hover on them is definitionally near-invisible
    //     (measured 1.008–1.019:1 on Sunken, 1.027–1.051:1 on Sidebar, versus a 1.047–1.093:1
    //     reference step). That is structural across the whole preset family — 12 of the 14 built-in
    //     token sets take the derived path — not one palette's unlucky hexes, so it cannot be fixed
    //     by editing values. Dark is unharmed: those hosts step 1.28–1.36:1 from here.
    // 2 = overlay family (Surface3 per the overlay-hover rule; Surface2 rides here because it is
    //     itself a host in places like the DataGrid header, where a Surface2 wash would vanish).
    // 3 = top.
    //
    // Header stays at rung 0 deliberately: it measures 1.065–1.121:1 there in both modes — above
    // the weakest step §3.1 itself sanctions anywhere in the family (light Slate's base hover, at
    // 1.047:1) — and rung 1 would overshoot a chrome strip.
    private static int Rung(SurfaceLevel host) =>
        host switch
        {
            SurfaceLevel.Raised or SurfaceLevel.Surface1 or SurfaceLevel.Sunken or SurfaceLevel.Sidebar => 1,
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
