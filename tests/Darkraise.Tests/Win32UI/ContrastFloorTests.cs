namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Theming;
using Xunit;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// design-system.md §10 accessibility floors, run programmatically over every built-in palette,
/// mode, and accent preset: <c>Foreground</c>/<c>ForegroundMuted</c> clear 4.5:1 against every §3.1
/// role surface, each accent's on-color foreground clears the <see cref="ColorHelper"/> rule's own
/// 2:1 floor against its base, and the §3.5 chart slots clear 3:1 against <c>SurfaceRaised</c> —
/// closing the §3.5 PROVISIONAL flag.
/// </summary>
[Collection("ThemeManager")]
public class ContrastFloorTests
{
    /// <summary>The 12 built-in palettes (7 hand-authored + 5 HSL-built). Custom is caller-supplied and excluded.</summary>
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

    /// <summary>The 17 distinct accent presets (<see cref="AccentPreset.Default"/> is a Teal alias, not a distinct color).</summary>
    public static TheoryData<AccentPreset> AllAccents =>
        new()
        {
            AccentPreset.Red,
            AccentPreset.Orange,
            AccentPreset.Amber,
            AccentPreset.Yellow,
            AccentPreset.Lime,
            AccentPreset.Green,
            AccentPreset.Emerald,
            AccentPreset.Teal,
            AccentPreset.Cyan,
            AccentPreset.Sky,
            AccentPreset.Blue,
            AccentPreset.Indigo,
            AccentPreset.Violet,
            AccentPreset.Purple,
            AccentPreset.Fuchsia,
            AccentPreset.Pink,
            AccentPreset.Rose,
        };

