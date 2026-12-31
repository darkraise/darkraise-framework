using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class SliceCommandTests : IAsyncDisposable
{
    private readonly List<EngineRuntime> _engines = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
            await engine.DisposeAsync();
    }

    private async Task<Document> Doc()
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        _engines.Add(engine);
        return await engine.Documents.CreateAsync(
            new SizeI(300, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
    }

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private static int Entries(Document doc) => doc.History.Snapshot.Entries.Length;

    private static string LastEntryName(Document doc) => doc.History.Snapshot.Entries[^1].DisplayName;

    private static async Task SetUp(Document doc, params Slice[] slices) =>
        Assert.True((await doc.ExecuteAsync(new SetSlicesCommand(slices.ToImmutableArray()), null, Ct)).Succeeded);

    [Fact]
    public async Task ANewDocumentHasNoSlices_AndNextIdIsMaxPlusOne()
    {
        var doc = await Doc();
        Assert.False(doc.CurrentRevision.Slices.IsDefault);
        Assert.Empty(doc.CurrentRevision.Slices);
        Assert.Equal(new SliceId(1), SliceIds.Next(doc.CurrentRevision.Slices));
        Assert.Equal(new SliceId(8), SliceIds.Next([S(3, "a", 0, 0, 1, 1), S(7, "b", 0, 0, 1, 1)]));
    }

    [Fact]
    public async Task AddSlice_AppendsInOrder_InOneEntry_AndUndoRemovesIt()
    {
        var doc = await Doc();
        var a = S(1, "hat.tex", 0, 0, 64, 64);
        var b = S(2, "axe.tex", 64, 0, 32, 32);
        Assert.True((await doc.ExecuteAsync(new AddSliceCommand(a), null, Ct)).Succeeded);
        int before = Entries(doc);

        Assert.True((await doc.ExecuteAsync(new AddSliceCommand(b), null, Ct)).Succeeded);

        Assert.Equal(new[] { a, b }, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal(before + 1, Entries(doc));
        Assert.Equal("New Slice", LastEntryName(doc));
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(new[] { a }, doc.CurrentRevision.Slices.ToArray());
    }

    [Fact]
    public async Task AddSlice_AcceptsRepeatedNamesAndBoundsPastTheCanvas()
    {
        var doc = await Doc();
        await SetUp(doc, S(1, "dup", 0, 0, 10, 10));

        var added = await doc.ExecuteAsync(new AddSliceCommand(S(2, "dup", -5, 190, 50, 50)), null, Ct);

        Assert.True(added.Succeeded);
        Assert.Equal(2, doc.CurrentRevision.Slices.Length);
        Assert.Equal(new RectI(-5, 190, 50, 50), doc.CurrentRevision.Slices[1].Bounds);
    }

    [Fact]
    public async Task UpdateSlice_ChangesNameAndBoundsIndependently_OneEntryEach_AndUndoRestores()
    {
        var doc = await Doc();
        await SetUp(doc, S(1, "a", 0, 0, 10, 10), S(2, "b", 20, 0, 10, 10));
        int baseline = Entries(doc);

        await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(2), "renamed", null), null, Ct);
        Assert.Equal(S(2, "renamed", 20, 0, 10, 10), doc.CurrentRevision.Slices[1]);
        await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(2), null, new RectI(5, 6, 7, 8)), null, Ct);
        Assert.Equal(S(2, "renamed", 5, 6, 7, 8), doc.CurrentRevision.Slices[1]);
        await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(1), "x", new RectI(1, 1, 2, 2)), null, Ct);
        Assert.Equal(S(1, "x", 1, 1, 2, 2), doc.CurrentRevision.Slices[0]);

        Assert.Equal(baseline + 3, Entries(doc));
        Assert.Equal("Edit Slice", LastEntryName(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(S(1, "a", 0, 0, 10, 10), doc.CurrentRevision.Slices[0]);
    }

    [Fact]
    public async Task UpdateSlice_OfAnUnknownId_FailsAndLeavesTheDocument()
    {
        var doc = await Doc();
        await SetUp(doc, S(1, "a", 0, 0, 10, 10));
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(99), "x", null), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal("UnknownLayer", result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task RemoveSlices_DropsOnlyTheListedIds_KeepsOrder_IgnoresUnknownIds_AndUndoRestoresOrder()
    {
        var doc = await Doc();
        var a = S(1, "a", 0, 0, 10, 10);
        var b = S(2, "b", 20, 0, 10, 10);
        var c = S(3, "c", 40, 0, 10, 10);
        await SetUp(doc, a, b, c);
        int baseline = Entries(doc);

        var result = await doc.ExecuteAsync(
            new RemoveSlicesCommand(new[] { new SliceId(1), new SliceId(3), new SliceId(99) }),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { b }, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal(baseline + 1, Entries(doc));
        Assert.Equal("Delete Slice", LastEntryName(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { a, b, c }, doc.CurrentRevision.Slices.ToArray());
    }

    [Fact]
    public async Task SetSlices_ReplacesTheList_InOneEntry_AndUndoRestoresIt()
    {
        var doc = await Doc();
        var a = S(1, "a", 0, 0, 10, 10);
        await SetUp(doc, a);
        int baseline = Entries(doc);
        var replacement = new[] { S(5, "z", 1, 1, 2, 2), S(6, "y", 3, 3, 4, 4) };

        Assert.True((await doc.ExecuteAsync(new SetSlicesCommand(replacement.ToImmutableArray()), null, Ct)).Succeeded);

        Assert.Equal(replacement, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal(baseline + 1, Entries(doc));
        Assert.Equal("Set Slices", LastEntryName(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { a }, doc.CurrentRevision.Slices.ToArray());
    }

    [Fact]
    public async Task CommandsThatChangeNothing_PublishNothing()
    {
        var doc = await Doc();
        var a = S(1, "a", 0, 0, 10, 10);
        await SetUp(doc, a);
        var before = doc.CurrentRevision;
        int baseline = Entries(doc);

        Assert.True(
            (await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(1), "a", new RectI(0, 0, 10, 10)), null, Ct)).Succeeded
        );
        Assert.True((await doc.ExecuteAsync(new UpdateSliceCommand(new SliceId(1), null, null), null, Ct)).Succeeded);
        Assert.True((await doc.ExecuteAsync(new RemoveSlicesCommand(new[] { new SliceId(42) }), null, Ct)).Succeeded);
        Assert.True((await doc.ExecuteAsync(new SetSlicesCommand([a]), null, Ct)).Succeeded);

        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(baseline, Entries(doc));
    }

    [Fact]
    public async Task InvalidSlices_AreRefused_AndNothingIsPublished()
    {
        var doc = await Doc();
        await SetUp(doc, S(1, "a", 0, 0, 10, 10));
        var before = doc.CurrentRevision;

        async Task Refused(DocumentCommand command)
        {
            var result = await doc.ExecuteAsync(command, null, Ct);
            Assert.False(result.Succeeded);
            Assert.Equal("InvalidSliceException", result.Failure!.Code);
            Assert.Same(before, doc.CurrentRevision);
        }

        await Refused(new AddSliceCommand(S(2, "empty", 0, 0, 0, 5)));
        await Refused(new AddSliceCommand(S(3, "negative", 0, 0, 5, -1)));
        await Refused(new AddSliceCommand(S(1, "same id", 20, 0, 5, 5)));
        await Refused(new AddSliceCommand(S(6, "past the largest coordinate", int.MaxValue, 0, 1, 5)));
        await Refused(new UpdateSliceCommand(new SliceId(1), null, new RectI(0, 0, 0, 0)));
        await Refused(new SetSlicesCommand([S(4, "a", 0, 0, 1, 1), S(4, "b", 2, 0, 1, 1)]));
        await Refused(new SetSlicesCommand([S(5, "flat", 0, 0, 3, 0)]));
    }
}
