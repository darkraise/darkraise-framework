using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Camera raw discrimination (FR-FILE-09, doc 10 §Probe funnel). Raw files open with TIFF magic — the
// corpus ARW starts II*\0 exactly as a real TIFF does — so before this the signature table matched them
// as TIFF and handed them to WIC. NeedsDevelop was therefore false on every path, which made
// NeedsDevelopException unreachable and left the whole Develop divert dead code.
public sealed class RawProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Fact]
    public async Task AGenuineTiff_StillProbesAsTiff()
    {
        // The discriminating negative control. A rule that fired on TIFF magic alone would drag every
        // real TIFF into Develop and break TIFF open outright, and this synthetic one carries no camera
        // tags at all — which is exactly what separates it from the corpus raw.
        var size = new SizeI(8, 8);
        byte[] tiff = new WicEncoder(new WicFactory()).EncodeTiff(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 3),
            size,
            TileFormat.Bgra8,
            TiffCompression.Zip
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        await File.WriteAllBytesAsync(path, tiff, Ct);
        await using var engine = NewEngine();
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Tiff, probe.Format);
            Assert.False(probe.NeedsDevelop);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ARawExtensionOnNonRawContent_IsNotCameraRaw()
    {
        // "Content, not extension, governs" (FR-FILE-03) still holds: the extension only breaks the tie
        // between two files that BOTH open with TIFF magic. A PNG called .arw is a PNG.
        var size = new SizeI(4, 4);
        byte[] png = new WicEncoder(new WicFactory()).EncodePng(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 9),
            size,
            TileFormat.Bgra8
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.arw");
        await File.WriteAllBytesAsync(path, png, Ct);
        await using var engine = NewEngine();
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Png, probe.Format);
            Assert.False(probe.NeedsDevelop);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnOrdinaryTiffUnderARawExtension_IsStillATiff()
    {
        // The mirror image, pinning the IFD half: a raw extension alone must not be enough. This file
        // has no Make tag, so renaming an editor's TIFF to .arw cannot divert it into Develop.
        var size = new SizeI(8, 8);
        byte[] tiff = new WicEncoder(new WicFactory()).EncodeTiff(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 4),
            size,
            TileFormat.Bgra8,
            TiffCompression.None
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.arw");
        await File.WriteAllBytesAsync(path, tiff, Ct);
        await using var engine = NewEngine();
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Tiff, probe.Format);
            Assert.False(probe.NeedsDevelop);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
