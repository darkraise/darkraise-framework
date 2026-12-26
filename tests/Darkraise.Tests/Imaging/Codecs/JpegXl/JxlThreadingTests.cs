using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A7: the codec keeps no state between calls, so eight threads decoding one source at once deliver what one thread
// does. The cases reach most stages: an LF frame, squeeze, VarDCT with Gaborish and EPF through the SIMD kernels and XYB
// (synth-lf-frame-2); cropped modular frames blended over an unsaved slot, with extra channels (synth-crop-empty-canvas);
// and a JPEG rebuilt from its jbrd box (jbrd-progressive).
public sealed class JxlThreadingTests
{
    [Theory]
    [InlineData("synth-lf-frame-2")]
    [InlineData("synth-crop-empty-canvas")]
    [InlineData("jbrd-progressive")]
    public void Eight_threads_decoding_one_source_give_the_single_thread_result(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        byte[] file = corpus.Read(row, "input.jxl").Data!;
        using IByteSource source = ByteSource.FromMemory(file);
        string expected = Digest(source);

        const int threads = 8;
        const int rounds = 3;
        var results = new string[threads][];
        var start = new Barrier(threads);
        Thread[] workers =
        [
            .. Enumerable
                .Range(0, threads)
                .Select(t => new Thread(() =>
                {
                    var mine = new string[rounds];
                    start.SignalAndWait();
                    for (int k = 0; k < rounds; k++)
                        mine[k] = Digest(source);
                    results[t] = mine;
                })),
        ];
        foreach (Thread worker in workers)
            worker.Start();
        foreach (Thread worker in workers)
            worker.Join();

        for (int t = 0; t < threads; t++)
            Assert.Equal(Enumerable.Repeat(expected, rounds), results[t]);
    }

    // The SHA-256 of every frame's rows, then of each extra channel's, then of the rebuilt JPEG when there is one.
    private static string Digest(IByteSource source)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var codec = new JpegXlCodec();
        var frames = new Frames();
        codec.DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);
        foreach (BufferSink sink in frames.Sinks)
        {
            using var buffer = sink.TakeBuffer();
            for (int y = 0; y < buffer.Height; y++)
                hash.AppendData(buffer.GetRow(0, y));
            sink.Dispose();
        }

        foreach (JpegXlExtraChannel channel in codec.DecodeExtraChannels(source, new DecodeRequest(), CancellationToken.None))
        {
            using (channel)
            {
                for (int y = 0; y < channel.Pixels.Height; y++)
                    hash.AppendData(channel.Pixels.GetRow(0, y));
            }
        }

        using var jpeg = new MemoryStream();
        if (codec.TryReconstructJpeg(source, jpeg, DecodeLimits.Default, CancellationToken.None))
            hash.AppendData(jpeg.ToArray());
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private sealed class Frames : IFrameSink
    {
        public List<BufferSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            Sinks.Add(sink);
            return sink;
        }
    }
}
