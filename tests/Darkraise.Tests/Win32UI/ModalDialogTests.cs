namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModalDialogTests
{
    public ModalDialogTests() => ThemeManager.Initialize();

    [Fact]
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // MS-30: the × is a REAL child control now — hover state lives on it, and its box style
        // paints the same SubtleHoverFill chip at RadiusSm the hand-painted version used.
        var dialog = new ModalDialog { Title = "", BackdropBlur = 0 };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true; // no FrameScheduler -> snaps to shown
        dialog.CloseButtonForTest.IsHovered = true;

        var tokens = ThemeManager.Current;
        var style = dialog.CloseButtonForTest.CurrentBoxStyle;
        Assert.Equal(tokens.SubtleHoverFill, style.Background);
        Assert.Equal(tokens.RadiusSm, style.Radius.TopLeft);
    }

    [Fact]
    public void CloseButton_IsTabbable_KeyboardOperable_AndRinged()
    {
        // MS-30 (modals.md): the close X is individually focusable with the §6 ring; Enter/Space
        // dismiss even when Dismissible=false — it's an explicit affordance.
        var dialog = new ModalDialog { Dismissible = false };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        var close = dialog.CloseButtonForTest;
        Assert.True(close.Focusable);
        Assert.True(close.Visible);

        close.IsFocusVisible = true;
        Assert.NotNull(close.CurrentBoxStyle.FocusRing);

        Assert.True(close.OnKeyDown(0x0D)); // Enter fires on key-down
        Assert.False(dialog.IsOpen);
    }

    // MS-5 (2026-07-10 review): variant used to tint the card border via Tokens.AccentBorderFor
    // (Task 2.3's interim swap) and the title text. modals.md is explicit that the variant is
    // expressed SOLELY as the leading title icon — a tinted border/title would dilute the
    // accent-means-interactive rule. These replace the superseded Task 2.3 border-tint pin.
    [Theory]
    [InlineData(SemanticVariant.Default)]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Destructive)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    public void CardBorder_IsAlwaysTokensBorder_RegardlessOfVariant(SemanticVariant variant)
    {
        var dialog = new ModalDialog { Variant = variant };
        var t = ThemeManager.Current;
        Assert.Equal(t.Border, dialog.CardBorderColorForTests);
    }

    [Theory]
    [InlineData(SemanticVariant.Default)]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Destructive)]
    [InlineData(SemanticVariant.Warning)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    public void TitleTextColor_IsAlwaysForeground_RegardlessOfVariant(SemanticVariant variant)
    {
        var dialog = new ModalDialog { Variant = variant };
        var t = ThemeManager.Current;
        Assert.Equal(t.Foreground, dialog.TitleTextColorForTests);
    }

    [Fact]
    public void TitleIconColor_TracksVariantAccent()
    {
        var dialog = new ModalDialog { Variant = SemanticVariant.Destructive };
        var t = ThemeManager.Current;
        Assert.Equal(t.Destructive.Base, dialog.TitleIconColorForTests);
    }

    [Fact]
    public void TitleIconColor_DefaultVariant_FallsBackToNeutralBorder()
    {
        var dialog = new ModalDialog { Variant = SemanticVariant.Default };
        var t = ThemeManager.Current;
        Assert.Equal(t.Border, dialog.TitleIconColorForTests);
    }

    // ── Reduced motion (Task 5.3, M-27): the token clamp reaches a mid-flight fade ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void FrameTick_OpeningMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var dialog = new ModalDialog { IsVisualNode = true };
        dialog.OwnerWindow = WireWindow();
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true;
        var fx = (IFrameTickable)dialog;
        fx.OnFrameTick(ThemeManager.Current.MotionExpressiveMs / 2f); // partway through the open fade
        Assert.True(dialog.Opacity < 0.999f);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f); // OpenDuration now reads 0 live — one more tick settles fully
        Assert.Equal(1f, dialog.Opacity);
    }
}
