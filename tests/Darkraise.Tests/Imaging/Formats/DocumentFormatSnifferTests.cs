using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Camera raw discrimination (FR-FILE-09, doc 10 §Probe funnel). Raw files open with TIFF magic — the
// corpus ARW starts II*\0 exactly as a real TIFF does — so before this the signature table matched them
// as TIFF and handed them to WIC. NeedsDevelop was therefore false on every path, which made
// NeedsDevelopException unreachable and left the whole Develop divert dead code.
public sealed class DocumentFormatSnifferTests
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
        try
        {
            Assert.Equal(DocumentKind.Other, Sniff(await File.ReadAllBytesAsync(path, Ct), Path.GetExtension(path)));
            // Left to the registry, it is recognised as TIFF, and the TIFF codec finds no pixels in it to decode.
            using var source = ByteSource.FromFile(path);
            var registry = global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault();
            Assert.Equal("tiff", registry.Detect(source, Path.GetExtension(path))?.Id);
            var ex = Assert.Throws<MalformedFileException>(() =>
                registry.DecodeToBuffer(source, extensionHint: Path.GetExtension(path))
            );
            Assert.StartsWith("TIFF page 0", ex.Message, StringComparison.Ordinal);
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
        byte[] png = TestPng.Encode(SyntheticImage.Bgra8(size.Width, size.Height, seed: 9), size, TileFormat.Bgra8);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.arw");
        await File.WriteAllBytesAsync(path, png, Ct);
        await using var engine = NewEngine();
        try
        {
            Assert.Equal(DocumentKind.Other, Sniff(await File.ReadAllBytesAsync(path, Ct), Path.GetExtension(path)));
            using (var source = ByteSource.FromFile(path))
                Assert.Equal("png", TestEngines.Registry.Detect(source, Path.GetExtension(path))?.Id);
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
        try
        {
            Assert.Equal(DocumentKind.Other, Sniff(await File.ReadAllBytesAsync(path, Ct), Path.GetExtension(path)));
            // Left to the registry, it is recognised as TIFF, and the TIFF codec finds no pixels in it to decode.
            using var source = ByteSource.FromFile(path);
            var registry = global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault();
            Assert.Equal("tiff", registry.Detect(source, Path.GetExtension(path))?.Id);
            var ex = Assert.Throws<MalformedFileException>(() =>
                registry.DecodeToBuffer(source, extensionHint: Path.GetExtension(path))
            );
            Assert.StartsWith("TIFF page 0", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Sniff_NamesDocumentsAndRawFromContentAndExtension()
    {
        Assert.Equal(DocumentKind.Other, Sniff(MinimalTiff(), ".nef"));
        Assert.Equal(DocumentKind.CameraRaw, Sniff(MinimalTiff(0x010F), ".nef"));
        Assert.Equal(DocumentKind.Other, Sniff(MinimalTiff(0x010F), ".tif"));
        Assert.Equal(DocumentKind.CameraRaw, Sniff(MinimalTiff(0xC612), ".tif"));
        Assert.Equal(DocumentKind.Dfp, Sniff([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00], ".dfp"));
        Assert.Equal(DocumentKind.Psd, Sniff([.. "8BPS"u8, 0x00, 0x01], ".psd"));
        // The containers that are no TIFF, whatever the file is called.
        Assert.Equal(DocumentKind.CameraRaw, Sniff([.. "FUJIFILMCCD-RAW 0201"u8], ".jpg"));
        Assert.Equal(DocumentKind.CameraRaw, Sniff([0, 0, 0, 24, .. "ftypcrx "u8, 0, 0, 0, 1, .. "crx isom"u8], ".heic"));
        Assert.Equal(DocumentKind.Other, Sniff([0, 0, 0, 24, .. "ftypavif"u8, 0, 0, 0, 0, .. "avifmif1"u8], ".cr3"));
        var size = new SizeI(4, 4);
        Assert.Equal(
            DocumentKind.Other,
            Sniff(TestPng.Encode(SyntheticImage.Bgra8(4, 4, seed: 2), size, TileFormat.Bgra8), ".png")
        );

        byte[] truncated = MinimalTiff(0x010F);
        BinaryPrimitives.WriteUInt16LittleEndian(truncated.AsSpan(8), 40); // forty entries declared, three present
        Assert.Equal(DocumentKind.Other, Sniff(truncated, ".nef"));
        Assert.Equal(DocumentKind.Other, Sniff([0x49, 0x49, 0x2A, 0x00, 0xFF, 0xFF], ".nef"));
    }

    [Fact]
    public void DocumentFormats_ListDfpAndPsd()
    {
        Assert.Equal(2, DocumentFormats.All.Count);
        AssertRow(DocumentFormats.All[0], "dfp", ".dfp", canSave: true);
        AssertRow(DocumentFormats.All[1], "psd", ".psd", canSave: false);

        static void AssertRow(DocumentFormatInfo row, string id, string extension, bool canSave)
        {
            Assert.Equal(id, row.Id);
            Assert.Equal([extension], row.Extensions);
            Assert.True(row.CanOpen);
            Assert.Equal(canSave, row.CanSave);
        }
    }

    private static DocumentKind Sniff(byte[] file, string extension)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return DocumentFormatSniffer.Sniff(source, extension);
    }

    // A little-endian TIFF whose one IFD carries only ImageWidth and ImageLength: a real TIFF to the probe (the
    // II* magic and a well-formed IFD0) that, with no Make tag and no DNG version, can never be a camera raw.
    // extraTag, when given, adds a third SHORT entry: 0x010F (Make) or 0xC612 (DNGVersion) for the raw cases.
    internal static byte[] MinimalTiff(ushort? extraTag = null)
    {
        int entries = extraTag is null ? 2 : 3;
        var tiff = new byte[8 + 2 + (entries * 12) + 4];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8); // IFD0 right after the header
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), (ushort)entries); // then a zero next-IFD offset
        WriteShortEntry(tiff.AsSpan(10), tag: 0x0100, value: 8); // ImageWidth
        WriteShortEntry(tiff.AsSpan(22), tag: 0x0101, value: 8); // ImageLength
        if (extraTag is { } tag)
            WriteShortEntry(tiff.AsSpan(34), tag, value: 1);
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
