using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// Everything 24 megapixels ask for on 8 threads: the calling thread rents for all of them before it starts them.
public class RawMemoryTests
{
    private const int Width = 6000;
    private const int Height = 4000;
    private const long Megabyte = 1_000_000;

    // 48 MB are the samples of the picture, twice in no stage.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Bayer_file_takes_at_most_90_MB(bool tiled) =>
        Assert.InRange(Requested(Mosaic(raw => Store(raw, tiled))), 48 * Megabyte, 90 * Megabyte);

    // Floats and integers over 16 bits are held in 32 bits, so 96 MB, until the levels are applied.
    [Theory]
    [InlineData(16, 3)]
    [InlineData(32, 1)]
    public void A_Bayer_file_of_floats_or_deep_integers_takes_at_most_130_MB(int bits, int sampleFormat)
    {
        byte[] file = Mosaic(raw =>
        {
            raw.Set(258, 3, (ulong)bits).Set(259, 3, 8).Set(339, 3, (ulong)sampleFormat).Set(278, 4, Height);
            raw.Set(50717, 4, 1).Strip(RawLimitsTests.DeflatedZeros((long)Width * Height * bits / 8));
        });

        Assert.InRange(Requested(file), 96 * Megabyte, 130 * Megabyte);
    }

    // WarpRectilinear of one plane set, over the three channels of the whole picture and a copy of them.
    [Fact]
    public void A_warp_adds_two_pictures_of_three_channels()
    {
        uint scale = 0x3FEFAE14;
        uint half = 0x3FE00000;
        uint[] warp = [1, scale, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, half, 0, half, 0];
        byte[] file = Mosaic(raw => Store(raw, tiled: true).Opcodes(51022, (1, warp)));

        Assert.InRange(Requested(file), (48 + 2 * 144) * Megabyte, (90 + 2 * 144) * Megabyte);
    }

    [Fact]
    public void An_X_Trans_file_takes_at_most_200_MB()
    {
        byte[] file = Mosaic(raw =>
            Store(raw, tiled: true)
                .Set(33421, 3, 6, 6)
                .Remove(33422)
                .Bytes(
                    33422,
                    1,
                    [1, 1, 0, 1, 1, 2, 1, 1, 2, 1, 1, 0, 2, 0, 1, 0, 2, 1, 1, 1, 2, 1, 1, 0, 1, 1, 0, 1, 1, 2, 0, 2, 1, 2, 0, 1]
                )
        );

        Assert.InRange(Requested(file), 48 * Megabyte, 200 * Megabyte);
    }

    private static byte[] Mosaic(Action<TiffTestDirectory> change) =>
        DngTestFile.Build(raw =>
        {
            raw.Set(256, 4, Width).Set(257, 4, Height).Set(259, 3, 7).Set(50717, 4, 16383);
            change(raw);
        });

    // Every tile is the same stream.
    private static TiffTestDirectory Store(TiffTestDirectory raw, bool tiled)
    {
        if (!tiled)
            return raw.Set(278, 4, Height).Strip(RawLimitsTests.Flat(Width, Height));

        const int Side = 256;
        const int Tiles = (Width + Side - 1) / Side * ((Height + Side - 1) / Side);
        byte[] tile = RawLimitsTests.Flat(Side, Side);
        raw.Remove(273).Remove(278).Remove(279).Set(322, 4, Side).Set(323, 4, Side);
        raw.Segments([.. Enumerable.Repeat(tile, Tiles)], tiles: true);
        return raw;
    }

    // Until the first rows come: no stage before them is still to rent then, and the rest of the picture takes seconds.
    private static long Requested(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return DngTestFile.Requested(() =>
            Assert.Throws<EnoughException>(() =>
                RawPipeline.Run(new DngReader(), source, new FirstRowsSink(), RawCorpusCase.Context(workers: 8))
            )
        );
    }

    private sealed class EnoughException : Exception;

    private sealed class FirstRowsSink : IPixelSink
    {
        public void Begin(ImageHeader header) => Assert.Equal((Width, Height), (header.Size.Width, header.Size.Height));

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => throw new EnoughException();
    }
}
