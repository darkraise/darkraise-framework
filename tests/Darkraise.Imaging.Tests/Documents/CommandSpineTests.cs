using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

file sealed class RenameCommand(LayerId id, string name) : DocumentCommand
{
    public override string DisplayName => "Rename Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(id);
        var renamed = node.WithCommon(
            node.Common with
            {
                Name = name,
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        var root = TreeOps.Replace(ctx.Revision.Root, id, renamed);
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}

// Constructs a revision via ctx.With (addref'ing the whole tree) then throws: the abandoned revision
// must be Released in ExecuteAsync's finally, never leaked.
file sealed class LeakyCommand : DocumentCommand
{
    public DocumentRevision? Abandoned;

    public override string DisplayName => "Leaky";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        Abandoned = ctx.With(root: ctx.Revision.Root);
        throw new ScratchStorageException("leak after With");
    }
}

public sealed class CommandSpineTests
{
    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task ExecuteAsync_RunsCommand_PublishesNewRevision()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var bg = doc.CurrentRevision.Root.Children[0].Id;
        var before = doc.CurrentRevision.Id;
        var result = await doc.ExecuteAsync(
            new RenameCommand(bg, "Renamed"),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded);
        Assert.NotEqual(before, doc.CurrentRevision.Id);
        Assert.Equal("Renamed", doc.CurrentRevision.FindLayer(bg)!.Name);
    }

    [Fact]
    public async Task RequireLayer_UnknownId_FailsCommandWithTypedReason()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var result = await doc.ExecuteAsync(
            new RenameCommand(new LayerId(999), "x"),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.UnknownLayer), result.Failure!.Code);
    }

    [Fact]
    public async Task FailedCommand_AfterWith_ReleasesAbandonedRevision()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var cmd = new LeakyCommand();
        var result = await doc.ExecuteAsync(cmd, null, TestContext.Current.CancellationToken);
        Assert.False(result.Succeeded);
        Assert.NotNull(cmd.Abandoned);
        Assert.Equal(0, cmd.Abandoned!.RefCount); // the finally released the unpublished revision

        // The document still functions after the failure.
        var bg = doc.CurrentRevision.Root.Children[0].Id;
        var ok = await doc.ExecuteAsync(
            new RenameCommand(bg, "After"),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(ok.Succeeded);
        Assert.Equal("After", doc.CurrentRevision.FindLayer(bg)!.Name);
    }
}
