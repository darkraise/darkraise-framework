namespace Darkraise.Inference.Cpu;

/// <summary>The width of the vectors that kernels use.</summary>
internal enum CpuTier
{
    Scalar,
    V128,
    V256,
    V512,
}
