using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Plans;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>The nodes that keep something of a text, on a graphics card.</summary>
public sealed class VulkanRecurrentTests
{
    [Theory]
    [InlineData(2, 2, 128, 4, false)]
    [InlineData(2, 6, 64, 4, false)]
    [InlineData(2, 4, 128, 4, true)]
    [InlineData(1, 2, 256, 3, false)]
    [InlineData(2, 4, 20, 9, true)]
    public void AText_EqualsPlainLoopsAndHasTheSameBitsWhereverItIsCut(
        int keyHeads,
        int valueHeads,
        int width,
        int taps,
        bool areAlternating
    )
    {
        using VulkanBackend backend = new(RealCard.Open());
        HeadSharing sharing = areAlternating ? HeadSharing.Alternating : HeadSharing.Neighbours;
        using RecurrentTexts texts = Open(backend, new(keyHeads, valueHeads, width, taps, sharing));

        texts.RequireSameBits();
    }

    [Fact]
    public void WrongRuns_AreRefusedBeforeAnythingIsWritten()
    {
        using VulkanBackend backend = new(RealCard.Open());
        using RecurrentTexts texts = Open(backend, new(2, 2, 64, 4, HeadSharing.Neighbours));

        texts.RequireRefusals();
    }

    [Fact]
    public void Run_AfterTheFirstTime_AllocatesNothing()
    {
        using VulkanBackend backend = new(RealCard.Open());
        using RecurrentTexts texts = Open(backend, new(2, 2, 64, 4, HeadSharing.Neighbours));

        texts.RequireNoAllocation();
    }

    [Fact]
    public void WhatIsTooMuchForASubmission_IsCutByHeads()
    {
        RecurrentShape shape = new(16, 16, 256, 4, HeadSharing.Neighbours);
        RecurrentPiece[] pieces = [new(0, 0, 9, -1, 0), new(1, 0, 20, -1, 1)];
        using VulkanBackend backend = new(RealCard.Open());
        using RecurrentTexts whole = Open(backend, shape);
        backend.LimitWork(0);
        using RecurrentTexts cut = Open(backend, shape);

        Assert.Equal((1, 2), (((VulkanPlan)whole.Plan).Submissions, ((VulkanPlan)cut.Plan).Submissions));
        float[][] expected = whole.Run(comparesWithPlain: true, pieces),
            actual = cut.Run(comparesWithPlain: false, pieces);
        Assert.All(expected.Zip(actual), pair => Assert.True(pair.First.AsSpan().SequenceEqual(pair.Second)));
    }

    [Theory]
    [InlineData(260, "up to 256, not 260")]
    [InlineData(6, "multiple of 4 columns")]
    public void AWidthThatNoShaderHas_IsRefused(int width, string reason)
    {
        using VulkanBackend backend = new(RealCard.Open());

        NotSupportedException e = Assert.Throws<NotSupportedException>(() =>
            Open(backend, new(1, 1, width, 4, HeadSharing.Neighbours))
        );

        Assert.Contains(reason, e.Message, StringComparison.Ordinal);
    }

    private static RecurrentTexts Open(VulkanBackend backend, RecurrentShape shape) => new(backend, shape, 1e-3f, state =>
        {
            float[] numbers = new float[state.Request.Rows * state.Request.Columns];
            backend.Card.Memory.Read(((VulkanState)state).Rows.Region, 0, MemoryMarshal.AsBytes(numbers.AsSpan()));
            return numbers;
        });
}
