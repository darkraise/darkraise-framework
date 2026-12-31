using Darkraise.Inference.Cpu;

namespace Darkraise.Inference.Running;

/// <summary>What the host does with logits, by the kernels of the processor whatever the model runs on.</summary>
internal static unsafe class HostKernels
{
    private static readonly CpuKernels Kernels = CpuKernels.Best;

    /// <summary>
    /// The logarithm of the sum of e^x. A logit less this number is a log-probability. It is negative infinity when every
    /// logit is.
    /// </summary>
    internal static float LogSum(ReadOnlySpan<float> logits)
    {
        fixed (float* x = logits)
            return Kernels.LogSum(x, logits.Length);
    }

    /// <summary>The first place from <paramref name="start"/> on whose logit is above a bound; the length when there is none.</summary>
    internal static int FindAbove(ReadOnlySpan<float> logits, int start, float bound)
    {
        fixed (float* x = logits)
            return Kernels.FindAbove(x, start, logits.Length, bound);
    }
}
