using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A5: the codec keeps no state between calls, so eight threads decoding commit cases at once, each in its own order,
// deliver what one thread does. The cases cover every stage with a static table or a pool: each layout and depth, film
// grain, superres, restoration, palette and intra block copy, a grid with alpha and a sequence.
public sealed class AvifThreadingTests
{
    private static readonly string[] CaseIds =
    [
        "gen-intra-d8",
        "gen-intra-d10",
        "gen-intra-d12",
        "gen-grain-d10",
        "gen-superres-d12",
        "gen-tiles-d8",
        "gen-grid-alpha",
        "gen-sequence-d12-444",
        "gen-sequence-intra-alpha",
        "gen-palette-d8",
        "gen-intrabc-d8",
    ];

    [Fact]
    public void Eight_threads_give_the_single_thread_result()
    {
        byte[][] files = [.. CaseIds.Select(File)];
        string[] expected = [.. files.Select(Digest)];

        const int threads = 8;
        var results = new string[threads][];
        var start = new Barrier(threads);
        Thread[] workers =
        [
            .. Enumerable
                .Range(0, threads)
                .Select(t => new Thread(() =>
                {
                    var mine = new string[files.Length];
                    start.SignalAndWait();
                    for (int k = 0; k < files.Length; k++)
                    {
                        int index = (k + t) % files.Length;
                        mine[index] = Digest(files[index]);
                    }
                    results[t] = mine;
                })),
        ];
        foreach (Thread worker in workers)
            worker.Start();
        foreach (Thread worker in workers)
            worker.Join();

        for (int t = 0; t < threads; t++)
            Assert.Equal(expected, results[t]);
    }

    // The SHA-256 of every frame's delivered rows, with grain.
    private static string Digest(byte[] file)
    {
        var frames = new DigestFrames();
        new AvifCodec().DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, CancellationToken.None);
        return frames.Finish();
    }

    private static byte[] File(string caseId)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == caseId);
        byte[] file = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the avif-decode cases are not fetched from Git LFS");
        return file;
    }

    private sealed class DigestFrames : IFrameSink
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly List<BufferSink> _sinks = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public string Finish()
        {
            foreach (BufferSink sink in _sinks)
            {
                using var buffer = sink.TakeBuffer();
                for (int y = 0; y < buffer.Height; y++)
                    _hash.AppendData(buffer.GetRow(0, y));
                sink.Dispose();
            }
            return Convert.ToHexString(_hash.GetHashAndReset());
        }
    }
}
