using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class BoxStyleTests
{
    public BoxStyleTests() => ThemeManager.Initialize();

    // ── CornerRadius ──

    [Fact]
    public void CornerRadius_Uniform_SetsAllCorners()
    {
        var r = new CornerRadius(8f);
        Assert.Equal(8f, r.TopLeft);
        Assert.Equal(8f, r.TopRight);
        Assert.Equal(8f, r.BottomRight);
        Assert.Equal(8f, r.BottomLeft);
    }

    [Fact]
    public void CornerRadius_PerCorner_SetsIndividually()
    {
        var r = new CornerRadius(1f, 2f, 3f, 4f);
        Assert.Equal(1f, r.TopLeft);
        Assert.Equal(2f, r.TopRight);
        Assert.Equal(3f, r.BottomRight);
        Assert.Equal(4f, r.BottomLeft);
    }

    [Fact]
    public void CornerRadius_HasRounding_TrueWhenNonZero()
    {
        Assert.True(new CornerRadius(8f).HasRounding);
        Assert.True(new CornerRadius(0f, 0f, 0f, 1f).HasRounding);
        Assert.False(CornerRadius.Zero.HasRounding);
    }

    [Fact]
    public void CornerRadius_Inner_SubtractsBorderWidth()
    {
        var outer = new CornerRadius(8f);
        var inner = outer.Inner(2f);
        Assert.Equal(6f, inner.TopLeft);
        Assert.Equal(6f, inner.BottomRight);
    }

    [Fact]
    public void CornerRadius_Inner_ClampsToZero()
    {
        var outer = new CornerRadius(2f);
        var inner = outer.Inner(5f);
        Assert.Equal(0f, inner.TopLeft);
    }

    // ── BoxShadow ──

    [Fact]
    public void BoxShadow_None_IsNone()
    {
        Assert.True(BoxShadow.None.IsNone);
    }

    [Fact]
    public void BoxShadow_Sm_HasCorrectValues()
    {
        var s = BoxShadow.Sm;
        Assert.Equal(0f, s.OffsetX);
        Assert.Equal(1f, s.OffsetY);
        Assert.Equal(3f, s.BlurRadius);
        Assert.Equal(0f, s.SpreadRadius);
        Assert.Equal(26, s.Color.A);
        Assert.False(s.Inset);
    }

    [Fact]
    public void BoxShadow_InsetHighlight_IsInset()
    {
        Assert.True(BoxShadow.InsetHighlight.Inset);
    }

    [Fact]
    public void BoxShadow_ShadowMd_HasTwoLayers()
    {
        Assert.Equal(2, BoxShadow.ShadowMd.Length);
    }

    // ── FocusRing ──

    [Fact]
    public void FocusRing_Default_HaloUsesFocusHaloWidthAndAlpha()
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Default(tokens);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Width);
        Assert.Equal(2f, ring.Offset);
        Assert.Equal((byte)(255 * ThemeTokens.FocusHaloAlpha), ring.Color.A);
        Assert.Equal(tokens.Primary.Base.R, ring.Color.R);
        Assert.Equal(tokens.Primary.Base.G, ring.Color.G);
        Assert.Equal(tokens.Primary.Base.B, ring.Color.B);
    }

    [Fact]
    public void FocusRing_Default_CarriesAnOpaque1pxBorderFocusInnerRing()
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Default(tokens);
        Assert.Equal(tokens.BorderFocus, ring.InnerColor);
        Assert.Equal(1f, ring.InnerWidth);
    }

    [Fact]
    public void FocusRing_Halo_IsSingleStrokeKeyboardHalo()
    {
        // The text-input recipe (§6/TI-6): halo ONLY — the shell's own border is the 1px outline,
        // so no inner-ring component; FocusHaloWidth stroke at FocusHaloAlpha.
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Halo(tokens);
        Assert.Null(ring.InnerColor);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Width);
        Assert.Equal(tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring.Color);
    }

    [Fact]
    public void FocusRing_Halo_DestructiveTintWhileInvalid()
    {
        var tokens = ThemeManager.Current;
        var ring = FocusRing.Halo(tokens, tokens.Destructive);
        Assert.Equal(tokens.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring.Color);
    }

    // ── BoxStyle ──

    [Fact]
    public void BoxStyle_Default_HasNullBackground()
    {
        var style = BoxStyle.Default;
        Assert.Null(style.Background);
        Assert.Null(style.BorderColor);
        Assert.True(style.ClipChildren);
        Assert.Equal(1f, style.Opacity);
    }

    [Fact]
    public void BoxStyle_Equality_ValueBased()
    {
        var a = new BoxStyle { Background = new Color(255, 0, 0), Radius = new CornerRadius(8f) };
        var b = new BoxStyle { Background = new Color(255, 0, 0), Radius = new CornerRadius(8f) };
        Assert.Equal(a, b);
    }

    // Regression test: default(BoxStyle) — the zero-init layout — has Opacity = 0
    // and ClipChildren = false. The struct's parameterless ctor (BoxStyle.Default
    // or new BoxStyle()) runs the field initializers and gives Opacity = 1,
    // ClipChildren = true. Any field/auto-property of type BoxStyle declared
    // without an explicit initializer would default to the zero-init layout,
    // making content invisible (style.Opacity = 0). This test pins the contrast
    // so a refactor that re-typed _currentBoxStyle to something with implicit
    // zero-init can't silently regress the symptom we fixed in the demo.
    [Fact]
    public void BoxStyle_DefaultStruct_ZeroInit_OpacityIsZero()
    {
        var zeroInit = default(BoxStyle);
        Assert.Equal(0f, zeroInit.Opacity);
        Assert.False(zeroInit.ClipChildren);
    }

    [Fact]
    public void BoxStyle_ParameterlessCtor_RunsFieldInitializers()
    {
        var ctorInit = new BoxStyle();
        Assert.Equal(1f, ctorInit.Opacity);
        Assert.True(ctorInit.ClipChildren);
    }

    [Fact]
    public void BoxStyle_ClipContent_DefaultsOff()
    {
        // The whole safety story for T-1.4: every control that doesn't opt in paints exactly as before.
        Assert.False(BoxStyle.Default.ClipContent);
        Assert.False(new BoxStyle().ClipContent);
        Assert.False(default(BoxStyle).ClipContent);
    }

    [Fact]
    public void BoxStyle_ClipContent_ParticipatesInEqualityAndHashing()
    {
        var unclipped = new BoxStyle();
        var clipped = new BoxStyle { ClipContent = true };

        Assert.NotEqual(unclipped, clipped);
        Assert.NotEqual(unclipped.GetHashCode(), clipped.GetHashCode());
        Assert.Equal(clipped, new BoxStyle { ClipContent = true });
    }

    // ── AllowsChromeOverrides seam (T-2.5) ──
    // A control can opt out of the universal border/corner-radius overrides (ApplyBorderOverrides)
    // while ApplyOverflowOverride still runs — the opt-out is scoped to chrome only. Default is true
    // everywhere; no control opts out yet, so every existing control keeps today's behaviour.

    private sealed class ChromeLockedControl : Control
    {
        public ChromeLockedControl() => UsesBoxModel = true;

        protected override bool AllowsChromeOverrides => false;
    }

    private sealed class ChromeLockedContainer : ContainerControl
    {
        public ChromeLockedContainer() => UsesBoxModel = true;

        protected override bool AllowsChromeOverrides => false;
    }

    [Fact]
    public void AllowsChromeOverrides_DefaultsToTrue_BorderColorOverrideIsHonoured()
    {
        var red = ThemeManager.Current.Destructive.Base;
        var c = new Panel { BorderColor = red };
        Assert.Equal(red, c.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AllowsChromeOverrides_False_BorderColorOverrideIsSkipped()
    {
        var red = ThemeManager.Current.Destructive.Base;
        var c = new ChromeLockedControl { BorderColor = red };
        Assert.Null(c.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AllowsChromeOverrides_False_CornerRadiusOverrideIsSkipped()
    {
        var c = new ChromeLockedControl { CornerRadius = 12 };
        Assert.Equal(CornerRadius.Zero, c.CurrentBoxStyle.Radius);
    }

    [Fact]
    public void AllowsChromeOverrides_False_OverflowOverrideStillApplies()
    {
        // Border chrome is skipped, but the unrelated overflow/clip override must still run.
        var c = new ChromeLockedContainer { Overflow = Overflow.Visible, BorderColor = ThemeManager.Current.Destructive.Base };
        Assert.False(c.CurrentBoxStyle.ClipChildren);
        Assert.Null(c.CurrentBoxStyle.BorderColor);
    }
}
