using System.Text;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git;

public sealed class DeltaApplierTests
{
    private static readonly byte[] HelloWorld = Encoding.ASCII.GetBytes("hello world");

    [Fact]
    public void Copy_and_insert_instructions_rebuild_the_target()
    {
        // base 11, result 17; copy(0, 5); insert " there"; copy(5, 6)
        byte[] delta = [0x0B, 0x11, 0x91, 0x00, 0x05, 0x06, .. " there"u8, 0x91, 0x05, 0x06];

        var result = DeltaApplier.Apply(HelloWorld, delta);

        Assert.Equal("hello there world", Encoding.ASCII.GetString(result));
    }

    [Fact]
    public void A_copy_without_size_bytes_copies_65536_bytes()
    {
        var baseObject = new byte[0x10000];
        new Random(3).NextBytes(baseObject);
        // sizes 0x10000 as varints (80 80 04); command 0x80 = copy, offset 0, size 0 meaning 0x10000
        byte[] delta = [0x80, 0x80, 0x04, 0x80, 0x80, 0x04, 0x80];

        Assert.Equal(baseObject, DeltaApplier.Apply(baseObject, delta));
    }

    [Fact]
    public void Offset_bytes_may_be_sparse_and_multi_byte()
    {
        var baseObject = new byte[0x300];
        for (var i = 0; i < baseObject.Length; i++)
            baseObject[i] = (byte)(i * 7);
        // base 0x300 (80 06), result 0x14; copy offset 0x0201 size 0x10 (cmd 0x93); copy offset 0x0200 size 4 (cmd 0x92)
        byte[] delta = [0x80, 0x06, 0x14, 0x93, 0x01, 0x02, 0x10, 0x92, 0x02, 0x04];

        var result = DeltaApplier.Apply(baseObject, delta);

        Assert.Equal(baseObject.AsSpan(0x201, 0x10).ToArray().Concat(baseObject.AsSpan(0x200, 4).ToArray()), result);
    }

    [Fact]
    public void ReadSize_reads_little_endian_seven_bit_groups()
    {
        byte[] data = [0xE5, 0x8E, 0x26, 0x7F];
        var position = 0;

        Assert.Equal(624485UL, DeltaApplier.ReadSize(data, ref position));
        Assert.Equal(3, position);
        Assert.Equal(127UL, DeltaApplier.ReadSize(data, ref position));
    }

    [Fact]
    public void ReadSize_reads_the_largest_64_bit_value_and_rejects_overflow()
    {
        byte[] largest = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01];
        byte[] overflow = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02];
        var position = 0;

        Assert.Equal(ulong.MaxValue, DeltaApplier.ReadSize(largest, ref position));
        Assert.Throws<InvalidDataException>(() =>
        {
            var start = 0;
            DeltaApplier.ReadSize(overflow, ref start);
        });
    }

    [Fact]
    public void A_corrupt_result_size_is_rejected_before_it_is_allocated()
    {
        // base 11, result 1 GiB (80 80 80 80 04), then a single 3-byte insert
        byte[] delta = [0x0B, 0x80, 0x80, 0x80, 0x80, 0x04, 0x03, .. "abc"u8];
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => DeltaApplier.Apply(HelloWorld, delta));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
    }

    [Theory]
    [InlineData(new byte[] { 0x0A, 0x05, 0x05, 0x61, 0x62, 0x63, 0x64, 0x65 })] // base size 10, actual 11
    [InlineData(new byte[] { 0x0B, 0x05, 0x91, 0x08, 0x05 })] // copy 5 bytes at 8 runs past the base
    [InlineData(new byte[] { 0x0B, 0x05, 0x00 })] // reserved instruction 0
    [InlineData(new byte[] { 0x0B, 0x05, 0x05, 0x61, 0x62 })] // insert runs past the delta
    [InlineData(new byte[] { 0x0B, 0x05, 0x91, 0x00 })] // copy truncated before its size byte
    [InlineData(new byte[] { 0x0B, 0x06, 0x91, 0x00, 0x05 })] // produces 5 bytes, declares 6
    [InlineData(new byte[] { 0x0B, 0x02, 0x91, 0x00, 0x05 })] // copy overflows the declared 2-byte result
    [InlineData(new byte[] { 0x8B })] // base size varint never ends
    // base size 2^64 + 11 would wrap to 11 if the tenth byte's high bits were dropped
    [InlineData(new byte[] { 0x8B, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02, 0x05 })]
    // result size 2^64 + 5, same wrap
    [InlineData(new byte[] { 0x0B, 0x85, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x02 })]
    public void Malformed_deltas_are_invalid_data(byte[] delta)
    {
        Assert.Throws<InvalidDataException>(() => DeltaApplier.Apply(HelloWorld, delta));
    }
}
