using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D8's recovery and D14's cancellation on CCITT pages 8 pixels wide, WhiteIsZero, their lines coded by hand from T.4's
// tables. The expected rows are libtiff 4.7.1's for the same files (tiff_reference).
public sealed class TiffFaxTests
{
    private const string Eol = "000000000001";
    private const string White0 = "00110101";
    private const string White3 = "1000";
    private const string Black2 = "11";
    private const string Black8 = "000101";
    private const string Horizontal = "001";
    private const string V0 = "1";

    // A white run of 3 and then eight zeros and a one, which start no black code.
    private const string BadLine = Eol + White3 + "000000001";

    private static readonly byte[] ThreeTwoThree = [255, 255, 255, 0, 0, 255, 255, 255];
    private static readonly byte[] White = [.. Enumerable.Repeat((byte)255, 8)];
    private static readonly byte[] Black = new byte[8];

    [Fact]
    public void Cancellation_is_checked_before_each_line_of_CCITT_data()
    {
        // Group 4: the second and third lines repeat the first.
        byte[] file = Page(4, rowsPerStrip: 3, Horizontal + White3 + Black2 + V0 + V0 + V0 + V0 + V0 + V0 + V0);
        var lines = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.FaxLine)
                lines.Add(value);
        };
        try
        {
            Assert.Equal([.. ThreeTwoThree, .. ThreeTwoThree, .. ThreeTwoThree], Decode(file).Pixels);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0L, 1L, 2L], lines);

        using var cancellation = new CancellationTokenSource();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.FaxLine && value == 1)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => Decode(file, cancellation.Token));
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void A_page_with_damaged_lines_gives_one_warning_that_names_the_first()
    {
        byte[] file = Page(3, rowsPerStrip: 3, BadLine + Eol + White0 + Black8 + BadLine);

        (ImageInfo info, byte[] pixels) = Decode(file);

        Assert.Equal([.. White, .. Black, .. White], pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("tiff.fax-damaged", warning.Code);
        Assert.StartsWith("TIFF page 0, strip 0, line 0: a bad code word at x 3;", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EOLs_found_missing_in_one_strip_are_not_looked_for_in_the_next_as_in_libtiff()
    {
        // Strip 0 has no EOL and is decoded again without them; libtiff's FAXMODE_NOEOL then lasts for the directory,
        // so strip 1's EOL is read as a code, which ends its line.
        byte[] file = Page(3, rowsPerStrip: 1, White3 + Black2 + White3, Eol + White0 + Black8);

        (ImageInfo info, byte[] pixels) = Decode(file);

        Assert.Equal([.. ThreeTwoThree, .. White], pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.StartsWith(
            "TIFF page 0, strip 1, line 0: a premature EOL at 0 of 8 pixels;",
            warning.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(Black, Decode(Page(3, rowsPerStrip: 1, Eol + White0 + Black8)).Pixels);
    }

    // A page of strips of the given codes, each strip's last byte padded with zeros.
    private static byte[] Page(int compression, int rowsPerStrip, params string[] strips)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(8, rowsPerStrip * strips.Length, bitsPerSample: 1, photometric: 0))
            .Remove(259)
            .Short(259, compression)
            .Remove(278)
            .Long(278, (uint)rowsPerStrip)
            .Segments([.. strips.Select(Bits)]);
        return tiff.Build();
    }

    private static byte[] Bits(string codes)
    {
        var bytes = new byte[(codes.Length + 7) / 8];
        for (int i = 0; i < codes.Length; i++)
        {
            if (codes[i] == '1')
                bytes[i >> 3] |= (byte)(0x80 >> (i & 7));
        }

        return bytes;
    }

    private static (ImageInfo Info, byte[] Pixels) Decode(byte[] file, CancellationToken cancellationToken = default)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        ImageInfo info = new TiffCodec().Decode(
            source,
            new DecodeRequest { Limits = DecodeLimits.Default },
            sink,
            cancellationToken
        );
        using PixelBuffer buffer = sink.TakeBuffer();
        int rowBytes = buffer.Width * buffer.Format.BytesPerPixel(0);
        var pixels = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(pixels.AsSpan(y * rowBytes));
        return (info, pixels);
    }
}
