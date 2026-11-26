using System.ComponentModel;
using System.Reflection;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;
using static Darkraise.Imaging.Editor.Tests.ControlClicks;

namespace Darkraise.Imaging.Editor.Tests;

using Color = Darkraise.Win32UI.Graphics.Color;
using ColorRgba = Darkraise.Imaging.Primitives.ColorRgba;
using ShapeKind = Darkraise.Imaging.Vector.ShapeKind;

[Collection("ThemeManager")]
public class ToolOptionsBarViewTests
{
    public ToolOptionsBarViewTests() => ThemeInitializer.Initialize();

    [Fact]
    public void TheGradientsStopsSwatchOpensTheEditor()
    {
        var manager = NewAttachedManager();
        GradientOptionsViewModel? opened = null;
        var bar = ToolOptionsBarView.Build(manager, editGradient: g => opened = g);
        manager.Select(ToolId.Gradient);

        var swatch = Assert.Single(ToolOptionsBarView.ControlsForTest<GradientSwatchButton>(bar));
        Assert.Equal("edit-gradient", swatch.Name);
        Assert.DoesNotContain(ToolOptionsBarView.ControlsForTest<Button>(bar), b => b.Text == "Gradient...");

        RaiseClick(swatch);

        Assert.Same(manager.Active.Options, opened);
    }

