using System.Diagnostics.CodeAnalysis;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Imaging.Kernels;

public enum SimdLevel
{
    Scalar = 0,
    V128 = 1,
    V256 = 2,
}

public static class KernelDispatch
{
    public static SimdLevel DetectedLevel { get; } =
        Avx2.IsSupported ? SimdLevel.V256
        : Sse2.IsSupported || AdvSimd.IsSupported ? SimdLevel.V128
        : SimdLevel.Scalar;
}

[SuppressMessage(
    "Design",
    "CA1000:Do not declare static members on generic types",
    Justification = "Run is a per-closed-type dispatch cache selected once via TKernel/TArgs; "
        + "both type arguments must always be specified explicitly to pick the kernel, "
        + "so there is no ambiguity this rule guards against."
)]
public static unsafe class KernelRunner<TKernel, TArgs>
    where TKernel : IPixelRowKernel<TArgs>
    where TArgs : struct
{
    private static readonly delegate* <ReadOnlySpan<byte>, Span<byte>, in TArgs, void> s_row =
        Select();

    public static void Run(ReadOnlySpan<byte> src, Span<byte> dst, in TArgs args) =>
        s_row(src, dst, in args);

    private static delegate* <ReadOnlySpan<byte>, Span<byte>, in TArgs, void> Select() =>
        KernelDispatch.DetectedLevel switch
        {
            SimdLevel.V256 when TKernel.HasV256 => &RunV256,
            >= SimdLevel.V128 when TKernel.HasV128 => &RunV128,
            _ => &RunScalar,
        };

    private static void RunScalar(ReadOnlySpan<byte> s, Span<byte> d, in TArgs a) =>
        TKernel.ProcessRow(s, d, in a);

    private static void RunV128(ReadOnlySpan<byte> s, Span<byte> d, in TArgs a) =>
        TKernel.ProcessRowV128(s, d, in a);

    private static void RunV256(ReadOnlySpan<byte> s, Span<byte> d, in TArgs a) =>
        TKernel.ProcessRowV256(s, d, in a);
}
