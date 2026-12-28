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
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class SystemCodecExportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<Document> NewDocAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(
            new SizeI(32, 16),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Color(0xFF336699),
            Ct
        );

    // TIFF is a portable codec now: the export writes the document's pixels as an RGBA page, which reads back exactly.
    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Zip)]
    [InlineData(TiffCompression.PackBits)]
    public async Task Export_Tiff_WithoutSystemCodecs_UsesThePortableCodec(TiffCompression compression)
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(engine);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        try
        {
            var settings = new ExportSettings(
                "tiff",
                new TiffOptions(compression, PixelDepthOption.Bpc8),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            await engine.Export.ExportAsync(doc.CurrentRevision, path, settings, null, Ct);

            using EnginePixelBuffer pixels = CodecRegistry
                .CreateDefault()
                .DecodeToBuffer(ByteSource.FromMemory(File.ReadAllBytes(path)));
            Assert.Equal(PixelFormat.Rgba8, pixels.Format);
            Assert.Equal((32, 16), (pixels.Width, pixels.Height));
            for (int y = 0; y < pixels.Height; y++)
            {
                ReadOnlySpan<byte> row = pixels.GetRow(0, y);
                for (int x = 0; x < row.Length; x += 4)
                    Assert.Equal((byte[])[0x33, 0x66, 0x99, 0xFF], row.Slice(x, 4).ToArray());
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Export_Png_WithoutSystemCodecs_StillWorks()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(engine);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            await engine.Export.ExportAsync(doc.CurrentRevision, path, settings, null, Ct);
            Assert.True(new FileInfo(path).Length > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Runtime_Export_IsOneInstance()
    {
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Same(engine.Export, engine.Export);
    }

    [Fact]
    public async Task Runtime_Export_AfterDispose_Throws()
    {
        var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        await engine.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => engine.Export);
    }
}
