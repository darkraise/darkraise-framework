using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

// A30 against a real engine document: a combined pixel-and-PPI edit is ONE history step.
public sealed class ImageSizeHistoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PixelsAndPpiTogether_AreOneUndoStep()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var vm = new ImageSizeViewModel(256, 256, 72) { Resample = true };
        vm.Ppi = 144; // holds the print size, so the pixels double too: two engine commands
        int before = doc.History.Snapshot.Entries.Length;

        await ImageSizeDialog.ApplyAsync(vm, new DocumentLayerEditPort(doc), _ => { }, Ct);

        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
        Assert.Equal(new SizeI(512, 512), doc.CurrentRevision.CanvasSize);
        Assert.Equal(144, doc.CurrentRevision.Ppi, 6);

        await doc.History.UndoAsync(Ct);

        Assert.Equal(new SizeI(256, 256), doc.CurrentRevision.CanvasSize);
        Assert.Equal(72, doc.CurrentRevision.Ppi, 6);
    }
}
