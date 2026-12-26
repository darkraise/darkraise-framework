using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

// The kernel records of the corpus, each checked at every vector width.
internal static class HevcKernelTraces
{
    internal static TheoryData<string, int> Files
    {
        get
        {
            var files = new TheoryData<string, int>();
            foreach ((string file, int depth) in HeicEncodeCorpus.Kernels)
                files.Add(file, depth);
            return files;
        }
    }

    internal static void Check<TRecord>(string file, Action<TRecord> check)
        where TRecord : HevcKernelRecord
    {
        TRecord[] records = [.. HevcEncodeTrace.Kernels(file).OfType<TRecord>()];
        Assert.NotEmpty(records);
        AtEveryWidth(() => Array.ForEach(records, record => check(record)));
    }

    internal static void AtEveryWidth(Action check)
    {
        foreach (SimdWidth width in HevcVectors.Widths)
        {
            using (HevcSimd.Force(width))
            {
                try
                {
                    check();
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException($"The {width} path fails.", e);
                }
            }
        }
    }
}
