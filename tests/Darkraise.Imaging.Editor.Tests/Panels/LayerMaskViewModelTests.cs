using System.Reflection;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// The five mask operations (doc 02 §Layer operations, spec §3.7) and the layer-versus-mask focus
/// state (spec §3.8) that decides which surface a brush stroke targets (spec §3.9).
/// </summary>
public sealed class LayerMaskViewModelTests
{
    private static readonly LayerId A = new(1);
    private static readonly LayerId B = new(2);

    private static LayerRowInfo RowWithoutMask(LayerId id) =>
        new(
            id,
            LayerId.Root,
            0,
            $"layer {id.Value}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false
        );

    private static LayerRowInfo RowWithMask(LayerId id, bool enabled, bool linked) =>
        new(
            id,
            LayerId.Root,
            0,
            $"layer {id.Value}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: true,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false,
            MaskEnabled: enabled,
            MaskLinked: linked
        );

    /// <summary>
    /// The brief's sketch calls NewModel(rows: [...]) and returns (model, edit) — reusing the real fakes
    /// (FakeLayerTreeSource, FakeLayerEditPort) that LayersPanelViewModelTests and ClipToBelowTests
    /// already exercise, rather than inventing new ones. The tree is returned too, standing in for the
    /// sketch's parameterless ReprojectWith: a test reprojects by calling tree.Publish again directly.
    /// </summary>
    private static (
        LayersPanelViewModel Model,
        FakeLayerEditPort Edit,
        FakeLayerTreeSource Tree
    ) NewModel(IEnumerable<LayerRowInfo> rows)
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        var model = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([.. rows]);
        return (model, edit, tree);
    }

    /// <summary>
    /// SetLayerMaskStateCommand exposes neither Id, Enabled, nor Linked publicly (unlike
    /// DuplicateLayersCommand.Ids or UngroupCommand.GroupId — no public accessor was added here,
    /// because this task adds no engine code). Reflection is the only way to look inside the exact
    /// command the view-model issued, matching ClipToBelowTests.Unpack's precedent for
    /// SetLayerPropertiesCommand.
    /// </summary>
    private static (LayerId Target, bool? Enabled, bool? Linked) UnpackMaskState(
        DocumentCommand command
    )
    {
        var cmd = Assert.IsType<SetLayerMaskStateCommand>(command);
        var fields = typeof(SetLayerMaskStateCommand).GetFields(
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var idField = fields.Single(f => f.FieldType == typeof(LayerId));
        var enabledField = fields.Single(f =>
            f.FieldType == typeof(bool?) && f.Name.Contains("Enabled")
        );
        var linkedField = fields.Single(f =>
            f.FieldType == typeof(bool?) && f.Name.Contains("Linked")
        );
        return (
            (LayerId)idField.GetValue(cmd)!,
            (bool?)enabledField.GetValue(cmd),
            (bool?)linkedField.GetValue(cmd)
        );
    }

    [Fact]
    public async Task AddMaskAsync_IssuesAddLayerMaskForEverySelectedRow()
    {
        var (model, edit, _) = NewModel([RowWithoutMask(A), RowWithoutMask(B)]);
        using var _model = model;
        model.Select(A, additive: false);
        model.Select(B, additive: true);

        await model.AddMaskAsync(
            new MaskInitialContent.RevealAll(),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, edit.Commands.OfType<AddLayerMaskCommand>().Count());
    }

    [Fact]
    public async Task AddMaskAsync_WithNothingSelected_Refuses()
    {
        var (model, edit, _) = NewModel([RowWithoutMask(A)]);
        using var _model = model;

        var result = await model.AddMaskAsync(
            new MaskInitialContent.RevealAll(),
            TestContext.Current.CancellationToken
        );

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Commands);
        Assert.Empty(edit.Log); // no history group was opened for nothing to do
    }

    [Fact]
    public async Task DeleteMaskAsync_IssuesDeleteLayerMaskForEverySelectedRow()
    {
        var (model, edit, _) = NewModel([
            RowWithMask(A, enabled: true, linked: true),
            RowWithMask(B, enabled: true, linked: true),
        ]);
        using var _model = model;
        model.Select(A, additive: false);
        model.Select(B, additive: true);

        await model.DeleteMaskAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, edit.Commands.OfType<DeleteLayerMaskCommand>().Count());
    }

    [Fact]
    public async Task DeleteMaskAsync_WithNothingSelected_Refuses()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;

        var result = await model.DeleteMaskAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Commands);
    }

    [Fact]
    public async Task ApplyMaskAsync_IssuesApplyLayerMaskForEverySelectedRow()
    {
        var (model, edit, _) = NewModel([
            RowWithMask(A, enabled: true, linked: true),
            RowWithMask(B, enabled: true, linked: true),
        ]);
        using var _model = model;
        model.Select(A, additive: false);
        model.Select(B, additive: true);

        await model.ApplyMaskAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, edit.Commands.OfType<ApplyLayerMaskCommand>().Count());
    }

    [Fact]
    public async Task ApplyMaskAsync_WithNothingSelected_Refuses()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;

        var result = await model.ApplyMaskAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Commands);
    }

    [Fact]
    public async Task ToggleMaskEnabledAsync_SendsTheOppositeOfTheCurrentState()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        await model.ToggleMaskEnabledAsync(TestContext.Current.CancellationToken);

        var (target, enabled, linked) = UnpackMaskState(Assert.Single(edit.Commands));
        Assert.Equal(A, target);
        Assert.False(enabled);
        Assert.Null(linked); // untouched
    }

    [Fact]
    public async Task ToggleMaskEnabledAsync_WhenCurrentlyDisabled_SendsTrue()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: false, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        await model.ToggleMaskEnabledAsync(TestContext.Current.CancellationToken);

        var (_, enabled, linked) = UnpackMaskState(Assert.Single(edit.Commands));
        Assert.True(enabled);
        Assert.Null(linked);
    }

    [Fact]
    public async Task ToggleMaskLinkedAsync_SendsTheOppositeOfTheCurrentState()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        await model.ToggleMaskLinkedAsync(TestContext.Current.CancellationToken);

        var (target, enabled, linked) = UnpackMaskState(Assert.Single(edit.Commands));
        Assert.Equal(A, target);
        Assert.Null(enabled); // untouched
        Assert.False(linked);
    }

    [Fact]
    public async Task ToggleMaskEnabledAsync_WithNothingSelected_Refuses()
    {
        var (model, edit, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;

        var result = await model.ToggleMaskEnabledAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Empty(edit.Commands);
    }

    /// <summary>
    /// The controller's ruling for this task: a mixed-state selection moves as one decision read from
    /// the first selected row, not a per-row inversion — because the menu row that will call this
    /// (built in a later task) is labelled from the first selected row's state ("Disable Layer Mask" /
    /// "Enable Layer Mask"), and a per-row inversion would make that label a lie for a mixed selection.
    /// A is selected first with its mask enabled; B is selected second with its mask already disabled.
    /// Per-row inversion would send B's negation (true) rather than A's (false), so this discriminates
    /// the ruled-on semantics from the alternative the plain single-row tests above cannot rule out.
    /// </summary>
    [Fact]
    public async Task ToggleMaskEnabledAsync_WithAMixedSelection_SendsTheFirstRowsNegationToEveryRow()
    {
        var (model, edit, _) = NewModel([
            RowWithMask(A, enabled: true, linked: true),
            RowWithMask(B, enabled: false, linked: true),
        ]);
        using var _model = model;
        model.Select(A, additive: false);
        model.Select(B, additive: true);

        await model.ToggleMaskEnabledAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, edit.Commands.Count);
        var (firstTarget, firstEnabled, firstLinked) = UnpackMaskState(edit.Commands[0]);
        var (secondTarget, secondEnabled, secondLinked) = UnpackMaskState(edit.Commands[1]);
        Assert.Equal(A, firstTarget);
        Assert.Equal(B, secondTarget);
        // Both carry A's negation (false), not B's own negation (true) nor B's own current value.
        Assert.False(firstEnabled);
        Assert.False(secondEnabled);
        Assert.Null(firstLinked); // untouched
        Assert.Null(secondLinked);
    }

    /// <summary>The Linked counterpart of the mixed-selection test above.</summary>
    [Fact]
    public async Task ToggleMaskLinkedAsync_WithAMixedSelection_SendsTheFirstRowsNegationToEveryRow()
    {
        var (model, edit, _) = NewModel([
            RowWithMask(A, enabled: true, linked: true),
            RowWithMask(B, enabled: true, linked: false),
        ]);
        using var _model = model;
        model.Select(A, additive: false);
        model.Select(B, additive: true);

        await model.ToggleMaskLinkedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, edit.Commands.Count);
        var (firstTarget, firstEnabled, firstLinked) = UnpackMaskState(edit.Commands[0]);
        var (secondTarget, secondEnabled, secondLinked) = UnpackMaskState(edit.Commands[1]);
        Assert.Equal(A, firstTarget);
        Assert.Equal(B, secondTarget);
        // Both carry A's negation (false), not B's own negation (true) nor B's own current value.
        Assert.False(firstLinked);
        Assert.False(secondLinked);
        Assert.Null(firstEnabled); // untouched
        Assert.Null(secondEnabled);
    }

    [Fact]
    public void SetFocus_MovesFocusToTheMask()
    {
        var (model, _, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        model.SetFocus(A, MaskFocus.Mask);

        Assert.Equal(MaskFocus.Mask, model.ActiveFocus);
    }

    [Fact]
    public void SetFocus_OnARowWithoutAMask_StaysAtLayer()
    {
        // The SetFocus-side half of the guard: a caller cannot put the panel into a state Refresh
        // would otherwise have to clean up.
        var (model, _, _) = NewModel([RowWithoutMask(A)]);
        using var _model = model;
        model.Select(A, additive: false);

        model.SetFocus(A, MaskFocus.Mask);

        Assert.Equal(MaskFocus.Layer, model.ActiveFocus);
    }

    [Fact]
    public void FocusResetsToLayer_WhenTheMaskGoesAway()
    {
        // The row is reprojected on every revision. A row that had focus on its mask and now reports
        // HasMask false must not keep pointing at a mask that is gone — the CurvesEditorState.ActiveChannel
        // staleness v0.7b's findings recorded, fixed at the point it would otherwise be introduced.
        var (model, _, tree) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);
        model.SetFocus(A, MaskFocus.Mask);
        Assert.Equal(MaskFocus.Mask, model.ActiveFocus); // precondition

        tree.Publish([RowWithoutMask(A)]);

        Assert.Equal(MaskFocus.Layer, model.ActiveFocus);
    }

    private static LayerRowInfo AdjustmentRow(LayerId id, bool hasMask) =>
        new(
            id,
            LayerId.Root,
            0,
            $"adjustment {id.Value}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: hasMask,
            ClipsToBelow: false,
            EffectCount: 0,
            IsGroup: false,
            Adjustment: AdjustmentKind.Curves,
            MaskEnabled: hasMask,
            MaskLinked: hasMask
        );

    [Fact]
    public void ActivePaintTarget_FollowsTheFocusToTheMask()
    {
        var (model, _, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);
        model.SetFocus(A, MaskFocus.Mask);

        Assert.Equal(PaintTargetKind.LayerMask, model.ActivePaintTarget);
    }

    [Fact]
    public void ActivePaintTarget_FollowsTheFocusToThePixels()
    {
        var (model, _, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        Assert.Equal(MaskFocus.Layer, model.ActiveFocus); // precondition
        Assert.Equal(PaintTargetKind.LayerPixels, model.ActivePaintTarget);
    }

    [Fact]
    public void ActivePaintTarget_OnAnAdjustmentLayer_RedirectsToTheMask_WhateverTheFocusSays()
    {
        // doc 05 §Targets, binding: an adjustment layer has no pixels to paint, so the tool redirects.
        var (model, _, _) = NewModel([AdjustmentRow(A, hasMask: true)]);
        using var _model = model;
        model.Select(A, additive: false);

        Assert.Equal(MaskFocus.Layer, model.ActiveFocus); // precondition: the focus says pixels
        Assert.Equal(PaintTargetKind.LayerMask, model.ActivePaintTarget);
    }

    [Fact]
    public void ActivePaintTarget_OnAnAdjustmentWithNoMask_StaysOnThePixels()
    {
        // A document written before this version carries adjustments with no mask, and is not migrated
        // on open. The engine refuses the pixel stroke with a message the status bar shows.
        var (model, _, _) = NewModel([AdjustmentRow(A, hasMask: false)]);
        using var _model = model;
        model.Select(A, additive: false);

        Assert.Equal(PaintTargetKind.LayerPixels, model.ActivePaintTarget);
    }

    [Fact]
    public void ActivePaintTarget_IsThePixels_WhenNothingIsSelected()
    {
        var (model, _, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;

        Assert.Equal(PaintTargetKind.LayerPixels, model.ActivePaintTarget);
    }

    [Fact]
    public void ActiveFocus_IsLayer_WhenNothingIsSelected()
    {
        var (model, _, _) = NewModel([RowWithMask(A, enabled: true, linked: true)]);
        using var _model = model;

        Assert.Equal(MaskFocus.Layer, model.ActiveFocus);
    }

    [Fact]
    public void ActiveFocus_TracksTheFirstSelectedRow()
    {
        var (model, _, _) = NewModel([
            RowWithMask(A, enabled: true, linked: true),
            RowWithMask(B, enabled: true, linked: true),
        ]);
        using var _model = model;
        model.Select(A, additive: false);
        model.SetFocus(A, MaskFocus.Mask);
        model.Select(B, additive: true);

        // A is still the first selected id, so its focus is what ActiveFocus reports.
        Assert.Equal(MaskFocus.Mask, model.ActiveFocus);
    }
}
