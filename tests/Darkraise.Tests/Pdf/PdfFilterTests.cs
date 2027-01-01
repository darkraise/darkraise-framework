using System.IO.Compression;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf;
using Darkraise.Pdf.Filters;
using Darkraise.Pdf.Objects;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfFilterTests
{
    [Theory]
    [InlineData("/ASCIIHexDecode", "61 62\n6>zz", "ab`")]
    [InlineData("/AHx", "6162", "ab")]
    [InlineData("/ASCII85Decode", "<~87cURD]i,\"Ebo80~>", "Hello World!")]
    [InlineData("/A85", "z87cUR~>", "\0\0\0\0Hell")]
    [InlineData("/A85", "87cURDZ~>", "Hello")]
    [InlineData("/RunLengthDecode", "\u0002abc\u00fex\u0080yz", "abcxxx")]
    [InlineData("/RL", "\u0005ab", "ab")]
    [InlineData("[/AHx/RL]", "02 61 62 63 FE 78 80>", "abcxxx")]
    [InlineData("/LZWDecode", "\u0080\u000b\u0060\u0050\u0022\u000c\u000c\u0085\u0001", "-----A---B")]
    [InlineData("[]", "abc", "abc")]
    public void A_filter_is_undone(string filter, string data, string expected)
    {
        PdfStreamData decoded = Decode($"/Filter{filter}", data);

        Assert.Equal(expected, Encoding.Latin1.GetString(decoded.Bytes.Span));
        Assert.True(decoded.IsComplete);
        Assert.Null(decoded.Picture);
    }

    [Fact]
    public void Damaged_deflated_data_is_kept_as_far_as_it_goes()
    {
        byte[] data = [.. Enumerable.Range(0, 100_000).Select(i => (byte)(i * i >> 7))];
        byte[] packed = Deflate(data);
        using var damaged = new MemoryStream();
        using (var deflater = new ZLibStream(damaged, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflater.Write(data);
            deflater.Flush();
            // A block of a kind there is not.
            damaged.Write([0xFF, 0xFF, 0xFF]);
        }

        PdfStreamData whole = Decode("/Filter/FlateDecode", Encoding.Latin1.GetString(packed)),
            raw = Decode("/Filter/Fl", Encoding.Latin1.GetString(packed.AsSpan(2))),
            unsummed = Decode("/Filter/Fl", Encoding.Latin1.GetString(packed.AsSpan(0, packed.Length - 4))),
            part = Decode("/Filter/FlateDecode", Encoding.Latin1.GetString(damaged.ToArray()));

        Assert.Equal(data, whole.Bytes.ToArray());
        Assert.Equal(data, raw.Bytes.ToArray());
        Assert.Equal(data, unsummed.Bytes.ToArray());
        Assert.True(whole.IsComplete && unsummed.IsComplete);
        Assert.False(part.IsComplete);
        // The inflater fails together with the byte before the damage.
        Assert.Equal(data[..^1], part.Bytes.ToArray());
    }

    [Theory]
    // None, Sub, Up, Average and Paeth, and a row that is cut short.
    [InlineData(
        "/Predictor 15/Columns 3",
        new byte[] { 0, 1, 2, 3, 1, 1, 1, 1, 2, 1, 1, 1, 3, 1, 1, 1, 4, 1, 1, 1, 2, 5 },
        new byte[] { 1, 2, 3, 1, 2, 3, 2, 3, 4, 2, 3, 4, 3, 4, 5, 8 }
    )]
    [InlineData("/Predictor 2/Columns 3", new byte[] { 1, 1, 1, 5, 255, 1 }, new byte[] { 1, 2, 3, 5, 4, 5 })]
    [InlineData("/Predictor 2/Columns 2/Colors 2", new byte[] { 1, 10, 1, 1 }, new byte[] { 1, 10, 2, 11 })]
    [InlineData("/Predictor 2/Columns 2/BitsPerComponent 16", new byte[] { 0, 255, 0, 1 }, new byte[] { 0, 255, 1, 0 })]
    [InlineData("/Predictor 2/Columns 4/BitsPerComponent 2", new byte[] { 0b01_01_01_01 }, new byte[] { 0b01_10_11_00 })]
    // A pixel of 12 bits is two bytes away from the one before it.
    [InlineData(
        "/Predictor 15/Columns 4/Colors 3/BitsPerComponent 4",
        new byte[] { 1, 0x11, 0x22, 1, 1, 1, 1, 3, 1, 1, 1, 1, 1, 1, 4, 1, 1, 1, 1, 1, 1 },
        new byte[] { 0x11, 0x22, 0x12, 0x23, 0x13, 0x24, 9, 18, 14, 27, 17, 32, 10, 19, 15, 28, 18, 33 }
    )]
    [InlineData("/Predictor 1/Columns 0", new byte[] { 1, 2 }, new byte[] { 1, 2 })]
    public void A_predictor_is_undone(string parameters, byte[] data, byte[] expected)
    {
        PdfStreamData decoded = Decode(
            $"/Filter/FlateDecode/DecodeParms<<{parameters}>>",
            Encoding.Latin1.GetString(Deflate(data))
        );

        Assert.Equal(expected, decoded.Bytes.ToArray());
    }

    [Fact]
    public void A_filter_that_makes_a_picture_is_left_with_its_parameters()
    {
        PdfStreamData decoded = Decode("/Filter[/AHx/CCITTFaxDecode]/DecodeParms[null<</K -1>>]", "0102>");

        Assert.Equal(PdfPictureFilter.CcittFax, decoded.Picture);
        Assert.Equal(-1, decoded.Parameters.GetInt32("K"));
        Assert.Equal([1, 2], decoded.Bytes.ToArray());
    }

    [Fact]
    public void What_cannot_be_unpacked_is_refused()
    {
        string bomb = Encoding.Latin1.GetString(Deflate(new byte[2_000_000]));

        Assert.Throws<UnsupportedFormatException>(() => Decode("/Filter/Foo", ""));
        Assert.Throws<LimitExceededException>(() => Decode("/Filter/Fl", bomb, 1_000_000));
        Assert.Throws<LimitExceededException>(() => Decode($"/Filter[{string.Concat(Enumerable.Repeat("/AHx", 33))}]", ""));
        Assert.Throws<MalformedFileException>(() => Decode("/Filter/Fl/DecodeParms<</Predictor 2/Columns 0>>", bomb));
        Assert.Throws<LimitExceededException>(() =>
            Decode("/Filter/Fl/DecodeParms<</Predictor 12/Colors 32/BitsPerComponent 16/Columns 2000000000>>", bomb)
        );
    }

    private static PdfStreamData Decode(string entries, string data, long maxBytes = 1 << 24)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create(PdfFiles.Stream(entries, data)));
        var stream = Assert.IsType<PdfStream>(document.File.Load(4));
        return stream.Decode(document.File.Structure, maxBytes, TestContext.Current.CancellationToken);
    }

    private static byte[] Deflate(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var deflater = new ZLibStream(packed, CompressionLevel.Optimal))
            deflater.Write(data);
        return packed.ToArray();
    }
}
