using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// A host reaches a document's flattened pixels through its surface (modder-adoption spec §3.2).
public sealed class ExportPortTests
{
    [EditorFact]
    public async Task FlattenToRgba8Async_ReturnsThePixelsAnExportWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var surface = document.Surface;

        var image = await surface.Export.FlattenToRgba8Async(ct);

        Assert.Equal(surface.CanvasSize, image.Size);
        Assert.Equal(image.Size.Width * image.Size.Height * 4, image.Rgba.Length);

        string png = Path.Combine(h.TempPath, "flatten.png");
        await surface.Export.ExportAsync(
            png,
            new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        var exported = Png.Decode(png);
        Assert.Equal(image.Size.Width, exported.Width);
        Assert.Equal(image.Size.Height, exported.Height);
        Assert.Equal(BitDepth.Eight, exported.Depth);
        int mismatches = 0;
        for (int y = 0; y < exported.Height; y++)
        {
            for (int x = 0; x < exported.Width; x++)
            {
                for (int c = 0; c < 4; c++)
                {
                    byte want =
                        c < exported.Channels ? exported.Data[(y * exported.Stride) + (x * exported.Channels) + c] : (byte)0xFF;
                    if (want != image.Rgba[(((y * exported.Width) + x) * 4) + c])
                        mismatches++;
                }
            }
        }
        Assert.Equal(0, mismatches);
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task AnAlreadyCancelledToken_IsHonoured()
    {
        await using var h = new EditorTestHost();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            document.Surface.Export.FlattenToRgba8Async(cancelled.Token)
        );
        Assert.False(document.Surface.IsDirty);
    }

    [EditorFact]
    public async Task TheFakePort_HandsOutWhatItWasGiven_AndCounts()
    {
        var port = new FakeExportPort { Flattened = new FlattenedImage(new SizeI(2, 1), new byte[8]) };

        var image = await port.FlattenToRgba8Async(TestContext.Current.CancellationToken);

        Assert.Same(port.Flattened, image);
        Assert.Equal(1, port.FlattenCalls);
        port.FlattenFailure = new InvalidOperationException("closed");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            port.FlattenToRgba8Async(TestContext.Current.CancellationToken)
        );
        Assert.Equal(2, port.FlattenCalls);
    }

    private static async Task<ImmutableArray<ExportFormatOption>> FormatsOfAsync(EngineOptions options)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = TestEngines.Create(options with { WorkerThreads = 2, Gpu = GpuMode.Off });
        var document = await engine.Documents.CreateAsync(
            new SizeI(2, 2),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        using var adapter = new ExportServiceAdapter(engine, document);
        return adapter.Formats;
    }

    private static global::Darkraise.Imaging.Codecs.CodecRegistry WithWebP(FixtureWebPCodec codec) =>
        WithoutWebP().Add(codec).Build();

    // The default registry without its WebP codec: a host whose WebP comes from a plugin, or that has none.
    private static global::Darkraise.Imaging.Codecs.CodecRegistryBuilder WithoutWebP()
    {
        var builder = new global::Darkraise.Imaging.Codecs.CodecRegistryBuilder();
        foreach (var codec in global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault().Codecs)
        {
            if (codec.Format.Id != "webp")
                builder.Add(codec);
        }
        return builder;
    }

    [EditorFact]
    public async Task Formats_FollowTheEnginesCodecsEncoderAndNote()
    {
        const string note = "WebP needs libwebp.dll, which did not load: gone.";

        var live = await FormatsOfAsync(new EngineOptions { Codecs = WithWebP(new FixtureWebPCodec()) });
        var withoutEncoder = await FormatsOfAsync(
            new EngineOptions { Codecs = WithWebP(new FixtureWebPCodec { EncodeEnabled = false }), WebPUnavailableNote = note }
        );
        var withoutPlugin = await FormatsOfAsync(
            new EngineOptions { Codecs = WithoutWebP().Build(), WebPUnavailableNote = note }
        );
        var bare = await FormatsOfAsync(new EngineOptions { Codecs = WithoutWebP().Build() });
        var builtIn = await FormatsOfAsync(new EngineOptions { WebPUnavailableNote = note });

        Assert.True(live.Single(f => f.FormatId == "webp").IsSupported);
        Assert.True(live.Single(f => f.FormatId == "gif").IsSupported);
        Assert.Equal(note, withoutEncoder.Single(f => f.FormatId == "webp").UnsupportedNote);
        Assert.Equal(note, withoutPlugin.Single(f => f.FormatId == "webp").UnsupportedNote);
        Assert.Equal(
            "WebP export needs a codec that encodes webp (EngineOptions.Codecs).",
            bare.Single(f => f.FormatId == "webp").UnsupportedNote
        );
        Assert.True(builtIn.Single(f => f.FormatId == "webp").IsSupported);
        Assert.Null(builtIn.Single(f => f.FormatId == "webp").UnsupportedNote);
    }
}
