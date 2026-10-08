using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Benchmarks.Kernels;

namespace Darkraise.Imaging.Benchmarks;

public readonly record struct SimdSpikeReport(
    bool Vector256HardwareAccelerated,
    bool Avx2Supported,
    bool Avx512FSupported,
    bool ScalarEqualsVector,
    double ScalarMs,
    double VectorMs
);

public static class SimdSpike
{
    public static SimdSpikeReport Run()
    {
        const int n = 256 * 256 * 4 * 8; // 8 tiles' worth of bytes
        var rng = new Random(20260704);
        byte[] src = new byte[n],
            dst = new byte[n],
            a = new byte[n],
            b = new byte[n];
        rng.NextBytes(src);
        rng.NextBytes(dst);

        TileBlend.NormalScalar(src, dst, a, 91);
        TileBlend.NormalScalar(src, dst, a, 91); // warm
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
            TileBlend.NormalScalar(src, dst, a, 91);
        double scalarMs = sw.Elapsed.TotalMilliseconds / 20;

        TileBlend.NormalVector(src, dst, b, 91); // warm
        sw.Restart();
        for (int i = 0; i < 20; i++)
            TileBlend.NormalVector(src, dst, b, 91);
        double vectorMs = sw.Elapsed.TotalMilliseconds / 20;

        return new SimdSpikeReport(
            Vector256.IsHardwareAccelerated,
            Avx2.IsSupported,
            Avx512F.IsSupported,
            a.AsSpan().SequenceEqual(b),
            scalarMs,
            vectorMs
        );
    }
}
