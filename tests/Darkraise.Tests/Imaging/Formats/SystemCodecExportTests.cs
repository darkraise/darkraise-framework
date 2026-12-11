using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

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

    [Fact]
    public async Task Export_Tiff_WithoutSystemCodecs_IsCodecUnavailable()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(engine);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        try
        {
            var settings = new ExportSettings(
                "tiff",
                new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            await Assert.ThrowsAsync<CodecUnavailableException>(() =>
                engine.Export.ExportAsync(doc.CurrentRevision, path, settings, null, Ct)
            );
            Assert.False(File.Exists(path));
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
