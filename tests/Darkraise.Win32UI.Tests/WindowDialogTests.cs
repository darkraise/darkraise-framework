using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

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

    private static (int X, int Y) OriginWithin(Control root, Control child)
    {
        int x = 0,
            y = 0;
        for (Control? c = child; c is not null && c != root; c = c.Parent)
        {
            x += c.X;
            y += c.Y;
        }
        return (x, y);
    }

    // Client area the custom-frame WM_NCCALCSIZE handler takes back, re-derived here from the OS metrics
    // the handler itself reads rather than from Window.NonClientLoss — a test that borrowed the production
    // helper would move both sides of every assertion together and stop discriminating.
    private static (int W, int H) FrameShave(uint dpi = 96)
    {
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXFRAME, dpi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CYFRAME, dpi);
        int padding = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXPADDEDBORDER, dpi);
        return ((int)Math.Ceiling(2 * (frameX + padding) * 96.0 / dpi), (int)Math.Ceiling((frameY + padding) * 96.0 / dpi));
    }

    /// <summary>
    /// Arrange the dialog the way <c>Window.FillChildren</c> does on a live window: over the client rect
    /// the frame actually leaves, with the title-bar strip reserved. The <see cref="ScrollViewer"/> this
    /// returns carries the REALIZED viewport — the only honest thing to assert on here. Asserting on
    /// <c>MeasureDialog()</c>'s output instead would only restate the budget, and the budget is the
    /// number the frame shave invalidates.
    /// </summary>
    private static ScrollViewer ArrangeAsShown(WindowDialog d, Size measured)
    {
        var (shaveW, shaveH) = FrameShave();
        int titleH = d.ChromeForTest.TitleBarHeight;
        var scroll = Descendants(d.ContentRoot).OfType<ScrollViewer>().Single();
        d.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, titleH, measured.Width - shaveW, measured.Height - shaveH - titleH));
        return scroll;
    }

    // The message row inside the body ScrollViewer. Measure it only on a FRESH dialog: Icon and Button
    // report their arranged size back out of MeasureOverride, so a re-measure taken after any arrange is
    // not comparable with one taken before.
    private static Control MessageRow(WindowDialog d) =>
        ((ContainerControl)Descendants(d.ContentRoot).OfType<ScrollViewer>().Single()).Children[0];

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

    // Divider CONTROL coverage moved to WindowDialogFooterTests (the band's BorderThickness now carries
    // the hairline) — these pin the same behaviour through the footer band instead.

    [Fact]
    public void FooterDivider_PresentByDefault_WhenFooterExists()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OK,
        };
        Assert.Equal(1f, d.FooterBandForTest?.BorderThickness?.Top);
    }

    [Fact]
    public void FooterDivider_AbsentWhenFlagFalse()
    {
        // Teeth: flipping ShowFooterDivider off with an unchanged footer removes the hairline, not the band.
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OK,
            ShowFooterDivider = false,
        };
        Assert.NotNull(d.FooterBandForTest);
        Assert.True(d.FooterBandForTest!.BorderThickness is null || d.FooterBandForTest.BorderThickness.Value.Top == 0f);
    }

    [Fact]
    public void FooterDivider_AbsentWhenNoFooter_EvenWithFlagTrue()
    {
        // No footer -> no band at all, regardless of the (default-true) flag.
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = null,
            ShowFooterDivider = true,
        };
        Assert.Null(d.FooterBandForTest);
    }

    [Fact]
    public void FooterDivider_PresentWithCustomFooter()
    {
        // "Has footer" is footer-existence, not preset-specific: a custom Footer also gets the hairline.
        var custom = new Button { Text = "Apply" };
        var d = new WindowDialog
        {
            Title = "T",
            Buttons = null,
            Footer = custom,
        };
        Assert.Equal(1f, d.FooterBandForTest?.BorderThickness?.Top);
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

        // Add order is band (footer + hairline), then body host (BuildContent) — DockLayout carves
        // Bottom bands off in that order, so this directly checks the arranged geometry the add order
        // produces. There is no separate divider control anymore: the band owns the hairline as its own
        // top border, so the body host abuts the band with no gap between them.
        var children = d.ContentRoot.Children;
        Assert.Equal(2, children.Count);
        var band = children[0];
        var bodyHost = children[1];

        Assert.Same(d.FooterBandForTest, band);
        Assert.Equal(band.Y, bodyHost.Y + bodyHost.Height); // body host fills up to (and touches) the band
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
        // 720 + ContentPad*2 (16*2) + the frame the custom-frame WM_NCCALCSIZE takes off both sides,
        // so the content is arranged at the 720 it authored rather than 720 minus the frame.
        Assert.Equal(752 + FrameLoss(d), size.Width);
        Assert.True(size.Height >= 560, $"height={size.Height}");
    }

    private static int FrameLoss(WindowDialog d) => Window.NonClientLoss(d.LayoutDpi, d.LayoutUiScale).Width;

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
        Assert.Equal(752 + FrameLoss(d), d.MeasureDialog().Width); // 720 + 16*2 + frame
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
        Assert.Equal(728 + FrameLoss(d), d.MeasureDialog().Width); // 720 + 4*2 + frame
    }

    [Fact]
    public void RevealedContent_GrowsTheMeasure_AndFitToContentIsSafeBeforeShow()
    {
        var message = new Label { Text = "Use a name without these characters.", Visible = false };
        var body = new Panel { Layout = new StackLayout(Orientation.Vertical, 8) };
        body.Add(new Label { Text = "Name" });
        body.Add(new TextBox());
        body.Add(message);
        var d = new WindowDialog
        {
            Title = "Rename",
            Content = body,
            Buttons = DialogButtons.OKCancel,
        };
        var before = d.MeasureDialog().Height;

        message.Visible = true;
        d.FitToContent();

        Assert.True(d.MeasureDialog().Height > before, $"before={before}, after={d.MeasureDialog().Height}");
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
        // Content now sits inside the body host, one level below _root — mark the whole subtree
        // visual so ArrangeOverride cascades into it too (what Window.Show does via PropagateRetainedMode).
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 200));
        var content = d.Content!;
        var host = content.Parent!;
        // X/Y are parent-relative (PerformLayout arranges each container's own children against its own
        // local (0,0)), so the 16px inset from _root's top is now split across two frames: _root's own
        // padding positions the body host, and the host's own padding positions Content within it. Sum
        // both to recover the inset from the dialog's own top-left, matching the pre-band contract.
        Assert.True(host.X + content.X >= 16, $"content.X={content.X}, host.X={host.X}");
        Assert.True(host.Y + content.Y >= 16, $"content.Y={content.Y}, host.Y={host.Y}");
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

        var scroll = ArrangeAsShown(d, size);

        // The realized viewport is the WHOLE cap, not the cap minus the frame shave: grow-to-fit-then-scroll
        // is unchanged, it simply gets the room it budgeted for. Past the cap the body still scrolls.
        Assert.Equal(480, scroll.Height); // MaxBodyHeight
        Assert.True(scroll.MaxScrollY > 0, $"capped body must overflow and scroll; MaxScrollY={scroll.MaxScrollY}");
    }

    // ── Work-area clamp ──
    // The measured height is also the MINIMUM pinned under Resizable, so a dialog that measures
    // taller than the monitor can show would pin a minimum the user can never resize back down to.
    // The clamp is exercised through its pure step so the assertions do not depend on the monitor
    // the suite happens to run on.

    [Fact]
    public void WorkAreaClamp_LeavesADialogThatAlreadyFits()
    {
        Assert.Equal(400, WindowDialog.ClampToWorkArea(400, workAreaHeightPhysical: 1040, uiScale: 1f));
    }

    [Fact]
    public void WorkAreaClamp_CapsADialogTallerThanTheMonitor()
    {
        Assert.Equal(1040, WindowDialog.ClampToWorkArea(4200, workAreaHeightPhysical: 1040, uiScale: 1f));
    }

    [Fact]
    public void WorkAreaClamp_ConvertsTheWorkAreaToLogicalPixels()
    {
        // 1440 physical at 150% is 960 logical — clamping in physical units would let the dialog
        // measure half again as tall as the screen can show.
        Assert.Equal(960, WindowDialog.ClampToWorkArea(4200, workAreaHeightPhysical: 1440, uiScale: 1.5f));
    }

    [Fact]
    public void WorkAreaClamp_DividesByTheUiScale()
    {
        // 1440 physical at 150% monitor and 1.2 zoom is 800 logical.
        Assert.Equal(800, WindowDialog.ClampToWorkArea(4200, workAreaHeightPhysical: 1440, uiScale: 1.8f));
    }

    [Fact]
    public void WorkAreaClamp_NeverGoesBelowTheDialogMinimum()
    {
        Assert.Equal(140, WindowDialog.ClampToWorkArea(400, workAreaHeightPhysical: 60, uiScale: 1f));
    }

    [Fact]
    public void WorkAreaClamp_IgnoresAnUnusableWorkArea()
    {
        Assert.Equal(4200, WindowDialog.ClampToWorkArea(4200, workAreaHeightPhysical: 0, uiScale: 1f));
    }

    // ── Custom content that hugs its own height ──
    // The preset MaxBodyHeight cap covers the built-in message body only; custom Content is measured
    // by the generic child.Measure path, where a plain ScrollViewer reports the whole 4096 measure
    // budget and grows the dialog to the work-area clamp. ScrollViewer.HugContent is the opt-in that
    // makes such a body content-driven.
    // A screen tall enough that MeasureDialog's work-area clamp never engages. Without it these tests
    // read the real monitor, and a 1024x768 CI runner clamps the tall case below the 620 body cap.
    private static readonly Size UnclampedWorkArea = new(8000, 8000);

    private static (WindowDialog Dialog, ScrollViewer Scroll) HuggingBodyDialog(int childHeight, int footerHeight = 40)
    {
        var scroll = new ScrollViewer { HugContent = true, MaxHeight = 620 };
        scroll.Add(new Panel { Height = childHeight });

        var footer = new Panel { Height = footerHeight };
        var body = new Panel();
        var dock = new DockLayout();
        dock.SetDockPosition(footer, DockPosition.Bottom);
        body.Add(footer);
        dock.SetDockPosition(scroll, DockPosition.Fill);
        body.Add(scroll);
        body.Layout = dock;

        return (
            new WindowDialog
            {
                Title = "Editor",
                Content = body,
                Buttons = null,
                WorkAreaForTest = UnclampedWorkArea,
            },
            scroll
        );
    }

    [Fact]
    public void HuggingCustomBody_SizesDialogToContent_NotToTheMeasureBudget()
    {
        var (d, _) = HuggingBodyDialog(childHeight: 300);
        var shortH = d.MeasureDialog().Height;

        // Without hug this body reports the whole 4096 budget and the dialog grows until the OS
        // work-area clamp catches it.
        Assert.True(shortH < 600, $"dialog should fit its content; height={shortH}");

        // The docked footer is real estate the body needs ON TOP OF the scroller, not beside it:
        // a taller footer must move the dialog by exactly its own extra height.
        var (taller, _) = HuggingBodyDialog(childHeight: 300, footerHeight: 90);
        Assert.Equal(shortH + 50, taller.MeasureDialog().Height);
    }

    [Fact]
    public void HuggingCustomBody_ShortContent_FillsWithoutScrolling()
    {
        var (d, scroll) = HuggingBodyDialog(childHeight: 300);
        var size = d.MeasureDialog();

        ArrangeAsShown(d, size);

        Assert.Equal(300, scroll.Height);
        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Fact]
    public void HuggingCustomBody_TallContent_CapsAtMaxHeightAndScrolls()
    {
        var (d, scroll) = HuggingBodyDialog(childHeight: 3000);
        var size = d.MeasureDialog();

        Assert.True(size.Height < 900, $"capped body should keep the dialog small; height={size.Height}");

        ArrangeAsShown(d, size);

        Assert.Equal(620, scroll.Height); // MaxHeight, via Control.Measure's clamp
        Assert.True(scroll.MaxScrollY > 0, $"capped body must scroll; MaxScrollY={scroll.MaxScrollY}");
    }

    [Fact]
    public void HuggingCustomBody_TallContent_OnAShortScreen_ShrinksBelowMaxHeightAndScrolls()
    {
        var (d, scroll) = HuggingBodyDialog(childHeight: 3000);
        d.WorkAreaForTest = new Size(1024, 600);
        var size = d.MeasureDialog();

        Assert.Equal(WindowDialog.ClampToWorkArea(int.MaxValue, 600, d.LayoutUiScale), size.Height);

        ArrangeAsShown(d, size);

        Assert.True(scroll.Height < 620, $"the screen, not MaxHeight, should bound the body; height={scroll.Height}");
        Assert.True(scroll.MaxScrollY > 0, $"clamped body must scroll; MaxScrollY={scroll.MaxScrollY}");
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

        // Arranged over the REALIZED client rect. This test used to arrange at the raw measured size, which
        // hands the body the room MeasureDialog budgeted instead of the room the frame leaves it — so it
        // passed while a one-line dialog clipped and grew a scrollbar on screen.
        var scroll = ArrangeAsShown(d, d.MeasureDialog());

        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Fact]
    public void ShortMessage_WithSemanticIcon_BodyDoesNotScroll()
    {
        // The 28px semantic glyph is taller than a single text line, so this case starts with even less
        // slack under the MinDialogHeight floor than the plain one above and overflows further.
        var d = new WindowDialog
        {
            Title = "Info",
            Message = "Just so you know.",
            Variant = SemanticVariant.Info,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        var scroll = ArrangeAsShown(d, d.MeasureDialog());

        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Fact]
    public void SemanticMessage_SitsSpacingMdRightOfItsGlyph_AndTwoPixelsDown()
    {
        var d = new WindowDialog
        {
            Title = "Info",
            Message = "Just so you know.",
            Variant = SemanticVariant.Info,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };
        ArrangeAsShown(d, d.MeasureDialog());

        var glyph = Descendants(d.ContentRoot).OfType<Icon>().Single(i => i.IconSize == 28);
        var message = Descendants(d.ContentRoot).OfType<Label>().Single(l => l.Text == "Just so you know.");
        var (glyphX, glyphY) = OriginWithin(d.ContentRoot, glyph);
        var (messageX, messageY) = OriginWithin(d.ContentRoot, message);

        Assert.Equal(ThemeManager.Current.SpacingMd, messageX - (glyphX + glyph.Width));
        Assert.Equal(2, messageY - glyphY);
    }

    // ── The body's measure column: the two ways of getting it wrong, pinned separately ──
    //
    // The column the body really wraps into is (outer width − frame shave − content padding). Measuring
    // wider under-counts the lines and the dialog clips; measuring narrower over-counts them and the dialog
    // opens taller than its own content, which is the user's complaint inverted. Neither shows up in the
    // one-line case, so each direction gets a message chosen to be sensitive to it and a self-check that
    // fails loudly if font metrics ever stop making it sensitive.

    // The demo's own "Release notes" body (WindowDialogDemos.cs:172-174): gains a line between the
    // pre-shave column and the real client column.
    private const string WrapSensitiveMessage =
        "This release reworks the dialog body so a long message wraps across as many lines as it "
        + "needs instead of clipping to a single line. The window grows to fit the wrapped text, "
        + "up to a sensible maximum, keeping the reading width comfortable at the medium preset.";

    // Gains a line between the real client column and the scrollbar-reserved column, while staying under
    // MaxBodyHeight at both — so a dialog measured at the reserved column would reserve room for a
    // scrollbar it never shows.
    private static readonly string ReserveSensitiveMessage = string.Concat(
        Enumerable.Repeat(
            "Permission is hereby granted, free of charge, to any person obtaining a copy of this software "
                + "and associated documentation files, to deal in the software without restriction. ",
            7
        )
    );

    private static WindowDialog WrapDialog(string message, SemanticVariant variant) =>
        new()
        {
            Title = "Notice",
            Message = message,
            Variant = variant,
            Size = DialogSize.Medium,
            Buttons = DialogButtons.OK,
        };

    [Fact]
    public void WrappingBody_MeasuredAtClientColumn_NotThePreShaveColumn()
    {
        var (shaveW, _) = FrameShave();
        int padH = new WindowDialog().ContentPadding.Horizontal;
        int preShaveColumn = 480 - padH;
        int clientColumn = preShaveColumn - shaveW;

        // One fresh, never-arranged instance per column — Measure is not comparable across an arrange.
        int atPreShave = MessageRow(WrapDialog(WrapSensitiveMessage, SemanticVariant.Info))
            .Measure(new Size(preShaveColumn, 4096))
            .Height;
        int atClient = MessageRow(WrapDialog(WrapSensitiveMessage, SemanticVariant.Info))
            .Measure(new Size(clientColumn, 4096))
            .Height;
        Assert.True(atClient > atPreShave, $"message no longer gains a line at the client column ({atPreShave} vs {atClient})");

        var d = WrapDialog(WrapSensitiveMessage, SemanticVariant.Info);
        var scroll = ArrangeAsShown(d, d.MeasureDialog());

        Assert.Equal(atClient, scroll.Height);
        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Fact]
    public void WrappingBody_MeasuredAtClientColumn_NotTheScrollbarReservedColumn()
    {
        var (shaveW, _) = FrameShave();
        int padH = new WindowDialog().ContentPadding.Horizontal;
        int clientColumn = 480 - shaveW - padH;
        int reservedColumn = clientColumn - ScrollbarPainter.StripWidth;

        int atClient = MessageRow(WrapDialog(ReserveSensitiveMessage, SemanticVariant.Default))
            .Measure(new Size(clientColumn, 4096))
            .Height;
        int atReserved = MessageRow(WrapDialog(ReserveSensitiveMessage, SemanticVariant.Default))
            .Measure(new Size(reservedColumn, 4096))
            .Height;
        Assert.True(atReserved > atClient, $"message no longer gains a line at the reserved column ({atClient} vs {atReserved})");
        Assert.True(atReserved <= 480, $"this pin needs a body under MaxBodyHeight at both columns; atReserved={atReserved}");

        var d = WrapDialog(ReserveSensitiveMessage, SemanticVariant.Default);
        var scroll = ArrangeAsShown(d, d.MeasureDialog());

        // Exactly its content, with no spare strip: the body never overflows, so no scrollbar is reserved
        // and the dialog is not grown for one.
        Assert.Equal(atClient, scroll.Height);
        Assert.Equal(scroll.ContentHeight, scroll.Height);
        Assert.Equal(0, scroll.MaxScrollY);
    }

    [Theory]
    [InlineData(96u)]
    [InlineData(120u)]
    [InlineData(144u)]
    [InlineData(192u)]
    public void NonClientLoss_CoversTheFrameShave_AtEveryScale(uint dpi)
    {
        // The handler shaves PHYSICAL pixels while Show() scales the compensation up through ToPhysical, so
        // the logical figure has to round UP: truncating loses a fraction of a pixel at 125%/150% and the
        // clip comes back. Derived from the OS metrics independently of the helper under test.
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXFRAME, dpi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CYFRAME, dpi);
        int padding = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXPADDEDBORDER, dpi);
        double scale = dpi / 96.0;

        var loss = Window.NonClientLoss(dpi, dpi / 96f);

        // Covers the shave, and overshoots it by strictly less than one logical pixel.
        Assert.InRange(loss.Width * scale, 2 * (frameX + padding), 2 * (frameX + padding) + scale - 0.001);
        Assert.InRange(loss.Height * scale, frameY + padding, frameY + padding + scale - 0.001);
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
