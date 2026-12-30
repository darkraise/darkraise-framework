using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

public class HevcEncoderPictureTests
{
    private static readonly HevcEncoderSettings s_settings = new(8, 30, HevcSearchEffort.Slow);

    // The last tile of planes 6 samples wide and 4 high: 4x2 samples from (2, 2) in a tile of 12x10. A picture loaded
    // after another leaves nothing of it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_view_repeats_its_last_column_and_row(bool isSecond)
    {
        ushort[] luma = [.. Enumerable.Range(0, 24).Select(i => (ushort)i)];
        ushort[] cb = [100, 101, 102, 103, 104, 105];
        ushort[] cr = [200, 201, 202, 203, 204, 205];
        var view = new HevcEncoderInput(12, 10, 4, 2, luma, 14, 6, cb, cr, 4, 3);
        ushort[] full = [.. Enumerable.Repeat((ushort)255, 12 * 10)];
        var picture = new HevcEncoderPicture(isSecond ? HevcEncoderInput.Whole(12, 10, full, full, full) : view, s_settings);
        if (isSecond)
            picture.Load(view);

        Assert.Equal((16, 16, 1, 1), (picture.Width, picture.Height, picture.WidthInCtus, picture.HeightInCtus));
        for (int y = 0; y < 16; y++)
        {
            ushort first = (ushort)(y == 0 ? 14 : 20);
            Assert.Equal(
                [first, (ushort)(first + 1), (ushort)(first + 2), .. Enumerable.Repeat((ushort)(first + 3), 13)],
                picture.Source[0][(y * 16)..((y + 1) * 16)]
            );
        }

        for (int y = 0; y < 8; y++)
        {
            Assert.Equal([104, 105, 105, 105, 105, 105, 105, 105], picture.Source[1][(y * 8)..((y + 1) * 8)]);
            Assert.Equal([204, 205, 205, 205, 205, 205, 205, 205], picture.Source[2][(y * 8)..((y + 1) * 8)]);
        }
    }

    // Three pictures of 64x128 samples of two bytes, a cell of 6 bytes for each 4x4 unit, and three SAO entries of 28 bytes
    // for each of the two CTUs.
    [Theory]
    [InlineData(true, new long[] { 16384, 4096, 4096, 16384, 4096, 4096, 16384, 4096, 4096, 3072, 168 })]
    [InlineData(false, new long[] { 16384, 16384, 16384, 3072, 168 })]
    public void The_constructor_announces_every_array(bool hasChroma, long[] expected)
    {
        ushort[]? chroma = hasChroma ? new ushort[32 * 64] : null;
        HevcEncoderInput input = HevcEncoderInput.Whole(64, 128, new ushort[64 * 128], chroma, chroma);
        HevcEncoderPicture? picture = null;

        Assert.Equal(expected, Requests(() => picture = new HevcEncoderPicture(input, s_settings)));
        Assert.Equal(hasChroma ? [64 * 128, 32 * 64, 32 * 64] : [64 * 128], picture!.Deblocked.Select(plane => plane.Length));
        Assert.Equal((16 * 32, 2 * 3), (picture.Cells.Length, picture.Sao.Length));
    }

    // Y, Cb, Cr and alpha of 5x3 pixels at the even size of 6x4, two bytes a sample.
    [Fact]
    public void The_planes_of_a_source_are_all_announced()
    {
        using PixelBuffer source = PixelBuffer.Allocate(5, 3, PixelFormat.Rgba8);
        source.GetRow(0, 0)[3] = 128;

        Assert.Equal([48, 12, 12, 48], Requests(() => HeicStillEncoder.ToPlanes(source, 8, CancellationToken.None)));
    }

    // The z-order of 4x4 units: x gives the even bits.
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(4, 0, 16)]
    [InlineData(0, 4, 32)]
    [InlineData(8, 0, 64)]
    [InlineData(32, 0, 1024)]
    [InlineData(0, 32, 2048)]
    [InlineData(60, 60, 4080)]
    public void The_levels_of_a_unit_start_at_its_z_order_index(int x, int y, int start) =>
        Assert.Equal(start, HevcCtu.LevelsAt(x, y));

    private static List<long> Requests(Action action)
    {
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requests;
    }
}
