using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class RawDecoderSeamTests
{
    private sealed class CountingDecoder : IRawDecoder
    {
        internal int Decodes;

        public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file) => new FixtureRawDecoder().ReadCameraColor(file);

        public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct)
        {
            Interlocked.Increment(ref Decodes);
            return new FixtureRawDecoder().DecodeCameraSpace(file, sink, ct);
        }
    }

    [Fact]
    public async Task OpenRawAsync_UsesTheDecoderTheOptionsSupply()
    {
        var decoder = new CountingDecoder();
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                RawDecoder = decoder,
            }
        );

        var opened = await engine.Documents.OpenRawAsync(RawTestCorpus.SonyArwPath(), ct: TestContext.Current.CancellationToken);

        Assert.Same(decoder, engine.RawDecoder);
        Assert.Equal(1, decoder.Decodes);
        await engine.Documents.CloseAsync(opened.Document.Id);
    }

    [Fact]
    public async Task WithNoDecoder_ARawOpenIsCodecUnavailable()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );

        Assert.Null(engine.RawDecoder);
        await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Documents.OpenRawAsync(RawTestCorpus.SonyArwPath(), ct: TestContext.Current.CancellationToken)
        );
        Assert.Empty(engine.Documents.OpenDocuments);
    }

    [Fact]
    public async Task WithNoDecoder_ARawOpenFailsBeforeTheFileIsRead()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        string missing = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-missing-{Guid.NewGuid():N}.arw");

        await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Documents.OpenRawAsync(missing, ct: TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task WithNoPlugin_AWebPOpenIsCodecUnavailable()
    {
        // The default registry decodes WebP, so the engine here holds every built-in codec but WebP's.
        var builder = new global::Darkraise.Imaging.Codecs.CodecRegistryBuilder();
        foreach (var codec in global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault().Codecs)
        {
            if (codec.Format.Id != "webp")
                builder.Add(codec);
        }
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = builder.Build(),
            }
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(
            path,
            FixtureWebP.Encode(new byte[16 * 4], new SizeI(4, 4)),
            TestContext.Current.CancellationToken
        );
        try
        {
            Assert.Null(engine.Documents.Codecs.Find("webp", global::Darkraise.Imaging.Codecs.CodecCapabilities.Decode));
            await Assert.ThrowsAsync<CodecUnavailableException>(() =>
                engine.Documents.OpenAsync(path, ct: TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }
}
