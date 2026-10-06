using System.Collections.Immutable;
using System.Reflection;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class LayersPanelViewModelTests
{
    private static LayerRowInfo Row(
        uint id,
        bool visible = true,
        bool isGroup = false,
        bool hasMask = false,
        ulong version = 0
    ) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            $"layer {id}",
            visible,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: hasMask,
            ClipsToBelow: false,
            EffectCount: 0,
            isGroup,
            ContentVersion: version
        );

    [Fact]
    public void Construction_ProjectsTheRowsThatAlreadyExist()
    {
        var tree = new FakeLayerTreeSource();
        tree.Publish([Row(1), Row(2)]); // a panel opened onto an already-loaded document

        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);

        Assert.Equal([new LayerId(1), new LayerId(2)], vm.Rows.Select(r => r.Id));
    }

    [Fact]
    public void Refresh_KeepsSelectionByIdWhenRowsReorder()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2), Row(3)]);
        vm.Select(new LayerId(3), additive: false);

        tree.Publish([Row(3), Row(1), Row(2)]); // the user dragged layer 3 to the top

        Assert.Equal([new LayerId(3)], vm.SelectedIds.ToArray());
        Assert.True(vm.Rows[0].IsSelected); // index-based selection would now highlight layer 1
        Assert.Equal([new LayerId(3), new LayerId(1), new LayerId(2)], vm.Rows.Select(r => r.Id));
    }

    [Fact]
    public void Refresh_DropsSelectionForLayersThatVanished()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(new LayerId(1), additive: false);
        vm.Select(new LayerId(2), additive: true);

        tree.Publish([Row(2)]);

        // A stale id here becomes a DeleteLayersCommand against a layer the engine no longer has.
        Assert.Equal([new LayerId(2)], vm.SelectedIds.ToArray());
        Assert.Equal([new LayerId(2)], vm.Rows.Select(r => r.Id));
    }

    [Fact]
    public void Refresh_RaisesSelectedIdsWhenASelectedLayerVanishes()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(new LayerId(1), additive: false);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        tree.Publish([Row(2)]);

        // Without this the view never learns the selected layer was deleted under it.
        Assert.Contains("SelectedIds", raised);
    }

    [Fact]
    public void Refresh_DoesNotRaiseSelectedIdsWhenTheSelectionSurvives()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(new LayerId(1), additive: false);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        tree.Publish([Row(2), Row(1)]); // reordered, nothing dropped

        Assert.DoesNotContain("SelectedIds", raised);
    }

    [Fact]
    public void SelectedIds_IsASnapshotNotTheLiveList()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(new LayerId(1), additive: false);

        var before = vm.SelectedIds;
        vm.Select(new LayerId(2), additive: true);

        // A live handout mutates under a caller that captured it, and under any binding holding it.
        Assert.Single(before);
        Assert.Equal(2, vm.SelectedIds.Count);
    }

    [Fact]
    public void Refresh_InsertsANewRowAtItsRealPosition()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);

        // New Layer lands on top, so the new row arrives at a non-final index — appending instead
        // of inserting is identical for every grow-at-the-end or shrink case.
        tree.Publish([Row(3), Row(1), Row(2)]);

        Assert.Equal([new LayerId(3), new LayerId(1), new LayerId(2)], vm.Rows.Select(r => r.Id));
    }

    [Fact]
    public void Refresh_RaisesOnlyForRowsWhoseInfoActuallyChanged()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        var raised = new List<string?>();
        foreach (var row in vm.Rows)
            row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        tree.Publish([Row(1), Row(2, visible: false)]);

        Assert.Equal(["Info", "Name", "IsVisible"], raised);
    }

    [Fact]
    public void Select_AdditivelyTogglesARowThatIsAlreadySelected()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);

        vm.Select(new LayerId(1), additive: false);
        vm.Select(new LayerId(2), additive: true);
        vm.Select(new LayerId(1), additive: true);

        Assert.Equal([new LayerId(2)], vm.SelectedIds.ToArray());
        Assert.False(vm.Rows[0].IsSelected);
    }

    [Fact]
    public void Dispose_UnsubscribesFromTheTreeSource()
    {
        var tree = new FakeLayerTreeSource();
        var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1)]);

        vm.Dispose();
        tree.Publish([Row(1), Row(2)]);

        Assert.False(tree.HasSubscribers);
        Assert.Single(vm.Rows);
    }

    [Fact]
    public async Task Solo_IssuesOneHistoryGroupAroundEveryChange()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2), Row(3)]);

        await vm.ToggleVisibilityAsync(
            new LayerId(2),
            alt: true,
            TestContext.Current.CancellationToken
        );

        // Ungrouped, this would be two undo entries for one Alt-click.
        Assert.Equal(
            [
                "group:Solo Layer",
                "cmd:SetLayerPropertiesCommand",
                "cmd:SetLayerPropertiesCommand",
                "endgroup",
            ],
            edit.Log
        );
    }

    [Fact]
    public async Task Solo_WithNothingWorthChanging_OpensNoHistoryGroup()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);

        await vm.ToggleVisibilityAsync(
            new LayerId(1),
            alt: true,
            TestContext.Current.CancellationToken
        );

        // A lone layer has no siblings to hide or restore, so an empty undo entry must not be
        // pushed onto the history log.
        Assert.Empty(edit.Log);
    }

    [Fact]
    public async Task PlainVisibilityToggle_IssuesOneUngroupedCommand()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2)]);

        await vm.ToggleVisibilityAsync(
            new LayerId(2),
            alt: false,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(["cmd:SetLayerPropertiesCommand"], edit.Log);
    }

    [Fact]
    public async Task PlainVisibilityToggle_OnAnUnknownLayer_IssuesNothing()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2)]);

        var result = await vm.ToggleVisibilityAsync(
            new LayerId(99),
            alt: false,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(edit.Log);
        Assert.True(result.Succeeded); // nothing was attempted, so nothing failed
    }

    [Fact]
    public async Task PlainVisibilityToggle_ReturnsTheEngineFailure()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("LayerLocked", "pixels locked")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);

        var result = await vm.ToggleVisibilityAsync(
            new LayerId(1),
            alt: false,
            TestContext.Current.CancellationToken
        );

        // Document.ExecuteCoreAsync turns a ImagingException into CommandResult.Fail, so
        // discarding the result makes a click on a locked layer a silent no-op.
        Assert.False(result.Succeeded);
        Assert.Equal("LayerLocked", result.Failure!.Code);
    }

    [Fact]
    public async Task Solo_StopsAtTheFirstFailure()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("LayerLocked", "pixels locked")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2), Row(3)]);

        var result = await vm.ToggleVisibilityAsync(
            new LayerId(2),
            alt: true,
            TestContext.Current.CancellationToken
        );

        Assert.False(result.Succeeded);
        // Carrying on would commit half a solo as one undo entry.
        Assert.Equal(["group:Solo Layer", "cmd:SetLayerPropertiesCommand", "endgroup"], edit.Log);
    }

    [Fact]
    public async Task DeleteSelected_ReturnsTheEngineFailure()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("UnknownLayer", "gone")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);
        vm.Select(new LayerId(1), additive: false);

        var result = await vm.DeleteSelectedAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal("UnknownLayer", result.Failure!.Code);
    }

    [Fact]
    public async Task PropertyEdits_ReturnTheEngineFailure()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("PassThroughOnNonGroup", "not a group")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);
        var ct = TestContext.Current.CancellationToken;

        Assert.False((await vm.SetOpacityAsync(new LayerId(1), 50, ct)).Succeeded);
        Assert.False((await vm.SetBlendAsync(new LayerId(1), BlendMode.Multiply, ct)).Succeeded);
        Assert.False((await vm.RenameAsync(new LayerId(1), "renamed", ct)).Succeeded);
    }

    [Fact]
    public async Task DeleteSelected_IssuesASingleDeleteLayersCommand()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2), Row(3)]);
        vm.Select(new LayerId(1), additive: false);
        vm.Select(new LayerId(2), additive: true);

        await vm.DeleteSelectedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["cmd:DeleteLayersCommand"], edit.Log); // DeleteLayersCommand is plural
    }

    [Fact]
    public async Task DeleteSelected_WithAnEmptySelection_IssuesNothing()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);

        var result = await vm.DeleteSelectedAsync(TestContext.Current.CancellationToken);

        Assert.Empty(edit.Log);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task PropertyEdits_MapToTheirOwnCommands()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);
        var ct = TestContext.Current.CancellationToken;

        await vm.SetOpacityAsync(new LayerId(1), 50, ct);
        await vm.SetBlendAsync(new LayerId(1), BlendMode.Multiply, ct);
        await vm.RenameAsync(new LayerId(1), "renamed", ct);

        // Rename has its own command; routing it through SetLayerPropertiesCommand would name the
        // undo entry "Layer Properties" instead of "Rename Layer".
        Assert.Equal(
            [
                "cmd:SetLayerPropertiesCommand",
                "cmd:SetLayerPropertiesCommand",
                "cmd:RenameLayerCommand",
            ],
            edit.Log
        );
    }

    [Fact]
    public async Task VetoedDrop_ExecutesNothing()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2)]);

        var applied = await vm.ApplyDropAsync(
            [new LayerId(1)],
            new LayerId(2),
            TreeDropPosition.Into, // layer 2 is not a group
            TestContext.Current.CancellationToken
        );

        Assert.False(applied);
        Assert.Empty(edit.Log);
    }

    [Fact]
    public async Task AcceptedDrop_ExecutesOneReorderCommand()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2, isGroup: true)]);

        var applied = await vm.ApplyDropAsync(
            [new LayerId(1)],
            new LayerId(2),
            TreeDropPosition.Into,
            TestContext.Current.CancellationToken
        );

        Assert.True(applied);
        Assert.Equal(["cmd:ReorderLayersCommand"], edit.Log);
    }

    [Fact]
    public async Task RejectedDrop_ReportsTheEngineFailure_NotAVeto()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("layer.locked", "position locked")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2, isGroup: true)]);

        var applied = await vm.ApplyDropAsync(
            [new LayerId(1)],
            new LayerId(2),
            TreeDropPosition.Into,
            TestContext.Current.CancellationToken
        );

        // A vetoed drop runs nothing; a failed one runs and comes back false.
        Assert.False(applied);
        Assert.Equal(["cmd:ReorderLayersCommand"], edit.Log);
    }

    private static readonly LayerId FirstId = new(1);
    private static readonly LayerId SecondId = new(2);

    private static (LayersPanelViewModel Vm, FakeLayerTreeSource Tree) NewPanelOverTree(
        params LayerRowInfo[] rows
    )
    {
        var tree = new FakeLayerTreeSource();
        var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([.. rows]);
        return (vm, tree);
    }

    private static (LayersPanelViewModel Vm, FakeLayerEditPort Edit) NewPanelWithTwoLayers()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(FirstId.Value), Row(SecondId.Value)]);
        return (vm, edit);
    }

    [Fact]
    public async Task DuplicateSelected_SendsOneDuplicateCommandForTheSelection()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        await vm.DuplicateSelectedAsync(TestContext.Current.CancellationToken);

        var command = Assert.IsType<DuplicateLayersCommand>(Assert.Single(edit.Commands));
        Assert.Equal([FirstId, SecondId], command.Ids.ToArray());
    }

    [Fact]
    public async Task GroupSelected_SendsOneGroupCommandForTheSelection()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        await vm.GroupSelectedAsync(TestContext.Current.CancellationToken);

        var command = Assert.IsType<GroupLayersCommand>(Assert.Single(edit.Commands));
        Assert.Equal([FirstId, SecondId], command.Ids.ToArray());
    }

    [Fact]
    public async Task Ungroup_SendsOneUngroupCommandForThatGroup()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        await vm.UngroupAsync(FirstId, TestContext.Current.CancellationToken);

        var command = Assert.IsType<UngroupCommand>(Assert.Single(edit.Commands));
        Assert.Equal(FirstId, command.GroupId);
    }

    [Fact]
    public async Task DuplicateSelected_WithNothingSelected_SendsNoCommand()
    {
        // Every operation on a selection has to survive an empty one, because the panel
        // is reachable with no rows selected and the context menu does not disappear.
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        var result = await vm.DuplicateSelectedAsync(TestContext.Current.CancellationToken);

        Assert.Empty(edit.Commands);
        Assert.False(result.Succeeded);
        Assert.Equal("NothingSelected", result.Failure!.Code);
    }

    [Fact]
    public async Task GroupSelected_WithNothingSelected_SendsNoCommand()
    {
        // GroupLayersCommand throws on an empty id array rather than failing, so the guard has to
        // be on this side of the port.
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        var result = await vm.GroupSelectedAsync(TestContext.Current.CancellationToken);

        Assert.Empty(edit.Commands);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task AddEmptyLayer_SendsOneAddEmptyLayerCommand()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        await vm.AddEmptyLayerAsync(TestContext.Current.CancellationToken);

        Assert.IsType<AddEmptyLayerCommand>(Assert.Single(edit.Commands));
    }

    [Fact]
    public void SelectTopLayerIfNoneSelected_TakesTheTopRow()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]); // rows arrive top-to-bottom

        vm.SelectTopLayerIfNoneSelected();

        Assert.Equal([new LayerId(1)], vm.SelectedIds.ToArray());
        Assert.True(vm.Rows[0].IsSelected);
    }

    [Fact]
    public void SelectTopLayerIfNoneSelected_RaisesSelectedIds()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectTopLayerIfNoneSelected();

        Assert.Contains("SelectedIds", raised);
    }

    [Fact]
    public void SelectTopLayerIfNoneSelected_LeavesAnExistingSelectionAlone()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(new LayerId(2), additive: false);

        vm.SelectTopLayerIfNoneSelected();

        Assert.Equal([new LayerId(2)], vm.SelectedIds.ToArray());
    }

    [Fact]
    public void SelectTopLayerIfNoneSelected_WithNoRowsDoesNothing()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);

        vm.SelectTopLayerIfNoneSelected();

        Assert.Empty(vm.SelectedIds);
    }

    // ── Rotate / flip a layer (Task 9, FR-XFRM-04) ──────────────────────

    /// <summary>
    /// Same reflection technique as ShellWindowBuilderTests.GetCtorArg and ClipToBelowTests.Unpack, kept
    /// as its own copy for the same reason those two are separate from each other: RotateLayersCommand
    /// and FlipLayersCommand expose neither their ids nor their kind/axis publicly (unlike
    /// DuplicateLayersCommand.Ids/GroupLayersCommand.Ids above), and this task adds no engine code, so
    /// reflection is the only way to look inside what the view-model actually issued.
    ///
    /// <para>Safe only when <typeparamref name="TCommand"/>'s constructor parameters are all distinct
    /// types — verified against RotateFlipCommands.cs: RotateLayersCommand takes
    /// <c>ImmutableArray&lt;LayerId&gt;</c>, <see cref="RotationKind"/>, <c>double</c> and
    /// <see cref="ResampleFilter"/> (four distinct types); FlipLayersCommand takes
    /// <c>ImmutableArray&lt;LayerId&gt;</c> and <see cref="FlipAxis"/> (two). A shared type between two
    /// parameters would make the lookup ambiguous, which <see cref="Enumerable.Single{T}"/> catches by
    /// throwing rather than silently picking one.</para>
    /// </summary>
    private static TValue GetCtorArg<TCommand, TValue>(TCommand command)
        where TValue : struct
    {
        var field = typeof(TCommand)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(f => f.FieldType == typeof(TValue));
        object boxed =
            field.GetValue(command)
            ?? throw new InvalidOperationException(
                $"{typeof(TCommand).Name}'s captured {typeof(TValue).Name} field was unexpectedly null."
            );
        return (TValue)boxed;
    }

    /// <summary>
    /// Pins the actual <see cref="RotationKind"/> the view-model issues — a type-only check would pass
    /// silently on a swapped Cw90/Ccw90 pair, exactly the review finding Task 8 was reopened for.
    /// </summary>
    [Theory]
    [InlineData(RotationKind.Cw90)]
    [InlineData(RotationKind.Ccw90)]
    [InlineData(RotationKind.Half)]
    public async Task RotateSelected_SendsOneRotateCommandForTheWholeSelection(RotationKind kind)
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        await vm.RotateSelectedAsync(kind, TestContext.Current.CancellationToken);

        var command = Assert.IsType<RotateLayersCommand>(Assert.Single(edit.Commands));
        Assert.Equal(
            [FirstId, SecondId],
            GetCtorArg<RotateLayersCommand, ImmutableArray<LayerId>>(command).ToArray()
        );
        Assert.Equal(kind, GetCtorArg<RotateLayersCommand, RotationKind>(command));
    }

    /// <summary>
    /// The binding behaviour this task exists to prove: a flip acts on the WHOLE selection, not just
    /// the panel's single "active" layer, so two selected layers land as one command carrying two ids —
    /// and, same as above, the actual <see cref="FlipAxis"/> is pinned rather than just the type.
    /// </summary>
    [Theory]
    [InlineData(FlipAxis.Horizontal)]
    [InlineData(FlipAxis.Vertical)]
    public async Task FlipSelected_SendsOneFlipCommandForTheWholeSelection(FlipAxis axis)
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        await vm.FlipSelectedAsync(axis, TestContext.Current.CancellationToken);

        var command = Assert.IsType<FlipLayersCommand>(Assert.Single(edit.Commands));
        Assert.Equal(
            [FirstId, SecondId],
            GetCtorArg<FlipLayersCommand, ImmutableArray<LayerId>>(command).ToArray()
        );
        Assert.Equal(axis, GetCtorArg<FlipLayersCommand, FlipAxis>(command));
    }

    [Fact]
    public async Task RotateSelected_WithNothingSelected_SendsNoCommand()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        var result = await vm.RotateSelectedAsync(
            RotationKind.Cw90,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(edit.Commands);
        Assert.False(result.Succeeded);
        Assert.Equal("NothingSelected", result.Failure!.Code);
    }

    [Fact]
    public async Task FlipSelected_WithNothingSelected_SendsNoCommand()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        var result = await vm.FlipSelectedAsync(
            FlipAxis.Horizontal,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(edit.Commands);
        Assert.False(result.Succeeded);
        Assert.Equal("NothingSelected", result.Failure!.Code);
    }

    /// <summary>
    /// LayerTargets.Validate (RotateFlipCommands.cs) throws TargetNotTransformable on the first
    /// non-raster id it finds, so a menu row gated on plain "is anything selected" would offer a
    /// rotate/flip that transforms nothing when a group (or, by the same rule, an adjustment layer) is
    /// among the selected rows. CanTransformSelection is what ShellWindowBuilder's five Transform rows
    /// gate on instead of HasLayerSelection, so these prove it agrees with the engine's own refusal.
    /// </summary>
    [Fact]
    public void CanTransformSelection_IsFalseForAGroupSelection()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1, isGroup: true)]);
        vm.Select(new LayerId(1), additive: false);

        Assert.False(vm.CanTransformSelection);
    }

    /// <summary>
    /// A mixed selection fails for a DIFFERENT reason than the all-group case above: Validate accepts
    /// the raster id it reaches first and only throws once it reaches the group id, so "any raster
    /// present" would wrongly enable the row here even though the engine still refuses the whole set.
    /// </summary>
    [Fact]
    public void CanTransformSelection_IsFalseForARasterPlusGroupSelection()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1), Row(2, isGroup: true)]);
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        Assert.False(vm.CanTransformSelection);
    }

    [Fact]
    public void CanTransformSelection_IsTrueWhenEverySelectedLayerIsRaster()
    {
        var (vm, _) = NewPanelWithTwoLayers();
        using var _dispose = vm;
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        Assert.True(vm.CanTransformSelection);
    }

    [Fact]
    public void CanTransformSelection_IsFalseWithNothingSelected()
    {
        var (vm, _) = NewPanelWithTwoLayers();
        using var _dispose = vm;

        Assert.False(vm.CanTransformSelection);
    }

    // ── Thumbnails ───────────────────────────────────────────────────────

    /// <summary>Fires the queue's debounce arm the instant Request is called, bypassing the real Timer.</summary>
    private static IDisposable RunImmediately(Action action)
    {
        action();
        return NullScope;
    }

    /// <summary>Runs the queue's UI hop synchronously, matching LayerThumbnailQueueTests' own Inline.</summary>
    private static void Inline(Action action) => action();

    private static readonly IDisposable NullScope = new NullScopeImpl();

    private sealed class NullScopeImpl : IDisposable
    {
        public void Dispose() { }
    }

    [Fact]
    public void Refresh_RequestsAThumbnailForEachNewRow_AndReadyPopulatesTheRightRow()
    {
        // Two layers with distinct, id-derived fake content, published out of id order so row
        // POSITION and id do not coincide (row 0 holds id 2, row 1 holds id 1): a panel that painted
        // every row from the same render, that mixed up which delivery belongs to which row, or that
        // routed by arrival/insertion position rather than by the request's own id, fails this — not
        // just "a request happened somewhere".
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(2), Row(1)]);

        Assert.Equal([new LayerId(2), new LayerId(1)], renderer.Calls);
        Assert.Empty(renderer.MaskCalls); // neither row has a mask
        var row1 = vm.Rows.Single(r => r.Id == new LayerId(1));
        var row2 = vm.Rows.Single(r => r.Id == new LayerId(2));
        Assert.True(row1.HasThumbnail);
        Assert.True(row2.HasThumbnail);
        Assert.Equal(
            FakeThumbnailRenderer.Bitmap(new LayerId(1), mask: false).Bgra.ToArray(),
            row1.Thumbnail!.Bgra.ToArray()
        );
        Assert.Equal(
            FakeThumbnailRenderer.Bitmap(new LayerId(2), mask: false).Bgra.ToArray(),
            row2.Thumbnail!.Bgra.ToArray()
        );
    }

    [Fact]
    public void Refresh_DoesNotRequestTheSameRowAgain_WhenItsContentVersionDidNotMove()
    {
        // Inverts what v0.10a pinned here. That test asserted the opposite — every row re-requested
        // on every reproject — and named the breadth as this panel's central judgement call; the
        // v0.10a findings then recorded the cost of it, so the policy moved and its test moves with
        // it rather than being deleted. A document with N layers reprojects on every edit to any one
        // of them, and past LayerThumbnailRenderer's 64-entry cache cliff the untouched rows are
        // re-rendered at full downsample cost.
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, version: 5)]);
        Assert.Equal([new LayerId(1)], renderer.Calls);

        tree.Publish([Row(1, version: 5)]); // the layer itself did not change

        Assert.Equal([new LayerId(1)], renderer.Calls);
    }

    [Fact]
    public void Refresh_RequestsTheRowAgain_WhenItsContentVersionMoved()
    {
        // The other half of the scoping rule, and the one a broken comparison silently breaks: an
        // edited layer must still refresh. Only the version differs between the two publishes, so a
        // panel comparing anything else about the row fails here.
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, version: 5)]);
        tree.Publish([Row(1, version: 6)]);

        Assert.Equal([new LayerId(1), new LayerId(1)], renderer.Calls);
    }

    [Fact]
    public void Refresh_ScopesTheMaskLaneByTheLayersOwnVersion()
    {
        // Both lanes are cached by the engine under the layer's ContentVersion
        // (LayerThumbnailRenderer's key), and every mask command bumps it, so one number scopes
        // both. A panel that scoped the layer lane but left the mask lane unconditional would keep
        // exactly half the cost this change removes — masked rows are also the rows that reach the
        // cache cliff at half the layer count.
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, hasMask: true, version: 5)]);
        Assert.Equal([new LayerId(1)], renderer.MaskCalls);

        tree.Publish([Row(1, hasMask: true, version: 5)]);
        Assert.Equal([new LayerId(1)], renderer.MaskCalls);

        tree.Publish([Row(1, hasMask: true, version: 6)]);
        Assert.Equal([new LayerId(1), new LayerId(1)], renderer.MaskCalls);
    }

    [Fact]
    public void Refresh_RequestsTheRowAgain_WhenAnEarlierRequestNeverDelivered()
    {
        // Scoping must key off what actually reached the row, not off what was asked for. A render
        // abandoned because the layer vanished mid-flight (LayerThumbnailQueue.FailureCount's own
        // case) leaves the row with no bitmap, and a panel that recorded the request as satisfied
        // would leave that row blank until the layer is edited again.
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer { ThrowUnknownLayer = true };
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, version: 5)]);
        Assert.Equal([new LayerId(1)], renderer.Calls);
        Assert.False(vm.Rows.Single().HasThumbnail);

        renderer.ThrowUnknownLayer = false;
        tree.Publish([Row(1, version: 5)]); // same version, still nothing on the row

        Assert.Equal([new LayerId(1), new LayerId(1)], renderer.Calls);
        Assert.True(vm.Rows.Single().HasThumbnail);
    }

    [Fact]
    public void Refresh_RequestsARowThatLeftTheDocumentAndCameBack()
    {
        // The remembered versions are per-row state, so they have to leave with the row: otherwise
        // the panel both grows a map that never shrinks across a long session, and — for an id the
        // engine reuses — answers a genuinely new row from a version it remembers about the old one.
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, version: 5), Row(2, version: 5)]);
        tree.Publish([Row(2, version: 5)]); // layer 1 deleted
        tree.Publish([Row(1, version: 5), Row(2, version: 5)]); // and back, at the same version

        Assert.Equal([new LayerId(1), new LayerId(2), new LayerId(1)], renderer.Calls);
    }

    [Fact]
    public void Refresh_AlsoRequestsAndDeliversTheMaskLane_WhenTheRowHasAMask()
    {
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1, hasMask: true)]);

        Assert.Equal([new LayerId(1)], renderer.Calls);
        Assert.Equal([new LayerId(1)], renderer.MaskCalls);
        var row = vm.Rows.Single(r => r.Id == new LayerId(1));
        Assert.True(row.HasThumbnail);
        Assert.True(row.HasMaskThumbnail);
        // The mask lane must not be a copy of the layer lane's own delivery — the whole point of the
        // (id, mask) key the queue coalesces on.
        Assert.NotEqual(row.Thumbnail!.Bgra.ToArray(), row.MaskThumbnail!.Bgra.ToArray());
        Assert.Equal(
            FakeThumbnailRenderer.Bitmap(new LayerId(1), mask: true).Bgra.ToArray(),
            row.MaskThumbnail!.Bgra.ToArray()
        );
    }

    [Fact]
    public void Refresh_DoesNotRequestAThumbnail_WhenTheRendererIsNull()
    {
        // thumbnailRenderer has no default (LayersPanelViewModel.cs's own constructor): every caller,
        // in or out of this suite, must say null explicitly rather than silently getting no thumbnails
        // by omitting an optional argument. The panel must still keep working exactly as it did before
        // thumbnails existed for a caller that genuinely passes null.
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);

        tree.Publish([Row(1)]);

        var row = vm.Rows.Single(r => r.Id == new LayerId(1));
        Assert.False(row.HasThumbnail);
        Assert.Equal(0, vm.ThumbnailFailureCount);
    }

    [Fact]
    public void OnThumbnailReady_BumpsThumbnailRevision_AndRaisesPropertyChanged()
    {
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        tree.Publish([Row(1)]); // one row, no mask: exactly one delivery

        Assert.Equal(1, vm.ThumbnailRevision);
        Assert.Contains(nameof(LayersPanelViewModel.ThumbnailRevision), raised);
    }

    [Fact]
    public void ThumbnailFailureCount_ReflectsARenderAbandonedForADeletedLayer()
    {
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer { ThrowUnknownLayer = true };
        using var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );

        tree.Publish([Row(1)]);

        Assert.Equal(1, vm.ThumbnailFailureCount);
        var row = vm.Rows.Single(r => r.Id == new LayerId(1));
        Assert.False(row.HasThumbnail); // a failure must not fabricate a delivery
    }

    [Fact]
    public void Dispose_DisposesTheThumbnailQueue()
    {
        var tree = new FakeLayerTreeSource();
        var renderer = new FakeThumbnailRenderer();
        var vm = new LayersPanelViewModel(
            tree,
            new FakeLayerEditPort(),
            renderer,
            RunImmediately,
            Inline
        );
        tree.Publish([Row(1)]);
        int callsBeforeDispose = renderer.Calls.Count;
        Assert.True(callsBeforeDispose > 0); // positive control: the queue is live before Dispose

        var queue = ThumbnailQueueOf(vm);
        vm.Dispose();
        queue.Request(new ThumbnailRequest(new LayerId(2), Mask: false));

        // A disposed queue's own Request is a documented no-op (LayerThumbnailQueue.cs:64-65); a
        // request reaching the renderer here means the panel handed out a queue it did not dispose.
        Assert.Equal(callsBeforeDispose, renderer.Calls.Count);
    }

    private static LayerThumbnailQueue ThumbnailQueueOf(LayersPanelViewModel vm)
    {
        var field =
            typeof(LayersPanelViewModel).GetField(
                "_thumbnails",
                BindingFlags.Instance | BindingFlags.NonPublic
            )
            ?? throw new InvalidOperationException(
                "LayersPanelViewModel has no field '_thumbnails' — the type changed shape."
            );
        return (LayerThumbnailQueue)field.GetValue(vm)!;
    }

    private static MethodInfo ScheduleOffThreadPoolMethod() =>
        typeof(LayersPanelViewModel).GetMethod(
            "ScheduleOffThreadPool",
            BindingFlags.NonPublic | BindingFlags.Static
        )
        ?? throw new InvalidOperationException(
            "LayersPanelViewModel has no method 'ScheduleOffThreadPool' — the type changed shape."
        );

    [Fact]
    public void DefaultThumbnailSchedule_RunsTheFlushOffTheSharedThreadPool()
    {
        // The load-bearing guarantee behind the fix: LayerThumbnailQueue's own default schedule (a raw
        // Timer) fires its callback on the shared .NET ThreadPool, which CompositeSampler's multi-tile
        // composite also draws from via Parallel.For. A GuiVerify run's own captured trace showed a
        // full-frame composite still not complete 20+ seconds after being scheduled, concurrently with
        // a debounced thumbnail render landing on that same shared pool, even though the render's own
        // cost never exceeded 160 ms in that run — a pool-contention stall, not a slow render. This
        // asserts the production default (LayersPanelViewModel's own ScheduleOffThreadPool) never
        // touches that shared pool at all: a wrong implementation that reverted to a plain Timer, or
        // routed through Task.Run/ThreadPool.QueueUserWorkItem, fails this on IsThreadPoolThread alone.
        bool? ranOnPoolThread = null;
        ThreadPriority? priority = null;
        using var done = new ManualResetEventSlim(false);
        var arm = (IDisposable)
            ScheduleOffThreadPoolMethod()
                .Invoke(
                    null,
                    [
                        (Action)(
                            () =>
                            {
                                ranOnPoolThread = Thread.CurrentThread.IsThreadPoolThread;
                                priority = Thread.CurrentThread.Priority;
                                done.Set();
                            }
                        ),
                    ]
                )!;
        try
        {
            Assert.True(
                done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken),
                "the scheduled action never ran"
            );
            Assert.False(ranOnPoolThread);
            Assert.Equal(ThreadPriority.BelowNormal, priority);
        }
        finally
        {
            arm.Dispose();
        }
    }

    [Fact]
    public void DefaultThumbnailSchedule_DisposingBeforeItFires_CancelsIt()
    {
        bool ran = false;
        var arm = (IDisposable)
            ScheduleOffThreadPoolMethod().Invoke(null, [(Action)(() => ran = true)])!;

        arm.Dispose();
        Thread.Sleep(400); // past the 250 ms debounce, so a late fire would have shown up by now

        Assert.False(ran);
    }

    /// <summary>Calls <paramref name="onRender"/> from whatever thread the queue actually renders on.</summary>
    private sealed class ThreadCapturingRenderer(Action onRender) : ILayerThumbnailRenderer
    {
        public ValueTask<ThumbnailBitmap> RenderLayerThumbnailAsync(
            LayerId id,
            int maxSize,
            CancellationToken ct
        )
        {
            onRender();
            return new ValueTask<ThumbnailBitmap>(
                new ThumbnailBitmap
                {
                    Width = 1,
                    Height = 1,
                    Bgra = new byte[4],
                    HasContent = true,
                }
            );
        }

        public ValueTask<ThumbnailBitmap> RenderMaskThumbnailAsync(
            LayerId id,
            int maxSize,
            CancellationToken ct
        ) => new(ThumbnailBitmap.Glyph);
    }

    [Fact]
    public void Construction_WithoutAScheduleOverride_RunsTheDefaultRenderOffTheSharedThreadPool()
    {
        // Pins the WIRING, not only ScheduleOffThreadPool's own isolated behaviour: a constructor that
        // silently stopped passing it as the default (falling back to LayerThumbnailQueue's own
        // shared-ThreadPool Timer) would still pass every other test in this class, since none of the
        // rest constructs without overriding thumbnailSchedule. This one deliberately does not.
        var tree = new FakeLayerTreeSource();
        bool? ranOnPoolThread = null;
        using var done = new ManualResetEventSlim(false);
        var renderer = new ThreadCapturingRenderer(() =>
        {
            ranOnPoolThread = Thread.CurrentThread.IsThreadPoolThread;
            done.Set();
        });
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), renderer);

        tree.Publish([Row(1)]);

        Assert.True(
            done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken),
            "the default schedule never fired a render"
        );
        Assert.False(ranOnPoolThread);
    }

    // A new text layer's preview mints a fresh layer id on every keystroke, so the panel sees a row appear,
    // vanish and reappear under another id. The layer the person had selected must stay selected.
    [Fact]
    public void Selection_SurvivesAPreviewRowThatChangesIdEveryKeystroke()
    {
        var tree = new FakeLayerTreeSource();
        using var vm = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        tree.Publish([Row(1)]);
        vm.Select(new LayerId(1), additive: false);

        tree.Publish([Row(10), Row(1)]); // the first keystroke's preview
        tree.Publish([Row(11), Row(1)]); // the next keystroke's preview, under a fresh id
        tree.Publish([Row(12), Row(1)]); // the committed layer

        Assert.Equal([new LayerId(1)], vm.SelectedIds.ToArray());
        Assert.Equal([new LayerId(12), new LayerId(1)], vm.Rows.Select(r => r.Id));
    }

    [Theory]
    [InlineData(new string[0], "Layer 1")]
    [InlineData(new[] { "Background", "Layer 1", "Layer 3" }, "Layer 4")]
    [InlineData(new[] { "Layer 2 copy" }, "Layer 1")]
    public void NewLayersAreNumbered(string[] existing, string expected) =>
        Assert.Equal(expected, LayersPanelViewModel.NextLayerName(existing));

    [Fact]
    public async Task ANewLayerGoesAboveTheTopmostSelectedLayer()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;
        vm.Select(SecondId, additive: false);
        vm.Select(FirstId, additive: true);

        await vm.AddEmptyLayerAsync(TestContext.Current.CancellationToken);

        // The panel lists top first, so FirstId is the topmost of the two selected.
        var command = Assert.IsType<AddEmptyLayerCommand>(Assert.Single(edit.Commands));
        Assert.Equal(new LayerInsertion(FirstId, InsertRelation.Above), command.Insertion);
    }

    [Fact]
    public async Task WithNothingSelectedANewLayerGoesOnTop()
    {
        var (vm, edit) = NewPanelWithTwoLayers();
        using var _ = vm;

        await vm.AddEmptyLayerAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            LayerInsertion.AboveTop,
            Assert.IsType<AddEmptyLayerCommand>(Assert.Single(edit.Commands)).Insertion
        );
    }

    [Fact]
    public async Task DuplicatingSelectsTheCopiesOnceTheyArrive()
    {
        var (vm, tree) = NewPanelOverTree(Row(1u), Row(2u));
        using var _ = vm;
        vm.Select(new LayerId(1u), additive: false);

        await vm.DuplicateSelectedAsync(TestContext.Current.CancellationToken);
        tree.Publish([Row(3u), Row(1u), Row(2u)]);

        Assert.Equal([new LayerId(3u)], vm.SelectedIds);
    }

    [Fact]
    public async Task ARefusedDuplicateDoesNotClaimTheNextRowsToArrive()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("Refused", "Refused for the test.")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1u), Row(2u)]);
        vm.Select(new LayerId(1u), additive: false);

        await vm.DuplicateSelectedAsync(TestContext.Current.CancellationToken);
        tree.Publish([Row(3u), Row(1u), Row(2u)]);

        Assert.Equal([new LayerId(1u)], vm.SelectedIds);
    }

    [Fact]
    public void AddedRowsAreSelectedOnceTheyArrive()
    {
        var (vm, tree) = NewPanelOverTree(Row(1u), Row(2u));
        using var _ = vm;

        vm.SelectNextAddedLayers();
        tree.Publish([Row(3u), Row(1u), Row(2u)]);
        Assert.Equal([new LayerId(3u)], vm.SelectedIds);

        tree.Publish([Row(4u), Row(3u), Row(1u), Row(2u)]);
        Assert.Equal([new LayerId(3u)], vm.SelectedIds); // disarmed after the first arrival
    }
}
