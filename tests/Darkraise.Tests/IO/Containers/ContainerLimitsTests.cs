using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Tests.IO.Containers;

public sealed class ContainerLimitsTests
{
    [Fact]
    public void Budget_refuses_before_allocating()
    {
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            var budget = new AllocationBudget(new ContainerLimits(4, 4, 1000, 1500));

            byte[] values = budget.Allocate<byte>(1000, "tag 0x0111", 8);
            Assert.Equal(1000, values.Length);
            long[] reported = [1000];
            Assert.Equal(reported, requested);

            var perValue = Assert.Throws<ImageLimitExceededException>(() => budget.Allocate<long>(126, "tag 0x0111", 8));
            Assert.Contains("tag 0x0111", perValue.Message, StringComparison.Ordinal);
            Assert.Contains("at 8", perValue.Message, StringComparison.Ordinal);
            Assert.Contains("over the MaxValueBytes cap of 1000", perValue.Message, StringComparison.Ordinal);

            var total = Assert.Throws<ImageLimitExceededException>(() => budget.Allocate<byte>(600, "tag 0x0111", 8));
            Assert.Contains("over the MaxTotalBytes cap of 1500", total.Message, StringComparison.Ordinal);

            Assert.Throws<ImageLimitExceededException>(() => budget.Allocate<long>((long)Array.MaxLength + 1, "tag 0x0111", 8));

            Assert.Equal(reported, requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void Decode_limits_map()
    {
        ContainerLimits limits = new DecodeLimits
        {
            MaxNestingDepth = 5,
            MaxFrames = 7,
            MaxDecompressedBytes = 900,
        }.ToContainerLimits();

        Assert.Equal(new ContainerLimits(5, 7, 900, 900, 65_535), limits);
    }
}
