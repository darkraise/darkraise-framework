namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Phase 7.8 (MS-3): AlertDialog as a real control — docs/superpowers/specs/2026-07-14-alertdialog-design.md
/// tests (a)-(i). All HWND-free: <see cref="ContainerControl.PropagateVisualMode"/> stamps IsVisualNode/
/// OwnerWindow onto the dialog's constructor-built subtree (badge body, footer buttons) the same way
/// <c>Window.PropagateRetainedMode</c> would on a real HWND creation, so layout/paint run without ever
/// creating a popup/window handle.
/// </summary>
[Collection("ThemeManager")]
public class AlertDialogTests
{
    public AlertDialogTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;
    private const int VkReturn = 0x0D;

    private static (Window Window, InputRouter Router) Arrange(AlertDialog dialog, int w = 800, int h = 600)
    {
        var window = new Window { Width = w, Height = h };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, w, h));
        return (window, router);
    }

    private static (Button Cancel, Button Confirm) Footer(AlertDialog dialog)
    {
        var footer = Assert.IsType<Panel>(dialog.Footer);
        return ((Button)footer.Children[0], (Button)footer.Children[1]);
    }

    // ── (a) Defaults ──

    [Fact]
    public void ConfirmAndCancelText_SetThroughAModalDialogReference_ReachTheButtons()
    {
        var dialog = new AlertDialog { Message = "m" };
        ModalDialog modal = dialog;

        modal.ConfirmText = "Delete file";
        modal.CancelText = "Keep";

        var (cancel, confirm) = Footer(dialog);
        Assert.Equal("Delete file", confirm.Text);
        Assert.Equal("Keep", cancel.Text);
        Assert.Equal("Delete file", dialog.ConfirmText);
    }

    [Fact]
    public void Defaults_DismissibleFalse_NoCloseButton_CardWidth360()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };

        Assert.False(dialog.Dismissible);
        Assert.False(dialog.ShowCloseButton);
        Assert.Equal(360, dialog.CardWidth);

        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var card = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Equal(360, card.W);

        // PaintCloseButton's X glyph strokes at 1.5px thickness — absent entirely since
        // ShowCloseButton=false (and ShowHeaderRow=false skips the whole header block).
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Thickness == 1.5f);
    }

    [Fact]
    public void Defaults_VariantIsDestructive()
    {
        var dialog = new AlertDialog();
        Assert.Equal(SemanticVariant.Destructive, dialog.Variant);
    }

    // ── (b) Esc cancels despite Dismissible=false; scrim click no-op; popover eats first Esc ──

    [Fact]
    public void Escape_ClosesDespiteDismissibleFalse_AsCancelNotConfirm()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        dialog.IsOpen = true;
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.False(dialog.IsOpen);
        Assert.False(confirmed);
    }

    [Fact]
    public void ScrimClick_IsANoOp_DismissibleStaysFalse()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;

        dialog.OnMouseDown(MouseButton.Left, 5, 5); // top-left corner, well outside the 360-wide card

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Escape_PopoverInsideDialog_FirstClosesPopover_SecondCancelsDialog()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        dialog.IsOpen = true;
        var (cancel, _) = Footer(dialog);

        var popover = new Popover { Target = cancel };
        popover.MarkOpenForTest();

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.True(dialog.IsOpen);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(dialog.IsOpen);
    }

    // ── (c) Badge paint ops ──

    [Fact]
    public void Badge_PaintsFilledEllipseAndStrokedGlyph_DestructiveByDefault()
    {
        var dialog = new AlertDialog
        {
            Title = "Delete this file?",
            Message = "m",
            ConfirmText = "Delete",
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var t = ThemeManager.Current;
        var card = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        var badgeFill = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        Assert.Equal(40, badgeFill.W);
        Assert.Equal(40, badgeFill.H);
        Assert.Equal(t.Destructive.Base.WithAlpha(36), badgeFill.Color);

        // Acceptance (c) insets: SpacingLg above the badge (measured from the card's top edge —
        // AlertDialog has no header row) and, in the default Left ROW anatomy, SpacingMd between the
        // badge's right edge and the title's left edge.
        Assert.Equal(t.SpacingLg, badgeFill.Y - card.Y);
        var title = Assert.Single(ctx.Texts, x => x.Text == "Delete this file?");
        Assert.Equal(badgeFill.X + 40 + t.SpacingMd, title.X);
        Assert.Equal(badgeFill.Y, title.Y); // badge and title share the row's top edge (modals.md anatomy)

        // 20px glyph, centered in the 40px badge: stroke geometry confined to the central
        // 20x20 square (IconPainter translates to badge origin + (40-20)/2 = 10 on both axes).
        var glyph = Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Destructive.Base);
        Assert.True(glyph.W is > 0f and <= 20f, $"glyph width {glyph.W} outside (0, 20]");
        Assert.True(glyph.H is > 0f and <= 20f, $"glyph height {glyph.H} outside (0, 20]");
        Assert.True(glyph.X >= badgeFill.X + 10f - 0.01f, "glyph starts left of the 20px center square");
        Assert.True(glyph.X + glyph.W <= badgeFill.X + 30f + 0.01f, "glyph overruns the 20px center square");
        Assert.True(glyph.Y >= badgeFill.Y + 10f - 0.01f, "glyph starts above the 20px center square");
        Assert.True(glyph.Y + glyph.H <= badgeFill.Y + 30f + 0.01f, "glyph overruns the 20px center square");
    }

    [Fact]
    public void Warning_RendersWarningColorSetOnBadgeAndVerbButton()
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Restart",
            Variant = SemanticVariant.Warning,
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var t = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == t.Warning.Base.WithAlpha(36));

        var (_, confirm) = Footer(dialog);
        Assert.Equal(ButtonVariant.Warning, confirm.Variant);
    }

    // ── (c2) BadgeContent slot: hosts an arbitrary control centred inside the tinted ellipse ──

    [Fact]
    public void BadgeContent_HostedControl_MeasuredAndArrangedCenteredInBadgeBox()
    {
        var icon = new Icon { Kind = IconKind.User, IconSize = 20f };
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            BadgeContent = icon,
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        Assert.Same(icon, dialog.BadgeContent);
        // 20px content centred in the 40px badge box (body-local coords): (10, 10, 20, 20).
        Assert.Equal(20, icon.Width);
        Assert.Equal(20, icon.Height);
        Assert.Equal(10, icon.X);
        Assert.Equal(10, icon.Y);
    }

    [Fact]
    public void BadgeContent_KeepsEllipseBackdrop_SuppressesDefaultGlyph_PaintsContentOnTop()
    {
        var dialog = new AlertDialog
        {
            Title = "Remove teammate?",
            Message = "m",
            ConfirmText = "Remove",
            BadgeContent = new Avatar { Initials = "DK", Size = Avatar.AvatarSize.Md },
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var t = ThemeManager.Current;
        // The tinted ellipse backdrop is still painted (the variant's identity is kept).
        var badgeFill = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        Assert.Equal(t.Destructive.Base.WithAlpha(36), badgeFill.Color);
        // The default hand-painted glyph is suppressed — nothing strokes in the variant base color.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Destructive.Base);
        // The hosted content paints (Avatar initials) inside the badge box, over the backdrop.
        var initials = Assert.Single(ctx.Texts, x => x.Text == "DK");
        Assert.True(initials.Y >= badgeFill.Y && initials.Y < badgeFill.Y + 40, "avatar initials paint inside the badge box");
    }

    [Fact]
    public void BadgeContent_Null_StillPaintsDefaultGlyph_DefaultPathUnchanged()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var t = ThemeManager.Current;
        Assert.Null(dialog.BadgeContent);
        Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        // Default hand-painted glyph still strokes in the variant base (byte-identical to pre-slot behaviour).
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Destructive.Base);
    }

    // ── (c3) ContentAlignment: Left is a badge-beside-text ROW, Center keeps the stacked column ──

    // Body content box: CardWidth(360) - ModalDialog's Pad(20) - BodyPadR(6) = 334 wide.
    private const int BodyContentWidth = 334;
    private const int BadgeSize = 40;

    [Fact]
    public void ContentAlignment_DefaultsToLeft_BadgeAndTextShareOneRow()
    {
        var dialog = new AlertDialog
        {
            Title = "Delete this file?",
            Message = "m",
            ConfirmText = "Delete",
        };
        Assert.Equal(AlertDialog.AlertContentAlignment.Left, dialog.ContentAlignment);
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var badgeFill = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        var title = Assert.Single(ctx.Texts, x => x.Text == "Delete this file?");
        var message = Assert.Single(ctx.Texts, x => x.Text == "m");

        int gap = ThemeManager.Current.SpacingMd;
        // The badge keeps the content box's left edge; the text column clears the badge column entirely,
        // so title/message start BadgeSize + SpacingMd to its right and lose exactly that much width.
        Assert.Equal(badgeFill.X, title.X - BadgeSize - gap);
        Assert.Equal(badgeFill.X, message.X - BadgeSize - gap);
        Assert.Equal((float)(BodyContentWidth - BadgeSize - gap), title.W);
        Assert.Equal((float)(BodyContentWidth - BadgeSize - gap), message.W);

        // One ROW: the title's top edge is the badge's top edge (the badge no longer sits above the text).
        Assert.Equal(badgeFill.Y, title.Y);
        // The message still stacks under the title inside that right-hand column.
        Assert.True(message.Y > title.Y, "message stacks under the title, not beside it");

        // Left keeps near-alignment (HAlign 0) for both labels.
        Assert.Equal(0, title.HAlign);
        Assert.Equal(0, message.HAlign);
    }

    [Fact]
    public void ContentAlignment_Left_ConfirmInputIsAFullWidthRowUnderTheBadgeAndText()
    {
        var dialog = new AlertDialog
        {
            Title = "Delete this workspace?",
            Message = "m",
            ConfirmText = "Delete",
            TypeToConfirm = "darkraise-prod",
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        var input = Assert.IsType<TextBox>(dialog.ConfirmInput);
        // Body-local coordinates: the input spans the whole content box, unindented by the badge column.
        Assert.Equal(0, input.X);
        Assert.Equal(BodyContentWidth, input.Width);
        Assert.Equal(ThemeManager.Current.Cell, input.Height);
        // It clears the badge column, so it can never overlap the 40px circle.
        Assert.True(input.Y >= BadgeSize + ThemeManager.Current.SpacingMd, "confirm input sits below the badge row");
    }

    [Fact]
    public void ContentAlignment_Left_RowIsNeverShorterThanTheBadgeBox()
    {
        // Comfortable type is tall enough that title + SpacingXs + message always exceeds BadgeSize, so the
        // row's badge-height floor is only reachable at Compact density with empty copy:
        // title (14.5px font -> 18) + SpacingXs (4) + message (12px font -> 16) = 38 < BadgeSize (40).
        ThemeManager.SetDensity(Density.Compact);
        try
        {
            var dialog = new AlertDialog
            {
                Title = "",
                Message = "",
                ConfirmText = "Delete",
                TypeToConfirm = "x",
            };
            Arrange(dialog);
            dialog.IsOpen = true;

            var input = Assert.IsType<TextBox>(dialog.ConfirmInput);
            // The row is floored at the badge box, so the input lands at BadgeSize(40) + Compact SpacingMd(10)
            // = 50 — not at the shorter text block's bottom (38 + 10 = 48), which would ride up over the circle.
            Assert.Equal(50, input.Y);
            // And the body reserves exactly that row plus the input's own SpacingMd + Compact Cell(28): 78.
            Assert.Equal(78, dialog.Content!.Height);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }

    // Both body-height pins below use empty copy, which holds each label at Label's fixed empty-text height
    // (Label.cs: (int)(fontSize + 4)) — 20 for the 16px title, 17 for the 13px message at Comfortable. The
    // expected heights are written as LITERALS rather than as the formula under test: a formula-shaped
    // expectation moves in lockstep with the production formula and would survive a coordinated change to
    // both, which is exactly what these two guard against. The derivation is in each comment.

    [Fact]
    public void ContentAlignment_Left_BodyHeightIsTheTallerColumn()
    {
        var dialog = new AlertDialog
        {
            Title = "",
            Message = "",
            ConfirmText = "Delete",
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        // Row: the badge is PARALLEL to the text and adds no height of its own, so the block is the text
        // column — max(BadgeSize 40, title 20 + SpacingXs 4 + message 17) = max(40, 41) = 41.
        Assert.Equal(41, dialog.Content!.Height);
    }

    [Fact]
    public void ContentAlignment_Center_BodyHeightReservesTheBadgeBoxAndItsGap()
    {
        var dialog = new AlertDialog
        {
            Title = "",
            Message = "",
            ConfirmText = "Delete",
            ContentAlignment = AlertDialog.AlertContentAlignment.Center,
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        // Stacked: the badge sits ABOVE the text and contributes its own box plus the gap —
        // BadgeSize 40 + SpacingMd 12 + (20 + 4 + 17) = 93, exactly 52 taller than the Left row above.
        Assert.Equal(93, dialog.Content!.Height);
    }

    [Fact]
    public void ContentAlignment_Center_CentresBadgeX_AndFlipsLabelHAlignToCenter()
    {
        var dialog = new AlertDialog
        {
            Title = "Delete this file?",
            Message = "This cannot be undone.",
            ConfirmText = "Delete",
            ContentAlignment = AlertDialog.AlertContentAlignment.Center,
        };
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var badgeFill = Assert.Single(ctx.Rects, r => r.Op == "FillEllipse");
        var title = Assert.Single(ctx.Texts, x => x.Text == "Delete this file?");
        var message = Assert.Single(ctx.Texts, x => x.Text == "This cannot be undone.");

        // Center keeps the STACKED column: the text box spans the whole content box (no badge column is
        // carved out) and the badge is centred within that same width — both read the SAME BadgeX seam.
        Assert.Equal((float)BodyContentWidth, title.W);
        Assert.Equal((float)BodyContentWidth, message.W);
        Assert.Equal(title.X + (BodyContentWidth - BadgeSize) / 2, badgeFill.X);

        // Stacked, not a row: the title starts a full badge box plus SpacingMd BELOW the badge's top.
        Assert.Equal(badgeFill.Y + BadgeSize + ThemeManager.Current.SpacingMd, title.Y);

        // Badge + title + message move together: both labels flip to centre alignment (hAlign 1).
        Assert.Equal(1, title.HAlign);
        Assert.Equal(1, message.HAlign);
    }

    // ── (d) Footer order/alignment/gap + initial focus ──

    [Fact]
    public void Footer_CancelThenVerb_RightAligned_SpacingSmGap()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        var (cancel, confirm) = Footer(dialog);

        Assert.Equal("Cancel", cancel.Text);
        Assert.Equal("Delete", confirm.Text);
        Assert.True(confirm.X > cancel.X); // verb sits after Cancel, right-aligned
        Assert.Equal(ThemeManager.Current.SpacingSm, confirm.X - (cancel.X + cancel.Width));
    }

    [Fact]
    public void InitialFocus_LandsOnCancel()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        dialog.IsOpen = true;
        var (cancel, _) = Footer(dialog);

        Assert.Same(cancel, router.FocusedControl);
    }

    [Fact]
    public void InitialFocus_TypeToConfirmVariant_LandsOnInput()
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            TypeToConfirm = "quarterly-report.xlsx",
        };
        var (_, router) = Arrange(dialog);
        dialog.IsOpen = true;

        Assert.NotNull(dialog.ConfirmInput);
        Assert.Same(dialog.ConfirmInput, router.FocusedControl);
    }

    [Fact]
    public void Enter_NeverConfirms_BecauseNoDefaultButtonIsNominated()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;
        router.SetFocus(null);

        router.HandleKeyDown(0x0D);

        Assert.Null(dialog.DefaultButton);
        Assert.False(confirmed);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_OnTheInitiallyFocusedCancel_ClosesWithoutConfirming()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;

        router.HandleKeyDown(0x0D);

        Assert.False(confirmed);
        Assert.False(dialog.IsOpen);
    }

    // ── (e) Confirmed fires on verb click/Enter then closes; Cancel/Esc close without Confirmed ──

    [Fact]
    public void Confirm_Click_FiresConfirmedThenCloses()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        var (_, confirm) = Footer(dialog);

        confirm.OnClick();

        Assert.True(confirmed);
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void Confirm_EnterKey_FiresConfirmedThenCloses()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        var (_, confirm) = Footer(dialog);

        confirm.OnKeyDown(VkReturn); // ActivatesOnEnter fires OnClick immediately

        Assert.True(confirmed);
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void Confirm_HandlerSetsBusySynchronously_SuppressesAutoClose()
    {
        // A Confirmed handler that flips IsBusy=true (kicking off a real async operation) keeps the
        // dialog open so the busy spinner is actually visible — the consumer owns closing it once
        // that operation resolves.
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        dialog.Confirmed += () => dialog.IsBusy = true;
        var (_, confirm) = Footer(dialog);

        confirm.OnClick();

        Assert.True(dialog.IsOpen);
        Assert.True(confirm.IsBusy);
    }

    [Fact]
    public void Cancel_Click_ClosesWithoutConfirmed()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        var (cancel, _) = Footer(dialog);

        cancel.OnClick();

        Assert.False(confirmed);
        Assert.False(dialog.IsOpen);
    }

    // ── (f) TypeToConfirm gating ──

    [Fact]
    public void TypeToConfirm_VerbDisabledUntilExactOrdinalMatch_MismatchReDisables()
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            TypeToConfirm = "quarterly-report.xlsx",
        };
        Arrange(dialog);
        dialog.IsOpen = true;
        var (_, confirm) = Footer(dialog);
        var input = dialog.ConfirmInput!;

        Assert.False(confirm.Enabled);

        input.SimulateTypedTextForTest("quarterly-report");
        Assert.False(confirm.Enabled); // partial match

        input.SimulateTypedTextForTest("quarterly-report.xlsx");
        Assert.True(confirm.Enabled);

        input.SimulateTypedTextForTest("Quarterly-Report.xlsx"); // case mismatch — ordinal, case-sensitive
        Assert.False(confirm.Enabled);
    }

    // ── (g) Busy: spinner swap + width held, both buttons ignore input, Esc no-op, restores ──

    [Fact]
    public void Busy_SwapsToSpinner_HoldsWidth_IgnoresInput_EscNoOp_ThenRestores()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var (_, router) = Arrange(dialog);
        dialog.IsOpen = true;
        var (cancel, confirm) = Footer(dialog);
        int widthBefore = confirm.Width;
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;

        dialog.IsBusy = true;
        Assert.True(confirm.IsBusy);

        // Force a fresh remeasure while busy — the width must still match, proving the hold is
        // structural (Text stays set, MeasureOverride is unaffected by IsBusy), not incidental.
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        Assert.Equal(widthBefore, confirm.Width);
        Assert.True(confirm.Enabled); // busy must NOT dim to DisabledOpacity — distinct from disabled

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath"); // spinner arc paints via SpinnerArc.Draw

        confirm.OnClick();
        Assert.False(confirmed);
        Assert.True(dialog.IsOpen);

        cancel.OnClick();
        Assert.True(dialog.IsOpen); // cancel ignored too

        Assert.False(router.HandleKeyDown(VkEscape)); // no-op while busy — not even consumed
        Assert.True(dialog.IsOpen);

        dialog.IsBusy = false;
        Assert.False(confirm.IsBusy);

        var ctx2 = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx2, 800, 600);
        Assert.Contains(ctx2.Texts, t => t.Text == "Delete"); // label restored

        Assert.True(router.HandleKeyDown(VkEscape)); // Esc works again
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void Close_WhileBusy_SelfHealsBusyState()
    {
        // A consumer closing programmatically without clearing IsBusy first must not leave the
        // hidden verb button registered on the FrameScheduler forever (spinner leak) — the close
        // path force-resets the busy state.
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        var (_, confirm) = Footer(dialog);
        dialog.IsBusy = true;

        dialog.IsOpen = false;

        Assert.False(dialog.IsBusy);
        Assert.False(confirm.IsBusy);
    }

    // ── (h) Verb focus-visible ring in variant base + 25% halo ──

    [Fact]
    public void ConfirmButton_FocusVisible_RingsInDestructiveColorSet()
    {
        var dialog = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        Arrange(dialog);
        dialog.IsOpen = true;
        var (_, confirm) = Footer(dialog);

        confirm.IsFocusVisible = true;
        confirm.OnGotFocus();

        var t = ThemeManager.Current;
        var expected = FocusRing.ForColorSet(t, t.Destructive) with { InnerColor = null };
        Assert.NotNull(confirm.CurrentBoxStyle.FocusRing);
        Assert.Equal(expected, confirm.CurrentBoxStyle.FocusRing!.Value);
    }

    [Fact]
    public void ConfirmButton_FocusVisible_Warning_RingsInWarningColorSet()
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Restart",
            Variant = SemanticVariant.Warning,
        };
        Arrange(dialog);
        dialog.IsOpen = true;
        var (_, confirm) = Footer(dialog);

        confirm.IsFocusVisible = true;
        confirm.OnGotFocus();

        var t = ThemeManager.Current;
        var expected = FocusRing.ForColorSet(t, t.Warning) with { InnerColor = null };
        Assert.Equal(expected, confirm.CurrentBoxStyle.FocusRing!.Value);
    }

    // D5 recon: confirms Button did NOT already derive its focus ring from a solid variant before
    // this task — every OTHER variant still gets the framework-default accent ring, not its own fill
    // color, so Destructive/Warning's ColorSet-derived ring above is the (additive) extension, not a pin.
    [Theory]
    [InlineData(ButtonVariant.Primary)]
    [InlineData(ButtonVariant.Outline)]
    public void Button_NonSemanticVariants_KeepDefaultAccentRing(ButtonVariant variant)
    {
        var btn = new Button { Variant = variant, Text = "OK" };
        btn.IsFocusVisible = true;
        btn.OnGotFocus();

        var t = ThemeManager.Current;
        // Primary keeps the default accent halo; its flush ring is painted on-colour inside the fill instead
        // (FocusRingContrastTests), because BorderFocus on the Primary fill is invisible.
        var expected = variant == ButtonVariant.Primary ? FocusRing.Default(t) with { InnerColor = null } : FocusRing.Default(t);
        Assert.Equal(expected, btn.CurrentBoxStyle.FocusRing!.Value);
    }

    // ── View factory (fix round): the stale Content/Footer-initializer factory used to dispose
    // the control's own body/footer via the non-shadowed ModalDialog setters — the factory must
    // produce a dialog that paints its full anatomy. ──

    [Fact]
    public void ViewFactory_BuildsWorkingControl_PaintsFullAnatomy()
    {
        var dialog = Darkraise.Win32UI.Builder.View.AlertDialog(
            "Delete 3 files?",
            "This permanently deletes 3 files and cannot be undone.",
            "Delete 3 files"
        );
        Arrange(dialog);
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var t = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == t.Destructive.Base.WithAlpha(36));
        Assert.Contains(ctx.Texts, x => x.Text == "Delete 3 files?");
        Assert.Contains(ctx.Texts, x => x.Text == "This permanently deletes 3 files and cannot be undone.");
        var (cancel, confirm) = Footer(dialog);
        Assert.Equal("Cancel", cancel.Text);
        Assert.Equal("Delete 3 files", confirm.Text);
    }

    [Fact]
    public void ViewFactory_OptionalArgs_FlowThrough()
    {
        var dialog = Darkraise.Win32UI.Builder.View.AlertDialog(
            "Restart the service?",
            "Active connections will drop.",
            "Restart",
            cancelText: "Keep running",
            variant: SemanticVariant.Warning,
            badgeIcon: IconKind.CircleAlert,
            typeToConfirm: "svc-prod",
            contentAlignment: AlertDialog.AlertContentAlignment.Center
        );

        Assert.Equal(SemanticVariant.Warning, dialog.Variant);
        Assert.Equal(IconKind.CircleAlert, dialog.BadgeIcon);
        Assert.Equal("svc-prod", dialog.TypeToConfirm);
        Assert.Equal(AlertDialog.AlertContentAlignment.Center, dialog.ContentAlignment);
        var (cancel, confirm) = Footer(dialog);
        Assert.Equal("Keep running", cancel.Text);
        Assert.Equal("Restart", confirm.Text);
        Assert.Equal(ButtonVariant.Warning, confirm.Variant);
    }

    // ── (i) CardWidth=null ModalDialog sizing regression ──

    [Fact]
    public void PlainModalDialog_CardWidthNull_StillAutoSizesToContentClamp()
    {
        // Mirrors ModalDialogTests.CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm's documented math:
        // Title="" -> card clamps to MinCardW=280.
        var dialog = new ModalDialog { Title = "", BackdropBlur = 0 };
        Assert.Null(dialog.CardWidth);
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);

        var card = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Equal(280, card.W);
    }

    // ── D5 Variant guard (decision 5: "guard to Destructive/Warning ... coerce documented") ──

    [Theory]
    [InlineData(SemanticVariant.Default)]
    [InlineData(SemanticVariant.Accent)]
    [InlineData(SemanticVariant.Success)]
    [InlineData(SemanticVariant.Info)]
    [InlineData(SemanticVariant.Custom)]
    public void Variant_NonAlertValue_CoercesToDestructive(SemanticVariant input)
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            Variant = input,
        };
        Assert.Equal(SemanticVariant.Destructive, dialog.Variant);
    }

    [Fact]
    public void Variant_Warning_IsAccepted()
    {
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Restart",
            Variant = SemanticVariant.Warning,
        };
        Assert.Equal(SemanticVariant.Warning, dialog.Variant);
    }
}
