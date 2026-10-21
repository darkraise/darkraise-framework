using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class AdjustmentCoordinatorTests
{
    private sealed class RecordingEditPort : ILayerEditPort
    {
        public List<DocumentCommand> Executed { get; } = [];

        public CommandResult Result { get; set; } = CommandResult.Ok();

        public Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default)
        {
            Executed.Add(command);
            return Task.FromResult(Result);
        }

        public IDisposable BeginHistoryGroup(string displayName) => new Group();

        private sealed class Group : IDisposable
        {
            public void Dispose() { }
        }
    }

    /// <summary>
    /// The registration guard. Five consecutive versions shipped a command id that was bound in a menu and
    /// registered nowhere, so this asserts every one of the nine before anything else is checked.
    /// </summary>
    [Fact]
    public void EveryTier1KindIsRegistered()
    {
        var dispatcher = new CommandDispatcher();
        var coordinator = new AdjustmentCoordinator(new RecordingEditPort(), () => null, _ => { });

        coordinator.Register(dispatcher);

        foreach (var kind in AdjustmentDefaults.Tier1)
            Assert.True(
                dispatcher.IsRegistered(AdjustmentCoordinator.CommandFor(kind)),
                $"{kind} is bound in the menu and registered nowhere"
            );
    }

    [Fact]
    public async Task CreatingSendsTheKindAndItsDefaults()
    {
        var port = new RecordingEditPort();
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => { });

        await coordinator.CreateAsync(AdjustmentKind.Vibrance, TestContext.Current.CancellationToken);

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(AdjustmentKind.Vibrance, command.Kind);
        Assert.Equal("Vibrance", command.LayerName);
        Assert.Equal(AdjustmentDefaults.For(AdjustmentKind.Vibrance), command.Parameters);
    }

    /// <summary>
    /// A new adjustment goes ABOVE the selected layer, because an adjustment affects what is below it —
    /// creating one below the layer a person just clicked would leave that layer unaffected, which reads
    /// as the adjustment not working.
    /// </summary>
    [Fact]
    public async Task CreatingPlacesTheLayerAboveTheSelection()
    {
        var port = new RecordingEditPort();
        var selected = new LayerId(12);
        var coordinator = new AdjustmentCoordinator(port, () => selected, _ => { });

        await coordinator.CreateAsync(AdjustmentKind.Invert, TestContext.Current.CancellationToken);

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(selected, command.At.Anchor);
        Assert.Equal(InsertRelation.Above, command.At.Relation);
    }

    [Fact]
    public async Task WithNothingSelectedTheLayerGoesOnTop()
    {
        var port = new RecordingEditPort();
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => { });

        await coordinator.CreateAsync(AdjustmentKind.Invert, TestContext.Current.CancellationToken);

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(LayerInsertion.AboveTop, command.At);
    }

    /// <summary>
    /// Creating an adjustment and being able to adjust it is one gesture. Without this the panel would
    /// stay empty until the person also clicked the row they just created.
    /// </summary>
    [Fact]
    public async Task CreatingSelectsTheNewLayer()
    {
        var port = new RecordingEditPort();
        int selectedCount = 0;
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => selectedCount++);

        await coordinator.CreateAsync(AdjustmentKind.Curves, TestContext.Current.CancellationToken);

        Assert.Equal(1, selectedCount);
    }

    [Fact]
    public void EveryKindMapsToADistinctCommandId()
    {
        var ids = AdjustmentDefaults.Tier1.Select(AdjustmentCoordinator.CommandFor).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task CreatingFromAPresetSendsItsParameters_UnderTheKindsName()
    {
        var port = new RecordingEditPort();
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => { });
        var preset = AdjustmentDefaults.PresetsFor(AdjustmentKind.Curves)[1];
        Assert.NotEqual(AdjustmentDefaults.For(AdjustmentKind.Curves), preset.Parameters);

        await coordinator.CreateAsync(AdjustmentKind.Curves, preset, TestContext.Current.CancellationToken);

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(AdjustmentKind.Curves, command.Kind);
        Assert.Equal("Curves", command.LayerName);
        Assert.NotEqual(preset.Name, command.LayerName);
        Assert.Equal(preset.Parameters, command.Parameters);
    }

    [Fact]
    public async Task CreatingFromAPresetPlacesAndSelectsLikeTheMenu()
    {
        var port = new RecordingEditPort();
        var selected = new LayerId(12);
        LayerId? reselected = null;
        var coordinator = new AdjustmentCoordinator(port, () => selected, id => reselected = id);

        await coordinator.CreateAsync(
            AdjustmentKind.Vibrance,
            AdjustmentDefaults.PresetsFor(AdjustmentKind.Vibrance)[2],
            TestContext.Current.CancellationToken
        );

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(selected, command.At.Anchor);
        Assert.Equal(InsertRelation.Above, command.At.Relation);
        Assert.NotNull(reselected);
        Assert.Equal(command.CreatedId, reselected);
    }

    [Fact]
    public async Task AFailedPresetCreationSelectsNothing()
    {
        var port = new RecordingEditPort { Result = CommandResult.Fail(new CommandFailure("Test", "refused")) };
        var selectedCount = 0;
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => selectedCount++);

        await coordinator.CreateAsync(
            AdjustmentKind.Curves,
            AdjustmentDefaults.PresetsFor(AdjustmentKind.Curves)[1],
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, selectedCount);
    }

    [Fact]
    public async Task APresetOfAnotherKindIsRefused_AndNothingIsExecuted()
    {
        var port = new RecordingEditPort();
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => { });

        await Assert.ThrowsAsync<ArgumentException>(() =>
            coordinator.CreateAsync(
                AdjustmentKind.Levels,
                AdjustmentDefaults.PresetsFor(AdjustmentKind.Curves)[1],
                TestContext.Current.CancellationToken
            )
        );
        Assert.Empty(port.Executed);
    }

    [Fact]
    public async Task ANullPresetIsRefusedByName_AndNothingIsExecuted()
    {
        var port = new RecordingEditPort();
        var coordinator = new AdjustmentCoordinator(port, () => null, _ => { });

        var refusal = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            coordinator.CreateAsync(AdjustmentKind.Levels, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("preset", refusal.ParamName);
        Assert.Empty(port.Executed);
    }

    [Fact]
    public async Task TheMenuCommandStillStartsFromTheDefaults()
    {
        var port = new RecordingEditPort();
        var dispatcher = new CommandDispatcher();
        new AdjustmentCoordinator(port, () => null, _ => { }).Register(dispatcher);

        await dispatcher.InvokeAsync(AdjustmentCoordinator.CommandFor(AdjustmentKind.Levels));

        var command = Assert.IsType<AddAdjustmentLayerCommand>(Assert.Single(port.Executed));
        Assert.Equal(AdjustmentDefaults.For(AdjustmentKind.Levels), command.Parameters);
        Assert.Equal(AdjustmentDefaults.PresetsFor(AdjustmentKind.Levels)[0].Parameters, command.Parameters);
    }
}
