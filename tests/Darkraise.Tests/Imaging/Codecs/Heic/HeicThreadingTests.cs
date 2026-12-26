using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A5: the codec keeps no state between calls, so eight threads decoding one file at once deliver what one thread does.
// The file is the commit case with the most stages: a 2x2 grid with partial last tiles and a coded alpha grid, whose
// tiles go through the HEVC decoder, its SIMD kernels and the layer's assembly and composition.
public sealed class HeicThreadingTests
{
    [Fact]
    public void Eight_threads_decoding_one_file_give_the_single_thread_result()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("alpha-grid"));
        string expected = Digest(file);

        const int threads = 8;
        const int rounds = 4;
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
                        mine[k] = Digest(file);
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

    // The SHA-256 of the decoded image's rows, then of each auxiliary image's.
    private static string Digest(byte[] file)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var codec = new HeicCodec();
        using IByteSource source = ByteSource.FromMemory(file);
        using (var sink = new BufferSink())
        {
            codec.Decode(source, new DecodeRequest(), sink, CancellationToken.None);
            Append(hash, sink);
        }
        int auxiliaries = codec.GetAuxiliaryImages(source, DecodeLimits.Default, CancellationToken.None).Count;
        for (int index = 0; index < auxiliaries; index++)
        {
            using var sink = new BufferSink();
            codec.DecodeAuxiliary(source, index, new DecodeRequest(), sink, CancellationToken.None);
            Append(hash, sink);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, BufferSink sink)
    {
        using var buffer = sink.TakeBuffer();
        for (int y = 0; y < buffer.Height; y++)
            hash.AppendData(buffer.GetRow(0, y));
    }
}
