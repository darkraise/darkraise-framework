using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Png;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class ApngCompositorTests
{
    public static TheoryData<int, int> DepthsAndChannels =>
        new()
        {
            { 8, 4 },
            { 8, 2 },
            { 16, 4 },
            { 16, 2 },
        };

    // Packs RGBA pixels at `depth` (16-bit big-endian); with 2 channels each pixel keeps its first and last samples.
    private static byte[] Row(int depth, int channels, params int[][] pixels)
    {
        int width = depth / 8;
        var row = new byte[pixels.Length * channels * width];
        for (int p = 0; p < pixels.Length; p++)
        {
            int[] samples = channels == 4 ? pixels[p] : [pixels[p][0], pixels[p][3]];
            for (int c = 0; c < channels; c++)
            {
                int at = ((p * channels) + c) * width;
                if (width == 2)
                    BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(at), (ushort)samples[c]);
                else
                    row[at] = (byte)samples[c];
            }
        }
        return row;
    }

    [Theory]
    [MemberData(nameof(DepthsAndChannels))]
    public void Over_HandComputedPixels(int depth, int channels)
    {
        bool wide = depth == 16;
        int max = wide ? 65535 : 255;
        int[] source = wide ? [51400, 25700, 12850, 32896] : [200, 100, 50, 128];
        int[] canvas = wide ? [2570, 5140, 7710, 51400] : [10, 20, 30, 200];
        int[] blended = wide ? [30030, 16702, 10600, 58495] : [116, 64, 41, 227];
        int[] opaque = [1, 2, 3, max];
        int[] clear = [9, 9, 9, 0];
        int[] emptyCanvas = [7, 7, 7, 0];
        byte[] frameRow = Row(depth, channels, source, opaque, clear, source);
        byte[] canvasRow = Row(depth, channels, canvas, canvas, canvas, emptyCanvas);

        ApngCompositor.Blend(canvasRow, frameRow, 4, channels, wide, over: true);

        // Blended; source alpha M replaces; source alpha 0 leaves the canvas; canvas alpha 0 replaces.
        Assert.Equal(Row(depth, channels, blended, opaque, canvas, source), canvasRow);
    }

    [Theory]
    [MemberData(nameof(DepthsAndChannels))]
    public void Source_Replaces(int depth, int channels)
    {
        bool wide = depth == 16;
        byte[] frameRow = Row(depth, channels, [200, 100, 50, 128], [9, 9, 9, 0], [1, 2, 3, 4]);
        byte[] canvasRow = Row(depth, channels, [10, 20, 30, 200], [40, 50, 60, 70], [5, 5, 5, 5]);
        byte[] expected = [.. frameRow];

        ApngCompositor.Blend(canvasRow, frameRow, 3, channels, wide, over: false);

        Assert.Equal(expected, canvasRow);
    }
}
