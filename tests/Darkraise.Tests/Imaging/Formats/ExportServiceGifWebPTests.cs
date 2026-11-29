using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class ExportServiceGifWebPTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ExportSettings Settings(string format, FormatOptions options) =>
        new(format, options, Resize: null, MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile);

    private static string TempPath(string extension) =>
        Path.Combine(Path.GetTempPath(), $"darkraise-export-{Guid.NewGuid():N}{extension}");

    private static EngineRuntime Engine(EngineExtras? holder = null) =>
        TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = holder?.Codec is { } codec ? CodecRegistry.CreateDefault().ToBuilder().Add(codec).Build() : null,
                WebPUnavailableNote = holder?.Note,
            }
        );

    private sealed record EngineExtras(FixtureWebPCodec? Codec, string? Note);

    private static async Task<string> ExportAsync(
        EngineRuntime engine,
        BackgroundFill fill,
        SizeI size,
        ExportSettings settings,
        string extension
    )
    {
        var document = await engine.Documents.CreateAsync(size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, fill, Ct);
        using var pin = document.PinForComposite();
        string path = TempPath(extension);
        await engine.Export.ExportAsync(pin.Revision, path, settings, null, Ct);
        return path;
    }

    [Fact]
    public async Task Gif_OfAnOpaqueDocument_IsAOneFrameStillOfTheCanvasSize()
    {
        await using var engine = Engine();
        string path = await ExportAsync(
            engine,
            BackgroundFill.White,
            new SizeI(8, 6),
            Settings("gif", new GifOptions(Dither: false)),
            ".gif"
        );
        try
        {
            var image = GifTestReader.Read(File.ReadAllBytes(path));

            Assert.Equal(new SizeI(8, 6), image.Size);
            Assert.Null(image.LoopCount);
            var frame = Assert.Single(image.Frames);
            Assert.Equal(0, frame.DelayCs);
            Assert.All(frame.BgraStraight.Chunk(4), p => Assert.Equal(new byte[] { 255, 255, 255, 255 }, p));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Gif_OfATransparentDocument_WritesTransparentPixels()
    {
        await using var engine = Engine();
        string path = await ExportAsync(
            engine,
            BackgroundFill.Transparent,
            new SizeI(5, 5),
            Settings("gif", new GifOptions(true)),
            ".gif"
        );
        try
        {
            var frame = Assert.Single(GifTestReader.Read(File.ReadAllBytes(path)).Frames);

            Assert.All(frame.BgraStraight.Chunk(4), p => Assert.Equal(new byte[] { 0, 0, 0, 0 }, p));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Gif_SizeEstimate_EqualsTheFileLength()
    {
        await using var engine = Engine();
        var document = await engine.Documents.CreateAsync(
            new SizeI(16, 16),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();
        var settings = Settings("gif", new GifOptions(false));
        string path = TempPath(".gif");
        try
        {
            long estimate = await engine.Export.EstimateSizeAsync(pin.Revision, settings, Ct);
            await engine.Export.ExportAsync(pin.Revision, path, settings, null, Ct);

            Assert.Equal(new FileInfo(path).Length, estimate);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WebP_HandsStraightBgraAndTheOptionsToTheEncoder_AndWritesItsBytes()
    {
        var codec = new FixtureWebPCodec();
        await using var engine = Engine(new EngineExtras(codec, null));
        string path = await ExportAsync(
            engine,
            BackgroundFill.White,
            new SizeI(8, 6),
            Settings("webp", new WebPOptions(Lossless: false, Quality: 73)),
            ".webp"
        );
        try
        {
            Assert.Equal([(false, 73)], codec.Calls.ToArray());
            using var source = ByteSource.FromMemory(File.ReadAllBytes(path));
            using var decoded = engine.Codecs.DecodeToBuffer(source, cancellationToken: Ct);
            Assert.Equal(new SizeI(8, 6), new SizeI(decoded.Width, decoded.Height));
            Assert.Equal(Enumerable.Repeat((byte)255, 8 * 6 * 4).ToArray(), decoded.GetPlane(0).ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WebP_WithoutAnEncoder_IsRefusedWithTheDefaultNote()
    {
        await using var engine = Engine();
        var document = await engine.Documents.CreateAsync(
            new SizeI(4, 4),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();
        string path = TempPath(".webp");

        var ex = await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Export.ExportAsync(pin.Revision, path, Settings("webp", new WebPOptions(true, 90)), null, Ct)
        );

        Assert.Equal("WebP export needs a codec that encodes webp (EngineOptions.Codecs).", ex.Message);
        Assert.Equal(ExportService.NoWebPEncoderNote, ex.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task WebP_WithoutAnEncoder_IsRefusedWithTheHostsNoteWhenItGaveOne()
    {
        await using var engine = Engine(new EngineExtras(null, "WebP needs libwebp.dll, which did not load: gone."));
        var document = await engine.Documents.CreateAsync(
            new SizeI(4, 4),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using var pin = document.PinForComposite();

        var ex = await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Export.ExportAsync(pin.Revision, TempPath(".webp"), Settings("webp", new WebPOptions(true, 90)), null, Ct)
        );

        Assert.Equal("WebP needs libwebp.dll, which did not load: gone.", ex.Message);
    }

    [Fact]
    public async Task TheRegistrysWebPRow_EncodesOnlyWhenTheEngineHasAnEncoder_WhateverThePluginAdvertises()
    {
        await using var with = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = global::Darkraise
                    .Imaging.Codecs.CodecRegistry.CreateDefault()
                    .ToBuilder()
                    .Add(new FixtureWebPCodec())
                    .Build(),
            }
        );
        await using var without = TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = global::Darkraise
                    .Imaging.Codecs.CodecRegistry.CreateDefault()
                    .ToBuilder()
                    .Add(new FixtureWebPCodec { EncodeEnabled = false })
                    .Build(),
            }
        );

        Assert.NotNull(
            with.Documents.Codecs.Find(
                "webp",
                global::Darkraise.Imaging.Codecs.CodecCapabilities.Decode
                    | global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode
            )
        );
        Assert.NotNull(without.Documents.Codecs.Find("webp", global::Darkraise.Imaging.Codecs.CodecCapabilities.Decode));
        Assert.Null(without.Documents.Codecs.Find("webp", global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode)); // export follows the codec's Encode capability
    }
}
