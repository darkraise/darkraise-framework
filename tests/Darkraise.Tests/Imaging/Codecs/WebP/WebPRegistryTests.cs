using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebP in the default registry (spec Ruling 22): no host codec is needed to decode, encode or export it, and a host
// codec takes WebP only when registered above CodecPriority.Default.
public sealed class WebPRegistryTests
{
    private const int Width = 33;
    private const int Height = 65;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Default_registry_ships_webp()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        Assert.IsType<WebPCodec>(
            registry.Find(
                "webp",
                CodecCapabilities.Decode
                    | CodecCapabilities.MultiFrameDecode
                    | CodecCapabilities.Encode
                    | CodecCapabilities.MultiFrameEncode
            )
        );

        byte[] rgba = Gradient();
        foreach (bool lossless in (ReadOnlySpan<bool>)[false, true])
        {
            byte[] file = Encode(registry, rgba, lossless);
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Equal("webp", registry.Detect(source)?.Id);
            ImageInfo info = registry.Identify(source, cancellationToken: Ct);
            Assert.Equal((Width, Height, 1), (info.Width, info.Height, info.FrameCount));
            using EnginePixelBuffer decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8, cancellationToken: Ct);
            byte[] pixels = Rows(decoded);
            if (lossless)
                Assert.Equal(rgba, pixels);
            else
                Assert.True(MeanDelta(rgba, pixels) < 4, $"mean delta {MeanDelta(rgba, pixels)}");
        }

        var above = new FixtureWebPCodec();
        CodecRegistry hosted = CodecRegistry.CreateDefault().ToBuilder().Add(above, CodecPriority.Default + 1).Build();
        Assert.Same(above, hosted.Find("webp", CodecCapabilities.Decode));
        Assert.Same(above, hosted.Find("webp", CodecCapabilities.Encode));

        CodecRegistry trailing = CodecRegistry.CreateDefault().ToBuilder().Add(new FixtureWebPCodec()).Build();
        Assert.IsType<WebPCodec>(trailing.Find("webp", CodecCapabilities.Decode));
        Assert.IsType<WebPCodec>(trailing.Find("webp", CodecCapabilities.Encode));
    }

    // An editor-free ExportService over the default registry: Preserve writes the document's EXIF (stamped upright, as
    // the exported frame is) and XMP, and warns once that IPTC, which WebP has no chunk for, was not carried.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Export_carries_exif_and_xmp(bool lossless)
    {
        byte[] exif = ExifOrientation.Stamp(null, 6)!;
        byte[] xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8.ToArray();
        byte[] iptc = [0x1C, 0x02, 0x00, 0x00, 0x02, 0x00, 0x04];
        var size = new SizeI(Width, Height);
        DocumentRevision revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            new DocumentMetadata
            {
                ExifBlock = exif,
                XmpBlock = xmp,
                IptcBlock = iptc,
            }
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-webp-export-{Guid.NewGuid():N}.webp");
        try
        {
            var settings = new ExportSettings(
                "webp",
                new WebPOptions(lossless, 75),
                Resize: null,
                MetadataPolicy.Preserve,
                ExportColorMode.KeepWorkingProfile
            );
            ExportResult result = await service.ExportAsync(revision, path, settings, null, Ct);

            byte[] file = await File.ReadAllBytesAsync(path, Ct);
            using IByteSource written = ByteSource.FromMemory(file);
            ImageInfo info = new WebPCodec().Identify(written, DecodeLimits.Default, Ct);
            Assert.Equal((Width, Height), (info.Width, info.Height));
            Assert.Equal(ExifOrientation.Stamp(exif, 1), info.Exif);
            Assert.Equal(xmp, info.Xmp);
            Assert.Equal(lossless, WebPTestReader.List(file).Chunks.Any(c => c.FourCc == "VP8L"));
            OperationWarning warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
            Assert.Contains(
                "Xmp",
                Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
                StringComparison.Ordinal
            );
            Assert.Equal("export.metadata-not-carried", warning.Code);
            Assert.Contains("IPTC", warning.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("EXIF", warning.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The editor's ExportFormats.For lists a row supported when the engine's registry finds an encoder for it; an
    // engine given no codecs holds the default registry, whose WebPCodec encodes.
    [Fact]
    public async Task Default_registry_encodes_for_the_editor()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.IsType<WebPCodec>(engine.Codecs.Find("webp", CodecCapabilities.Encode));
        Assert.Null(engine.WebPUnavailableNote);
    }

    // An opaque colour gradient, RGBA.
    private static byte[] Gradient()
    {
        var rgba = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int o = 4 * ((y * Width) + x);
                rgba[o] = (byte)(7 * x);
                rgba[o + 1] = (byte)(3 * y);
                rgba[o + 2] = (byte)(2 * (x + y));
                rgba[o + 3] = 255;
            }
        }
        return rgba;
    }

    private static byte[] Encode(CodecRegistry registry, byte[] rgba, bool lossless)
    {
        using var buffer = EnginePixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        for (int y = 0; y < Height; y++)
            rgba.AsSpan(y * Width * 4, Width * 4).CopyTo(buffer.GetRow(0, y));
        using var output = new MemoryStream();
        registry.Encode("webp", [new EncodeFrame(buffer)], output, new WebPEncoderOptions { Lossless = lossless }, Ct);
        return output.ToArray();
    }

    private static byte[] Rows(EnginePixelBuffer buffer)
    {
        var rgba = new byte[buffer.Width * buffer.Height * 4];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..(buffer.Width * 4)].CopyTo(rgba.AsSpan(y * buffer.Width * 4));
        return rgba;
    }

    private static double MeanDelta(byte[] a, byte[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
}
