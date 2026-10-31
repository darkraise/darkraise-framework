using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class InitialSlicesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly SizeI Size = new(8, 8);

    private static readonly ImmutableArray<Slice> Given = [new(new SliceId(7), "hat.tex", new RectI(1, 2, 3, 4))];

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static string WritePng()
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-slices-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, PngBuilder.FromBgra8(SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3), Size));
        return path;
    }

    [Fact]
    public async Task OpeningAPngWithSlicesStartsWithThemAndNoHistoryEntry()
    {
        await using var engine = NewEngine();
        string path = WritePng();
        try
        {
            var result = await engine.Documents.OpenAsync(path, new OpenOptions(Slices: Given), null, Ct);

            Assert.True(Given.SequenceEqual(result.Document.CurrentRevision.Slices));
            Assert.Empty(result.Document.History.Snapshot.Entries);
            Assert.False(result.Document.History.IsDirty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpeningAPngWithNoSliceListLeavesTheSlicesEmpty()
    {
        await using var engine = NewEngine();
        string path = WritePng();
        try
        {
            var result = await engine.Documents.OpenAsync(path, null, null, Ct);

            Assert.Empty(result.Document.CurrentRevision.Slices);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AGivenListReplacesTheOneADfpStored_AnEmptyListAndNoListBehaveAsTheyShould()
    {
        await using var engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"df-slices-{Guid.NewGuid():N}.dfp");
        ImmutableArray<Slice> stored = [new(new SliceId(1), "old", new RectI(0, 0, 2, 2))];
        try
        {
            var document = await engine.Documents.CreateAsync(
                Size,
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            Assert.True((await document.ExecuteAsync(new SetSlicesCommand(stored), null, Ct)).Succeeded);
            await engine.Documents.SaveAsync(document, path, ct: Ct);

            await using var reader = NewEngine();
            var replaced = await reader.Documents.OpenAsync(path, new OpenOptions(Slices: Given), null, Ct);
            Assert.True(Given.SequenceEqual(replaced.Document.CurrentRevision.Slices));
            Assert.Empty(replaced.Document.History.Snapshot.Entries);

            var emptied = await reader.Documents.OpenAsync(path, new OpenOptions(Slices: ImmutableArray<Slice>.Empty), null, Ct);
            Assert.Empty(emptied.Document.CurrentRevision.Slices);

            var kept = await reader.Documents.OpenAsync(path, null, null, Ct);
            Assert.True(stored.SequenceEqual(kept.Document.CurrentRevision.Slices));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CreatingFromASurfaceWithSlicesStartsWithThemAndNoHistoryEntry()
    {
        await using var engine = NewEngine();
        using var decoded = await engine.Clipboard.DecodeAsync(
            new ClipboardPixels(
                ClipboardFormat.Png,
                PngBuilder.FromBgra8(SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3), Size),
                ImmutableArray<string>.Empty
            ),
            Ct
        );

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            Ct,
            Given
        );

        Assert.True(Given.SequenceEqual(document.CurrentRevision.Slices));
        Assert.Empty(document.History.Snapshot.Entries);
        Assert.False(document.History.IsDirty);
    }
}
