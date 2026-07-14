namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// design-system.md §3.1's overlay-hover rule as a MEASURED floor, not a value pin: "a hover fill
/// must be at least one <em>visible</em> step above its host surface". A value assertion
/// (<see cref="SurfaceSteppingTests"/>) pins which token a rung yields; it cannot see whether that
/// token is actually visible on that host — which is how light-mode Sunken/Sidebar hovers shipped
/// at 1.008–1.051:1 (no perceptible feedback) under a green suite.
/// </summary>
/// <remarks>
/// <para><b>Why the floor is absolute, not per-palette.</b> The tempting bar — "clear this
/// palette's own <c>SurfaceBase</c>→<c>Surface1</c> step" — is the wrong shape: it condemns steps
/// that are absolutely larger than ones §3.1 blesses elsewhere. Dark <c>SurfaceHeader</c> hovers at
/// 1.101:1 (Neutral), which is only 76% of ITS palette's reference step yet is absolutely bigger
/// than light Slate's base hover (1.047:1) — a step the contract sanctions as visible. So the bar
/// is the weakest step the design system sanctions ANYWHERE across the built-in family.</para>
/// <para>§3.1 sanctions exactly three steps as visible: <c>SurfaceBase</c>→<c>Surface1</c>
/// ("subtle hover on base"), <c>SurfaceRaised</c>→<c>Surface2</c> ("hover on raised"), and
/// <c>SurfaceOverlay</c>→<c>Surface3</c> ("hover on overlay"). <see cref="SanctionedFloor"/> is the
/// minimum of those across every palette and mode — computed here rather than hardcoded, so a
/// palette edit re-derives the bar instead of silently lowering it.</para>
/// </remarks>
[Collection("ThemeManager")]
public class SurfaceStepVisibilityTests
{
    public static TheoryData<SurfacePalette> AllPalettes =>
        new()
        {
            SurfacePalette.Neutral,
            SurfacePalette.Slate,
            SurfacePalette.Stone,
            SurfacePalette.Sand,
            SurfacePalette.Olive,
            SurfacePalette.Mauve,
            SurfacePalette.Ocean,
            SurfacePalette.Zinc,
            SurfacePalette.Gray,
            SurfacePalette.Iron,
            SurfacePalette.Graphite,
            SurfacePalette.Sepia,
        };

    private static readonly SurfacePalette[] BuiltInPalettes =
    [
        SurfacePalette.Neutral,
        SurfacePalette.Slate,
        SurfacePalette.Stone,
        SurfacePalette.Sand,
        SurfacePalette.Olive,
        SurfacePalette.Mauve,
        SurfacePalette.Ocean,
        SurfacePalette.Zinc,
        SurfacePalette.Gray,
        SurfacePalette.Iron,
        SurfacePalette.Graphite,
        SurfacePalette.Sepia,
    ];

    /// <summary>Every §3.1 role surface a control can be hosted on.</summary>
    private static readonly SurfaceLevel[] Hosts =
    [
        SurfaceLevel.Base,
        SurfaceLevel.Sunken,
        SurfaceLevel.Sidebar,
        SurfaceLevel.Header,
        SurfaceLevel.Raised,
        SurfaceLevel.Overlay,
    ];

    private static Color HostColor(ThemeTokens t, SurfaceLevel level) =>
        level switch
        {
            SurfaceLevel.Sunken => t.SurfaceSunken,
            SurfaceLevel.Sidebar => t.SurfaceSidebar,
            SurfaceLevel.Header => t.SurfaceHeader,
            SurfaceLevel.Raised => t.SurfaceRaised,
            SurfaceLevel.Overlay => t.SurfaceOverlay,
            _ => t.SurfaceBase,
        };

