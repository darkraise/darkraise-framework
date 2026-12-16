namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Layout;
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

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void StandardHintPaintAndFocusRules(SurfacePalette palette)
    {
        try
        {
            foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
            foreach (var preset in new[] { ThemePreset.Default, ThemePreset.Flat })
            {
                ThemeManager.Initialize(mode, surface: palette, preset: preset);
                using var field = new Controls.TextBox
                {
                    Placeholder = "Hint",
                    Width = 260,
                    Height = 36,
                };
                var ctx = new RecordingDrawingContext();
                var bounds = new Rectangle(0, 0, 250, 32);
                field.OnPaintContent(ctx, bounds);
                var hint = Assert.Single(ctx.Texts, text => text.Text == "Hint");
                Color fill = field.CurrentBoxStyle.Background ?? throw new InvalidOperationException("Missing fill");
                AssertContrastAtLeast(hint.Color, fill, 4.5, $"{preset}/{mode}/{palette}");
                Assert.Equal(ThemeManager.Current.ForegroundMuted, hint.Color);
                foreach (
                    var state in new[]
                    {
                        (Enabled: false, Flat: false, Inline: false),
                        (Enabled: true, Flat: true, Inline: false),
                        (Enabled: true, Flat: false, Inline: true),
                    }
                )
                {
                    using var exempt = new Controls.TextBox
                    {
                        Placeholder = "Hint",
                        Width = 260,
                        Height = 36,
                        Enabled = state.Enabled,
                        Flat = state.Flat,
                        InlineHost = state.Inline,
                    };
                    var other = new RecordingDrawingContext();
                    exempt.OnPaintContent(other, bounds);
                    Assert.Equal(ThemeManager.Current.ForegroundSubtle, Assert.Single(other.Texts, t => t.Text == "Hint").Color);
                }
                field.OnGotFocus();
                Assert.False(field.PlaceholderVisible);
                field.PlaceholderWhileFocused = true;
                Assert.True(field.PlaceholderVisible);
                field.Text = "value";
                Assert.False(field.PlaceholderVisible);
                field.Text = "";
                Assert.True(field.PlaceholderVisible);
                field.PlaceholderWhileFocused = false;
                Assert.False(field.PlaceholderVisible);
                field.OnLostFocus();
                Assert.True(field.PlaceholderVisible);
            }
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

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

    // ── §3.4 text selection: the band reads as a band on the editor well, and the text on it stays body-text legible ──

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void TextSelection_IsVisibleAndLegible_Dark(AccentPreset accent) => AssertTextSelectionFloors(AppTheme.Dark, accent);

    [Theory]
    [MemberData(nameof(AllAccents))]
    public void TextSelection_IsVisibleAndLegible_Light(AccentPreset accent) => AssertTextSelectionFloors(AppTheme.Light, accent);

    private static void AssertTextSelectionFloors(AppTheme mode, AccentPreset accent)
    {
        ThemeManager.Initialize(mode, accent);
        var t = ThemeManager.Current;
        var band = CompositeOver(t.TextSelectionFill, t.SurfaceSunken);
        AssertContrastAtLeast(band, t.SurfaceSunken, 2.0, $"{accent}/{mode}: selection band vs SurfaceSunken");
        AssertContrastAtLeast(t.Foreground, band, 4.5, $"{accent}/{mode}: Foreground vs selection band");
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
        ThemeManager.Initialize(mode); // default accent + Neutral palette — the eight hues are palette-invariant
        var t = ThemeManager.Current;
        var s = t.SyntaxTokens;
        (string Name, Color Value)[] syntaxTokens =
        [
            ("Comment", s.Comment),
            ("Keyword", s.Keyword),
            ("ControlKeyword", s.ControlKeyword),
            ("String", s.StringLiteral),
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

    // ── T-5.24: the 4.5:1 syntax-hue floor above is enforced on the DEFAULT (VS) palette ONLY. Routed
    // through the SyntaxThemes registry too, so "VS Dark"/"VS Light" — the registry's default entries —
    // are pinned as the SAME enforced-floor palette as ThemeManager.Current.SyntaxTokens above, not a
    // diverged copy. ──

    [Theory]
    [InlineData("VS Dark", AppTheme.Dark)]
    [InlineData("VS Light", AppTheme.Light)]
    public void SyntaxThemes_VsDarkAndVsLight_ClearTheBodyTextFloor_ViaTheRegistry(string name, AppTheme mode)
    {
        ThemeManager.Initialize(mode); // default accent + Neutral palette — matches the un-scoped test above
        Assert.True(SyntaxThemes.TryGet(name, out var theme));
        var t = ThemeManager.Current;
        (string Name, Color Value)[] hues =
        [
            ("Comment", theme!.Comment),
            ("Keyword", theme.Keyword),
            ("ControlKeyword", theme.ControlKeyword),
            ("String", theme.StringLiteral),
            ("Number", theme.Number),
            ("Type", theme.Type),
            ("Function", theme.Function),
            ("Variable", theme.Variable),
            ("Operator", theme.Operator),
        ];
        (string Name, Color Surface)[] surfaces = [("SurfaceSunken", t.SurfaceSunken), ("SurfaceBase", t.SurfaceBase)];

        foreach (var (hueName, value) in hues)
        foreach (var (surfaceName, surface) in surfaces)
        {
            AssertContrastAtLeast(value, surface, 4.5, $"{name}/{mode}: {hueName} vs {surfaceName}");
        }
    }

    // The registry's other five presets — Darkraise, Monokai, Solarized Dark/Light, GitHub Dark/Light —
    // are DELIBERATELY EXEMPT from the floor above: they are faithful reproductions of real,
    // widely-shipped editor palettes (sourced and documented in SyntaxThemes.cs's own XML docs and
    // inline comments), and distorting their hexes to clear an accessibility floor the originals were
    // never designed against would stop them from being "Monokai"/"Solarized"/"GitHub" at all — a
    // scheme a user picks BY NAME is expected to look like the real thing, not a floor-adjusted
    // reinterpretation of it. No floor assertion is written for them anywhere in this file, on purpose,
    // not by oversight; this test exists purely so a reader searching this file for "Monokai" finds an
    // on-the-record reason instead of assuming the omission was accidental.
    [Fact]
    public void NamedThirdPartySchemes_AreDeliberatelyExemptFromTheSyntaxFloor_NotAssertedAnywhereInThisFile()
    {
        foreach (
            var exempt in new[] { "Darkraise", "Monokai", "Solarized Dark", "Solarized Light", "GitHub Dark", "GitHub Light" }
        )
            Assert.Contains(exempt, SyntaxThemes.Names); // sanity: the exempt schemes really do exist to be exempt
    }

    // ── §M #9 (SUPERSEDED): dividers no longer escalate on SurfaceOverlay-family hosts. Divider used
    // to stroke ForegroundSubtle there so the hairline cleared §10's 2:1 floor, which Border misses
    // against SurfaceOverlay (measured 1.18:1 at worst, Olive/Light; Border tops out at 1.91:1 and
    // BorderHover at 2.26:1). But ForegroundSubtle is a text-grade token — 2.43:1 to 3.70:1 there — and
    // a menu separator drawn with it read as a visibly heavier rule than the Border hairline on every
    // other surface. The framework now uses one divider colour everywhere: consistency was chosen over
    // the floor for a decorative mark. The KNOWN, ACCEPTED residual is recorded here rather than
    // asserted, so this file still documents the gap.
    //
    // Reinstating the floor would need a palette edit (a divider-grade token between Border and
    // ForegroundSubtle), not a per-control override — no existing non-text token clears 2:1 against
    // SurfaceOverlay. Same conclusion as §M #8 below. ──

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

    // ── §M #2 follow-up: hovered scrollbar stepper fill (Surface3 -> SubtleHoverFill composited on
    // the track). The hovered stepper used to paint the same flat Surface3 as the track panel behind
    // it (§M #8), an exact collision that made the stepper vanish at full hover. SubtleHoverFill
    // (§3.6: Foreground @10%) composited on top is the framework's ghost-hover recipe for a hover
    // chip on a surface it doesn't own; measured against the track, it never collides exactly (min
    // ratio 1.2043:1 at Light/Graphite, max 1.3500:1 at Dark/Graphite, across all 24 palette x mode
    // combinations). The alternative -- BorderHover used flat as the fill, the §3.6 top-of-ladder
    // press rule -- was measured and rejected: BorderHover == Surface3 exactly (the identical
    // dead-invisible collision) in 11 of the 12 light palettes, reconfirmed below. Neither recipe
    // clears the aspirational 2:1 hairline floor at the default Neutral palette (composited
    // SubtleHoverFill: 1.3336:1 dark / 1.2169:1 light) -- REPORTED, not chased with a palette edit,
    // same as the §M #8 track-fill pair above -- but SubtleHoverFill is the only one of the two that
    // is never an exact, invisible collision. ──

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void StepperHoverFill_NeverCollidesWithTrack_Dark(SurfacePalette palette) =>
        AssertStepperHoverFillDistinctFromTrack(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void StepperHoverFill_NeverCollidesWithTrack_Light(SurfacePalette palette) =>
        AssertStepperHoverFillDistinctFromTrack(AppTheme.Light, palette);

    private static void AssertStepperHoverFillDistinctFromTrack(AppTheme mode, SurfacePalette palette)
    {
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;
        var composited = CompositeOver(t.SubtleHoverFill, t.Surface3);
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(composited), ColorHelper.GetLuminance(t.Surface3));
        Assert.True(ratio > 1.0, $"{palette}/{mode}: SubtleHoverFill-on-Surface3 collided with the track ({ratio:F4}:1)");
    }

    // Reconfirms the rejected alternative would NOT have fixed the collision: BorderHover used flat
    // as the stepper fill equals Surface3 exactly (ratio == 1.0, still-invisible) in every light
    // palette except Neutral -- the reason SubtleHoverFill was picked over the top-of-ladder rule.
    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void KnownResidual_BorderHoverEqualsSurface3_LightHsl(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        var t = ThemeManager.Current;
        bool exactCollision = t.BorderHover == t.Surface3;
        bool expected = palette != SurfacePalette.Neutral;
        Assert.True(
            exactCollision == expected,
            $"{palette}: BorderHover==Surface3 was {exactCollision}, expected {expected} (rejected top-of-ladder recipe)"
        );
    }

    // Straight alpha source-over: fg (its own alpha) painted onto an opaque bg, matching what the
    // renderer actually composites when SubtleHoverFill is filled on top of the track panel.
    private static Color CompositeOver(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        return new Color(
            (byte)Math.Round(fg.R * a + bg.R * (1 - a)),
            (byte)Math.Round(fg.G * a + bg.G * (1 - a)),
            (byte)Math.Round(fg.B * a + bg.B * (1 - a))
        );
    }

    private static void AssertContrastAtLeast(Color foreground, Color background, double floor, string what)
    {
        var ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(foreground), ColorHelper.GetLuminance(background));
        Assert.True(ratio >= floor, $"{what}: {ratio:F2}:1 < {floor}:1 floor");
    }
}
