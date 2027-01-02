using System.Globalization;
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
        // So few rows would not share their keys by themselves.
        using VulkanBackend backend = new(RealCard.Open(), groupMemory: memory, fullGroups: 1);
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
    [InlineData("0*4", 1, 1, true)]
    [InlineData("0*4, 7", 1, 1, false)]
    [InlineData("0, 1, 2, 3", 1, 1, false)]
    [InlineData("3", 1, 1, false)]
    [InlineData("5*4", 2, 1, true)]
    // Seven groups of each head, and six.
    [InlineData("0*56", 1, 56, true)]
    [InlineData("0*48", 1, 56, false)]
    // Three texts more that end up in a group of their own, and in the one of the last rows.
    [InlineData("0*128, 1, 2, 3", 1, 56, false)]
    [InlineData("0*160, 1, 2, 3", 1, 56, true)]
    [InlineData("0*164, 1, 2, 3", 1, 56, false)]
    public void Rows_share_their_keys_when_enough_groups_read_one_text(string rows, int columns, int fullGroups, bool areShared)
    {
        GraphBuilder builder = new();
        GraphValue starts = builder.Input("starts", TensorType.I32, builder.Axis("rows", 512), columns);
        int[] numbers =
        [
            .. rows.Split(", ")
                .Select(part => part.Split('*'))
                .SelectMany(part =>
                    Enumerable.Repeat(
                        int.Parse(part[0], CultureInfo.InvariantCulture),
                        part.Length == 1 ? 1 : int.Parse(part[1], CultureInfo.InvariantCulture)
                    )
                )
                // What stands in the second column does not count.
                .SelectMany((start, row) => columns == 1 ? new[] { start } : [start, row]),
        ];

        Assert.Equal(areShared, new KeySharing(starts, RowsPerGroup: 8, Heads: 8).IsFaster(numbers, fullGroups));
    }
}
