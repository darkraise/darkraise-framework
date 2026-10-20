namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModalDialogTests
{
    public ModalDialogTests() => ThemeManager.Initialize();

    // A modal whose content is taller than the old hard 600px cap. The cap meant the only route to a
    // taller dialog was an authored CardHeight, and a caller reaching for one had to reproduce the
    // dialog's own private chrome constants to work out what to author.
    private static ModalDialog TallContentDialog(int? maxAuto = null) =>
        new()
        {
            Title = "Tall",
            Content = new Panel { Width = 400, Height = 900 },
            MaxAutoHeight = maxAuto,
        };

    [Fact]
    public void TitlePainter_ReservesTheSameSlotAsATitleIcon()
    {
        var bounds = new Rectangle(0, 0, 1200, 900);
        using var withIcon = new ModalDialog { Title = "Ship", TitleIcon = IconKind.Rocket };
        using var withPainter = new ModalDialog { Title = "Ship", TitlePainter = (_, _, _, _, _) => { } };

        Assert.Equal(withIcon.CardRectForTests(bounds).Width, withPainter.CardRectForTests(bounds).Width);
    }

    [Fact]
    public void Subtitle_WidensTheCard()
    {
        var bounds = new Rectangle(0, 0, 1200, 900);
        // Long enough on both sides to clear the MinCardW floor, or the clamp hides the difference.
        using var bare = new ModalDialog { Title = "Ship configuration" };
        using var named = new ModalDialog { Title = "Ship configuration", Subtitle = "PlayerFleetAlphaEscortWing" };

        Assert.True(
            named.CardRectForTests(bounds).Width > bare.CardRectForTests(bounds).Width,
            "a header carrying a subtitle must measure wider than one without"
        );
    }

    [Fact]
    public void AutoHeight_GrowsPastSixHundred_WhenTheWindowAllows()
    {
        using var dialog = TallContentDialog();
        var card = dialog.CardRectForTests(new Rectangle(0, 0, 1200, 1100));
        Assert.True(card.Height > 600, $"expected the card to exceed the old 600px cap, got {card.Height}");
    }

    [Fact]
    public void AutoHeight_StillFitsInsideTheWindow()
    {
        var bounds = new Rectangle(0, 0, 1200, 700);
        using var dialog = TallContentDialog();
        var card = dialog.CardRectForTests(bounds);
        Assert.True(card.Height <= bounds.Height, $"card {card.Height} overflowed a {bounds.Height} window");
    }

    [Fact]
    public void MaxAutoHeight_StillCapsWhenSet()
    {
        using var dialog = TallContentDialog(maxAuto: 500);
        var card = dialog.CardRectForTests(new Rectangle(0, 0, 1200, 1100));
        Assert.Equal(500, card.Height);
    }

    [Fact]
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // MS-30: the × is a REAL child control now — hover state lives on it, and its box style
        // paints the same SubtleHoverFill chip at RadiusSm the hand-painted version used.
        using var dialog = new ModalDialog { Title = "", BackdropBlur = 0 };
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
        using var dialog = new ModalDialog { Dismissible = false };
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
        using var dialog = new ModalDialog { Variant = variant };
        var t = ThemeManager.Current;
        Assert.Equal(t.Border, ModalDialog.CardBorderColorForTests);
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
        using var dialog = new ModalDialog { Variant = variant };
        var t = ThemeManager.Current;
        Assert.Equal(t.Foreground, ModalDialog.TitleTextColorForTests);
    }

    [Fact]
    public void TitleIconColor_TracksVariantAccent()
    {
        using var dialog = new ModalDialog { Variant = SemanticVariant.Destructive };
        var t = ThemeManager.Current;
        Assert.Equal(t.Destructive.Base, dialog.TitleIconColorForTests);
    }

    [Fact]
    public void TitleIconColor_DefaultVariant_FallsBackToNeutralBorder()
    {
        using var dialog = new ModalDialog { Variant = SemanticVariant.Default };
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
        using var dialog = new ModalDialog { IsVisualNode = true };
        dialog.OwnerWindow = WireWindow();
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true;
        var fx = (IFrameTickable)dialog;
        fx.OnFrameTick(ThemeTokens.MotionExpressiveMs / 2f); // partway through the open fade
        Assert.True(dialog.Opacity < 0.999f);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f); // OpenDuration now reads 0 live — one more tick settles fully
        Assert.Equal(1f, dialog.Opacity);
    }

    // ── T-6.23: CardHeight seam + CardWidth retro-clamp (controller ruling: both clamp to the
    // owner bounds minus Margin — a card larger than its own window is a bug, not a feature). ──

    private static RecordingDrawingContext.RecordedRect RenderCard(ModalDialog dialog, int w, int h)
    {
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, w, h));
        dialog.IsOpen = true; // no FrameScheduler -> snaps to shown

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, w, h);
        return Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
    }

    [Fact]
    public void ExplicitCard_UsesConfiguredOuterMargin_AcrossOwnerResizes()
    {
        using var dialog = new ModalDialog
        {
            CardWidth = 960,
            CardHeight = 760,
            OuterMargin = 24,
        };
        var small = RenderCard(dialog, 800, 600);
        Assert.Equal(24, small.X);
        Assert.Equal(24, small.Y);
        Assert.Equal(752, small.W);
        Assert.Equal(552, small.H);
        var large = RenderCard(dialog, 1400, 1000);
        Assert.Equal(960, large.W);
        Assert.Equal(760, large.H);
        dialog.OuterMargin = 12;
        var changed = RenderCard(dialog, 800, 600);
        Assert.Equal(12, changed.X);
        Assert.Equal(776, changed.W);
    }

    [Fact]
    public void CardHeight_WithinOwnerBounds_SetsHeightVerbatim_NotTheContentAutoSizedDefault()
    {
        // Perturbation: with CardHeight unset, this same empty-content dialog auto-sizes to 56
        // (header-only, no footer/content) — see CloseButton_Hover_...'s documented math. A value
        // that "would be true anyway" from that default would be a tautological pin; 250 is neither
        // the default (56) nor MaxCardH (600), so only an actually-wired CardHeight produces it.
        using var dialog = new ModalDialog
        {
            Title = "",
            BackdropBlur = 0,
            CardHeight = 250,
        };
        var card = RenderCard(dialog, 800, 600);
        Assert.Equal(250, card.H);
    }

    [Fact]
    public void CardHeight_LargerThanOwnerBounds_ClampsToWindowMinusMargin_NeverOverflows()
    {
        // Perturbation: an owner window only 200 DIPs tall against a requested CardHeight of
        // 5000. Bypass-like-CardWidth's old behaviour would paint a 5000-tall card inside a
        // 200-tall window; the controller ruling says that is a bug, so the card must clamp to
        // bounds.Height - Margin*2 (here Max(200-80, headerH+Pad) = 120).
        using var dialog = new ModalDialog
        {
            Title = "",
            BackdropBlur = 0,
            CardHeight = 5000,
        };
        var card = RenderCard(dialog, 300, 200);
        Assert.Equal(120, card.H);
    }

    [Fact]
    public void CardWidth_LargerThanOwnerBounds_RetroClampsToWindowMinusMargin_NeverOverflows()
    {
        // Perturbation: this is the pre-existing FileDialogs.ShowOverlay hazard the controller
        // ruling calls a bug fix, not a feature request — CardWidth used to be applied verbatim
        // with zero clamping (ModalDialog.cs's old `CardWidth ?? Clamp(...)` short-circuits the
        // window-derived bound entirely). At an 800x600 owner, Max(800 - Margin*2, MinCardW) = 720
        // is distinct from both the pre-fix bypass (980) and MaxCardW if CardWidth were ignored
        // outright (560), so only an actually-applied retro-clamp produces 720. (A degenerate
        // 300x200 owner cannot tell "clamped to the window" apart from "CardWidth ignored", since
        // both the windowMaxW path and the null-CardWidth path bottom out at the same MinCardW
        // floor there — see the MinCardW-floor case below.)
        using var dialog = new ModalDialog
        {
            Title = "",
            BackdropBlur = 0,
            CardWidth = 980,
        };
        var card = RenderCard(dialog, 800, 600);
        Assert.Equal(720, card.W);
    }

    [Fact]
    public void CardWidth_LargerThanNarrowOwnerBounds_FloorsAtMinCardW()
    {
        // A 300x200 owner is narrower than MinCardW + Margin*2, so the retro-clamp bottoms out
        // at the MinCardW floor itself: Max(300 - Margin*2, MinCardW) = 280.
        using var dialog = new ModalDialog
        {
            Title = "",
            BackdropBlur = 0,
            CardWidth = 980,
        };
        var card = RenderCard(dialog, 300, 200);
        Assert.Equal(280, card.W);
    }

    [Fact]
    public void CardHeight_WithFooter_FloorsAtHeaderPlusFooterReserve_NotHeaderPlusPad()
    {
        // Perturbation: swapping the floor back to the documented-but-wrong `headerH + Pad` (76,
        // ignoring the Footer) turns this RED with card.H == 76 -- every other CardHeight test is
        // footer-less and so never exercises this branch. bounds.Height=100, Margin*2=80 =>
        // windowMaxH = Max(20, 76) = 76; maxH = Min(200, 76) = 76; the real floor is
        // Max(76, headerH + FooterH) = Max(76, 116) = 116, taller than the window's own clamp.
        using var dialog = new ModalDialog
        {
            Title = "",
            BackdropBlur = 0,
            CardHeight = 200,
            Footer = new Panel { Width = 10, Height = 10 },
        };
        var card = RenderCard(dialog, 400, 100);
        Assert.Equal(116, card.H);
    }

    [Fact]
    public void OpenFileAsync_Overlay_CardHeight_RecoversAfterOwnerShrinkAndGrow_NoRatchet()
    {
        // Guards against a height ratchet in FileDialogs.OpenFileAsync's real ShowOverlay
        // wiring: open at 1200x900 (card 660), shrink the owner to 1200x500 (card clamps to 420),
        // then grow it back to 1200x900 and expect the card to return to 660, not stay stuck at
        // 420. This holds because ShowOverlay pins CardHeight explicitly, and CardRect's
        // CardHeight-is-not-null branch never reads back the content's measured height. Without
        // that pin, the null-CardHeight path re-derives desiredH from the content's own
        // last-arranged height (ContainerControl.MeasureOverride's fixed-size branch echoes
        // _height back verbatim once both Width/Height are > 0), so the card would ratchet down
        // on shrink and never grow back.
        var owner = new Window();
        var task = FileDialogs.OpenFileAsync(owner, presentation: DialogPresentation.Overlay);
        var dialog = Assert.IsType<ModalDialog>(Assert.Single(owner.Children));

        var tall1 = RenderCard(dialog, 1200, 900);
        Assert.Equal(660, tall1.H);

        var shortB = RenderCard(dialog, 1200, 500);
        Assert.Equal(420, shortB.H);

        var tall2 = RenderCard(dialog, 1200, 900);
        Assert.Equal(660, tall2.H);

        dialog.CloseButtonForTest.OnClick();
        Assert.True(task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task OpenFileAsync_Overlay_CloseButtonClick_CompletesTaskWithNull()
    {
        // Pins the actual coincidence the superseded CloseButtonClick_... test only restated
        // structurally: driving FileDialogs.OpenFileAsync's real ShowOverlay host to close via the
        // × must resolve the returned task with null, exactly as if FileBrowserView.Cancelled had
        // fired. Perturbation: route the × ctor lambda in ModalDialog through Content's Cancelled
        // event instead of a direct IsOpen = false (a plausible-looking but wrong "fix" — the ×
        // isn't part of FileBrowserView's own cancel affordance) and this fails fast at
        // Assert.True(task.IsCompletedSuccessfully), because FileBrowserView never wires Cancelled
        // to the close button, so IsOpen — and the task — never resolves.
        var owner = new Window();
        var task = FileDialogs.OpenFileAsync(owner, presentation: DialogPresentation.Overlay);
        var dialog = Assert.IsType<ModalDialog>(Assert.Single(owner.Children));

        dialog.CloseButtonForTest.OnClick();

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Null(await task);
        Assert.Empty(owner.Children); // Closed's owner.Remove(dialog) already ran
    }
}
