using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan;
using Darkraise.Inference.Vulkan.Plans;
using Darkraise.Tests.Inference.Compute;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>Attention on a graphics card whose first key moves with the row.</summary>
public sealed class VulkanWindowTests
{
    private const uint LeastMemory = PlanCompiler.LeastGroupMemory;

    // The rows of a group that shares its keys, and 0 where none fits into the memory.
    [Theory]
    [InlineData(64, true, LeastMemory, 8)]
    [InlineData(64, false, LeastMemory, 8)]
    [InlineData(128, true, LeastMemory, 8)]
    [InlineData(128, false, LeastMemory, 8)]
    [InlineData(256, true, LeastMemory, 4)]
    [InlineData(256, false, LeastMemory, 0)]
    [InlineData(256, true, 32u << 10, 8)]
    [InlineData(256, false, 32u << 10, 8)]
    public void A_row_has_the_same_bits_in_both_shaders_and_in_every_slot(int width, bool inHalves, uint memory, int rowsPerGroup)
    {
        using VulkanBackend backend = new(RealCard.Open(), groupMemory: memory);
        Assert.SkipUnless(
            memory <= backend.Card.Physical.Limits.maxComputeSharedMemorySize,
            "The groups of the card share less."
        );
        using WindowedTexts texts = new(backend, inHalves ? TensorType.F16 : TensorType.F32, width);
        var plan = (VulkanPlan)texts.Plan;

        texts.RequireSameBits(rows =>
        {
            int shared = rowsPerGroup == 0 ? 0 : WindowedTexts.Heads * ((rows + rowsPerGroup - 1) / rowsPerGroup);
            int others = rowsPerGroup == 0 ? WindowedTexts.Heads * rows : 0;
            Assert.Equal((shared, others), (plan.GroupsOf("attention_shared"), plan.GroupsOf("attention")));
        });

        // The last run had one row.
        Assert.Equal((0, WindowedTexts.Heads), (plan.GroupsOf("attention_shared"), plan.GroupsOf("attention")));
    }

    [Theory]
    [InlineData("0, 0, 0, 0", 1, true)]
    [InlineData("0, 0, 0, 0, 7", 1, false)]
    [InlineData("0, 1, 2, 3", 1, false)]
    [InlineData("5, 1, 5, 2, 5, 3, 5, 4", 2, true)]
    [InlineData("5, 9, 6, 9, 7, 9, 8, 9", 2, false)]
    [InlineData("3", 1, false)]
    public void Rows_share_their_keys_when_four_in_a_row_have_the_same_start(string starts, int columns, bool areShared) =>
        Assert.Equal(areShared, KeyChoice.IsShared([.. starts.Split(", ").Select(int.Parse)], columns));
}
