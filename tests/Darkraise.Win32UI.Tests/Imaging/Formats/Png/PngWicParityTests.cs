using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

// The managed PNG codec against WIC, which decoded every PNG before it: the same files give the same pixels,
// depth and ICC profile. Two differences are intended and asserted here as rules: a plain 16-bit greyscale
// image stays 16-bit (WIC reduced it to 8), and the managed decoder reports the orientation of a PNG's eXIf,
// which WIC ignores (it reports 1). Windows only, since WIC is the oracle.
public sealed class PngWicParityTests
{
    private const int W = 23;
    private const int H = 19;

    private static readonly string[] SkippedDirectories =
    [
        "bin",
        "obj",
        ".git",
        "node_modules",
        "artifacts",
        "TestResults",
        ".vs",
        ".superpowers",
        ".worktrees",
        ".claude",
    ];

    private static (MemoryPixelSink Sink, byte[]? Icc, MetadataBlocks Blocks) Managed(byte[] file)
    {
        var sink = new MemoryPixelSink();
        var result = TestPng.Decode(file, sink, CancellationToken.None);
        return (sink, result.IccProfile, new MetadataBlocks(result.Exif, result.Xmp));
    }

    private static (MemoryPixelSink Sink, byte[]? Icc, MetadataBlocks Blocks) Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var decoder = new WicDecoder(factory);
        var sink = new MemoryPixelSink();
        decoder.DecodeToSink(file, sink, CancellationToken.None, out byte[]? icc);
        return (sink, icc, decoder.ReadFrameMetadata(file, WicMetadataBlocks.Read));
    }

    // A PNG whose eXIf holds a big-endian IFD with one entry, Orientation (0x0112) = 6, and whose iTXt holds an XMP packet.
    private static (byte[] File, byte[] Exif, byte[] Xmp) ExifAndXmpFixture()
    {
        byte[] exif =
        [
            0x4D,
            0x4D,
            0x00,
            0x2A,
            0x00,
            0x00,
            0x00,
            0x08,
            0x00,
            0x01,
            0x01,
            0x12,
            0x00,
            0x03,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x06,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        byte[] packet = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[] file = PngFixture.Encode(
            W,
            H,
            8,
            6,
            false,
            PngFixture.Samples(W, H, 8, 6),
            extra: [PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(packet)]
        );
        return (file, exif, packet);
    }

    // Null when both decoders agree, otherwise what differs first. A file that one decoder refuses is a
    // difference too, so one bad file is reported by name instead of ending the run.
    private static string? Difference(byte[] file)
    {
        (MemoryPixelSink Sink, byte[]? Icc, MetadataBlocks Blocks) managed;
        (MemoryPixelSink Sink, byte[]? Icc, MetadataBlocks Blocks) wic;
        try
        {
            managed = Managed(file);
        }
        catch (FileFormatException ex)
        {
            return $"the managed decoder refuses it: {ex.Message}";
        }
        try
        {
            wic = Wic(file);
        }
        catch (FileFormatException ex)
        {
            return $"WIC refuses it: {ex.Message}";
        }
        if (managed.Sink.Format != wic.Sink.Format)
            return $"format: managed {managed.Sink.Format}, WIC {wic.Sink.Format}";
        if (managed.Sink.Size != wic.Sink.Size)
            return $"size: managed {managed.Sink.Size}, WIC {wic.Sink.Size}";
        int at = managed.Sink.Pixels.AsSpan().CommonPrefixLength(wic.Sink.Pixels);
        if (at != managed.Sink.Pixels.Length)
            return $"first differing byte {at}: managed {managed.Sink.Pixels[at]}, WIC {wic.Sink.Pixels[at]}";
        if (!(managed.Icc ?? []).AsSpan().SequenceEqual(wic.Icc ?? []))
            return $"ICC profile: managed {managed.Icc?.Length ?? 0} bytes, WIC {wic.Icc?.Length ?? 0} bytes";
        // The EXIF orientation and the EXIF and XMP blocks are not compared: WIC does not read a PNG's eXIf and XMP
        // iTXt as the bytes the file holds (probe, 2026-10-20: WIC exif none, xmp none), so it reports orientation 1
        // and cannot be the oracle for them. PngChunkReaderTests pins the managed reader's eXIf and XMP instead.
        return null;
    }

    [Theory]
    [MemberData(nameof(PngFixture.EveryTypeDepthAndInterlace), MemberType = typeof(PngFixture))]
    public void EveryColourTypeAndDepth_DecodesAsWicDecodesIt(int colorType, int depth, bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[] file = PngFixture.Encode(
            W,
            H,
            depth,
            colorType,
            interlaced,
            samples,
            palette: PngFixture.PaletteFor(colorType, depth)
        );

        if (colorType == 0 && depth == 16)
        {
            var managed = Managed(file).Sink;
            var wic = Wic(file).Sink;
            Assert.Equal(TileFormat.Bgra16, managed.Format);
            Assert.Equal(TileFormat.Bgra8, wic.Format);
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int sample = samples[(y * W) + x];
                Assert.Equal(new[] { (ushort)sample, (ushort)sample, (ushort)sample, (ushort)0xFFFF }, managed.Pixel16At(x, y));
                // WIC's reduction to 8 bits rounds or truncates; either is within one step of the rounded value.
                int narrowed = ((sample * 255) + 32767) / 65535;
                Assert.InRange(wic.Pixel8At(x, y)[2], narrowed - 1, narrowed + 1);
            }
            return;
        }
        Assert.Null(Difference(file));
    }

    [Theory]
    [MemberData(nameof(PngFixture.TransparencyVariants), MemberType = typeof(PngFixture))]
    public void Transparency_DecodesAsWicDecodesIt(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[] transparency = PngFixture.Transparency(colorType, kind, samples, palette);

        Assert.Null(
            Difference(
                PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency)
            )
        );
    }

    [Fact]
    public void AnEmbeddedProfile_IsTheOneWicReports()
    {
        byte[] profile = IccTestProfiles.SRgb();
        byte[] file = PngFixture.Encode(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6), extra: [PngFixture.Iccp(profile)]);

        Assert.Equal(profile, Managed(file).Icc);
        Assert.Null(Difference(file));
    }

    [Fact]
    public void AnEmbeddedExifBlockAndXmpPacket_DecodeAsWicDecodesThem()
    {
        byte[] file = ExifAndXmpFixture().File;

        Assert.Equal(6, Managed(file).Sink.ExifOrientation);
        Assert.Null(Difference(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatTheManagedEncoderWrites_WicReadsBackExactly(bool wide)
    {
        var size = new SizeI(37, 29);
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixels = wide ? SyntheticImage.Bgra16(37, 29, seed: 5) : SyntheticImage.BgraWithAlpha(37, 29);

        byte[] file = TestPng.Encode(pixels, size, format);

        var wic = Wic(file);
        Assert.Equal(format, wic.Sink.Format);
        Assert.Equal(pixels, wic.Sink.Pixels);
        Assert.Null(Difference(file));
    }

    [Fact]
    public void EveryPngInTheRepository_DecodesAsWicDecodesIt()
    {
        string root = RepositoryRoot();
        var differences = new List<string>();
        int compared = 0;
        foreach (string path in PngFiles(root))
        {
            string name = Path.GetRelativePath(root, path).Replace('\\', '/');
            // The conformance and fuzz corpora have their own oracles (libpng, apngdis, the fuzz harness) and are built
            // to hold the differences this class asserts as rules or as their own theories.
            if (
                name.StartsWith("tests/assets/verification/fuzz/", StringComparison.Ordinal)
                || name.StartsWith("tests/assets/verification/conformance/", StringComparison.Ordinal)
            )
                continue;
            byte[] file = File.ReadAllBytes(path);
            compared++;
            if (Difference(file) is { } difference)
                differences.Add($"{name}: {difference}");
        }

        Assert.True(differences.Count == 0, string.Join("\n", differences));
        Assert.True(compared >= 50, $"only {compared} PNG files were found under {root}");
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Darkraise Framework.slnx was not found above the test output.");
    }

    private static IEnumerable<string> PngFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string child in Directory.GetDirectories(directory))
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(child)))
                    pending.Push(child);
            }
            foreach (string file in Directory.GetFiles(directory, "*.png"))
                yield return file;
        }
    }
}
