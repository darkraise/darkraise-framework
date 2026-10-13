namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S1): the §3.1/§6 ladder encoded by <see cref="SurfaceStepping"/> — hover is
/// one visible step above the host surface, press one further, and the top-of-ladder press is
/// BorderHover used as a fill (design-system.md §3.6).
/// </summary>
[Collection("ThemeManager")]
public class SurfaceSteppingTests
{
    public SurfaceSteppingTests() => ThemeManager.Initialize();

    private static ThemeTokens T => ThemeManager.Current;

    /// <summary>The page itself — §3.1's <c>Surface1</c> "subtle hover on base" applies literally.</summary>
    public static TheoryData<SurfaceLevel> PageFamily =>
        [SurfaceLevel.None, SurfaceLevel.Background, SurfaceLevel.Base, SurfaceLevel.Header];

    [Theory]
    [MemberData(nameof(PageFamily))]
    public void PageFamilyHost_HoverS1_PressS2(SurfaceLevel host)
    {
        Assert.Equal(T.Surface1, T.HoverStepFor(host));
        Assert.Equal(T.Surface2, T.PressStepFor(host));
    }

    [Theory]
    [InlineData(SurfaceLevel.Raised)]
    [InlineData(SurfaceLevel.Surface1)]
    [InlineData(SurfaceLevel.Sunken)]
    [InlineData(SurfaceLevel.Sidebar)]
    public void RaisedFamilyHost_HoverS2_PressS3(SurfaceLevel host)
    {
        // Sunken/Sidebar ride this rung, not the page rung: light-mode derivation places them
        // ~0.75 / ~0.40 of the way to Surface1 (SurfaceStyles.DeriveSunken/DeriveSidebar), so a
        // Surface1 hover on them is invisible by construction — see SurfaceStepVisibilityTests.
        Assert.Equal(T.Surface2, T.HoverStepFor(host));
        Assert.Equal(T.Surface3, T.PressStepFor(host));
    }

    [Theory]
    [InlineData(SurfaceLevel.Overlay)]
    [InlineData(SurfaceLevel.Surface2)]
    public void OverlayFamilyHost_HoverS3_PressBorderHover(SurfaceLevel host)
    {
        // §3.1's overlay-hover rule + §3.6's top-of-ladder press rule. Surface2 rides the same
        // rung: it is itself a host in places like the DataGrid header, where a Surface2 wash vanishes.
        Assert.Equal(T.Surface3, T.HoverStepFor(host));
        Assert.Equal(T.BorderHover, T.PressStepFor(host));
    }

    [Fact]
    public void Surface3Host_HoversToBorderHover_AndPressesOneStepPastIt()
    {
        Assert.Equal(T.BorderHover, T.HoverStepFor(SurfaceLevel.Surface3));
        Assert.NotEqual(T.BorderHover, T.PressStepFor(SurfaceLevel.Surface3));
    }

    [Fact]
    public void RestFill_EscalatesTheRung()
    {
        // A control resting at Surface1 (Secondary Button) must hover past its own rest fill
        // even on a base host …
        Assert.Equal(T.Surface2, T.HoverStepFor(SurfaceLevel.Base, restFill: SurfaceLevel.Surface1));
        Assert.Equal(T.Surface3, T.PressStepFor(SurfaceLevel.Base, restFill: SurfaceLevel.Surface1));

        // … while a higher host still dominates the rest fill.
        Assert.Equal(T.Surface3, T.HoverStepFor(SurfaceLevel.Overlay, restFill: SurfaceLevel.Surface1));
        Assert.Equal(T.BorderHover, T.PressStepFor(SurfaceLevel.Overlay, restFill: SurfaceLevel.Surface1));
    }
}
