using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Kernels;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Kernels;

public sealed class KernelDispatchTests
{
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
