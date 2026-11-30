using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

internal enum SimdWidth
{
    Scalar = 0,
    V128 = 1,
    V256 = 2,
}

internal static class SimdSupport
{
    internal static SimdWidth Detected { get; } =
        Vector256.IsHardwareAccelerated ? SimdWidth.V256
        : Vector128.IsHardwareAccelerated ? SimdWidth.V128
        : SimdWidth.Scalar;
}
