using Darkraise.Imaging.Formats.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Gif;

public sealed class GifLzwTests
{
    // The canonical one-pixel stream: Clear (4), index 0, End (5) at three bits each, packed low bit first.
    [Fact]
    public void ASinglePixel_WritesClearIndexEndInOneSubBlock()
    {
        using var ms = new MemoryStream();

        GifLzw.Encode(new byte[] { 0 }, 2, ms);

        Assert.Equal(new byte[] { 0x02, 0x44, 0x01, 0x00 }, ms.ToArray());
    }

    [Fact]
    public void LongInput_IsSplitIntoSubBlocksOfAtMost255Bytes_AndTerminated()
    {
        var random = new Random(5);
        byte[] indices = new byte[60_000];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = (byte)random.Next(4);
        using var ms = new MemoryStream();

        GifLzw.Encode(indices, 2, ms);

        byte[] bytes = ms.ToArray();
        var lengths = new List<int>();
        int pos = 0;
        while (bytes[pos] != 0)
        {
            lengths.Add(bytes[pos]);
            pos += bytes[pos] + 1;
        }
        Assert.Equal(bytes.Length - 1, pos); // the zero terminator is the last byte
        Assert.True(lengths.Count > 1);
        Assert.All(lengths[..^1], l => Assert.Equal(255, l));
        Assert.InRange(lengths[^1], 1, 255);
    }
}
