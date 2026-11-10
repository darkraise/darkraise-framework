using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class DevelopPanelViewTests
{
    /// <summary>v0.18 spec 4.3's ten, v0.30's seven curve and eight HSL sliders, and v0.35's two Presence and six Detail sliders.</summary>
    [Fact]
    public void TheColumnCarriesEverySliderTheSpecsEnumerate()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var names = DevelopPanelView.SlidersForTest(host).Select(s => s.Name).ToArray();

        Assert.Equal(
            [
                "Angle",
                "Temperature",
                "Tint",
                "Exposure",
                "Contrast",
                "Highlights",
                "Shadows",
                "Whites",
                "Blacks",
                "Texture",
                "Clarity",
                "Dehaze",
                "Vibrance",
                "Saturation",
                "Curve Highlights",
                "Curve Lights",
                "Curve Darks",
                "Curve Shadows",
                "Shadow Split",
                "Midtone Split",
                "Highlight Split",
                "Red",
                "Orange",
                "Yellow",
                "Green",
                "Aqua",
                "Blue",
                "Purple",
                "Magenta",
                "Amount",
                "Radius",
                "Detail",
                "Masking",
                "Luminance",
                "Luminance Detail",
                "Luminance Contrast",
                "Color",
                "Color Detail",
                "Color Smoothness",
                "Vignette Amount",
                "Midpoint",
                "Roundness",
                "Feather",
                "Vignette Highlights",
            ],
            names
        );
    }

    [Fact]
    public void EverySectionIsCaptioned()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        // Each caption is a collapsible section's title since v0.32 (§3.3); SectionForTest throws on a
        // missing one.
        foreach (var caption in new[] { "White Balance", "Tone", "Presence", "Tone Curve", "HSL", "Detail", "Crop", "Effects" })
            Assert.Equal(caption, DevelopPanelView.SectionForTest(host, caption).Title);
    }

    [Fact]
    public void EverySectionHeaderIsSmallCaps()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var captions = DevelopPanelView.SectionCaptionsForTest(host);

        Assert.NotEmpty(captions);
        Assert.All(
            captions,
            c => Assert.Equal(CollapsibleHeaderStyle.Caps, DevelopPanelView.SectionForTest(host, c).HeaderStyle)
        );
    }

    /// <summary>
    /// v0.3 shipped a tab strip that measured zero height, so it never appeared on screen while every
    /// headless test passed. The same guard as PanelRegionTests applies to what goes inside a group.
    /// </summary>
    [Fact]
    public void TheColumnMeasuresANonZeroHeight()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var measured = host.Measure(new Size(PanelRegionView.MinExtentPx, 2000));

        Assert.True(
            measured.Height > 0,
            $"the develop column measured {measured.Width}x{measured.Height}, "
                + "but content that measures zero never appears on screen"
        );
    }

    [Fact]
    public void ASliderMoveReachesTheSession()
    {
        var host = new Panel();
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        DevelopPanelView.SliderForTest(host, "Exposure").Value = 1.5;

        Assert.Equal(1.5, port.LastUpdate!.Tone.ExposureEv);
    }

    /// <summary>
    /// A keyboard nudge raises the same ValueChanged a drag step does and no drag terminator at all
    /// (Slider.OnKeyDown). A test cannot press a slider, so an unpressed one IS the keyboard path — and
    /// it has to preview like any other, because the develop session is already open and a nudge is a
    /// whole edit on its own.
    /// </summary>
    [Fact]
    public void AKeyboardNudge_PreviewsLikeADragStep()
    {
        var host = new Panel();
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        DevelopPanelView.SliderForTest(host, "Contrast").Value = 20;

        Assert.Equal(20.0, port.LastUpdate!.Tone.Contrast);
    }

    [Fact]
    public void Reset_PutsEverySliderBackAndPostsTheDefaults()
    {
        var host = new Panel();
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        DevelopPanelView.SliderForTest(host, "Vibrance").Value = 40;
        DevelopPanelView.SliderForTest(host, "Temperature").Value = 8000;

        model.Reset();

        Assert.Equal(0, DevelopPanelView.SliderForTest(host, "Vibrance").Value);
        Assert.Equal(6500, DevelopPanelView.SliderForTest(host, "Temperature").Value);
        Assert.True(port.LastUpdate!.IsIdentity);
    }

    /// <summary>
    /// The model-to-view push raises ValueChanged exactly as a person's drag does, so an unguarded
    /// write-back would post the pushed value to the session as a fresh edit. One reset must post one
    /// record, not one per slider it moved.
    /// </summary>
    [Fact]
    public void TheWriteBack_DoesNotEchoIntoTheSession()
    {
        var host = new Panel();
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        DevelopPanelView.SliderForTest(host, "Vibrance").Value = 40;
        var before = port.UpdateCount;

        model.Reset();

        Assert.Equal(before + 1, port.UpdateCount);
    }

    /// <summary>
    /// Presets are camera-referred (spec §3.5): a raw document's session carries a camera reading, so
    /// the combo exists and offers the words a person reads, not <see cref="WhiteBalanceMode"/>'s own
    /// declaration names.
    /// </summary>
    [Fact]
    public void OnARawDocument_TheComboOffersEveryModeInDisplayWords()
    {
        var host = new Panel();
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6) };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var combo = DevelopPanelView.WhiteBalanceModeComboForTest(host);

        Assert.NotNull(combo);
        Assert.Equal(["As Shot", "Custom", "Daylight", "Cloudy", "Shade", "Tungsten", "Fluorescent", "Flash"], combo!.Items);
    }

    /// <summary>
    /// The negative half of the check above: a rendered document's port reports no camera reading, so
    /// <see cref="DevelopPanelViewModel.ShowsWhiteBalanceModes"/> is false and no combo is built at all
    /// -- the gate that keeps Adobe's daylight-locus preset tints off an ordinary JPEG.
    /// </summary>
    [Fact]
    public void OnARenderedDocument_NoComboIsBuilt()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        Assert.Null(DevelopPanelView.WhiteBalanceModeComboForTest(host));
    }

    [Fact]
    public void OnARawDocument_TheComboStartsOnAsShot()
    {
        var host = new Panel();
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6) };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var combo = DevelopPanelView.WhiteBalanceModeComboForTest(host)!;

        Assert.Equal("As Shot", combo.SelectedItem);
    }

    [Fact]
    public void ChoosingAComboItem_PostsThatModeToTheSession()
    {
        var host = new Panel();
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6) };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        var combo = DevelopPanelView.WhiteBalanceModeComboForTest(host)!;

        combo.SelectedIndex = Array.IndexOf(Enum.GetValues<WhiteBalanceMode>(), WhiteBalanceMode.Tungsten);

        Assert.Equal(WhiteBalanceMode.Tungsten, port.LastUpdate!.WhiteBalance.Mode);
    }

    /// <summary>
    /// Reset posts <see cref="WhiteBalanceMode.AsShot"/> and raises <c>WhiteBalanceMode</c>, so the
    /// combo a person left on a preset must snap back with everything else.
    /// </summary>
    [Fact]
    public void Reset_PutsTheComboBackToAsShot()
    {
        var host = new Panel();
        var port = new FakeDevelopPort { CameraReading = new DevelopCameraReading(5200, 6) };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        var combo = DevelopPanelView.WhiteBalanceModeComboForTest(host)!;
        combo.SelectedIndex = Array.IndexOf(Enum.GetValues<WhiteBalanceMode>(), WhiteBalanceMode.Shade);

        model.Reset();

        Assert.Equal("As Shot", combo.SelectedItem);
    }

    private static readonly Func<string, bool> NoCollapse = _ => false;
    private static readonly Action<string, bool> NoCollapseStore = (_, _) => { };

    private static (Panel Host, DevelopPanelViewModel Model) AttachWith(
        Func<string, bool>? isCollapsed = null,
        Action<string, bool>? setCollapsed = null
    )
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        DevelopPanelView.Attach(host, model, NoPresets(model), isCollapsed ?? NoCollapse, setCollapsed ?? NoCollapseStore);
        return (host, model);
    }

    [Fact]
    public void EachSectionIsACollapsibleThatRemembersItsState()
    {
        var stored = new Dictionary<string, bool> { ["develop.Presence"] = true };
        var (host, _) = AttachWith(isCollapsed: k => stored.GetValueOrDefault(k), setCollapsed: (k, v) => stored[k] = v);

        var tone = DevelopPanelView.SectionForTest(host, "Tone");
        var presence = DevelopPanelView.SectionForTest(host, "Presence");
        Assert.True(tone.IsOpen);
        Assert.False(presence.IsOpen);

        tone.IsOpen = false;
        Assert.True(stored["develop.Tone"]);
    }

    [Fact]
    public void SlidersAreRowsWithSignedValuesAndTwoSidedOnesFillFromTheirNeutral()
    {
        var (host, model) = AttachWith();
        model.ExposureEv = 0.35;

        var exposure = DevelopPanelView.SliderForTest(host, "Exposure");
        Assert.Equal(0, exposure.FillOrigin);
        var row = DevelopPanelView.RowForTest(host, "Exposure");
        Assert.Equal("+0.35", row.Value!.Text);
        Assert.Null(DevelopPanelView.SliderForTest(host, "Temperature").FillOrigin);
    }

    [Fact]
    public void TheRowsOfOneSectionShareALabelColumn()
    {
        var (host, _) = AttachWith();
        var widths = new[] { "Exposure", "Contrast", "Highlights" }
            .Select(l => DevelopPanelView.RowForTest(host, l).LabelWidth)
            .Distinct();
        Assert.Single(widths);
    }

    [Fact]
    public void ThePanelNoLongerCarriesResetOrEditInEditor()
    {
        var (host, _) = AttachWith();
        Assert.DoesNotContain(DevelopPanelView.ButtonsForTest(host), b => b.Text is "Reset" or "Edit in Editor");
    }

    /// <summary>
    /// A browser over an EMPTY store in a folder that is never created — <see cref="DevelopPresetStore.Scan"/>
    /// answers a missing root with an empty scan, and nothing in this file saves. Every test here is about
    /// the sliders; <c>DevelopPanelViewPresetsTests</c> is where the Presets group is driven.
    /// </summary>
    private static DevelopPresetsViewModel NoPresets(DevelopPanelViewModel model) =>
        new(
            new DevelopPresetStore(Path.Combine(Path.GetTempPath(), "df-develop-view-" + Path.GetRandomFileName())),
            model,
            DevelopPresetSourceKind.Any,
            _ => { }
        );

    private static CameraProfileInfo Profile(string hash, string name, long length = 1000) =>
        new(hash, name, "SONY ILCE-6400", $"C:/profiles/{name}.dcp", length);

    /// <summary>
    /// Built the way v0.21 built the mode dropdown: items and index mapping derived from ONE list, so
    /// this also proves every match is offered, not only the preferred one -- the corpus camera's
    /// Adobe Standard profile carries no tone curve, so the curve is reachable only through a
    /// deliberate non-default pick, and a picker that dropped the rest would make that pick impossible.
    /// </summary>
    [Fact]
    public void OnARawDocumentWithMatches_TheCameraProfileComboListsEveryMatchPlusEmbedded()
    {
        var host = new Panel();
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var vivid = Profile("hash-vivid", "Vivid");
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        var combo = DevelopPanelView.CameraProfileComboForTest(host);

        Assert.NotNull(combo);
        Assert.Equal(["Embedded matrix", "Adobe Standard", "Vivid"], combo!.Items);
    }

    /// <summary>The negative half of the check above: a rendered document's port reports no camera
    /// reading, so the picker is gated off exactly as the mode dropdown is.</summary>
    [Fact]
    public void OnARenderedDocument_NoCameraProfileComboIsBuilt()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        Assert.Null(DevelopPanelView.CameraProfileComboForTest(host));
    }

    [Fact]
    public void ChoosingACameraProfileComboItem_PostsThatIdentity()
    {
        var host = new Panel();
        var adobeStandard = Profile("hash-standard", "Adobe Standard", 120692);
        var vivid = Profile("hash-vivid", "Vivid", 99999);
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        var combo = DevelopPanelView.CameraProfileComboForTest(host)!;

        combo.SelectedIndex = 2; // Embedded matrix(0), Adobe Standard(1), Vivid(2)

        Assert.Equal(vivid.ContentHash, port.LastUpdate!.CameraProfileId);
        Assert.Equal(vivid.Length, port.LastUpdate!.CameraProfileBytes);
    }

    [Fact]
    public void ChoosingEmbeddedMatrixInTheCombo_PostsNull()
    {
        var host = new Panel();
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var port = new FakeDevelopPort(
            DevelopParameters.Defaults with
            {
                CameraProfileId = adobeStandard.ContentHash,
                CameraProfileBytes = adobeStandard.Length,
            }
        )
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard],
        };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        var combo = DevelopPanelView.CameraProfileComboForTest(host)!;
        // Presence control: the combo has to start on the document's own stored selection, not on
        // "Embedded matrix" by default -- otherwise choosing index 0 below would be a no-op.
        Assert.Equal("Adobe Standard", combo.SelectedItem);

        combo.SelectedIndex = 0;

        Assert.Null(port.LastUpdate!.CameraProfileId);
        Assert.Null(port.LastUpdate!.CameraProfileBytes);
    }

    [Fact]
    public void Reset_PutsTheCameraProfileComboBackToTheAutoSelected()
    {
        var host = new Panel();
        var adobeStandard = Profile("hash-standard", "Adobe Standard");
        var vivid = Profile("hash-vivid", "Vivid");
        var port = new FakeDevelopPort
        {
            CameraReading = new DevelopCameraReading(5200, 6),
            CameraProfiles = [adobeStandard, vivid],
        };
        var model = new DevelopPanelViewModel(port);
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        var combo = DevelopPanelView.CameraProfileComboForTest(host)!;
        combo.SelectedIndex = 2; // Vivid

        model.Reset();

        Assert.Equal("Adobe Standard", combo.SelectedItem);
    }

    private const int VkEscape = 0x1B;

    private static (Panel Host, DevelopPanelViewModel Model, RecordingDevelopPort Port, IDisposable View) Attached()
    {
        var host = new Panel();
        var port = new RecordingDevelopPort();
        var model = new DevelopPanelViewModel(port);
        var view = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);
        return (host, model, port, view);
    }

    [Fact]
    public void ACurveDragInThePanel_PostsTheCompositeCurve()
    {
        var (host, _, port, view) = Attached();
        using var attachment = view;
        var curve = DevelopPanelView.CurveEditorForTest(host);

        curve.MouseDownForTest(MouseButton.Left, 100, 100);
        curve.MouseMoveForTest(100, 60);
        curve.MouseUpForTest(MouseButton.Left, 100, 60);

        Assert.NotNull(port.Posts[^1].ToneCurve.Composite);
    }

    [Fact]
    public void ARefreshDuringACurveDrag_DoesNotStrandTheDraggedPoint()
    {
        var (host, model, port, view) = Attached();
        using var attachment = view;
        var curve = DevelopPanelView.CurveEditorForTest(host);

        curve.MouseDownForTest(MouseButton.Left, 100, 100);
        model.Contrast = 5; // a PropertyChanged, so the view runs RefreshValues mid-drag
        curve.MouseMoveForTest(100, 40);
        curve.MouseUpForTest(MouseButton.Left, 100, 40);

        var points = port.Posts[^1].ToneCurve.Composite!.Points;
        Assert.Contains(points, p => p.X > 0.4 && p.X < 0.6 && p.Y > 0.65);
    }

    [Fact]
    public void EscapeDuringACurveDrag_PostsTheRolledBackCurve()
    {
        var (host, _, port, view) = Attached();
        using var attachment = view;
        var curve = DevelopPanelView.CurveEditorForTest(host);

        curve.MouseDownForTest(MouseButton.Left, 100, 100);
        curve.MouseMoveForTest(100, 50);
        Assert.NotNull(port.Posts[^1].ToneCurve.Composite);
        Assert.True(curve.KeyDownForTest(VkEscape));

        Assert.Null(port.Posts[^1].ToneCurve.Composite);
    }

    [Fact]
    public void TheChannelCombo_SwitchesTheEditedChannel()
    {
        var (host, model, _, view) = Attached();
        using var attachment = view;
        var combo = DevelopPanelView.CurveChannelComboForTest(host);

        combo.SelectedIndex = (int)CurveChannel.Red;

        Assert.Equal(CurveChannel.Red, model.CurveChannel);
        Assert.Equal(CurveChannel.Red, model.Curves.ActiveChannel);
    }

    [Fact]
    public void TheHslModeCombo_RepointsTheEightSliders()
    {
        var (host, model, _, view) = Attached();
        using var attachment = view;
        model.HslMode = HslMode.Saturation;
        model.SetHsl(HslBandId.Aqua, -45);
        var combo = DevelopPanelView.HslModeComboForTest(host);

        combo.SelectedIndex = (int)HslMode.Hue;
        Assert.Equal(0, DevelopPanelView.SliderForTest(host, "Aqua").Value);

        combo.SelectedIndex = (int)HslMode.Saturation;
        Assert.Equal(-45, DevelopPanelView.SliderForTest(host, "Aqua").Value);
    }

    [Fact]
    public void SaveCurrentAs_OffersBothNewGroups_Ticked()
    {
        var options = DevelopPanelView.CaptureOptionsForTest(showsCameraProfiles: false);

        Assert.Contains(options, o => o.Label == "Tone Curve" && o.Group == DevelopPresetGroups.ToneCurve && o.Checked);
        Assert.Contains(options, o => o.Label == "HSL" && o.Group == DevelopPresetGroups.Hsl && o.Checked);
    }

    /// <summary>The GUI check's own sequence: the mode through the combo, then a band slider's Value.
    /// What reaches the session must be that band's saturation.</summary>
    [Fact]
    public void AnHslSliderMove_ReachesTheSession()
    {
        var (host, _, port, view) = Attached();
        using var attachment = view;

        DevelopPanelView.HslModeComboForTest(host).SelectedIndex = (int)HslMode.Saturation;
        DevelopPanelView.SliderForTest(host, "Blue").Value = -60;

        Assert.Equal(-60, port.Posts[^1].Hsl.Blue.Saturation);
    }

    [Fact]
    public void ASplitSliderDraggedPastItsNeighbourStopsWhereItWouldLand()
    {
        var (host, model) = AttachWith();
        var shadow = DevelopPanelView.SliderForTest(host, "Shadow Split");
        shadow.BeginDragForTest();

        shadow.Value = model.MidtoneSplit + 20;

        Assert.Equal(model.MidtoneSplit - DevelopPanelViewModel.SplitGap, shadow.Value);
        Assert.Equal(shadow.Value, model.ShadowSplit);
    }

    [Fact]
    public void Presence_ReadsTextureClarityDehazeVibranceSaturation()
    {
        var (host, _) = AttachWith();
        Assert.Equal(
            ["row:Texture", "row:Clarity", "row:Dehaze", "row:Vibrance", "row:Saturation"],
            DevelopPanelView.RowNamesForTest(host, "Presence")
        );
    }

    [Fact]
    public void Detail_HoldsSharpeningThenNoiseReduction()
    {
        var (host, _) = AttachWith();

        Assert.Equal(
            [
                "row:Amount",
                "row:Radius",
                "row:Detail",
                "row:Masking",
                "row:Luminance",
                "row:Luminance Detail",
                "row:Luminance Contrast",
                "row:Color",
                "row:Color Detail",
                "row:Color Smoothness",
            ],
            DevelopPanelView.RowNamesForTest(host, "Detail")
        );
        var labels = DevelopPanelView.LabelTextsForTest(host, "Detail");
        int sharpening = Array.IndexOf(labels, "Sharpening");
        int noise = Array.IndexOf(labels, "Noise Reduction");
        Assert.True(sharpening >= 0 && noise > sharpening);
    }

    [Fact]
    public void Radius_ShowsOneDecimal_AndAmountAWholeNumber()
    {
        var (host, model) = AttachWith();
        model.SharpenRadius = 1.4;
        model.SharpenAmount = 70;
        Assert.Equal("1.4", DevelopPanelView.RowForTest(host, "Radius").Value!.Text);
        Assert.Equal("70", DevelopPanelView.RowForTest(host, "Amount").Value!.Text);
    }

    [Fact]
    public void ADetailSliderMove_ReachesTheSession()
    {
        var (host, _, port, view) = Attached();
        using var attachment = view;

        DevelopPanelView.SliderForTest(host, "Amount").Value = 70;
        DevelopPanelView.SliderForTest(host, "Clarity").Value = 25;

        Assert.Equal(25, port.Posts[^1].Presence.Clarity);
        Assert.Equal(70, port.Posts[^1].Detail.Sharpening.Amount);
    }

    [Fact]
    public void SaveCurrentAs_OffersTheDetailGroup_Ticked()
    {
        var options = DevelopPanelView.CaptureOptionsForTest(showsCameraProfiles: false);
        Assert.Contains(options, o => o.Label == "Detail" && o.Group == DevelopPresetGroups.Detail && o.Checked);
    }

    private static float Luma(GradientStop stop) => 0.2126f * stop.Color.R + 0.7152f * stop.Color.G + 0.0722f * stop.Color.B;

    [Fact]
    public void TheTemperatureTrackRunsFromBlueToAmber()
    {
        var (host, _) = AttachWith();

        var stops = DevelopPanelView.SliderForTest(host, "Temperature").TrackStops!;

        Assert.True(stops[0].Color.B > stops[0].Color.R, "Temperature's cold end is not blue");
        Assert.True(stops[^1].Color.R > stops[^1].Color.B, "Temperature's warm end is not amber");
    }

    [Fact]
    public void TheTintTrackRunsFromGreenToMagenta()
    {
        var (host, _) = AttachWith();

        var stops = DevelopPanelView.SliderForTest(host, "Tint").TrackStops!;

        Assert.True(stops[0].Color.G > stops[0].Color.R && stops[0].Color.G > stops[0].Color.B);
        Assert.True(stops[^1].Color.R > stops[^1].Color.G && stops[^1].Color.B > stops[^1].Color.G);
    }

    [Theory]
    [InlineData("Exposure")]
    [InlineData("Highlights")]
    [InlineData("Shadows")]
    [InlineData("Whites")]
    [InlineData("Blacks")]
    public void ToneTracksRunFromDarkToLight(string label)
    {
        var (host, _) = AttachWith();

        var stops = DevelopPanelView.SliderForTest(host, label).TrackStops!;

        Assert.True(Luma(stops[0]) < Luma(stops[^1]));
    }

    [Theory]
    [InlineData("Vibrance")]
    [InlineData("Saturation")]
    public void ColourTracksStartGrey(string label)
    {
        var (host, _) = AttachWith();

        var stops = DevelopPanelView.SliderForTest(host, label).TrackStops!;
        var first = stops[0].Color;

        Assert.Equal(first.R, first.G);
        Assert.Equal(first.G, first.B);
        var last = stops[^1].Color;
        Assert.False(last.R == last.G && last.G == last.B, "the colour ramp never leaves grey");
    }

    [Fact]
    public void ASliderWithNoTrackKeepsItsAccentFill()
    {
        var (host, _) = AttachWith();

        Assert.Null(DevelopPanelView.SliderForTest(host, "Contrast").TrackStops);
        Assert.Null(DevelopPanelView.SliderForTest(host, "Amount").TrackStops);
        Assert.NotNull(DevelopPanelView.SliderForTest(host, "Tint").TrackStops);
    }

    [Fact]
    public void TwoSidedSlidersShowTheirOriginNotch_AndOneSidedOnesDoNot()
    {
        var (host, _) = AttachWith();

        Assert.True(DevelopPanelView.SliderForTest(host, "Tint").ShowOriginNotch);
        Assert.True(DevelopPanelView.SliderForTest(host, "Exposure").ShowOriginNotch);
        Assert.False(DevelopPanelView.SliderForTest(host, "Temperature").ShowOriginNotch);
        Assert.False(DevelopPanelView.SliderForTest(host, "Radius").ShowOriginNotch);
    }

    [Fact]
    public void EveryValueReadsAsPlainText()
    {
        var (host, _) = AttachWith();

        var sliders = DevelopPanelView.SlidersForTest(host).ToArray();
        Assert.NotEmpty(sliders);
        foreach (var slider in sliders)
        {
            var value = Assert.IsType<ScrubField>(DevelopPanelView.RowForTest(host, slider.Name).Value);
            Assert.Null(value.Min);
            Assert.Null(value.Max);
            Assert.Equal(ScrubFieldSize.Sm, value.Size);
            Assert.True(value.IsPlain);
        }
    }

    [Fact]
    public void AValuePastTheEndOfASliderAlreadyAtItsBoundSnapsBack()
    {
        var (host, model) = AttachWith();
        var slider = DevelopPanelView.SliderForTest(host, "Exposure");
        var value = DevelopPanelView.RowForTest(host, "Exposure").Value!;

        model.ExposureEv = slider.Max;
        var textAtMax = value.Text;
        value.Value = slider.Max + 100;
        Assert.Equal(slider.Max, value.Value);
        Assert.Equal(textAtMax, value.Text);
        Assert.Equal(slider.Max, slider.Value);
        Assert.Equal(slider.Max, model.ExposureEv);

        model.ExposureEv = slider.Min;
        var textAtMin = value.Text;
        value.Value = slider.Min - 100;
        Assert.Equal(slider.Min, value.Value);
        Assert.Equal(textAtMin, value.Text);
        Assert.Equal(slider.Min, slider.Value);
        Assert.Equal(slider.Min, model.ExposureEv);
    }

    [Fact]
    public void ThePlainValueAndTheSliderMoveTogether()
    {
        var (host, model) = AttachWith();
        var value = DevelopPanelView.RowForTest(host, "Exposure").Value!;

        value.Value = 1.5;

        Assert.Equal(1.5, DevelopPanelView.SliderForTest(host, "Exposure").Value);
        Assert.Equal(1.5, model.ExposureEv);

        model.ExposureEv = -0.25;

        Assert.Equal(-0.25, value.Value);
        Assert.Equal("−0.25", value.Text);
    }

    [Fact]
    public void EverySectionButCropHasASquarePowerSwitchInItsHeader()
    {
        var (host, _) = AttachWith();

        foreach (string caption in DevelopPanelView.SectionCaptionsForTest(host))
        {
            var actions = DevelopPanelView.SectionForTest(host, caption).HeaderActions;
            if (caption == "Crop")
            {
                Assert.Null(actions);
                continue;
            }
            var power = Assert.IsType<Button>(actions);
            Assert.Equal(IconKind.Power, power.Icon);
            Assert.Equal(EditorMetrics.SmallIconButton, power.Width);
            Assert.Equal(EditorMetrics.SmallIconButton, power.Height);
            Assert.Equal(EditorMetrics.SmallGlyph, power.IconSize);
        }
    }

    [Fact]
    public void PressingASwitch_TurnsItsSectionOffThroughTheSession_AndDimsIt()
    {
        var (host, model, port, view) = Attached();
        using var attachment = view;
        var power = DevelopPanelView.PowerSwitchForTest(host, "Tone");
        Assert.Null(power.IconColor);

        power.Command!.Execute(null);

        Assert.Equal(DevelopSections.Tone, port.Posts[^1].DisabledSections);
        Assert.False(model.IsSectionEnabled(DevelopSections.Tone));
        Assert.Equal(Darkraise.Win32UI.Theming.ThemeManager.Current.ForegroundSubtle, power.IconColor);

        power.Command.Execute(null);

        Assert.Equal(DevelopSections.None, port.Posts[^1].DisabledSections);
        Assert.Null(power.IconColor);
    }

    [Fact]
    public void ARestoredSwitchRepaintsItsButton()
    {
        var (host, model, _, view) = Attached();
        using var attachment = view;
        var power = DevelopPanelView.PowerSwitchForTest(host, "HSL");
        model.SetSectionEnabled(DevelopSections.Hsl, false);
        Assert.NotNull(power.IconColor);

        model.RestoreApplied();

        Assert.Null(power.IconColor);
    }

    [Fact]
    public void ASwitchedOffSection_FollowsATheme_Change()
    {
        var (host, model, _, view) = Attached();
        using var attachment = view;
        model.SetSectionEnabled(DevelopSections.Tone, false);

        try
        {
            Darkraise.Win32UI.Theming.ThemeManager.SetTheme(Darkraise.Win32UI.Theming.AppTheme.Light);

            Assert.Equal(
                Darkraise.Win32UI.Theming.ThemeManager.Current.ForegroundSubtle,
                DevelopPanelView.PowerSwitchForTest(host, "Tone").IconColor
            );
        }
        finally
        {
            Darkraise.Win32UI.Theming.ThemeManager.SetTheme(Darkraise.Win32UI.Theming.AppTheme.Dark);
        }
    }

    /// <summary>D137: a typed value or an arrow key is a whole gesture, so it is one undo step at once.</summary>
    [Fact]
    public void ANudgedSlider_IsOneStepOfDevelopsUndo()
    {
        var host = new Panel();
        var model = new DevelopPanelViewModel(new FakeDevelopPort());
        using var attachment = DevelopPanelView.Attach(host, model, NoPresets(model), NoCollapse, NoCollapseStore);

        DevelopPanelView.SliderForTest(host, "Contrast").Value = 20;
        Assert.True(model.CanRestoreApplied);
        DevelopPanelView.SliderForTest(host, "Contrast").Value = 30;

        Assert.True(model.RestoreApplied());
        Assert.Equal(20, model.Contrast);
    }

    [Fact]
    public void EveryDevelopRowSlider_PaintsAStrongRail()
    {
        var (host, _, _, view) = Attached();
        using var attachment = view;

        var sliders = DevelopPanelView.SlidersForTest(host).ToList();

        Assert.NotEmpty(sliders);
        Assert.All(sliders, s => Assert.True(s.StrongRail, $"'{s.Name}' paints the faint rail"));
    }

    [Fact]
    public void TheParametricCurve_IsDrawnUnderThePointCurve_AndFollowsItsSliders()
    {
        var (host, model, _, view) = Attached();
        using var attachment = view;
        var curve = DevelopPanelView.CurveEditorForTest(host);

        Assert.NotNull(curve.Underlay);
        Assert.Equal(0.1, curve.Underlay!(0.1), 6);

        model.CurveShadows = 100;

        Assert.NotEqual(0.1, curve.Underlay(0.1), 6);
    }
}