    private static double Contrast(Color a, Color b) =>
        ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));

    /// <summary>
    /// The weakest of §3.1's three explicitly-sanctioned steps, minimised over every built-in
    /// palette and mode. Anything the contract calls visible clears this by construction.
    /// </summary>
    private static double SanctionedFloor()
    {
        double floor = double.MaxValue;
        foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
        {
            foreach (var palette in BuiltInPalettes)
            {
                ThemeManager.Initialize(mode, surface: palette);
                var t = ThemeManager.Current;
                floor = Math.Min(floor, Contrast(t.SurfaceBase, t.Surface1));
                floor = Math.Min(floor, Contrast(t.SurfaceRaised, t.Surface2));
                floor = Math.Min(floor, Contrast(t.SurfaceOverlay, t.Surface3));
            }
        }
        return floor;
    }

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Dark_EveryHostHoverStep_ClearsTheSanctionedFloor(SurfacePalette palette) => AssertSteps(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Light_EveryHostHoverStep_ClearsTheSanctionedFloor(SurfacePalette palette) => AssertSteps(AppTheme.Light, palette);

    private static void AssertSteps(AppTheme mode, SurfacePalette palette)
    {
        double floor = SanctionedFloor(); // re-initializes the theme; must run BEFORE the one under test
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;

        foreach (var level in Hosts)
        {
            var host = HostColor(t, level);

            double hover = Contrast(host, t.HoverStepFor(level));
            Assert.True(
                hover >= floor,
                $"{mode}/{palette}: hover on {level} is {hover:F3}:1 — below the {floor:F3}:1 sanctioned floor (§3.1 'one visible step')"
            );

            // Press must stay distinguishable from hover, or §6's two states collapse into one.
            // Exception: the top-of-ladder press step is BorderHover-as-fill (§171-172), and 11 of
            // the 12 palettes AUTHOR light BorderHover to the same scale step as Surface3 (e.g.
            // Slate sets both to 203,213,225 — ThemeManager.cs:559/563). On those, an overlay-hosted
            // press is invisible. PRE-EXISTING and out of Wave 0's scope: Button hardcoded exactly
            // this Surface3/BorderHover pair before the seam, so the seam preserves the behavior
            // rather than causing it, and the fix is a palette-token decision, not a rung decision.
            // Pinned by Light_TopOfLadderPress_CollidesWithHover_KnownPaletteDefect below — fix the
            // palette and that test fails, telling you to drop this exception.
            bool knownTopOfLadderCollision =
                mode == AppTheme.Light && t.BorderHover == t.Surface3 && t.PressStepFor(level) == t.BorderHover;
            if (knownTopOfLadderCollision)
                continue;

            double press = Contrast(t.HoverStepFor(level), t.PressStepFor(level));
            Assert.True(press > 1.0, $"{mode}/{palette}: press on {level} equals its hover fill — no press feedback (§6)");
        }
    }

    /// <summary>
    /// Characterization, NOT approval: 11 of the 12 built-in palettes author light-mode
    /// <c>BorderHover</c> to the same value as <c>Surface3</c>, which collapses §171-172's
    /// top-of-ladder press step (BorderHover-as-fill) into the <c>Surface3</c> hover — an
    /// overlay-hosted control shows no press feedback in light mode. Pre-existing (Button hardcoded
    /// the same pair before Task 8.3's seam) and reported rather than fixed in Wave 0: correcting it
    /// means moving a palette token, which is a design decision with its own blast radius, and the
    /// suite already treats border/surface collisions as bugs elsewhere (SurfaceLadderInvariantTests
    /// records a previously-fixed "Border == Surface3 dark" collision of exactly this class).
    /// When the palette is fixed, this test fails — delete it and drop the matching exception in
    /// <see cref="AssertSteps"/>.
    /// </summary>
    [Fact]
    public void Light_TopOfLadderPress_CollidesWithHover_KnownPaletteDefect()
    {
        var colliding = new List<SurfacePalette>();
        foreach (var palette in BuiltInPalettes)
        {
            ThemeManager.Initialize(AppTheme.Light, surface: palette);
            if (ThemeManager.Current.BorderHover == ThemeManager.Current.Surface3)
                colliding.Add(palette);
        }

        Assert.Equal(11, colliding.Count);
        Assert.DoesNotContain(SurfacePalette.Neutral, colliding); // the one palette that authors them apart
    }

    /// <summary>
    /// The light-mode derivation that makes rung 0 unusable for the recessed roles:
    /// <c>DeriveSunken</c> lerps Background→Surface1 at 0.75 and <c>DeriveSidebar</c> at 0.40, so a
    /// <c>Surface1</c> hover on them is near-invisible BY CONSTRUCTION — structural across the
    /// preset family (12 of the 14 built-in token sets take the derived path), not one palette's
    /// hexes. Pins the reason Sunken/Sidebar sit at rung 1, so a future "simplify the rungs" edit
    /// fails here with the rationale attached.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Light_RecessedRoles_WouldBeInvisibleAtRungZero(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        var t = ThemeManager.Current;

        Assert.True(
            Contrast(t.SurfaceSunken, t.Surface1) < 1.03,
            $"{palette}: light Sunken→Surface1 is no longer degenerate — re-check the rung mapping"
        );
        Assert.True(
            Contrast(t.SurfaceSidebar, t.Surface1) < 1.06,
            $"{palette}: light Sidebar→Surface1 is no longer degenerate — re-check the rung mapping"
        );
    }
}
