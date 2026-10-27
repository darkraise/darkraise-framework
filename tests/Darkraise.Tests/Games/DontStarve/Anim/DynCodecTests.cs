namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public class DynCodecTests
{
    private static readonly int[] Order = [5, 3, 6, 7, 4, 2, 0, 1];

    private static byte[] Encode(byte[] plain)
    {
        var data = (byte[])plain.Clone();
        for (int off = 0; plain.Length - off > 8; off += 8)
        for (int i = 0; i < 8; i++)
            data[off + Order[i]] = (byte)(plain[off + i] ^ (0x8D + i));
        return data;
    }

    [Theory]
    [InlineData(17)]
    [InlineData(16)]
    [InlineData(8)]
    [InlineData(3)]
    public void Decode_InvertsTheBlockTransformAndLeavesTheTail(int length)
    {
        var plain = Enumerable.Range(0, length).Select(i => (byte)(i * 37 + 1)).ToArray();
        byte[] data = Encode(plain);
        Assert.Equal(plain, DynCodec.Decode(data));
        Assert.Equal(
            plain[^Math.Min(length, length % 8 == 0 ? 8 : length % 8)..],
            data[^Math.Min(length, length % 8 == 0 ? 8 : length % 8)..]
        );
    }

    [Fact]
    public void Decode_PassesZipDataThrough() =>
        Assert.Equal("PK\u0003\u0004zzzzzzzzzz"u8.ToArray(), DynCodec.Decode("PK\u0003\u0004zzzzzzzzzz"u8));
}
