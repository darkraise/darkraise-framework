using System.Reflection;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// FR-DOC-06's "or its clip base" half (task 16): <see cref="LayersPanelViewModel.ToggleClipToBelowAsync"/>
/// flips one selected layer's own <see cref="LayerRowInfo.ClipsToBelow"/> flag through
/// <see cref="SetClippingCommand"/>, so an adjustment above it starts reading only that one layer
/// instead of everything under it.
/// </summary>
public sealed class ClipToBelowTests
{
    private static readonly LayerId FirstId = new(1);
    private static readonly LayerId SecondId = new(2);

    private static LayerRowInfo Row(uint id, bool clipsToBelow = false) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            $"layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: clipsToBelow,
            EffectCount: 0,
            IsGroup: false
        );

    /// <summary>
    /// SetClippingCommand exposes neither its target id nor its flag (unlike DuplicateLayersCommand.Ids
    /// or UngroupCommand.GroupId — no public accessor was added, because reaching the command added no
    /// engine code). Reflection is the only way to look inside the exact command the view-model issued,
    /// which is what these tests pin rather than a view-model property.
    /// </summary>
    private static (LayerId Target, bool ClipsToBelow) Unpack(DocumentCommand command)
    {
        var cmd = Assert.IsType<SetClippingCommand>(command);
        var fields = typeof(SetClippingCommand).GetFields(
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        var idField = fields.Single(f => f.FieldType == typeof(LayerId));
        var flagField = fields.Single(f => f.FieldType == typeof(bool));
        return ((LayerId)idField.GetValue(cmd)!, (bool)flagField.GetValue(cmd)!);
    }

    [Fact]
    public async Task Toggle_SetsClipsToBelowTrue_ThenFalse()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]); // starts unclipped
        vm.Select(FirstId, additive: false);

        await vm.ToggleClipToBelowAsync(TestContext.Current.CancellationToken);

        var (firstTarget, firstClips) = Unpack(Assert.Single(edit.Commands));
        Assert.Equal(FirstId, firstTarget);
        Assert.True(firstClips);

        // The fake does not mutate the tree source, so this stands in for the engine reporting the
        // command back through ILayerTreeSource — exactly what a real document does after ExecuteAsync.
        edit.Commands.Clear();
        tree.Publish([Row(1, clipsToBelow: true)]);

        await vm.ToggleClipToBelowAsync(TestContext.Current.CancellationToken);

        var (secondTarget, secondClips) = Unpack(Assert.Single(edit.Commands));
        Assert.Equal(FirstId, secondTarget);
        Assert.False(secondClips);
    }

    [Fact]
    public async Task Toggle_WithNothingSelected_IsRefusedRatherThanThrowing()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1)]);

        var result = await vm.ToggleClipToBelowAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal("NothingSelected", result.Failure!.Code);
        Assert.Empty(edit.Commands);
        Assert.Empty(edit.Log); // no history group was opened for nothing to do
    }

    [Fact]
    public async Task Toggle_SeveralSelectedLayers_BracketsIntoOneHistoryGroup()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort();
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        var result = await vm.ToggleClipToBelowAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        // One undo entry for two layers — ungrouped, this would be two (LayersPanelViewModel's Solo
        // path is the exact precedent this follows).
        Assert.Equal(
            [
                "group:Clip to Layer Below",
                "cmd:SetClippingCommand",
                "cmd:SetClippingCommand",
                "endgroup",
            ],
            edit.Log
        );

        var (firstTarget, firstClips) = Unpack(edit.Commands[0]);
        var (secondTarget, secondClips) = Unpack(edit.Commands[1]);
        Assert.Equal(FirstId, firstTarget);
        Assert.Equal(SecondId, secondTarget);
        Assert.True(firstClips);
        Assert.True(secondClips);
    }

    /// <summary>
    /// Over a real document rather than the fake port: a group cannot clip to the layer below it, and
    /// the refusal has to come from the engine rule (<see cref="LayerOperationError.ClipGroup"/>) rather
    /// than a second copy of it on this side of the seam.
    /// </summary>
    [Fact]
    public async Task Toggle_OnAGroup_IsRefusedRatherThanClippingIt()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(32, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        await document.ExecuteAsync(new AddEmptyLayerCommand("upper"), null, ct);
        var children = document.CurrentRevision.Root.Children;
        await document.ExecuteAsync(
            new GroupLayersCommand([children[0].Id, children[1].Id]),
            null,
            ct
        );
        var groupId = document.CurrentRevision.Root.Children[0].Id;

        using var tree = new DocumentLayerTreeSource(document, action => action());
        using var vm = new LayersPanelViewModel(tree, new DocumentLayerEditPort(document), null);
        vm.Select(groupId, additive: false);

        var result = await vm.ToggleClipToBelowAsync(ct);

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.ClipGroup), result.Failure!.Code);
        Assert.False(document.CurrentRevision.FindLayer(groupId)!.ClipsToBelow);
    }

    [Fact]
    public async Task Toggle_StopsAtTheFirstFailure()
    {
        var tree = new FakeLayerTreeSource();
        var edit = new FakeLayerEditPort
        {
            Result = CommandResult.Fail(new CommandFailure("LayerLocked", "pixels locked")),
        };
        using var vm = new LayersPanelViewModel(tree, edit, null);
        tree.Publish([Row(1), Row(2)]);
        vm.Select(FirstId, additive: false);
        vm.Select(SecondId, additive: true);

        var result = await vm.ToggleClipToBelowAsync(TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        // Carrying on past the rejection would commit half the selection as one undo entry.
        Assert.Equal(["group:Clip to Layer Below", "cmd:SetClippingCommand", "endgroup"], edit.Log);
    }
}
