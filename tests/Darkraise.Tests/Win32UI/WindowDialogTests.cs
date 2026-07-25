using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class WindowDialogTests
{
    public WindowDialogTests() => ThemeManager.Initialize();

    private static List<Button> FooterButtons(WindowDialog d) => Descendants(d.ContentRoot).OfType<Button>().ToList();

    private static IEnumerable<Control> Descendants(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    // ── Footer composition ──

    [Fact]
    public void OkCancelPreset_BuildsCancelThenOk()
    {
        var d = new WindowDialog { Title = "Confirm", Buttons = DialogButtons.OKCancel };
        Assert.Equal(new[] { "Cancel", "OK" }, FooterButtons(d).Select(b => b.Text).ToArray());
    }

    [Fact]
    public void YesNoCancelPreset_BuildsThreeButtonsInOrder()
    {
        var d = new WindowDialog { Title = "Save?", Buttons = DialogButtons.YesNoCancel };
        Assert.Equal(new[] { "Cancel", "No", "Yes" }, FooterButtons(d).Select(b => b.Text).ToArray());
    }

    [Fact]
    public void OkPreset_BuildsSingleOkButton()
    {
        var d = new WindowDialog { Title = "Done", Buttons = DialogButtons.OK };
        Assert.Single(FooterButtons(d), b => b.Text == "OK");
    }

    [Fact]
    public void NullButtons_BuildsNoPresetFooter()
    {
        var d = new WindowDialog { Title = "Custom", Buttons = null };
        Assert.Empty(FooterButtons(d));
    }

    [Fact]
    public void CustomFooter_OverridesPreset()
    {
        var custom = new Button { Text = "Apply" };
        var d = new WindowDialog
        {
            Title = "Custom",
            Buttons = DialogButtons.OK,
            Footer = custom,
        };
        Assert.Single(FooterButtons(d), b => b.Text == "Apply");
    }

    // ── Body/footer divider ──

    [Fact]
    public void FooterDivider_PresentByDefault_WhenFooterExists()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OK,
        };
        Assert.Single(Descendants(d.ContentRoot).OfType<Divider>());
    }

    [Fact]
    public void FooterDivider_AbsentWhenFlagFalse()
    {
        // Teeth: flipping ShowFooterDivider off with an unchanged footer removes the divider.
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OK,
            ShowFooterDivider = false,
        };
        Assert.Empty(Descendants(d.ContentRoot).OfType<Divider>());
    }

    [Fact]
    public void FooterDivider_AbsentWhenNoFooter_EvenWithFlagTrue()
    {
        // No footer -> no divider, regardless of the (default-true) flag.
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = null,
            ShowFooterDivider = true,
        };
        Assert.Empty(Descendants(d.ContentRoot).OfType<Divider>());
    }

    [Fact]
    public void FooterDivider_PresentWithCustomFooter()
    {
        // "Has footer" is footer-existence, not preset-specific: a custom Footer also gets the divider.
        var custom = new Button { Text = "Apply" };
        var d = new WindowDialog
        {
            Title = "T",
            Buttons = null,
            Footer = custom,
        };
        Assert.Single(Descendants(d.ContentRoot).OfType<Divider>());
    }

    [Fact]
    public void FooterDivider_SitsDirectlyAboveFooter_AndBodyFillsUpToIt()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OK,
        };
        d.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 300));

        // Add order is footer, divider, body (BuildContent) — DockLayout carves Bottom bands off in
        // that order, so this directly checks the arranged geometry the add order produces.
        var children = d.ContentRoot.Children;
        Assert.Equal(3, children.Count);
        var footer = children[0];
        var divider = Assert.IsType<Divider>(children[1]);
        var body = children[2];

        Assert.Equal(1, divider.Height);
        Assert.Equal(footer.Y, divider.Y + divider.Height); // divider sits directly above the footer
        Assert.Equal(divider.Y, body.Y + body.Height); // body fills up to (and touches) the divider
    }

    // ── Size presets ──

    [Theory]
    [InlineData(DialogSize.Small, 360)]
    [InlineData(DialogSize.Medium, 480)]
    [InlineData(DialogSize.Large, 640)]
    public void SizePreset_MapsToFixedWidth(DialogSize size, int expectedWidth)
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hello",
            Size = size,
            Buttons = DialogButtons.OK,
        };
        Assert.Equal(expectedWidth, d.MeasureDialog().Width);
    }

    [Fact]
    public void AutoSize_ClampsWidthIntoRange()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Size = DialogSize.Auto,
            Buttons = DialogButtons.OK,
        };
        Assert.InRange(d.MeasureDialog().Width, 360, 640);
    }

    [Fact]
    public void AutoSize_WithExplicitlySizedContent_UsesContentSizeNotPresetClamp()
    {
        // A wide custom Content (e.g. a file dialog view) must not be throttled to the 640 cap.
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
        };
        var size = d.MeasureDialog();
        Assert.Equal(752, size.Width); // 720 + ContentPad*2 (16*2)
        Assert.True(size.Height >= 560, $"height={size.Height}");
    }

    [Fact]
    public void ContentPadding_DefaultsTo16_PreservingMeasuredWidth()
    {
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
        };
        Assert.Equal(new Padding(16), d.ContentPadding);
        Assert.Equal(752, d.MeasureDialog().Width); // 720 + 16*2
    }

    [Fact]
    public void ContentPadding_Custom_TightensMeasuredWidth()
    {
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
            ContentPadding = new Padding(4),
        };
        Assert.Equal(728, d.MeasureDialog().Width); // 720 + 4*2
    }

    [Fact]
    public void MeasuredHeight_IsAtLeastMinimum()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Size = DialogSize.Medium,
        };
        Assert.True(d.MeasureDialog().Height >= 140);
    }

    // ── Body layout ──

    [Fact]
    public void Body_ContentArrangesInsideContentRoot()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Content = new Panel { Width = 100, Height = 40 },
            Buttons = null,
        };
        d.ContentRoot.IsVisualNode = true;
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 200));
        var content = d.Content!;
        Assert.True(content.X >= 16, $"content.X={content.X}");
        Assert.True(content.Y >= 16, $"content.Y={content.Y}");
    }

    [Fact]
    public void FooterButtons_AreRightAligned()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OKCancel,
        };
        d.ContentRoot.IsVisualNode = true;
        // Mark the whole subtree visual so each level's ArrangeOverride cascades into its
        // own PerformLayout (what Window.Show does in the real app via PropagateRetainedMode).
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 300));

        var buttons = FooterButtons(d);
        int minX = buttons.Min(b => b.X);
        // Right-justified: the buttons are pushed into the right half (leftmost X would be
        // ~0/24 if they were left-aligned in this 480-wide dialog).
        Assert.True(minX > 200, $"footer buttons should be right-aligned; leftmost X={minX}");
    }

    // ── Body wrap + max-height scroll ──

    // Long enough that, wrapped at the medium body width, it spans many more lines than the single
    // (clipped) line the old horizontal-StackLayout body reserved.
    private const string LongMessage =
        "This is a deliberately long dialog message that must wrap across several lines within the dialog body "
        + "instead of clipping to a single truncated line. It states the problem first and then the next step the "
        + "user should take, spanning far more text than fits on one line so the wrapped height is unmistakable. "
        + "Reading it should never require a horizontal scroll or reveal text cut off at the right edge of the window.";

    private static readonly string VeryLongMessage = string.Concat(Enumerable.Repeat(LongMessage + " ", 12));

    [Fact]
    public void LongMessage_WrapsTallerThanSingleLine()
    {
        var shortDlg = new WindowDialog
        {
            Title = "Notice",
            Message = "One short line.",
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        var longDlg = new WindowDialog
        {
            Title = "Notice",
            Message = LongMessage,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };

        int shortH = shortDlg.MeasureDialog().Height;
        int longH = longDlg.MeasureDialog().Height;

        // The old body offered the wrapping Label int.MaxValue width, so BOTH measured a single line and
        // reported the same height. A wrapping body makes the long dialog taller.
        Assert.True(longH > shortH, $"wrapped long body ({longH}) must exceed the short body ({shortH})");

        // And the dialog must accommodate at least the wrapped text's own height (measured at a lower
        // bound on the body content width: medium width - padding - icon column).
        var reference = new Label
        {
            Text = LongMessage,
            Wrap = true,
            Width = 480 - 32 - 28,
        };
        int wrapped = reference.Measure(new Size(480 - 32 - 28, 4096)).Height;
        Assert.True(longH >= wrapped, $"dialog height {longH} must accommodate wrapped text {wrapped}");
    }

    [Fact]
    public void VeryLongMessage_CapsBodyHeight_AndScrolls()
    {
        var d = new WindowDialog
        {
            Title = "Report",
            Message = VeryLongMessage,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        var size = d.MeasureDialog();

        // Without the cap this body would be thousands of px tall; MaxBodyHeight keeps the whole dialog
        // comfortably inside a normal work area.
        Assert.True(size.Height < 900, $"body height should be capped; dialog height={size.Height}");

        var scroll = Descendants(d.ContentRoot).OfType<ScrollViewer>().Single();
        d.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        Assert.True(scroll.MaxScrollY > 0, $"capped body must overflow and scroll; MaxScrollY={scroll.MaxScrollY}");
    }

    [Fact]
    public void ShortMessage_BodyDoesNotScroll()
    {
        var d = new WindowDialog
        {
            Title = "Note",
            Message = "All good.",
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        var size = d.MeasureDialog();

        var scroll = Descendants(d.ContentRoot).OfType<ScrollViewer>().Single();
        d.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Fact]
    public void LongMessage_KeepsFixedPresetWidth()
    {
        // The height/wrap behaviour must not disturb the load-bearing width contract.
        var d = new WindowDialog
        {
            Title = "Notice",
            Message = VeryLongMessage,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        Assert.Equal(480, d.MeasureDialog().Width);
    }

    // ── Variant → chrome ──

    // MS-9 (2026-07-10 review): the Variant setter used to auto-enable TintedCaption for every
    // non-Default variant. modals.md reserves TintedCaption for "errors that must be unmissable" —
    // it is now an explicit opt-in only.
    [Fact]
    public void SettingVariant_DoesNotAutoEnableTintedCaption()
    {
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        Assert.False(d.TintedCaption);
    }

    [Fact]
    public void UntintedVariant_LeavesCaptionOverridesNull()
    {
        // Same setup as the superseded auto-tint pin, minus the (now-removed) auto opt-in:
        // Variant alone, with no explicit TintedCaption, must leave the caption untouched.
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
        Assert.Null(d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void TintedDestructive_CaptionIsSubtleCompositeOverSurface2_TextStaysForeground()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        // §3.4 subtle recipe (Task 3.3's Color.Lerp pre-composite form): variant base @14% (α36)
        // source-over Surface2 — never the solid `a.Base` a "SOLID semantic fill" review flagged.
        var expected = Color.Lerp(t.Surface2, t.Destructive.Base, 36 / 255f);
        Assert.Equal(expected, d.ChromeForTest.CaptionBackground);
        Assert.Equal(t.Foreground, d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void DefaultVariant_LeavesCaptionOverridesNull()
    {
        var d = new WindowDialog { Title = "Plain", Variant = SemanticVariant.Default };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
        Assert.Null(d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void TintedCaption_SystemButtonWashes_ResolveToOnColorOverlayTokens()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.OnColorHoverOverlay, d.ChromeForTest.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(t.OnColorPressedOverlay, d.ChromeForTest.ResolveSystemButtonPressedBackground(t));
    }

    [Fact]
    public void UntintedCaption_SystemButtonWashes_FallBackToOnColorOverlayTokens()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = false,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Null(d.ChromeForTest.SystemButtonHoverBackground);
        Assert.Null(d.ChromeForTest.SystemButtonPressedBackground);
        Assert.Equal(t.OnColorHoverOverlay, d.ChromeForTest.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(t.OnColorPressedOverlay, d.ChromeForTest.ResolveSystemButtonPressedBackground(t));
    }

    [Fact]
    public void NeutralCaption_WhenTintedCaptionFalse()
    {
        var d = new WindowDialog
        {
            Title = "Info",
            Variant = SemanticVariant.Info,
            TintedCaption = false,
        };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
    }

    [Fact]
    public void TintedDestructive_BorderMatchesAccentBorderForToken()
    {
        // MS-10 territory (deferred, P2 → Phase 8): the border tint is left exactly as it was —
        // identical for the tinted and untinted caption branches (see the Untinted twin below).
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.AccentBorderFor(t.Destructive), d.ChromeForTest.BorderColor);
    }

    [Fact]
    public void UntintedDestructive_BorderMatchesAccentBorderForToken()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = false,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.AccentBorderFor(t.Destructive), d.ChromeForTest.BorderColor);
    }

    [Fact]
    public void DefaultVariant_BorderFallsBackToNull()
    {
        var d = new WindowDialog { Title = "Plain", Variant = SemanticVariant.Default };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.BorderColor);
    }

    // WindowDialog.cs:358-359 collapsed the title-bar icon tint to `accent?.Base ?? t.ForegroundMuted`
    // regardless of TintedCaption — pinning both branches so a future edit is deliberate.
    [Fact]
    public void DestructiveVariant_TitleBarIconTintsWithVariantBase()
    {
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        var icon = Assert.IsType<Icon>(d.TitleBar!.Icon);
        Assert.Equal(t.Destructive.Base, icon.ColorOverride);
    }

    [Fact]
    public void DefaultVariant_TitleBarIconTintsWithForegroundMuted()
    {
        // IconForVariant(Default) is null, so TitleIcon must be set explicitly for the title bar
        // to carry an icon at all — otherwise there is nothing to pin the tint on.
        var d = new WindowDialog
        {
            Title = "Info",
            Variant = SemanticVariant.Default,
            TitleIcon = IconKind.Info,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        var icon = Assert.IsType<Icon>(d.TitleBar!.Icon);
        Assert.Equal(t.ForegroundMuted, icon.ColorOverride);
    }

    // ── Result delivery / idempotency ──

    [Fact]
    public void Close_NeverShown_SetsResultAndFiresClosedOnce()
    {
        var d = new WindowDialog { Title = "T", Buttons = DialogButtons.OKCancel };
        int fired = 0;
        DialogResult got = DialogResult.None;
        d.Closed += r =>
        {
            fired++;
            got = r;
        };

        d.Close(DialogResult.OK);
        d.Close(DialogResult.Cancel); // second call is a no-op

        Assert.Equal(1, fired);
        Assert.Equal(DialogResult.OK, got);
        Assert.Equal(DialogResult.OK, d.Result);
    }

    [Fact]
    public void PresetButtonCommand_ClosesWithMappedResult()
    {
        var d = new WindowDialog { Title = "T", Buttons = DialogButtons.YesNo };
        DialogResult got = DialogResult.None;
        d.Closed += r => got = r;

        FooterButtons(d).First(b => b.Text == "Yes").Command!.Execute(null);

        Assert.Equal(DialogResult.Yes, got);
    }

    // ── Title-bar config ──

    [Fact]
    public void Default_HasCloseOnlyTitleBar()
    {
        var d = new WindowDialog { Title = "T" };
        Assert.True(d.TitleBar!.ShowClose);
        Assert.False(d.TitleBar!.ShowMinimize);
        Assert.False(d.TitleBar!.ShowMaximize);
    }

    [Fact]
    public void NonDismissible_HidesCloseButton()
    {
        var d = new WindowDialog { Title = "T", Dismissible = false };
        Assert.False(d.TitleBar!.ShowClose);
    }

    // ── Blocked-owner attention flash: pulse state machine (headless / HWND-free) ──
    //
    // SPLIT: these cover ONLY the FrameScheduler-driven pulse scalar — that FlashAttention starts it,
    // it rises, and it settles to rest while dropping its continuous registration (no idle tick). The
    // native FlashWindowEx call, the WM_NCACTIVATE caption routing, and the disabled-owner-click hook
    // are all HWND-dependent and are verified manually in the Win32UIDemo (see the report).

    // A shown Window owns itself (Window.Show sets OwnerWindow = this) and drives its own scheduler, so
    // the dialog can register the pulse on that scheduler without a real HWND.
    private static WindowDialog WirePulseDialog()
    {
        var d = new WindowDialog { Title = "T", Message = "Hi" };
        d.OwnerWindow = d;
        d.SetFrameSchedulerForTest(new FrameScheduler(d));
        return d;
    }

    [Fact]
    public void FlashAttention_StartsPulse_AndRegistersExactlyOneContinuousTick()
    {
        using var _ = new MotionSettingsScope(true);
        var d = WirePulseDialog();
        var scheduler = d.FrameScheduler!;

        Assert.Equal(0f, d.AttentionPulse);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);

        d.FlashAttention();
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);

        // A partial tick lifts the scalar off rest (it is on a rising bounce crest early in the run).
        ((IFrameTickable)d).OnFrameTick(40f);
        Assert.True(d.AttentionPulse > 0f, $"pulse should rise off rest; value={d.AttentionPulse}");
    }

    [Fact]
    public void Pulse_SettlesToRest_AndStopsTicking_AfterDuration()
    {
        using var _ = new MotionSettingsScope(true);
        var d = WirePulseDialog();
        var scheduler = d.FrameScheduler!;
        d.FlashAttention();
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);

        // Drive well past the whole run in one tick — it settles to rest and unregisters (§11).
        ((IFrameTickable)d).OnFrameTick(100_000f);
        Assert.Equal(0f, d.AttentionPulse);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);

        // A further idle tick neither re-registers nor moves the scalar off rest.
        ((IFrameTickable)d).OnFrameTick(16f);
        Assert.Equal(0f, d.AttentionPulse);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }

    [Fact]
    public void Pulse_RestartsCleanly_OnRepeatFlash()
    {
        using var _ = new MotionSettingsScope(true);
        var d = WirePulseDialog();
        var scheduler = d.FrameScheduler!;

        d.FlashAttention();
        ((IFrameTickable)d).OnFrameTick(100_000f); // settle
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);

        d.FlashAttention(); // restart from rest
        Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);
        ((IFrameTickable)d).OnFrameTick(40f);
        Assert.True(d.AttentionPulse > 0f, $"restarted pulse should rise; value={d.AttentionPulse}");
    }

    [Fact]
    public void FlashAttention_UnderReducedMotion_SkipsInWindowPulse()
    {
        // Reduced motion collapses the §7 duration to 0, so the in-window pulse is skipped entirely
        // (no registration, scalar stays at rest). The OS FlashWindowEx cue is HWND-only → manual.
        using var _ = new MotionSettingsScope(false);
        var d = WirePulseDialog();
        var scheduler = d.FrameScheduler!;

        d.FlashAttention();
        Assert.Equal(0f, d.AttentionPulse);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }
}
