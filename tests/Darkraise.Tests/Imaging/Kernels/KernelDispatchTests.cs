using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Kernels;

public sealed class KernelDispatchTests
{
    private static byte[] RandomRow(int length, int seed)
    {
        var row = new byte[length];
        new Random(seed).NextBytes(row);
        return row;
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(1023)] // non-multiple of vector width exercises the scalar tail
    [InlineData(15)]
    public void ScalarV128V256_AreBitIdentical(int length)
    {
        var src = RandomRow(length, seed: 42);
        var scalar = new byte[length];
        var v128 = new byte[length];
        var v256 = new byte[length];
        InvertKernel.ProcessRow(src, scalar, new NoArgs());
        InvertKernel.ProcessRowV128(src, v128, new NoArgs());
        InvertKernel.ProcessRowV256(src, v256, new NoArgs());
        Assert.Equal(scalar, v128);
        Assert.Equal(scalar, v256);
    }

    [Fact]
    public void KernelRunner_MatchesScalarReference()
    {
        var src = RandomRow(4096, seed: 7);
        var viaRunner = new byte[4096];
        var reference = new byte[4096];
        KernelRunner<InvertKernel, NoArgs>.Run(src, viaRunner, new NoArgs());
        InvertKernel.ProcessRow(src, reference, new NoArgs());
        Assert.Equal(reference, viaRunner);
    }

    [Fact]
    public void DetectedLevel_IsProbedOnceAndStable()
    {
        var a = KernelDispatch.DetectedLevel;
        var b = KernelDispatch.DetectedLevel;
        Assert.Equal(a, b);
        Assert.True(Enum.IsDefined(a));
    }

    [Fact]
    public void DetectedLevel_MapsSimdSupport()
    {
        SimdWidth detected = SimdSupport.Detected;
        SimdWidth expected =
            Vector256.IsHardwareAccelerated ? SimdWidth.V256
            : Vector128.IsHardwareAccelerated ? SimdWidth.V128
            : SimdWidth.Scalar;
        SimdLevel previousFormula =
            Avx2.IsSupported ? SimdLevel.V256
            : Sse2.IsSupported || AdvSimd.IsSupported ? SimdLevel.V128
            : SimdLevel.Scalar;

        Assert.Equal((int)detected, (int)KernelDispatch.DetectedLevel);
        Assert.Equal(expected, detected);
        Assert.Equal((int)previousFormula, (int)detected);
    }
}
