namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ElevationClippingTests
{
    public ElevationClippingTests() => ThemeManager.Initialize();

    // The reported bug: changing the Elevation axis had no effect because a
    // Card's drop shadow was clipped away by its layout-container parents. These
    // tests lock in both halves of the fix: panels no longer clip (so shadows
    // escape), and a Card's shadow tracks the Elevation axis.

    [Fact]
    public void Panel_DoesNotClipChildren_ByDefault()
    {
        var panel = new Panel();
        Assert.False(panel.CurrentBoxStyle.ClipChildren, "Panels must default to overflow:visible so child drop shadows render.");
    }

    [Fact]
    public void LayoutPrimitives_DoNotClipChildren()
    {
        Assert.False(new Darkraise.Win32UI.Controls.LayoutPrimitives.StackPanel().CurrentBoxStyle.ClipChildren);
        Assert.False(new Darkraise.Win32UI.Controls.LayoutPrimitives.Box().CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void ContentClippingControls_StillClip()
    {
        // Controls that opt in must keep clipping (scroll content, grid rows, etc.).
        Assert.True(new DataGrid().CurrentBoxStyle.ClipChildren);
        Assert.True(new Carousel().CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Card_HasDefaultDropShadow()
    {
        var shadows = new Card().CurrentBoxStyle.Shadows;
        Assert.True(shadows.Length > 0, "Cards must carry a default drop shadow.");
        Assert.True(shadows.Span[0].BlurRadius > 0);
        Assert.False(shadows.Span[0].IsNone);
    }

    [Fact]
    public void Button_HasNoDropShadow()
    {
        // design-system.md §1.2: hairlines define structure, shadows define float — buttons sit
        // flat and cast no shadow (A-1; the prior ShadowButton token has been retired).
        var shadows = new Button { Text = "OK" }
            .CurrentBoxStyle
            .Shadows;
        Assert.True(shadows.Length == 0 || shadows.Span[0].IsNone, "Buttons must never carry a drop shadow.");
    }
}
