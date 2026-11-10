using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class OpenWithSlicesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ImmutableArray<Slice> Given = [new(new SliceId(7), "hat.tex", new RectI(1, 2, 3, 4))];

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task TheOpenPortStartsTheDocumentWithTheGivenSlices()
    {
        await using var engine = NewEngine();

        var opened = await new EngineDocumentOpenPort(engine).OpenAsync(MinimalHostTests.Fixture(), null, Ct, Given);

        Assert.True(Given.SequenceEqual(opened.Surface.Slices));
        Assert.Empty(opened.Surface.History.Snapshot.Entries);
        Assert.False(opened.Surface.IsDirty);
    }

    [Fact]
    public async Task TheOpenPortWithNoListLeavesTheSlicesEmpty()
    {
        await using var engine = NewEngine();

        var opened = await new EngineDocumentOpenPort(engine).OpenAsync(MinimalHostTests.Fixture(), null, Ct);

        Assert.Empty(opened.Surface.Slices);
    }

    [Fact]
    public async Task TheCreatePortStartsTheDocumentWithTheGivenSlices()
    {
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        var decoded = await engine.Clipboard.DecodeAsync(
            new ClipboardPixels(
                ClipboardFormat.Png,
                PngBuilder.FromBgra8(SyntheticImage.Bgra8(size.Width, size.Height, seed: 3), size),
                ImmutableArray<string>.Empty
            ),
            Ct
        );
        using var read = new ClipboardReadResult(size, false, ImmutableArray<string>.Empty, decoded);

        var opened = await new EngineDocumentCreatePort(engine).CreateFromSurfaceAsync(
            read,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            ImportColorPolicy.ConvertToWorking,
            Ct,
            Given
        );

        Assert.True(Given.SequenceEqual(opened.Surface.Slices));
        Assert.Empty(opened.Surface.History.Snapshot.Entries);
    }
}
