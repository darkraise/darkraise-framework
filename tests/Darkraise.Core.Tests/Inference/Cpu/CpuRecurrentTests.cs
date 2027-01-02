using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Cpu;

/// <summary>The nodes that keep something of a text, on the processor.</summary>
public sealed unsafe class CpuRecurrentTests
{
    private static readonly RecurrentShape[] Shapes =
    [
        new(2, 2, 128, 4, HeadSharing.Neighbours),
        new(2, 6, 64, 4, HeadSharing.Neighbours),
        new(2, 4, 24, 5, HeadSharing.Alternating),
        new(1, 3, 7, 2, HeadSharing.Alternating),
    ];

    [Fact]
    public void AText_AtEveryWidth_EqualsPlainLoopsAndHasTheSameBitsWhereverItIsCut()
    {
        foreach (CpuTier tier in Enum.GetValues<CpuTier>().Where(tier => tier <= CpuFeatures.Best))
        foreach (RecurrentShape shape in Shapes)
        {
            using CpuBackend backend = new(4, kernels: CpuKernels.For(tier));
            using RecurrentTexts texts = new(backend, shape, 1e-4f, Read);

            texts.RequireSameBits();
        }
    }

    [Fact]
    public void WrongRuns_AreRefusedBeforeAnythingIsWritten()
    {
        using CpuBackend backend = new(2);
        using RecurrentTexts texts = new(backend, Shapes[1], 1e-4f, Read);

        texts.RequireRefusals();
    }

    [Fact]
    public void Run_AfterTheFirstTime_AllocatesNothing()
    {
        // One thread, so that this one does all the work.
        using CpuBackend backend = new(1);
        using RecurrentTexts texts = new(backend, Shapes[1], 1e-4f, Read);

        texts.RequireNoAllocation();
    }

    private static float[] Read(IComputeState state) =>
        new ReadOnlySpan<float>(((CpuState)state).Rows, state.Request.Rows * state.Request.Columns).ToArray();
}
