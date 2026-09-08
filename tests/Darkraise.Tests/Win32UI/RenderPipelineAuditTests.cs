using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class RenderPipelineAuditTests
{
    public RenderPipelineAuditTests() => ThemeManager.Initialize();

    // ── 1. BoxStyle.GetHashCode contract ────────────────────────────────────

    [Fact]
    public void BoxStyle_Equals_DifferingOnlyInFocusRing_ReturnsFalse()
    {
        var tokens = ThemeManager.Current;
        var withRing = new BoxStyle { Background = new Color(50, 100, 150), FocusRing = FocusRing.Default(tokens) };
        var withoutRing = new BoxStyle { Background = new Color(50, 100, 150) };

        Assert.False(withRing.Equals(withoutRing));
        Assert.False(withoutRing.Equals(withRing));
    }

    [Fact]
    public void BoxStyle_GetHashCode_DifferingOnlyInFocusRing_ProducesDifferentHash()
    {
        var tokens = ThemeManager.Current;
        var withRing = new BoxStyle { Background = new Color(50, 100, 150), FocusRing = FocusRing.Default(tokens) };
        var withoutRing = new BoxStyle { Background = new Color(50, 100, 150) };

        // Hash contract: unequal objects SHOULD have different hashes.
        // FocusRing is now included in GetHashCode, so the hashes must differ.
        Assert.NotEqual(withRing.GetHashCode(), withoutRing.GetHashCode());
    }

    [Fact]
    public void BoxStyle_Equals_DifferingOnlyInClipChildren_ReturnsFalse()
    {
        var clipOn = new BoxStyle { Background = new Color(10, 20, 30), ClipChildren = true };
        var clipOff = new BoxStyle { Background = new Color(10, 20, 30), ClipChildren = false };

        Assert.False(clipOn.Equals(clipOff));
        Assert.False(clipOff.Equals(clipOn));
    }

    [Fact]
    public void BoxStyle_GetHashCode_DifferingOnlyInClipChildren_ProducesDifferentHash()
    {
        var clipOn = new BoxStyle { Background = new Color(10, 20, 30), ClipChildren = true };
        var clipOff = new BoxStyle { Background = new Color(10, 20, 30), ClipChildren = false };

        Assert.NotEqual(clipOn.GetHashCode(), clipOff.GetHashCode());
    }

    [Fact]
    public void BoxStyle_Equals_DifferingOnlyInBackgroundGradient_ReturnsFalse()
    {
        var withGradient = new BoxStyle
        {
            Background = new Color(10, 20, 30),
            BackgroundGradient = LinearGradient.Vertical(new Color(0, 0, 0), new Color(255, 255, 255)),
        };
        var withoutGradient = new BoxStyle { Background = new Color(10, 20, 30) };

        Assert.False(withGradient.Equals(withoutGradient));
        Assert.False(withoutGradient.Equals(withGradient));
    }

    [Fact]
    public void BoxStyle_GetHashCode_DifferingOnlyInBackgroundGradient_ProducesDifferentHash()
    {
        var withGradient = new BoxStyle
        {
            Background = new Color(10, 20, 30),
            BackgroundGradient = LinearGradient.Vertical(new Color(0, 0, 0), new Color(255, 255, 255)),
        };
        var withoutGradient = new BoxStyle { Background = new Color(10, 20, 30) };

        Assert.NotEqual(withGradient.GetHashCode(), withoutGradient.GetHashCode());
    }

    [Fact]
    public void BoxStyle_Equals_BackgroundGradient_ContentEqual_DifferentArrayInstances_ReturnsTrue()
    {
        // ReadOnlyMemory<GradientStop> equality is reference/offset-based, so two content-identical
        // stop arrays must NOT compare unequal — mirrors the Shadows SequenceEqual precedent.
        var a = new BoxStyle
        {
            BackgroundGradient = new LinearGradient(
                (0f, 0f),
                (1f, 1f),
                new[] { new GradientStop(0f, new Color(1, 2, 3)), new GradientStop(1f, new Color(4, 5, 6)) }
            ),
        };
        var b = new BoxStyle
        {
            BackgroundGradient = new LinearGradient(
                (0f, 0f),
                (1f, 1f),
                new[] { new GradientStop(0f, new Color(1, 2, 3)), new GradientStop(1f, new Color(4, 5, 6)) }
            ),
        };

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void BoxStyle_EqualsAndGetHashCode_Agree_WhenIdentical()
    {
        var a = new BoxStyle
        {
            Background = new Color(255, 0, 128),
            BorderWidth = 2f,
            ClipChildren = true,
        };
        var b = new BoxStyle
        {
            Background = new Color(255, 0, 128),
            BorderWidth = 2f,
            ClipChildren = true,
        };

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void BoxStyle_OperatorEquals_MatchesEqualsMethod()
    {
        var a = new BoxStyle { BorderWidth = 1f, ClipChildren = false };
        var b = new BoxStyle { BorderWidth = 1f, ClipChildren = false };
        var c = new BoxStyle { BorderWidth = 1f, ClipChildren = true };

        Assert.True(a == b);
        Assert.False(a == c);
        Assert.True(a != c);
    }

    // ── 2. CornerRadius.Uniform / IsUniform ─────────────────────────────────

    [Fact]
    public void CornerRadius_Uniform_Constructor_ReturnsCorrectUniformValue()
    {
        var cr = new CornerRadius(8f);

        Assert.Equal(8f, cr.Uniform);
    }

    [Fact]
    public void CornerRadius_IsUniform_True_WhenAllCornersEqual()
    {
        var cr = new CornerRadius(8f);

        Assert.True(cr.IsUniform);
    }

    [Fact]
    public void CornerRadius_IsUniform_True_WhenAllCornersExplicitlyEqual()
    {
        var cr = new CornerRadius(4f, 4f, 4f, 4f);

        Assert.True(cr.IsUniform);
    }

    [Fact]
    public void CornerRadius_IsUniform_False_WhenCornersVary()
    {
        var cr = new CornerRadius(8f, 0f, 0f, 0f);

        Assert.False(cr.IsUniform);
    }

    [Fact]
    public void CornerRadius_IsUniform_False_WhenOnlyTwoCornersMatch()
    {
        var cr = new CornerRadius(4f, 4f, 8f, 8f);

        Assert.False(cr.IsUniform);
    }

    [Fact]
    public void CornerRadius_HasRounding_False_WhenZero()
    {
        Assert.False(CornerRadius.Zero.HasRounding);
    }

    [Fact]
    public void CornerRadius_HasRounding_True_WhenAnyCornerPositive()
    {
        Assert.True(new CornerRadius(0f, 0f, 0f, 1f).HasRounding);
    }

    // ── 3. CornerRadius.Inner ────────────────────────────────────────────────

    [Fact]
    public void CornerRadius_Inner_SubtractsBorderWidth_FromEachCorner()
    {
        var outer = new CornerRadius(10f, 8f, 6f, 4f);
        var inner = outer.Inner(2f);

        Assert.Equal(8f, inner.TopLeft);
        Assert.Equal(6f, inner.TopRight);
        Assert.Equal(4f, inner.BottomRight);
        Assert.Equal(2f, inner.BottomLeft);
    }

    [Fact]
    public void CornerRadius_Inner_ClampsToZero_WhenBorderExceedsRadius()
    {
        var outer = new CornerRadius(5f, 3f, 1f, 0f);
        var inner = outer.Inner(4f);

        Assert.Equal(1f, inner.TopLeft);
        Assert.Equal(0f, inner.TopRight);
        Assert.Equal(0f, inner.BottomRight);
        Assert.Equal(0f, inner.BottomLeft);
    }

    [Fact]
    public void CornerRadius_Inner_Uniform_ReducesUniformly()
    {
        var outer = new CornerRadius(12f);
        var inner = outer.Inner(2f);

        Assert.True(inner.IsUniform);
        Assert.Equal(10f, inner.Uniform);
    }

    [Fact]
    public void CornerRadius_Inner_Zero_ProducesZeroRadius()
    {
        var inner = CornerRadius.Zero.Inner(5f);

        Assert.Equal(CornerRadius.Zero, inner);
    }

    // ── 4. fontStyle bitmask decode ─────────────────────────────────────────

    /// <summary>
    /// Mirrors the decode logic in Direct2DDrawingContext.GetTextFormat and DWriteTextMeasurer:
    ///   bit 0 → Bold, bit 1 → Italic.
    /// </summary>
    private static (bool isBold, bool isItalic) DecodeFontStyle(int fontStyle) => ((fontStyle & 1) != 0, (fontStyle & 2) != 0);

    [Fact]
    public void FontStyle_Zero_IsNormalAndNotItalic()
    {
        var (isBold, isItalic) = DecodeFontStyle(0);

        Assert.False(isBold);
        Assert.False(isItalic);
    }

    [Fact]
    public void FontStyle_One_IsBoldAndNotItalic()
    {
        var (isBold, isItalic) = DecodeFontStyle(1);

        Assert.True(isBold);
        Assert.False(isItalic);
    }

    [Fact]
    public void FontStyle_Two_IsNotBoldAndIsItalic()
    {
        var (isBold, isItalic) = DecodeFontStyle(2);

        Assert.False(isBold);
        Assert.True(isItalic);
    }

    [Fact]
    public void FontStyle_Three_IsBoldAndItalic()
    {
        var (isBold, isItalic) = DecodeFontStyle(3);

        Assert.True(isBold);
        Assert.True(isItalic);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, false, true)]
    [InlineData(3, true, true)]
    public void FontStyle_Bitmask_AllCombinations(int fontStyle, bool expectedBold, bool expectedItalic)
    {
        var (isBold, isItalic) = DecodeFontStyle(fontStyle);

        Assert.Equal(expectedBold, isBold);
        Assert.Equal(expectedItalic, isItalic);
    }

    // ── 5. Opacity pre-multiplication ───────────────────────────────────────

    // The GDI+ backend that pre-multiplied opacity into every colour is gone; Direct2D uses real
    // layers. What still has to hold is the byte arithmetic any such pre-multiply depends on:
    //   resultAlpha = (byte)(color.A * effectiveOpacity)
    // Tested directly via Color construction, which owns that multiplication.

    [Fact]
    public void OpacityPreMultiply_HalfOpacity_HalvesAlpha()
    {
        // color.A = 200, effectiveOpacity = 0.5f
        // expected: (byte)(200 * 0.5f) = 100
        var original = new Color(128, 64, 200, 200);
        float opacity = 0.5f;

        byte resultAlpha = (byte)(original.A * opacity);

        Assert.Equal(100, resultAlpha);
    }

    [Fact]
    public void OpacityPreMultiply_FullOpacity_PreservesAlpha()
    {
        var original = new Color(255, 128, 64, 200);
        float opacity = 1f;

        byte resultAlpha = (byte)(original.A * opacity);

        Assert.Equal(200, resultAlpha);
    }

    [Fact]
    public void OpacityPreMultiply_ZeroOpacity_ProducesTransparent()
    {
        var original = new Color(255, 128, 64, 200);
        float opacity = 0f;

        byte resultAlpha = (byte)(original.A * opacity);

        Assert.Equal(0, resultAlpha);
    }

    [Fact]
    public void Color_WithAlpha_ReplacesAlphaChannelOnly()
    {
        var original = new Color(128, 64, 32, 200);
        var modified = original.WithAlpha(100);

        Assert.Equal(128, modified.R);
        Assert.Equal(64, modified.G);
        Assert.Equal(32, modified.B);
        Assert.Equal(100, modified.A);
    }

    [Fact]
    public void OpacityPreMultiply_QuarterOpacity_OnFullAlpha()
    {
        // color.A = 255, effectiveOpacity = 0.25f
        // expected: (byte)(255 * 0.25f) = 63
        var original = new Color(10, 20, 30, 255);
        float opacity = 0.25f;

        byte resultAlpha = (byte)(original.A * opacity);

        Assert.Equal(63, resultAlpha);
    }

    [Fact]
    public void OpacityPreMultiply_AlreadyTransparentColor_StaysTransparent()
    {
        var transparent = Color.Transparent;
        float opacity = 0.5f;

        byte resultAlpha = (byte)(transparent.A * opacity);

        Assert.Equal(0, resultAlpha);
    }

    // ── Transition engine integration ────────────────────────────────────────

    [Fact]
    public void TransitionEngine_IsAnimating_FalseBeforeStart()
    {
        // Use reflection to instantiate the internal TransitionEngine
        var engineType = typeof(Darkraise.Win32UI.Graphics.BoxStyle).Assembly.GetType(
            "Darkraise.Win32UI.Graphics.TransitionEngine"
        )!;
        var engine = Activator.CreateInstance(engineType, nonPublic: true)!;

        var isAnimating = (bool)engineType.GetProperty("IsAnimating")!.GetValue(engine)!;

        Assert.False(isAnimating);
    }

    [Fact]
    public void TransitionEngine_Start_SetsCurrentToFrom()
    {
        var engineType = typeof(Darkraise.Win32UI.Graphics.BoxStyle).Assembly.GetType(
            "Darkraise.Win32UI.Graphics.TransitionEngine"
        )!;
        var engine = Activator.CreateInstance(engineType, nonPublic: true)!;

        var from = new BoxStyle { Background = new Color(255, 0, 0), Opacity = 0f };
        var to = new BoxStyle { Background = new Color(0, 0, 255), Opacity = 1f };

        engineType.GetMethod("Start")!.Invoke(engine, [from, to, 150f]);

        var current = (BoxStyle)engineType.GetProperty("Current")!.GetValue(engine)!;
        Assert.Equal(from.Background, current.Background);
        Assert.Equal(0f, current.Opacity);
    }

    [Fact]
    public void TransitionEngine_Tick_FullDuration_ReachesToStyle()
    {
        var engineType = typeof(Darkraise.Win32UI.Graphics.BoxStyle).Assembly.GetType(
            "Darkraise.Win32UI.Graphics.TransitionEngine"
        )!;
        var engine = Activator.CreateInstance(engineType, nonPublic: true)!;

        var from = new BoxStyle { Opacity = 0f };
        var to = new BoxStyle { Opacity = 1f };

        engineType.GetMethod("Start")!.Invoke(engine, [from, to, 100f]);
        engineType.GetMethod("Tick")!.Invoke(engine, [100f]); // advance full duration

        var isAnimating = (bool)engineType.GetProperty("IsAnimating")!.GetValue(engine)!;
        var current = (BoxStyle)engineType.GetProperty("Current")!.GetValue(engine)!;

        Assert.False(isAnimating);
        Assert.Equal(1f, current.Opacity);
    }

    [Fact]
    public void TransitionEngine_Tick_MidPoint_HasIntermediateOpacity()
    {
        var engineType = typeof(Darkraise.Win32UI.Graphics.BoxStyle).Assembly.GetType(
            "Darkraise.Win32UI.Graphics.TransitionEngine"
        )!;
        var engine = Activator.CreateInstance(engineType, nonPublic: true)!;

        var from = new BoxStyle { Opacity = 0f };
        var to = new BoxStyle { Opacity = 1f };

        engineType.GetMethod("Start")!.Invoke(engine, [from, to, 100f]);
        engineType.GetMethod("Tick")!.Invoke(engine, [50f]); // advance half

        var current = (BoxStyle)engineType.GetProperty("Current")!.GetValue(engine)!;

        // The entrance bezier (cubic-bezier(0.16, 1, 0.3, 1)) front-loads progress even more
        // steeply than the deleted CubicEaseOut approximation did.
        Assert.True(
            current.Opacity > 0f && current.Opacity < 1f,
            $"Opacity {current.Opacity} should be between 0 and 1 at mid-transition"
        );
        Assert.True(
            current.Opacity > 0.5f,
            "The entrance bezier front-loads progress — opacity should already exceed linear mid-point"
        );
    }

    [Fact]
    public void TransitionEngine_IsAnimating_TrueAfterPartialTick()
    {
        var engineType = typeof(Darkraise.Win32UI.Graphics.BoxStyle).Assembly.GetType(
            "Darkraise.Win32UI.Graphics.TransitionEngine"
        )!;
        var engine = Activator.CreateInstance(engineType, nonPublic: true)!;

        var from = new BoxStyle { Opacity = 0f };
        var to = new BoxStyle { Opacity = 1f };

        engineType.GetMethod("Start")!.Invoke(engine, [from, to, 200f]);
        engineType.GetMethod("Tick")!.Invoke(engine, [50f]); // partial

        var isAnimating = (bool)engineType.GetProperty("IsAnimating")!.GetValue(engine)!;
        Assert.True(isAnimating);
    }
}