    // ── §10 body-text floor: Foreground / ForegroundMuted >= 4.5:1 against every §3.1 role surface ──

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void ForegroundTokens_ClearBodyTextFloor_Dark(SurfacePalette palette) =>
        AssertForegroundFloors(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void ForegroundTokens_ClearBodyTextFloor_Light(SurfacePalette palette) =>
        AssertForegroundFloors(AppTheme.Light, palette);

    private static void AssertForegroundFloors(AppTheme mode, SurfacePalette palette)
    {
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;
        (string Name, Color Surface)[] roleSurfaces =
        [
            ("SurfaceSunken", t.SurfaceSunken),
            ("SurfaceBase", t.SurfaceBase),
            ("SurfaceSidebar", t.SurfaceSidebar),
            ("SurfaceHeader", t.SurfaceHeader),
            ("SurfaceRaised", t.SurfaceRaised),
            ("SurfaceOverlay", t.SurfaceOverlay),
            ("Surface1", t.Surface1),
            ("Surface2", t.Surface2),
            ("Surface3", t.Surface3),
        ];

        foreach (var (name, surface) in roleSurfaces)
        {
            AssertContrastAtLeast(t.Foreground, surface, 4.5, $"{palette}/{mode}: Foreground vs {name}");
            AssertContrastAtLeast(t.ForegroundMuted, surface, 4.5, $"{palette}/{mode}: ForegroundMuted vs {name}");
        }
    }

    // ── §3.4 on-color floor: the accent's on-color foreground clears the ColorHelper rule's own 2:1 floor ──

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentForeground_ClearsOnColorFloor_Dark(AccentPreset accent) =>
        AssertAccentForegroundFloor(AppTheme.Dark, accent);

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void AccentForeground_ClearsOnColorFloor_Light(AccentPreset accent) =>
        AssertAccentForegroundFloor(AppTheme.Light, accent);

    private static void AssertAccentForegroundFloor(AppTheme mode, AccentPreset accent)
    {
        ThemeManager.Initialize(mode, accent);
        var primary = ThemeManager.Current.Primary;
        AssertContrastAtLeast(primary.Foreground, primary.Base, 2.0, $"{accent}/{mode}: Primary.Foreground vs Primary.Base");
    }

    // ── §3.5 chart floor: slots 1-4 clear 3:1 against SurfaceRaised (clears the PROVISIONAL flag) ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void ChartSlots1To4_ClearUiGlyphFloor_AgainstSurfaceRaised(AppTheme mode)
    {
        ThemeManager.Initialize(mode); // default accent + Neutral palette
        var t = ThemeManager.Current;
        for (int i = 1; i <= 4; i++)
        {
            AssertContrastAtLeast(t.ChartColors[i], t.SurfaceRaised, 3.0, $"{mode}: ChartColors[{i}] vs SurfaceRaised");
        }
    }

    // ── code.md syntax-token floor: every SyntaxTokens hue >= 4.5:1 against SurfaceSunken AND
    // SurfaceBase, both modes ("Every value holds ≥ 4.5:1 contrast against both SurfaceSunken and
    // SurfaceBase in its theme; verify before changing any value") ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void SyntaxTokens_ClearBodyTextFloor_AgainstSurfaceSunkenAndSurfaceBase(AppTheme mode)
    {
        ThemeManager.Initialize(mode); // default accent + Neutral palette — the seven hues are palette-invariant
        var t = ThemeManager.Current;
        var s = t.SyntaxTokens;
        (string Name, Color Value)[] syntaxTokens =
        [
            ("Comment", s.Comment),
            ("Keyword", s.Keyword),
            ("String", s.String),
            ("Number", s.Number),
            ("Type", s.Type),
            ("Function", s.Function),
            ("Variable", s.Variable),
            ("Operator", s.Operator),
        ];
        (string Name, Color Surface)[] surfaces = [("SurfaceSunken", t.SurfaceSunken), ("SurfaceBase", t.SurfaceBase)];

        foreach (var (tokenName, value) in syntaxTokens)
        foreach (var (surfaceName, surface) in surfaces)
        {
            AssertContrastAtLeast(value, surface, 4.5, $"{mode}: Syntax.{tokenName} vs {surfaceName}");
        }
    }

    // ── §M #9: Divider.OnOverlay strokes ForegroundSubtle, not Border, on SurfaceOverlay-family
    // hosts (popovers, menus). Measured floor: Border tops out at 1.91:1 and BorderHover at 2.26:1
    // against SurfaceOverlay across the 12 palettes x 2 modes -- BOTH fail §10's 2:1 hairline floor in
    // every light-mode combination (BorderHover's light ceiling is 1.80:1, Dark/Iron). ForegroundSubtle
    // clears 2:1 everywhere (min 2.4295:1 at Light/Sand) -- the doc's own low-contrast "decorative
    // mark" token (§10), pinned here so a future palette edit cannot silently reopen the gap. ──

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void DividerOnOverlay_StrokeClearsHairlineFloor_Dark(SurfacePalette palette) =>
        AssertDividerOverlayStroke(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void DividerOnOverlay_StrokeClearsHairlineFloor_Light(SurfacePalette palette) =>
        AssertDividerOverlayStroke(AppTheme.Light, palette);

    private static void AssertDividerOverlayStroke(AppTheme mode, SurfacePalette palette)
    {
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;
        AssertContrastAtLeast(
            t.ForegroundSubtle,
            t.SurfaceOverlay,
            2.0,
            $"{palette}/{mode}: Divider.OnOverlay stroke vs SurfaceOverlay"
        );
    }

    // ── §M #8: scrollbar hover-track fill (Surface2 -> Surface3) and hairline-vs-track pairs.
    // Measured: neither pair clears §10's 2:1 hairline floor against SurfaceOverlay in every palette
    // (Surface3 tops out at 1.80:1 vs SurfaceOverlay; Border-vs-Surface3 tops out at 1.29:1) -- the
    // raise ladder keeps Surface2/Surface3/SurfaceOverlay deliberately close, and no existing
    // non-text token clears 2:1 without a palette edit (out of scope here; REPORTED, not fixed). The
    // swap is still a real improvement, pinned two ways: (1) Surface3 reads more distinctly against
    // SurfaceOverlay than the old Surface2 fill in every combination; (2) the hairline is never
    // exactly invisible against the new track fill, unlike the light-HSL Border==Surface2 collision
    // it replaces (ratio was precisely 1.0 in 11 of 12 light palettes; ContrastFloorTests reconfirms
    // that known Phase-8 residual below). ──

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void ScrollbarHoverTrack_ImprovesOverPriorFill_Dark(SurfacePalette palette) =>
        AssertScrollbarHoverTrack(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void ScrollbarHoverTrack_ImprovesOverPriorFill_Light(SurfacePalette palette) =>
        AssertScrollbarHoverTrack(AppTheme.Light, palette);

    private static void AssertScrollbarHoverTrack(AppTheme mode, SurfacePalette palette)
    {
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;
        double trackVsHost = ColorHelper.GetContrastRatio(
            ColorHelper.GetLuminance(t.Surface3),
            ColorHelper.GetLuminance(t.SurfaceOverlay)
        );
        double priorTrackVsHost = ColorHelper.GetContrastRatio(
            ColorHelper.GetLuminance(t.Surface2),
            ColorHelper.GetLuminance(t.SurfaceOverlay)
        );
        double hairlineVsTrack = ColorHelper.GetContrastRatio(
            ColorHelper.GetLuminance(t.Border),
            ColorHelper.GetLuminance(t.Surface3)
        );

        Assert.True(
            trackVsHost > priorTrackVsHost,
            $"{palette}/{mode}: Surface3 ({trackVsHost:F4}) vs SurfaceOverlay <= old Surface2 ({priorTrackVsHost:F4})"
        );
        Assert.True(
            hairlineVsTrack > 1.0,
            $"{palette}/{mode}: Border == Surface3 (still-invisible hairline), {hairlineVsTrack:F4}"
        );
    }

    // Re-confirms the known light-HSL residual (documented, out of scope to fix here): Border
    // literally equals Surface2 (ratio == 1.0, a dead-invisible hairline) in every light palette
    // except Neutral. This is why the Surface2->Surface3 track-fill swap above matters even though it
    // doesn't clear the aspirational floor -- Border-vs-Surface3 is never exactly 1.0.
    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void KnownResidual_BorderEqualsSurface2_LightHsl(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        var t = ThemeManager.Current;
        bool exactCollision = t.Border == t.Surface2;
        bool expected = palette != SurfacePalette.Neutral;
        Assert.True(
            exactCollision == expected,
            $"{palette}: Border==Surface2 was {exactCollision}, expected {expected} (Phase 8 residual pin)"
        );
    }

    private static void AssertContrastAtLeast(Color foreground, Color background, double floor, string what)
    {
        var ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(foreground), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= floor, $"{what}: {ratio:F2}:1 < {floor}:1 floor");
    }
}