    [Fact]
    public void TheShapesStripDrivesItsOptionsAndFollowsThemBack()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Shapes);
        var shapes = Assert.IsType<ShapeOptionsViewModel>(manager.Active.Options);
        var kind = Assert.Single(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));
        var strokeWidth = ToolOptionsBarView.ControlsForTest<ValueField>(bar)[0];

        kind.SelectedIndex = 1;
        CheckBoxNamed(bar, "Stroke").IsChecked = true;
        strokeWidth.Value = 5;
        ToolOptionsBarView.ControlsForTest<ColorPicker>(bar)[0].Value = new Color(10, 20, 30);

        Assert.Equal(ShapeKind.Ellipse, shapes.Kind);
        Assert.True(shapes.HasStroke);
        Assert.Equal(5, shapes.StrokeWidth);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), shapes.Fill);

        shapes.Kind = ShapeKind.Line;
        shapes.HasFill = false;
        shapes.StrokeWidth = 8;

        Assert.Equal(2, kind.SelectedIndex);
        Assert.False(CheckBoxNamed(bar, "Fill").IsChecked);
        Assert.Equal(8, strokeWidth.Value);
    }

    [Fact]
    public void AShapeColorSwitchedOffDisablesItsPicker()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Shapes);
        var shapes = (ShapeOptionsViewModel)manager.Active.Options!;
        var pickers = ToolOptionsBarView.ControlsForTest<ColorPicker>(bar);
        var (fill, stroke) = (pickers[0], pickers[1]);
        Assert.Equal(!shapes.HasFill, fill.Disabled);
        Assert.Equal(!shapes.HasStroke, stroke.Disabled);

        CheckBoxNamed(bar, "Fill").IsChecked = false;
        CheckBoxNamed(bar, "Stroke").IsChecked = true;
        Assert.True(fill.Disabled);
        Assert.False(stroke.Disabled);

        shapes.HasFill = true;
        shapes.HasStroke = false;
        Assert.False(fill.Disabled);
        Assert.True(stroke.Disabled);
    }

    [Fact]
    public void TheCornerRadiusShowsOnlyForARectangle()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Shapes);
        var shapes = (ShapeOptionsViewModel)manager.Active.Options!;
        var radiusGroup = ToolOptionsBarView.ControlsForTest<ValueField>(bar)[1].Parent!;
        var radiusDivider = OptionsOf(bar).Children[^2];
        Assert.True(radiusGroup.Visible);

        shapes.Kind = ShapeKind.Line;
        Assert.False(radiusGroup.Visible);
        Assert.False(radiusDivider.Visible);

        shapes.Kind = ShapeKind.Ellipse;
        Assert.False(radiusGroup.Visible);

        shapes.Kind = ShapeKind.Rectangle;
        Assert.True(radiusGroup.Visible);
        Assert.True(radiusDivider.Visible);
    }

    private static ToolManager NewAttachedManager()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        return manager;
    }

    [Fact]
    public void AToolWithNoOptionsShowsOnlyItsChip()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        // Populated first so the chip-only strip is a rebuild's RESULT, not just the bar's starting state.
        manager.Select(ToolId.Brush);

        manager.Select(ToolId.Hand);

        AssertChipOnly(bar);
    }

    [Fact]
    public void TheBrushGetsASizeFieldAndThreeScrubFields()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Brush);

        Assert.Equal(3, ToolOptionsBarView.ScrubFieldCountForTest(bar));
        Assert.Single(ToolOptionsBarView.ControlsForTest<ValueField>(bar));
    }

    [Fact]
    public void TheBrushStripScrubsHardnessOpacityAndFlowAtTheSmallSize()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Brush);

        var scrubs = ToolOptionsBarView.ControlsForTest<ScrubField>(bar);
        Assert.Equal(["Hardness", "Opacity", "Flow"], scrubs.Select(s => s.Label));
        Assert.All(scrubs, s => Assert.Equal(ScrubFieldSize.Sm, s.Size));
        Assert.Empty(ToolOptionsBarView.ControlsForTest<Slider>(bar));
    }

    [Fact]
    public void AScrubFieldMovesTheViewModel_AndTheViewModelMovesTheField()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var brush = (BrushOptionsViewModel)manager.Active.Options!;
        var scrubs = ToolOptionsBarView.ControlsForTest<ScrubField>(bar);

        scrubs[0].Value = 0.4;
        brush.Opacity = 0.3;

        Assert.Equal(0.4, brush.Hardness, 3);
        Assert.Equal(0.3, scrubs[1].Value, 3);
    }

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void NoStripKeepsASliderAndFieldPair(ToolId id)
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial"), editGradient: _ => { });

        manager.Select(id);

        Assert.Empty(ToolOptionsBarView.ControlsForTest<Slider>(bar));
    }

    public static TheoryData<ToolId> BrushFamily =>
        new(ToolId.Brush, ToolId.Pencil, ToolId.Eraser, ToolId.Clone, ToolId.SpotHeal, ToolId.HealingBrush);

    [Theory]
    [MemberData(nameof(BrushFamily))]
    public void EveryBrushFamilyStripShowsASquareTipPreview(ToolId id)
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(id);

        var preview = Assert.Single(ToolOptionsBarView.ControlsForTest<BrushTipPreview>(bar));
        var options = (BrushOptionsViewModel)manager.Active.Options!;
        Assert.Equal(EditorMetrics.TipPreview, preview.Width);
        Assert.Equal(EditorMetrics.TipPreview, preview.Height);
        Assert.Equal(options.Size, preview.TipSize);
        Assert.Equal(options.SupportsHardness ? options.Hardness : 1.0, preview.Hardness);
    }

    [Fact]
    public void TheTipPreviewFollowsSizeAndHardness()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var brush = (BrushOptionsViewModel)manager.Active.Options!;
        var preview = Assert.Single(ToolOptionsBarView.ControlsForTest<BrushTipPreview>(bar));

        brush.Size = 200;
        brush.Hardness = 0.25;

        Assert.Equal(200, preview.TipSize);
        Assert.Equal(0.25, preview.Hardness);
    }

    [Fact]
    public void AToolWithoutABrushHasNoTipPreview()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Wand);

        Assert.Empty(ToolOptionsBarView.ControlsForTest<BrushTipPreview>(bar));
    }

    [Fact]
    public void TheTipDiameterGrowsWithSizeInsideThePreview()
    {
        Assert.Equal(4f, BrushTipPreview.DiameterFor(BrushOptionsViewModel.MinSize), 3);
        Assert.Equal(EditorMetrics.TipPreview, BrushTipPreview.DiameterFor(BrushOptionsViewModel.MaxSize), 3);
        Assert.True(BrushTipPreview.DiameterFor(20) < BrushTipPreview.DiameterFor(200));
        Assert.Equal(10f, BrushTipPreview.CoreDiameterFor(20f, 0.5), 3);
        Assert.Equal(20f, BrushTipPreview.CoreDiameterFor(20f, 1.5), 3);
    }

    [Fact]
    public void TheSelectionModesAreSquareIconSegments()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.MarqueeRect);

        var modes = Assert.Single(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));
        Assert.Equal(ToolOptionsBarView.ModeGroupName, modes.Name);
        Assert.Equal(["", "", "", ""], modes.Items);
        Assert.Equal(4 * EditorMetrics.IconButton, modes.Width);
        Assert.Equal(EditorMetrics.IconButton, modes.Height);

        modes.SelectedIndex = 2;
        Assert.Equal(SelectionCombineMode.Subtract, manager.SelectionModes.Mode);

        manager.SelectionModes.Mode = SelectionCombineMode.Intersect;
        Assert.Equal(3, modes.SelectedIndex);
    }

    [Fact]
    public void TheViewSwitchReadsEditAndDevelop()
    {
        var (_, bar, _, _) = WithADocument();

        var group = (ContainerControl)bar.Root.Children.Single(c => c.Name == ToolOptionsBarView.ViewSwitcherGroupName);
        var switcher = group.Children.OfType<SegmentedControl>().Single(c => c.Name != ToolOptionsBarView.CompareViewName);

        Assert.Equal(["Edit", "Develop"], switcher.Items);
    }

    [Fact]
    public void SpotHealGetsSizeAndHardnessButNoOpacityOrFlow()
    {
        // SpotHeal takes no opacity or flow: a heal always replaces the area whole, so a field for
        // either would move and change nothing.
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.SpotHeal);

        Assert.Equal(1, ToolOptionsBarView.ScrubFieldCountForTest(bar));
        Assert.Single(ToolOptionsBarView.ControlsForTest<ValueField>(bar));
    }

    [Fact]
    public void TickingSampleAllLayersReachesTheSpotHealViewModel()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.SpotHeal);
        var heal = (SpotHealOptionsViewModel)manager.Active.Options!;
        Assert.False(heal.SampleAllLayers);

        CheckBoxNamed(bar, "Sample All Layers").IsChecked = true;

        Assert.True(heal.SampleAllLayers);
    }

    [Fact]
    public void TheTypeToolGetsEveryOneOfItsEightControls()
    {
        // FR-TXT-02's eight properties, all of them reachable. Counted by kind rather than by total
        // children, because each control is wrapped in its own labelled Stack.
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"));

        manager.Select(ToolId.Type);

        // Font, Weight, Style, Align.
        Assert.Equal(4, ToolOptionsBarView.ControlsForTest<ComboBox>(bar).Count);
        // Size, Leading, Tracking.
        Assert.Equal(3, ToolOptionsBarView.ControlsForTest<NumberInput>(bar).Count);
        Assert.Single(ToolOptionsBarView.ControlsForTest<ColorPicker>(bar));
    }

    [Fact]
    public void TheFamilyPickerIsFilledFromTheFontCatalogue_AndSeatedOnTheCurrentFace()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"));

        manager.Select(ToolId.Type);

        var family = ToolOptionsBarView.ControlsForTest<ComboBox>(bar)[0];
        Assert.Equal(["Arial", "Consolas", "Segoe UI"], family.Items);
        Assert.Equal("Segoe UI", family.SelectedItem); // the view-model's own default face
    }

    [Fact]
    public void WithNoFontCatalogue_TheRestOfTheStripStillBuilds()
    {
        // The headless suite has no reason to pay for a DirectWrite enumeration to assert an
        // alignment combo, so the family picker is left out rather than the strip failing to build.
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Type);

        Assert.Equal(3, ToolOptionsBarView.ControlsForTest<ComboBox>(bar).Count);
        Assert.Equal(3, ToolOptionsBarView.ControlsForTest<NumberInput>(bar).Count);
    }

    [Fact]
    public void ChoosingAFontMovesTheViewModel_AndHandsFocusBackToTheCanvas()
    {
        // The task-8 trap. The canvas must hold keyboard focus to receive WM_CHAR and every control
        // here takes focus when clicked, so without the hand-back the next keystroke after choosing
        // a font goes into the font picker instead of onto the picture.
        var manager = NewAttachedManager();
        int handedBack = 0;
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"),
            returnFocus: () => handedBack++
        );
        manager.Select(ToolId.Type);
        var options = (TextOptionsViewModel)manager.Active.Options!;

        ToolOptionsBarView.ControlsForTest<ComboBox>(bar)[0].SelectedIndex = 1;

        Assert.Equal("Consolas", options.FontFamily);
        Assert.Equal(1, handedBack);
    }

    [Fact]
    public void EveryTextControlHandsFocusBack_NotJustTheFontPicker()
    {
        // A single control that forgot would be invisible in any test that only drove the font
        // picker, and the person would find it by typing into a size box.
        var manager = NewAttachedManager();
        int handedBack = 0;
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas"),
            returnFocus: () => handedBack++
        );
        manager.Select(ToolId.Type);

        foreach (var combo in ToolOptionsBarView.ControlsForTest<ComboBox>(bar))
            // Off whatever index it currently sits at, never onto it: ComboBox.SelectedIndex raises
            // nothing when the incoming value already equals its own, and the Weight picker starts on
            // index 1 (Regular), which is what made the first version of this test count six.
            combo.SelectedIndex = combo.SelectedIndex == 0 ? 1 : 0;
        foreach (var number in ToolOptionsBarView.ControlsForTest<NumberInput>(bar))
            number.Value = number.Value + 3;

        // Four combos and three number fields. The colour picker is driven by a popup this suite
        // cannot open, so it is not counted here.
        Assert.Equal(7, handedBack);
    }

    [Fact]
    public void TheStripSurvivesHavingNoFocusCallbackAtAll()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial"));
        manager.Select(ToolId.Type);

        ToolOptionsBarView.ControlsForTest<NumberInput>(bar)[0].Value = 30;

        Assert.Equal(30, ((TextOptionsViewModel)manager.Active.Options!).SizePt);
    }

    [Fact]
    public void TheBarRebuildsWhenTheToolChanges()
    {
        // Counted by control KIND, not by Root.Children. The band holds one wrapper per populated
        // strip, so a child count only ever answers "has options / has none" — it cannot tell one
        // tool's strip from another's, and a rebuild that produced the WRONG tool's controls would
        // leave it green. Brush and Crop are compared because their strips share no control kind:
        // Brush is a size field and three scrub fields, Crop is a
        // ratio combo, two number inputs and two check boxes and no scrub field at all.
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Brush);
        Assert.Equal(3, ToolOptionsBarView.ControlsForTest<ScrubField>(bar).Count);
        Assert.Empty(ToolOptionsBarView.ControlsForTest<ComboBox>(bar));
        Assert.Equal(4, ToolOptionsBarView.ControlsForTest<NumberInput>(bar).Count);

        manager.Select(ToolId.Crop);
        Assert.Empty(ToolOptionsBarView.ControlsForTest<ScrubField>(bar));
        Assert.Single(ToolOptionsBarView.ControlsForTest<ComboBox>(bar));
        Assert.Equal(2, ToolOptionsBarView.ControlsForTest<NumberInput>(bar).Count);

        manager.Select(ToolId.Hand);
        AssertChipOnly(bar);
    }

    [Fact]
    public void MovingTheSizeSliderMovesTheViewModel()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);

        ToolOptionsBarView.SetSizeForTest(bar, 123);

        Assert.Equal(123, ((BrushOptionsViewModel)manager.Active.Options!).Size);
    }

    [Fact]
    public void ABracketKeyResizeMovesTheSlider()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var options = (BrushOptionsViewModel)manager.Active.Options!;

        options.StepSize(+1);

        Assert.Equal(options.Size, ToolOptionsBarView.SizeForTest(bar), precision: 3);
    }

    [Fact]
    public void SwitchingAwayReleasesThePreviousPropertyChangedHandler()
    {
        var manager = NewAttachedManager();
        _ = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var brush = (BrushOptionsViewModel)manager.Active.Options!;

        // Brush and Eraser each hold their OWN BrushOptionsViewModel (ToolManager's own remarks), so
        // ten round trips back to Brush re-subscribe to this SAME instance ten times. A rebuild that
        // disposes its old subscription leaves exactly one handler standing; one that doesn't leaves
        // ten stacked on top of the one from the Select above.
        for (var i = 0; i < 10; i++)
        {
            manager.Select(ToolId.Eraser);
            manager.Select(ToolId.Brush);
        }

        Assert.Equal(1, SubscriberCount(brush));
    }

    [Fact]
    public void TheCropToolGetsItsAspectPresetAndBothModeToggles()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.Crop);

        var presets = Assert.Single(ToolOptionsBarView.ControlsForTest<ComboBox>(bar));
        Assert.Equal(["Original", "Free", "1:1", "4:5", "3:2", "16:9", "Custom"], presets.Items);
        Assert.Equal(
            ["Straighten", "Delete Cropped Pixels"],
            ToolOptionsBarView.ControlsForTest<CheckBox>(bar).Select(b => b.Text)
        );
    }

    [Fact]
    public void TickingDeleteCroppedPixelsReachesTheCropViewModel()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        Assert.False(crop.DeleteCroppedPixels);

        CheckBoxNamed(bar, "Delete Cropped Pixels").IsChecked = true;

        Assert.True(crop.DeleteCroppedPixels);
    }

    [Fact]
    public void TickingStraightenReachesTheCropViewModel()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;

        CheckBoxNamed(bar, "Straighten").IsChecked = true;

        Assert.True(crop.StraightenMode);
    }

    [Fact]
    public void TheAspectPresetGoesBothWays()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        var presets = ToolOptionsBarView.ControlsForTest<ComboBox>(bar)[0];

        presets.SelectedIndex = 5;
        Assert.Equal(AspectPreset.SixteenNine, crop.Preset);

        crop.Preset = AspectPreset.Square;
        Assert.Equal(2, presets.SelectedIndex);
    }

    [Fact]
    public void TheCustomFieldsShowOnlyUnderCustom_AndSwapTurnsTheRatio()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        var width = ToolOptionsBarView.ControlsForTest<NumberInput>(bar)[0];

        crop.Preset = AspectPreset.Square;
        Assert.False(width.Parent!.Visible);
        crop.Preset = AspectPreset.Custom;
        Assert.True(width.Parent!.Visible);

        Assert.Single(ToolOptionsBarView.ControlsForTest<Button>(bar), b => b.Text == "Swap").PerformClick();
        Assert.True(crop.Portrait);
    }

    [Fact]
    public void TheCustomRatioFieldsGoBothWays()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        var fields = ToolOptionsBarView.ControlsForTest<NumberInput>(bar);

        fields[0].Value = 7;
        fields[1].Value = 3;
        Assert.Equal(7.0, crop.CustomWidth);
        Assert.Equal(3.0, crop.CustomHeight);

        crop.CustomHeight = 5;
        Assert.Equal(5.0, fields[1].Value);
    }

    [Fact]
    public void ACustomRatioFieldWillNotGoToZeroAndSilentlyDropTheRatio()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        var width = ToolOptionsBarView.ControlsForTest<NumberInput>(bar)[0];
        // Moved off the floor first: the field's own no-op-on-equal guard would swallow a write of 0
        // against a view-model already sitting at 1, and the test would pass without the bound existing.
        width.Value = 7;
        Assert.Equal(7.0, crop.CustomWidth);

        width.Value = 0;

        Assert.Equal(1.0, crop.CustomWidth);
        // Unbounded, a zero width takes RatioFor to null, which degrades Custom to Free with nothing
        // on screen saying so.
        Assert.Equal(1.0, crop.RatioFor(AspectPreset.Custom));
    }

    [Fact]
    public void TheMoveToolGetsItsAutoSelectToggle()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        // Move is the manager's OWN starting tool, so a bar that never rebuilt would show this too.
        // Leaving and coming back makes the toggle a rebuild's result rather than the starting state.
        manager.Select(ToolId.Hand);
        manager.Select(ToolId.Move);
        var move = (MoveOptionsViewModel)manager.Active.Options!;

        CheckBoxNamed(bar, "Auto-Select").IsChecked = true;

        Assert.True(move.AutoSelect);
    }

    [Fact]
    public void SwitchingAwayFromCropReleasesItsPropertyChangedHandler()
    {
        var manager = NewAttachedManager();
        _ = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Crop);
        var crop = (CropOptionsViewModel)manager.Active.Options!;
        // CropToolController subscribes to its own options for the app's whole lifetime (its
        // constructor's remarks say why), so one handler stands even with the tool put away. The strip's
        // is the second.
        Assert.Equal(2, SubscriberCount(crop));

        manager.Select(ToolId.Hand);

        Assert.Equal(1, SubscriberCount(crop));
    }

    [Fact]
    public void ALiveTransformGestureFillsTheStripTheRailToolLeftEmpty()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Hand);
        AssertChipOnly(bar);

        gesture.Begin();

        var options = (TransformOptionsViewModel)gesture.Options!;
        var fields = ToolOptionsBarView.ControlsForTest<NumberInput>(bar);
        Assert.Equal(7, fields.Count);
        // The strip opens on the layer's own bounds (FakeTransformPort's 100x50), not on zeroes.
        Assert.Equal(100.0, options.Width, 6);
        Assert.Equal(100.0, fields[2].Value, 6);

        fields[4].Value = 30;
        Assert.Equal(30.0, options.AngleDegrees, 6);
    }

    [Fact]
    public void ALiveTransformGestureStripOpensWithAFreeTransformTitle()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Hand);

        gesture.Begin();

        var chip = Assert.IsType<Inline>(OptionsOf(bar).Children[0]);
        Assert.Equal(ToolOptionsBarView.ToolChipName, chip.Name);
        Assert.Equal("Free Transform", Assert.Single(chip.Children.OfType<Label>()).Text);
    }

    [Fact]
    public void TheNumbersGreyWhileTheFrameIsAQuad()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Hand);

        gesture.Begin();
        var options = (TransformOptionsViewModel)gesture.Options!;
        Assert.All(ToolOptionsBarView.ControlsForTest<NumberInput>(bar), f => Assert.True(f.Enabled));

        options.IsNumericEntryEnabled = false;
        Assert.All(ToolOptionsBarView.ControlsForTest<NumberInput>(bar), f => Assert.False(f.Enabled));

        gesture.HandleKey(Escape);
        gesture.Begin(TransformStartMode.Distort);
        var fields = ToolOptionsBarView.ControlsForTest<NumberInput>(bar);
        Assert.Equal(7, fields.Count);
        Assert.All(fields, f => Assert.False(f.Enabled));
    }

    [Fact]
    public void TheGestureStripDisplacesTheRailToolsOwn()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Crop);

        gesture.Begin();

        Assert.Empty(ToolOptionsBarView.ControlsForTest<ComboBox>(bar));
        Assert.Empty(ToolOptionsBarView.ControlsForTest<CheckBox>(bar));
        Assert.Equal(7, ToolOptionsBarView.ControlsForTest<NumberInput>(bar).Count);
    }

    [Fact]
    public void AGestureOverAMarqueeHidesTheCombineModes()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.MarqueeRect);
        Assert.Single(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));

        gesture.Begin();

        Assert.Empty(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));
    }

    [Fact]
    public void EndingTheGestureGivesTheRailToolItsStripBack()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Crop);
        gesture.Begin();

        gesture.HandleKey(Escape);

        Assert.Single(ToolOptionsBarView.ControlsForTest<ComboBox>(bar));
        Assert.Equal(2, ToolOptionsBarView.ControlsForTest<CheckBox>(bar).Count);
    }

    [Fact]
    public void EndingTheGestureReleasesTheStripsPropertyChangedHandler()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        _ = ToolOptionsBarView.Build(manager, gesture);
        gesture.Begin();
        var options = (TransformOptionsViewModel)gesture.Options!;
        // The controller's own handler and the strip's, both live while the gesture is.
        Assert.Equal(2, SubscriberCount(options));

        gesture.HandleKey(Escape);

        Assert.Equal(0, SubscriberCount(options));
    }

    [Fact]
    public void ADetachedBarStopsFollowingTheGesture()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Hand);

        bar.Attachment.Dispose();
        gesture.Begin();

        AssertChipOnly(bar);
    }

    private static Inline OptionsOf(ToolOptionsBar bar) => (Inline)bar.Root.Children[^1];

    private static void AssertChipOnly(ToolOptionsBar bar) =>
        Assert.Equal(ToolOptionsBarView.ToolChipName, Assert.Single(OptionsOf(bar).Children).Name);

    private static Control StripOf(ToolOptionsBar bar) =>
        bar.Root.Children.Single(c => c.Name == ToolOptionsBarView.OptionsStripName);

    public static TheoryData<ToolId> EveryTool => new(Enum.GetValues<ToolId>());

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void EveryToolsStripStartsWithItsChip(ToolId id)
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(id);

        Assert.Equal(ToolOptionsBarView.ToolChipName, OptionsOf(bar).Children[0].Name);
    }

    [Fact]
    public void AFixedAutoSelectLeavesTheMoveToolItsChip()
    {
        var manager = new ToolManager(
            new CommandDispatcher(),
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.None)
        );
        manager.Attach();
        Assert.True(Assert.IsType<MoveOptionsViewModel>(manager.Active.Options).AutoSelectFixed);

        var bar = ToolOptionsBarView.Build(manager);

        AssertChipOnly(bar);
    }

    private static (ToolManager Manager, ToolOptionsBar Bar, FakeEditorDocuments Docs, EditorDocument Doc) WithADocument()
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        var doc = new EditorDocument(new FakeDocumentSurface(), "a", post: a => a());
        docs.Add(doc);
        var bar = ToolOptionsBarView.Build(manager, viewSwitch: new DocumentViewSwitch(docs, _ => { }));
        return (manager, bar, docs, doc);
    }

    [Fact]
    public void DevelopModeEmptiesTheStripAndLayersModeRestoresIt()
    {
        var (manager, bar, _, doc) = WithADocument();
        manager.Select(ToolId.Brush);

        doc.ViewMode = DocumentViewMode.Develop;

        Assert.Empty(((ContainerControl)StripOf(bar)).Children);
        Assert.Contains(
            ToolOptionsBarView.ControlsForTest<Button>(bar),
            b => b.Text == ToolOptionsBarView.DevelopCommitText && b.Visible
        );

        doc.ViewMode = DocumentViewMode.Layers;

        Assert.Equal(ToolOptionsBarView.ToolChipName, ((ContainerControl)StripOf(bar)).Children[0].Name);
        Assert.Equal(3, ToolOptionsBarView.ScrubFieldCountForTest(bar));
    }

    [Fact]
    public void TheCompareSegments_ShowInDevelopOnly_AndFollowTheDocument()
    {
        var (_, bar, _, doc) = WithADocument();
        var compare = ToolOptionsBarView
            .ControlsForTest<SegmentedControl>(bar)
            .Single(c => c.Name == ToolOptionsBarView.CompareViewName);

        Assert.False(compare.Visible);

        doc.ViewMode = DocumentViewMode.Develop;

        Assert.True(compare.Visible);
        Assert.Equal(3, compare.Items.Count);
        Assert.Equal(0, compare.SelectedIndex);

        compare.SelectedIndex = 2;
        Assert.Equal(DevelopCompareView.SideBySide, doc.CompareView);

        doc.CompareView = DevelopCompareView.Split;
        Assert.Equal(1, compare.SelectedIndex);

        doc.ViewMode = DocumentViewMode.Layers;
        Assert.False(compare.Visible);
    }

    private static SegmentedControl CompareSegments(ToolOptionsBar bar) =>
        ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar).Single(c => c.Name == ToolOptionsBarView.CompareViewName);

    [Theory]
    [InlineData(0, DevelopCompareView.Single)]
    [InlineData(1, DevelopCompareView.Split)]
    [InlineData(2, DevelopCompareView.SideBySide)]
    public void EachCompareSegment_SetsItsViewOnTheDocument_AndFollowsIt(int index, DevelopCompareView view)
    {
        var (_, bar, _, doc) = WithADocument();
        doc.ViewMode = DocumentViewMode.Develop;
        var compare = CompareSegments(bar);
        compare.SelectedIndex = (index + 1) % 3;
        Assert.NotEqual(view, doc.CompareView);

        compare.SelectedIndex = index;
        Assert.Equal(view, doc.CompareView);

        compare.SelectedIndex = (index + 1) % 3;
        doc.CompareView = view;
        Assert.Equal(index, compare.SelectedIndex);
    }

    [Fact]
    public void TheCompareSegments_AreIconsNamedByTheirTooltips()
    {
        var (_, bar, _, _) = WithADocument();
        var compare = CompareSegments(bar);
        object? Field(string name) =>
            typeof(SegmentedControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(compare);

        Assert.Equal(["", "", ""], compare.Items);
        Assert.Equal(
            ["Single view", "Split before and after", "Before and after side by side"],
            (List<string?>)Field("_tooltips")!
        );
        Assert.Equal([IconKind.Square, IconKind.SquareSplitHorizontal, IconKind.Columns2], (List<IconKind?>)Field("_icons")!);
    }

    [Fact]
    public void TheClippingOverlayToggle_ShowsInDevelopOnly_AndFollowsTheDocument()
    {
        var (_, bar, _, doc) = WithADocument();
        var overlay = ToolOptionsBarView
            .ControlsForTest<Toggle>(bar)
            .Single(t => t.Name == ToolOptionsBarView.ClippingOverlayToggleName);

        Assert.False(overlay.Visible);

        doc.ViewMode = DocumentViewMode.Develop;

        Assert.True(overlay.Visible);
        Assert.False(overlay.IsOn);

        overlay.IsOn = true;
        Assert.True(doc.ClippingOverlay);

        doc.ClippingOverlay = false;
        Assert.False(overlay.IsOn);

        doc.ViewMode = DocumentViewMode.Layers;
        Assert.False(overlay.Visible);
    }

    [Fact]
    public void OnlyTheActiveDocumentsViewModeRebuildsTheStrip()
    {
        var (manager, bar, docs, first) = WithADocument();
        manager.Select(ToolId.Brush);
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "b", post: a => a()));
        var strip = StripOf(bar);

        first.ViewMode = DocumentViewMode.Develop;

        Assert.Same(strip, StripOf(bar));
    }

    [Fact]
    public void TheStripStartsWithTheToolsNameAndIsPaddedOffTheEdge()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);

        var options = OptionsOf(bar);
        var chip = Assert.IsAssignableFrom<Control>(options.Children[0]);
        Assert.Equal(ToolOptionsBarView.ToolChipName, chip.Name);
        Assert.Contains(ToolOptionsBarView.ControlsForTest<Label>(bar), l => l.Text == "Brush");
        Assert.Equal(ThemeManager.Current.SpacingMd, options.Padding.Left);
    }

    [Fact]
    public void BrushSizeIsAPixelFieldAndEveryScrubFieldShowsItsValue()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);

        var size = Assert.Single(ToolOptionsBarView.ControlsForTest<ValueField>(bar));
        var scrubs = ToolOptionsBarView.ControlsForTest<ScrubField>(bar);
        Assert.Equal("20 px", size.Text); // Size, BrushOptionsViewModel's default
        Assert.Equal(3, scrubs.Count); // Hardness, Opacity, Flow
        Assert.Equal("100%", scrubs[0].Text); // Hardness 1.0
    }

    [Fact]
    public void TypingAHardnessValueMovesTheViewModel()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var hardness = ToolOptionsBarView.ControlsForTest<ScrubField>(bar)[0];

        hardness.SetTextForHostTest("40%");
        hardness.BlurForHostTest();

        Assert.Equal(0.4, ((BrushOptionsViewModel)manager.Active.Options!).Hardness, 3);
    }

    [Fact]
    public void SeparatorsSplitTheBrushGroups()
    {
        // After the chip, and between Size · Hardness and Opacity · Flow.
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        Assert.Equal(2, ToolOptionsBarView.ControlsForTest<Divider>(bar).Count);
    }

    [Fact]
    public void TheTypeColourIsASwatchWithoutAHexField()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Type);
        Assert.False(Assert.Single(ToolOptionsBarView.ControlsForTest<ColorPicker>(bar)).ShowHexInput);
    }

    [Fact]
    public void ATransformFieldShowsTwoDecimalsAndNeverWritesItsRoundingBack()
    {
        var manager = NewAttachedManager();
        var gesture = NewGesture();
        var bar = ToolOptionsBarView.Build(manager, gesture);
        manager.Select(ToolId.Hand);
        gesture.Begin();
        var options = (TransformOptionsViewModel)gesture.Options!;
        options.Width = 300.00000000000006;
        var width = ToolOptionsBarView.ControlsForTest<ValueField>(bar)[2];

        Assert.Equal("300.00", width.Text);
        width.BlurForHostTest();
        Assert.Equal(300.00000000000006, options.Width);
    }

    [Fact]
    public void AScrubFieldsEnterAndEscape_HandFocusBackToTheCanvas()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        int returned = 0;
        using var scope = CanvasFocus.Register(bar.Root, () => returned++);
        var hardness = ToolOptionsBarView.ControlsForTest<ScrubField>(bar)[0];

        hardness.SubmitForHostTest();
        Assert.Equal(1, returned);

        hardness.CancelForHostTest();
        Assert.Equal(2, returned);
    }

    [Fact]
    public void AScrubHandsFocusBackWhenItEnds_CommittedOrEscaped()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        int returned = 0;
        using var scope = CanvasFocus.Register(bar.Root, () => returned++);
        var hardness = ToolOptionsBarView.ControlsForTest<ScrubField>(bar)[0];

        ScrubLeft(hardness, 40);
        ReleaseScrub(hardness);
        Assert.Equal(1, returned);

        ScrubLeft(hardness, 40);
        EscapeScrub(hardness);
        Assert.Equal(2, returned);
    }

    [Fact]
    public void AnEscapedScrub_PutsTheBrushBackWhereItWas()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var brush = (BrushOptionsViewModel)manager.Active.Options!;
        var hardness = ToolOptionsBarView.ControlsForTest<ScrubField>(bar)[0];

        // Ten 4 px steps of 0.01 to the left of the default 1.0.
        ScrubLeft(hardness, 40);
        Assert.Equal(0.9, brush.Hardness, 3);

        EscapeScrub(hardness);

        Assert.Equal(1.0, brush.Hardness, 3);
        Assert.Equal(1.0, hardness.Value, 3);
    }

    [Fact]
    public void TextThatStillReadsAsTheHardness_WritesNoRoundingBack()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Brush);
        var brush = (BrushOptionsViewModel)manager.Active.Options!;
        var hardness = ToolOptionsBarView.ControlsForTest<ScrubField>(bar)[0];
        brush.Hardness = 0.123;
        Assert.Equal("12%", hardness.Text);

        hardness.BlurForHostTest();

        Assert.Equal(0.123, brush.Hardness);
    }

    [Fact]
    public void TheModeSegmentsShowTheirGlyphs_AndNameTheirModesInTooltips()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);

        manager.Select(ToolId.MarqueeRect);

        var modes = Assert.Single(ToolOptionsBarView.ControlsForTest<SegmentedControl>(bar));
        Assert.Equal<IconKind?>(
            [IconKind.Square, IconKind.SquaresUnite, IconKind.SquaresSubtract, IconKind.SquaresIntersect],
            SegmentList<IconKind?>(modes, "_icons")
        );
        Assert.Equal<string?>(
            ["New selection", "Add to selection", "Subtract from selection", "Intersect with selection"],
            SegmentList<string?>(modes, "_tooltips")
        );
    }

    [Fact]
    public void ThePencilsTipPreviewStaysHard_WhateverItsHardnessSays()
    {
        var manager = NewAttachedManager();
        var bar = ToolOptionsBarView.Build(manager);
        manager.Select(ToolId.Pencil);
        var pencil = (BrushOptionsViewModel)manager.Active.Options!;

        pencil.Hardness = 0.3;
        Assert.Equal(1.0, Assert.Single(ToolOptionsBarView.ControlsForTest<BrushTipPreview>(bar)).Hardness);

        // A rebuilt strip reads the pencil's 0.3 afresh.
        manager.Select(ToolId.Brush);
        manager.Select(ToolId.Pencil);
        Assert.Equal(1.0, Assert.Single(ToolOptionsBarView.ControlsForTest<BrushTipPreview>(bar)).Hardness);
    }

    // ScrubField's pointer handlers are protected and its move and key seams internal to Win32UI.
    private static void CallScrub(ScrubField field, string method, Type[] types, params object[] args) =>
        typeof(ScrubField).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, types)!.Invoke(field, args);

    private static void ScrubLeft(ScrubField field, int pixels)
    {
        CallScrub(field, "OnMouseDown", [typeof(MouseButton), typeof(int), typeof(int)], MouseButton.Left, 100, 10);
        CallScrub(
            field,
            "ScrubMoveForTest",
            [typeof(int), typeof(int), typeof(bool), typeof(bool)],
            100 - pixels,
            10,
            false,
            false
        );
    }

    private static void ReleaseScrub(ScrubField field) =>
        CallScrub(field, "OnMouseUp", [typeof(MouseButton), typeof(int), typeof(int)], MouseButton.Left, 60, 10);

    private static void EscapeScrub(ScrubField field) =>
        CallScrub(field, "KeyDownForTest", [typeof(int), typeof(bool)], 0x1B, false);

    // SegmentedControl keeps its segments' icons and tips private to Win32UI.
    private static List<T> SegmentList<T>(SegmentedControl control, string field) =>
        (List<T>)typeof(SegmentedControl).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(control)!;

    private static readonly KeyChord Escape = new(0x1B, false, false, false);

    private static FreeTransformController NewGesture() =>
        new(() => new FakeTransformPort(), () => new LayerId(1), () => new FakeSelectionPort { HasSelection = false });

    private static CheckBox CheckBoxNamed(ToolOptionsBar bar, string text) =>
        ToolOptionsBarView.ControlsForTest<CheckBox>(bar).Single(b => b.Text == text);

    private static int SubscriberCount(ObservableObject model)
    {
        var field = typeof(ObservableObject).GetField(
            nameof(ObservableObject.PropertyChanged),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var handler = (PropertyChangedEventHandler?)field!.GetValue(model);
        return handler?.GetInvocationList().Length ?? 0;
    }

    // The band's width in the 1800 x 1300 Surfaces capture, from x 272 to x 1468.
    private const int CapturedBandWidth = 1196;

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void EveryStripFitsBesideTheSwitcherAtTheCapturedWidth(ToolId id)
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "a", post: a => a()));
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"),
            editGradient: _ => { },
            viewSwitch: new DocumentViewSwitch(docs, _ => { }),
            trailing: LayoutButtonStandIn()
        );
        manager.Select(id);

        var root = bar.Root;
        root.Measure(new Size(CapturedBandWidth, root.Height));
        root.Layout!.Arrange(root.Children, new Rectangle(0, 0, CapturedBandWidth, root.Height), root.Padding);
        var options = (ContainerControl)StripOf(bar);
        options.Layout!.Arrange(options.Children, new Rectangle(0, 0, options.Width, options.Height), options.Padding);
        int limit = root.Children.Where(c => c != options).Min(c => c.X);

        foreach (var child in options.Children)
        {
            int right = options.X + child.X + child.Width;
            Assert.True(
                right <= limit,
                $"{id}: the {child.GetType().Name} '{child.Name}' ends at {right}, the layout button starts at {limit}"
            );
        }
    }

    // The band at the 1024 x 640 minimum window: the client width, 1024 less the frame.
    private const int MinimumWindowBandWidth = 1008;

    [Theory]
    [InlineData(new[] { 50, 50, 50 }, 10, 170, 20, 3)]
    [InlineData(new[] { 50, 50, 50 }, 10, 169, 20, 2)]
    [InlineData(new[] { 50, 50, 50 }, 10, 140, 20, 2)]
    [InlineData(new[] { 50, 50, 50 }, 10, 139, 20, 1)]
    [InlineData(new[] { 50, 50, 50 }, 10, 10, 20, 1)]
    [InlineData(new[] { 50, 0, 50 }, 10, 110, 20, 3)]
    public void TheStripKeepsTheLongestPrefixThatFitsBesideTheOverflowButton(
        int[] widths,
        int gap,
        int available,
        int overflowWidth,
        int expected
    ) => Assert.Equal(expected, ToolOptionsBarView.KeepCount(widths, gap, available, overflowWidth));

    [Theory]
    [InlineData(ToolId.Type, "opt:Leading")]
    [InlineData(ToolId.Shapes, "opt:Corner radius")]
    public void AtTheMinimumWindow_OptionsThatDoNotFitMoveIntoTheOverflowMenu(ToolId id, string overflowed)
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "a", post: a => a()));
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"),
            editGradient: _ => { },
            viewSwitch: new DocumentViewSwitch(docs, _ => { }),
            trailing: LayoutButtonStandIn()
        );
        manager.Select(id);

        var root = bar.Root;
        root.Measure(new Size(MinimumWindowBandWidth, root.Height));
        root.Layout!.Arrange(root.Children, new Rectangle(0, 0, MinimumWindowBandWidth, root.Height), root.Padding);
        var options = (ContainerControl)StripOf(bar);
        ToolOptionsBarView.ReflowForTest(bar);
        options.Layout!.Arrange(options.Children, new Rectangle(0, 0, options.Width, options.Height), options.Padding);
        int limit = root.Children.Where(c => c != options).Min(c => c.X);

        foreach (var child in options.Children.Where(c => c.Visible))
        {
            int right = options.X + child.X + child.Width;
            Assert.True(right <= limit, $"{id}: '{child.Name}' ends at {right}, the band's right group starts at {limit}");
        }
        Assert.Equal(ToolOptionsBarView.OverflowButtonName, options.Children[^1].Name);
        Assert.IsNotType<Divider>(options.Children[^2]);
        Assert.Contains(ToolOptionsBarView.OverflowedForTest(bar), c => c.Name == overflowed);
        Assert.DoesNotContain(options.Children, c => c.Name == overflowed);
    }

    [Fact]
    public void WhenEveryOptionFits_ThereIsNoOverflowButton()
    {
        var manager = NewAttachedManager();
        var docs = new FakeEditorDocuments();
        docs.Add(new EditorDocument(new FakeDocumentSurface(), "a", post: a => a()));
        var bar = ToolOptionsBarView.Build(
            manager,
            fonts: new FakeFontCatalog("Arial", "Consolas", "Segoe UI"),
            viewSwitch: new DocumentViewSwitch(docs, _ => { }),
            trailing: LayoutButtonStandIn()
        );
        manager.Select(ToolId.Brush);

        var root = bar.Root;
        root.Measure(new Size(MinimumWindowBandWidth, root.Height));
        root.Layout!.Arrange(root.Children, new Rectangle(0, 0, MinimumWindowBandWidth, root.Height), root.Padding);
        ToolOptionsBarView.ReflowForTest(bar);

        Assert.DoesNotContain(((ContainerControl)StripOf(bar)).Children, c => c.Name == ToolOptionsBarView.OverflowButtonName);
        Assert.Empty(ToolOptionsBarView.OverflowedForTest(bar));
    }

    // LayoutMenuView.BuildStripItem's footprint: it needs a whole workspace, and only its width matters here.
    private static Inline LayoutButtonStandIn()
    {
        var group = new Inline { Padding = Padding.Zero with { Left = ThemeManager.Current.SpacingSm } };
        group.Add(new Button { Width = EditorMetrics.IconButton, Height = EditorMetrics.IconButton });
        return group;
    }
}
