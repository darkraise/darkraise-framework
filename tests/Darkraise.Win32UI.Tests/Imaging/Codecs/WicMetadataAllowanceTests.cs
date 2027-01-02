using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class WicMetadataAllowanceTests
{
    [Fact]
    public void The_blocks_of_one_frame_share_the_limit()
    {
        var allowance = new WicMetadataAllowance(new DecodeLimits { MaxMetadataBytes = 100 });

        Assert.Equal(60, allowance.Allocate(60, "colour profile").Length);
        Assert.Throws<LimitExceededException>(() => allowance.Allocate(41, "metadata block"));
        Assert.Equal(40, allowance.Allocate(40, "metadata block").Length);
        Assert.Throws<LimitExceededException>(() => allowance.Allocate(1, "metadata block"));
    }

    [Theory]
    [InlineData((ulong)int.MaxValue)]
    [InlineData(ulong.MaxValue)]
    public void A_size_no_array_can_hold_is_a_limit(ulong bytes)
    {
        var allowance = new WicMetadataAllowance(new DecodeLimits { MaxMetadataBytes = long.MaxValue });

        Assert.Throws<LimitExceededException>(() => allowance.Allocate(bytes, "metadata block"));
    }

    [Fact]
    public void A_block_written_within_the_limit_counts()
    {
        var allowance = new WicMetadataAllowance(new DecodeLimits { MaxMetadataBytes = 100 });

        Assert.Equal([1, 2, 3], allowance.Take([1, 2, 3]));
        Assert.Equal(97, allowance.Left);
    }
}
