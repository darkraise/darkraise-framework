using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Xunit;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

// Every export format encodes through the engine's codec registry: the file it writes decodes, through that same
// registry, to the flattened document, and the source's EXIF, XMP and IPTC reach the containers that carry them.
public sealed class RegistryExportTests
{
    private const int W = 37;
    private const int H = 29;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Encoders() => ["png8", "png16", "gif", "jpeg", "tiff8", "tiff16", "webp"];

    [Theory]
    [MemberData(nameof(Encoders))]
    public async Task Export_EveryEncoder(string encoder)
    {
        var webp = new FixtureWebPCodec();
        await using var engine = NewEngine(webp);
        // GIF quantises, so the lossless cases use a six-colour picture; JPEG gets the smooth gradient its tolerance
        // was measured on.
        byte[] pixels = encoder == "jpeg" ? SyntheticImage.Gradient(W, H) : SixColours();
        var (settings, extension) = encoder switch
        {
            "png8" => (Settings("png", new PngOptions(PixelDepthOption.Bpc8, Alpha: true)), ".png"),
            "png16" => (Settings("png", new PngOptions(PixelDepthOption.Bpc16, Alpha: true)), ".png"),
            "gif" => (Settings("gif", new GifOptions(Dither: false)), ".gif"),
            "jpeg" => (Settings("jpeg", new JpegOptions(90, ChromaSubsampling.Y444)), ".jpg"),
            "tiff8" => (Settings("tiff", new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8)), ".tif"),
            "tiff16" => (Settings("tiff", new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc16)), ".tif"),
            "webp" => (Settings("webp", new WebPOptions(Lossless: true, Quality: 60)), ".webp"),
            _ => throw new ArgumentOutOfRangeException(nameof(encoder), encoder, null),
        };

        string source = await WriteTempAsync(".png", EncodePng(pixels));
        string destination = TempPath(extension);
        try
        {
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            var revision = opened.Document.CurrentRevision;
            byte[] expected = Bgra(engine.Export.FlattenToRgba8(revision, Ct).Rgba);

            await engine.Export.ExportAsync(revision, destination, settings, null, Ct);

            using IByteSource written = ByteSource.FromFile(destination);
            ImageInfo info = engine.Codecs.Identify(written, cancellationToken: Ct);
            Assert.Equal((W, H), (info.Width, info.Height));
            if (encoder is "png16" or "tiff16")
                Assert.Equal(16, info.BitsPerSample);
            using PixelBuffer decoded = engine.Codecs.DecodeToBuffer(written, target: PixelFormat.Bgra8, cancellationToken: Ct);
            byte[] actual = Packed(decoded);

            if (encoder == "jpeg")
                AssertWithinJpegTolerance(expected, actual);
            else
                Assert.Equal(expected, actual);
            if (encoder == "webp")
                Assert.Equal([(true, 60)], webp.Calls.ToArray());
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }

    public static TheoryData<string, MetadataPolicy> MetadataCases() =>
        new()
        {
            { "jpeg", MetadataPolicy.Preserve },
            { "tiff", MetadataPolicy.Preserve },
            { "jpeg", MetadataPolicy.StripAll },
            { "tiff", MetadataPolicy.StripAll },
        };

    [Theory]
    [MemberData(nameof(MetadataCases))]
    public async Task JpegAndTiff_KeepExifXmpAndIptc(string target, MetadataPolicy policy)
    {
        await using var engine = NewEngine(new FixtureWebPCodec());
        byte[] file = WithOrientation6(WicDecodeCodecTests.WithBlocks(WicDecodeCodecTests.WicEncoded(Wic.ContainerFormatJpeg)));
        using IByteSource fixture = ByteSource.FromMemory(file);
        ImageInfo before = engine.Codecs.Identify(fixture, cancellationToken: Ct);
        Assert.Equal(6, ExifOrientation(before.Exif!));
        Assert.NotNull(before.Xmp);
        Assert.NotNull(before.Iptc);

        string source = await WriteTempAsync(".jpg", file);
        string destination = TempPath(target == "jpeg" ? ".jpg" : ".tif");
        try
        {
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            File.Delete(source);
            FormatOptions options =
                target == "jpeg"
                    ? new JpegOptions(90, ChromaSubsampling.Y444)
                    : new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8);
            var result = await engine.Export.ExportAsync(
                opened.Document.CurrentRevision,
                destination,
                new ExportSettings(target, options, Resize: null, policy, ExportColorMode.KeepWorkingProfile),
                null,
                Ct
            );
            Assert.Empty(result.Warnings);

            using IByteSource written = ByteSource.FromFile(destination);
            ImageInfo after = engine.Codecs.Identify(written, cancellationToken: Ct);
            if (policy == MetadataPolicy.Preserve)
            {
                // The source's EXIF holds only its orientation, stamped 1 on export. A TIFF keeps orientation in its own
                // directory and writes no tag for 1, so its file has no EXIF block left.
                Assert.Equal(1, after.Orientation);
                if (target == "jpeg")
                    Assert.Equal(1, ExifOrientation(Assert.IsType<byte[]>(after.Exif)));
                else
                    Assert.Null(after.Exif);
                // WIC may reserialise the XMP packet on write (Task 19 ruling), so its marker stands for the packet.
                Assert.Contains(
                    XmpMarker(before.Xmp!),
                    Encoding.UTF8.GetString(Assert.IsType<byte[]>(after.Xmp)),
                    StringComparison.Ordinal
                );
                Assert.Equal(before.Iptc, after.Iptc);
            }
            else
            {
                Assert.Null(after.Exif);
                Assert.Null(after.Xmp);
                Assert.Null(after.Iptc);
            }
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }

    private static EngineRuntime NewEngine(FixtureWebPCodec webp) =>
        EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = CodecRegistry.CreateDefault().ToBuilder().Add(webp, CodecPriority.Default + 1).Build(),
            }.UseWindowsImaging()
        );

    private static ExportSettings Settings(string format, FormatOptions options) =>
        new(format, options, Resize: null, MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile);

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");

    private static async Task<string> WriteTempAsync(string extension, byte[] bytes)
    {
        string path = TempPath(extension);
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static byte[] SixColours()
    {
        uint[] palette = [0xFF1E90FF, 0xFFFF4500, 0xFF2E8B57, 0xFFFFD700, 0xFF000000, 0xFFFFFFFF];
        var data = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
            BinaryPrimitives.WriteUInt32LittleEndian(
                data.AsSpan(((y * W) + x) * 4),
                palette[((x / 3) + (y / 4)) % palette.Length]
            );
        return data;
    }

    private static byte[] EncodePng(byte[] bgra)
    {
        using var buffer = PixelBuffer.Wrap(bgra, W, H, PixelFormat.Bgra8, W * 4);
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], output, new EncoderOptions(), Ct);
        return output.ToArray();
    }

    private static byte[] Bgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }

    private static byte[] Packed(PixelBuffer buffer)
    {
        int row = buffer.Format.MinStride(0, buffer.Width);
        var packed = new byte[row * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..row].CopyTo(packed.AsSpan(y * row));
        return packed;
    }

    // The quality-90 4:4:4 bound WicEncodeCodecTests measures on the same gradient (Task 20 ruling).
    private static void AssertWithinJpegTolerance(byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        int worst = 0;
        long total = 0;
        for (int i = 0; i < expected.Length; i += 4)
        {
            for (int c = 0; c < 3; c++)
            {
                int delta = Math.Abs(expected[i + c] - actual[i + c]);
                worst = Math.Max(worst, delta);
                total += delta;
            }
        }
        Assert.True(worst <= 32 && total <= 3L * W * H * 3, $"worst channel error {worst}, total {total}");
    }

    // WithBlocks writes a one-entry IFD0 whose only tag is orientation 1; its value sits 18 bytes into the TIFF
    // structure that follows "Exif\0\0".
    private static byte[] WithOrientation6(byte[] jpeg)
    {
        int exif = jpeg.AsSpan().IndexOf("Exif\0\0"u8);
        Assert.True(exif > 0);
        var patched = (byte[])jpeg.Clone();
        Assert.Equal(0x0112, BinaryPrimitives.ReadUInt16LittleEndian(patched.AsSpan(exif + 6 + 10)));
        BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(exif + 6 + 18), 6);
        return patched;
    }

    private static string XmpMarker(byte[] xmp)
    {
        string packet = Encoding.UTF8.GetString(xmp);
        const string attribute = "xmp:CreatorTool=\"";
        int start = packet.IndexOf(attribute, StringComparison.Ordinal) + attribute.Length;
        Assert.True(start >= attribute.Length, "the fixture's XMP packet names no CreatorTool");
        return packet[start..packet.IndexOf('"', start)];
    }

    // Tag 0x0112 in IFD0 of a TIFF-structured EXIF block, or null.
    private static int? ExifOrientation(byte[] exif)
    {
        bool little = exif[0] == 0x49;
        ushort U16(int at) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(exif.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(exif.AsSpan(at));
        int ifd = (int)(
            little
                ? BinaryPrimitives.ReadUInt32LittleEndian(exif.AsSpan(4))
                : BinaryPrimitives.ReadUInt32BigEndian(exif.AsSpan(4))
        );
        int count = U16(ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (U16(entry) == 0x0112)
                return U16(entry + 8);
        }
        return null;
    }
}
