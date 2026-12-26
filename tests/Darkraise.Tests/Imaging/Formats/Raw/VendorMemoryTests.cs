using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using Darkraise.Tests.Imaging.Formats.Raw.Fujifilm;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// Everything 24 megapixels of a maker's file ask for on 8 threads, until the first rows come: the calling thread rents for all
// of them before it starts them. The samples of the picture are 48 MB. VendorRawFullCorpusTests measures the compressed files.
public class VendorMemoryTests
{
    private const int Width = 6000;
    private const int Height = 4000;

    [Fact]
    public void A_Bayer_file_takes_at_most_100_MB() => AssertRequested(File(), 100_000_000);

    // Four threads each hold what the three passes make of 512 rows.
    [Fact]
    public void An_X_Trans_file_takes_at_most_200_MB()
    {
        byte[] places = CameraStream.Hex("010100010102 010102010100 020001000201 010102010100 010100010102 000201020001");

        AssertRequested(File().Bytes(0x131, places), 200_000_000);
    }

    // A small sensor, whose turned pictures of three channels hold several times its samples.
    [Fact]
    public void A_SuperCCD_of_3_megapixels_takes_at_most_100_MB()
    {
        RafTestFile file = new RafTestFile { Data = new byte[1472 * 2160 * 2] }
            .Entry(0x100, 2160, 1472)
            .Bytes(0x130, 0x80, 0);

        AssertRequested(file, 100_000_000, 1472 * 2160 * 2);
    }

    private static RafTestFile File() => new RafTestFile { Data = new byte[Width * Height * 2] }.Entry(0x100, Height, Width);

    private static void AssertRequested(RafTestFile file, long most, long samples = 48_000_000)
    {
        using IByteSource source = ByteSource.FromMemory(file.Build());
        long requested = Requested(new FujifilmRafReader(), source);
        TestContext.Current.TestOutputHelper?.WriteLine($"{requested}");

        Assert.InRange(requested, samples, most);
    }

    internal static long Requested(IRawFormatReader reader, IByteSource source) =>
        CompactMakers.Requested(() =>
            Assert.Throws<EnoughException>(() =>
                RawPipeline.Run(reader, source, new FirstRowsSink(), CameraStream.Context(workers: 8))
            )
        );

    private sealed class EnoughException : Exception;

    private sealed class FirstRowsSink : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => throw new EnoughException();
    }
}
