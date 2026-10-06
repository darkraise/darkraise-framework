using System.ComponentModel;
using System.Reflection;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class ColorPanelViewTests
{
    public ColorPanelViewTests() => ThemeInitializer.Initialize();

    [Fact]
    public void AttachingBuildsTheWholePanel()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();

        using var attachment = ColorPanelView.Attach(host, model);

        Assert.NotEmpty(host.Children);
    }

    [Fact]
    public void TheHexFieldFollowsTheModel()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        model.Foreground.SetFromRgb(255, 0, 0, 255);

        Assert.Equal(model.Foreground.Hex, ColorPanelView.HexTextForTest(host));
    }

    [Fact]
    public void TypingAHexUpdatesTheModel()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        ColorPanelView.SetHexForTest(attachment, "#00FF00");

        Assert.Equal(0, model.Foreground.Rgba.R);
        Assert.Equal(255, model.Foreground.Rgba.G);
    }

    [Fact]
    public void AnUnparseableHexLeavesTheModelAlone()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);
        var before = model.Foreground.Rgba;

        ColorPanelView.SetHexForTest(attachment, "not a colour");

        Assert.Equal(before, model.Foreground.Rgba);
        // The brief asks specifically for the field to be RESTORED from the model, not cleared —
        // asserting only the model above would still pass if CommitHex left "not a colour" on
        // screen, or blanked the field, instead of writing Active.Hex back into it.
        Assert.Equal(model.Foreground.Hex, ColorPanelView.HexTextForTest(host));
    }

    [Fact]
    public void TheWellsAreSeededWithTheModelsColoursOnFirstAttach()
    {
        // SwatchColor is otherwise only written by _onForegroundChanged/_onBackgroundChanged, which
        // fire on a LATER model change. Without an explicit seed in RebindActive, the background
        // well paints default(Color) — transparent black — instead of the model's actual starting
        // white, on the very first paint; it only "looks fine" after any edit self-heals it.
        var host = new Panel();
        var model = new ColorPanelViewModel();

        using var attachment = ColorPanelView.Attach(host, model);

        var fgSwatch = Assert.IsType<ColorSwatchButton>(
            ColorPanelView.ControlForTest(host, "foregroundWell")
        );
        var bgSwatch = Assert.IsType<ColorSwatchButton>(
            ColorPanelView.ControlForTest(host, "backgroundWell")
        );
        Assert.Equal(model.Foreground.ToColor(), fgSwatch.SwatchColor);
        Assert.Equal(model.Background.ToColor(), bgSwatch.SwatchColor);
    }

    [Fact]
    public void ClickingTheSwapExchangesTheWells()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        model.Foreground.SetFromRgb(1, 2, 3, 255);
        model.Background.SetFromRgb(4, 5, 6, 255);
        using var attachment = ColorPanelView.Attach(host, model);

        ColorPanelView.SwapForTest(host);

        Assert.Equal(4, model.Foreground.Rgba.R);
        Assert.Equal(1, model.Background.Rgba.R);
    }

    [Fact]
    public void ClickingTheBackgroundWellMakesItActive()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        RaiseClick(ColorPanelView.ControlForTest(host, "backgroundWell")!);

        Assert.Equal(ColorWell.Background, model.ActiveWell);
    }

    [Fact]
    public void ClickingARecentSwatchAppliesItToTheActiveWell()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);
        model.ApplySample(new ColorRgba(10, 20, 30, 255));
        model.CommitRecent();
        // Moves away from the recent colour first — ApplySample above already leaves the model at
        // (10,20,30), so without this the assertion below would pass even if the click did nothing.
        model.ApplySample(new ColorRgba(99, 99, 99, 255));

        RaiseClick(ColorPanelView.ControlForTest(host, "recent0")!);

        Assert.Equal(new ColorRgba(10, 20, 30, 255), model.Foreground.Rgba);
    }

    [Fact]
    public void TheAlphaSliderMovesTheActiveWellsAlpha()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        ColorPanelView.SetAlphaForTest(host, 128);

        Assert.Equal(128, model.Active.A);
    }

    [Fact]
    public void DisposingReleasesEverySubscription()
    {
        var host = new Panel();
        var model = new ColorPanelViewModel();
        var attachment = ColorPanelView.Attach(host, model);

        attachment.Dispose();
        model.Foreground.SetFromRgb(9, 9, 9, 255);

        // No exception, and the detached view no longer tracks the model.
        Assert.NotEqual("#090909", ColorPanelView.HexTextForTest(host));
    }

    [Fact]
    public void DisposingUnsubscribesFromTheActiveColorStateItself()
    {
        // The test above proves the attachment's own tree comes down, but Attach also subscribes
        // directly to model.Foreground (the initially-active well) for the numeric fields' refresh —
        // and hands the SAME ColorState to the square/strip's own State property, which subscribes
        // again. host.Children is already empty by the time Dispose returns regardless of whether
        // either of those additional subscriptions was released, so the test above cannot catch a
        // leaked one; this counts live subscribers on the model's own event instead, the only way to
        // see a handler nobody else is holding a reference to anymore.
        //
        // The baseline is taken BEFORE Attach, not asserted as zero: ColorPanelViewModel itself keeps
        // one permanent subscriber on each well (it forwards direct edits into ColorsChanged, and
        // needs to for the model's whole lifetime, view attached or not) — Attach's own two
        // subscriptions are what this test isolates by comparing against that baseline instead.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        var baseline = SubscriberCount(model.Foreground);
        var attachment = ColorPanelView.Attach(host, model);
        Assert.True(SubscriberCount(model.Foreground) > baseline);

        attachment.Dispose();

        Assert.Equal(baseline, SubscriberCount(model.Foreground));
    }

    private static int SubscriberCount(ColorState state)
    {
        var field = typeof(ObservableObject).GetField(
            nameof(ObservableObject.PropertyChanged),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var handler = (PropertyChangedEventHandler?)field!.GetValue(state);
        return handler?.GetInvocationList().Length ?? 0;
    }

    /// <summary>
    /// Invokes a control's <see cref="Control.Click"/> the way a real mouse click eventually would
    /// (through <c>OnClick</c>), without one — that path is <c>protected internal</c> on a
    /// <see langword="sealed"/> control this test project cannot subclass, so this reaches the
    /// event's own backing field instead, the same reflection trick <see cref="SubscriberCount"/>
    /// already uses to count it.
    /// </summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(
            nameof(Control.Click),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    // ── Refresh cost and inbound scaling ─────────────────────────────────

    [Fact]
    public void OneModelEditRunsExactlyOneRefreshNotSeven()
    {
        // ColorState.RaiseAll fires all seven of H/S/V/A/Rgba/Hex/Hsl for a single mutation. The
        // active-state handler reacting to every one of them would run the full detach/reattach/
        // seven-write refresh seven times for one edit — on a hue-strip drag, seven times the work
        // per mouse-move. Filtering to one property name is what brings this back to one.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);
        var before = ColorPanelView.RefreshCountForTest(attachment);

        model.Foreground.SetAlpha(128);

        Assert.Equal(before + 1, ColorPanelView.RefreshCountForTest(attachment));
    }

    [Fact]
    public void TheHslRowDisplaysModelChangesAtItsOwnPercentScale()
    {
        // The inbound (model -> view) half of the HSL scale trap: RefreshAllFromActive multiplies
        // ColorState.Hsl's [0,1] S/L by 100 for display. No other test reads a NumberInput's Value,
        // and _onSChanged/_onLChanged re-derive Active.Hsl themselves rather than reading a sibling
        // field, so dropping either "* 100" here would not fail any outbound test — this is the only
        // thing that would catch it.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        model.Foreground.SetFromHsl(120, 0.5, 0.5);

        Assert.InRange(ColorPanelView.HNumberValueForTest(host), 110, 130);
        Assert.InRange(ColorPanelView.SNumberValueForTest(host), 30, 70); // ~50, not ~0.5
        Assert.InRange(ColorPanelView.LNumberValueForTest(host), 30, 70); // ~50, not ~0.5
    }

    // ── The unit-scale traps ─────────────────────────────────────────────

    [Fact]
    public void TheRgbFieldsUseByteScaleNotAZeroToOneFraction()
    {
        // ColorState.Rgba.R/G/B are bytes (0..255). If a control wrote a 0..1 fraction into the
        // model instead (e.g. treating R like the HSV S/V percentages), a mid-range edit here would
        // land at 1 rather than 128 — this fails unmistakably against either kind of scale mistake.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        ColorPanelView.SetRgbForTest(host, 128, 64, 32);

        Assert.Equal(128, model.Foreground.Rgba.R);
        Assert.Equal(64, model.Foreground.Rgba.G);
        Assert.Equal(32, model.Foreground.Rgba.B);
    }

    [Fact]
    public void TheHslSaturationFieldScalesFromAPercentToTheZeroToOneModel()
    {
        // ColorState.SetFromHsl takes S/L in [0,1] (the ColorHelper scale), but the HSL row's
        // NumberInput must display and accept 0..100 per the brief. Entering 50 here must reach the
        // model as 0.5, not 50 — a dropped "/100" would send 50 straight through and saturate every
        // colour to a value 100x too large, clamped to 1.0 by SetFromHsl, so this asserts the actual
        // resulting RGB rather than trusting an intermediate value the model doesn't expose directly.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        ColorPanelView.SetHslForTest(host, h: 0, s: 50, l: 50);

        // H=0, S=0.5, L=0.5 is a mid-saturated red: full-scale S=1.0 with the same H/L would clamp
        // to a fully saturated red instead, and both land at very different G/B values.
        var rgba = model.Foreground.Rgba;
        Assert.InRange(rgba.R, 180, 200);
        Assert.InRange(rgba.G, 60, 80);
        Assert.InRange(rgba.B, 60, 80);
    }

    [Fact]
    public void EditingRgbDoesNotReenterSetFromHslDuringItsOwnModelPush()
    {
        // RGB and HSL are both projections of the same ColorState; refreshing the HSL fields after an
        // RGB edit pushes newly-derived H/S/L values into their NumberInputs, which legitimately
        // differ from what was previously displayed and so fire their own ValueChanged. If the view
        // let that outbound event call SetFromHsl again, each RGB edit would trigger a SECOND,
        // unrequested SetFromRgb underneath the first — doubling (or more) how many times the model
        // republishes for one user edit, and risking rounding drift on every keystroke even on the
        // edits where it happens not to move a byte. Counting Rgba publishes catches the reentrant
        // call directly, rather than hoping a particular RGB triple happens to expose byte drift.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);
        var rgbaRaises = 0;
        model.Foreground.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ColorState.Rgba))
                rgbaRaises++;
        };

        ColorPanelView.SetRgbForTest(host, 200, 90, 30);

        Assert.Equal(3, rgbaRaises); // one SetFromRgb per edited channel, no reentrant fourth
        Assert.Equal(200, model.Foreground.Rgba.R);
        Assert.Equal(90, model.Foreground.Rgba.G);
        Assert.Equal(30, model.Foreground.Rgba.B);
    }

    // ── Sizing ────────────────────────────────────────────────────────────

    [Fact]
    public void TheHostMeasuresToANonZeroExtentWithNoManualLayoutCall()
    {
        // The framework host re-measures on content arrival on its own (fixed in b58ade43); this
        // proves the built panel actually reports a real size through that path, with no
        // PerformLayout call anywhere in ColorPanelView.
        var host = new Panel();
        var model = new ColorPanelViewModel();
        using var attachment = ColorPanelView.Attach(host, model);

        var size = host.Measure(new Size(400, 1000));

        Assert.True(size.Width > 0);
        Assert.True(size.Height > 0);
    }

    [Fact]
    public void SwapAndResetAreSmallIconButtons()
    {
        var host = new Panel();
        using var attachment = ColorPanelView.Attach(host, new ColorPanelViewModel());
        var swap = ColorPanelView.ButtonForTest(host, "swap");
        var reset = ColorPanelView.ButtonForTest(host, "reset");
        Assert.Equal(IconKind.ArrowLeftRight, swap.Icon);
        Assert.Equal(IconKind.RotateCcw, reset.Icon);
        Assert.True(string.IsNullOrEmpty(swap.Text));
    }

    [Fact]
    public void AlphaIsARowWithItsValue()
    {
        var host = new Panel();
        using var attachment = ColorPanelView.Attach(host, new ColorPanelViewModel());
        var row = ColorPanelView.RowForTest(host, "Alpha");
        Assert.Equal("alpha", row.Control.Name);
        Assert.NotNull(row.Value);
    }
}
