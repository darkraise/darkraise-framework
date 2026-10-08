using System.Diagnostics;
using Darkraise.Imaging.Benchmarks.Kernels;

namespace Darkraise.Imaging.Benchmarks.Rows;

public sealed class TileBlendBenchRow : BenchRow
{
    private readonly int _megapixels,
        _warmup,
        _iterations;

    public TileBlendBenchRow(int megapixels = 24, int warmup = 3, int iterations = 11)
    {
        _megapixels = megapixels;
        _warmup = warmup;
        _iterations = iterations;
    }

    public override string Id => "blend.tile";

    public override BenchSample Measure()
    {
        long pixels = _megapixels * 1_000_000L;
        int bytes = checked((int)(pixels * 4));
        var src = GC.AllocateUninitializedArray<byte>(bytes);
        var dst = GC.AllocateUninitializedArray<byte>(bytes);
        var outp = GC.AllocateUninitializedArray<byte>(bytes);
        new Random(7).NextBytes(src.AsSpan(0, Math.Min(bytes, 1 << 20)));

        void BlendOnce()
        {
            int slices = Environment.ProcessorCount;
            int chunk = (bytes / slices / 4) * 4;
            Parallel.For(
                0,
                slices,
                s =>
                {
                    int start = s * chunk,
                        len = s == slices - 1 ? bytes - start : chunk;
                    if (len > 0)
                        TileBlend.Normal(src.AsSpan(start, len), dst.AsSpan(start, len), outp.AsSpan(start, len), 128);
                }
            );
        }

        for (int w = 0; w < _warmup; w++)
            BlendOnce();
        var samples = new double[_iterations];
        for (int i = 0; i < _iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            BlendOnce();
            sw.Stop();
            samples[i] = sw.Elapsed.TotalMilliseconds / _megapixels; // ms per megapixel
        }
        Array.Sort(samples);
        // Value is the MEDIAN. The maximum goes to Worst, not to P99: this row computes no percentile,
        // and a maximum sitting in a field named P99 would be gated or dashboarded as one.
        return new BenchSample(samples[_iterations / 2], null, null, _iterations) { Worst = samples[^1] };
    }
}
