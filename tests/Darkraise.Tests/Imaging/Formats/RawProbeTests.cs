using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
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
        byte[] tiff = MinimalTiff();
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
        byte[] png = PngEncoder.Encode(SyntheticImage.Bgra8(size.Width, size.Height, seed: 9), size, TileFormat.Bgra8);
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
        byte[] tiff = MinimalTiff();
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

    // A little-endian TIFF whose one IFD carries only ImageWidth and ImageLength: a real TIFF to the probe (the
    // II* magic and a well-formed IFD0) that, with no Make tag and no DNG version, can never be a camera raw.
    private static byte[] MinimalTiff()
    {
        var tiff = new byte[8 + 2 + (2 * 12) + 4];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8); // IFD0 right after the header
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 2); // two entries, then a zero next-IFD offset
        WriteShortEntry(tiff.AsSpan(10), tag: 0x0100, value: 8); // ImageWidth
        WriteShortEntry(tiff.AsSpan(22), tag: 0x0101, value: 8); // ImageLength
        return tiff;

        static void WriteShortEntry(Span<byte> entry, ushort tag, ushort value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(entry, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], 3); // SHORT
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[8..], value);
        }
    }
}
