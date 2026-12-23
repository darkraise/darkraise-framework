using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heif.Writing;

public sealed class RgbToYuvTests
{
    private const ushort Unwritten = 0xBEEF;

    // The planes of one source, depth and layout serve several cases.
    public static TheoryData<string> Planes()
    {
        var ids = new TheoryData<string>();
        foreach (HeicEncodeCase row in HeicEncodeCorpus.Cases.Where(c => c.Source != "smooth").DistinctBy(c => c.Planes))
            ids.Add(row.Id);
        return ids;
    }

    // The references hold the planes extended to even sides by repeating the last column and row; the conversion writes
    // the source's own samples and leaves what lies past them alone. A 4:0:0 case of a colour source has its luma.
    [Theory]
    [MemberData(nameof(Planes))]
    public void Matches_the_planes_libavif_makes(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        using PixelBuffer source = Source(row.Source);
        bool gray = source.Format.ColorModel == ColorModel.Gray;
        int stride = row.CodedWidth + 3;
        int chromaStride = (row.CodedWidth / 2) + 5;
        ushort[] y = Unfilled(stride * row.CodedHeight);
        ushort[] cb = Unfilled(chromaStride * row.CodedHeight / 2);
        ushort[] cr = Unfilled(chromaStride * row.CodedHeight / 2);

        RgbToYuv.Convert(
            source,
            new RgbToYuvSettings(row.Depth, 1, 1, 6, true),
            y,
            stride,
            cb,
            cr,
            chromaStride,
            CancellationToken.None
        );

        ushort[] expected = HeicEncodeCorpus.Samples(row.Planes, row.Depth);
        int luma = row.CodedWidth * row.CodedHeight;
        AssertPlane(expected.AsSpan(0, luma), row.CodedWidth, y, stride, row.Width, row.Height);
        if (gray)
        {
            Assert.All(cb.Concat(cr), sample => Assert.Equal(Unwritten, sample));
        }
        else if (row.HasChroma)
        {
            int width = (row.Width + 1) / 2;
            int height = (row.Height + 1) / 2;
            AssertPlane(expected.AsSpan(luma, luma / 4), row.CodedWidth / 2, cb, chromaStride, width, height);
            AssertPlane(expected.AsSpan(luma * 5 / 4), row.CodedWidth / 2, cr, chromaStride, width, height);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Alpha_matches_the_plane_libavif_makes(int depth)
    {
        (int width, int height, ushort[] expected) = HeicEncodeCorpus.Alpha(depth);
        using PixelBuffer source = Source("alpha");
        ushort[] alpha = Unfilled((width + 1) * height);

        Assert.True(RgbToYuv.ConvertAlpha(source, depth, alpha, width + 1, CancellationToken.None));

        AssertPlane(expected, width, alpha, width + 1, source.Width, source.Height);
    }

    [Theory]
    [InlineData(8, 255)]
    [InlineData(10, 1023)]
    public void Opaque_alpha_is_told_apart_by_one_sample(int depth, int maximum)
    {
        using PixelBuffer source = PixelBuffer.Allocate(3, 3, PixelFormat.Rgba8);
        for (int y = 0; y < 3; y++)
            source.GetRow(0, y).Fill(255);
        var alpha = new ushort[9];

        Assert.False(RgbToYuv.ConvertAlpha(source, depth, alpha, 3, CancellationToken.None));
        Assert.All(alpha, sample => Assert.Equal(maximum, sample));

        source.GetRow(0, 2)[11] = 254;
        Assert.True(RgbToYuv.ConvertAlpha(source, depth, alpha, 3, CancellationToken.None));
    }

    // Columns of red at 0.2 and 0.6 of full scale, then a black one with red in its last row. Y is 0.299 r and Cr is
    // 128 + 255 (0.5 r): the pair of columns averages to r = 0.4 in both chroma rows, and the corner sample is its one pixel's.
    [Fact]
    public void An_odd_edge_averages_the_samples_that_exist()
    {
        using PixelBuffer source = PixelBuffer.Allocate(3, 3, PixelFormat.Rgb8);
        for (int y = 0; y < 3; y++)
        {
            Span<byte> row = source.GetRow(0, y);
            row.Clear();
            row[0] = 51;
            row[3] = 153;
            row[6] = (byte)(y == 2 ? 255 : 0);
        }

        var luma = new ushort[9];
        var cb = new ushort[4];
        var cr = new ushort[4];
        RgbToYuv.Convert(source, new RgbToYuvSettings(8, 1, 1, 6, true), luma, 3, cb, cr, 2, CancellationToken.None);

        Assert.Equal([15, 46, 0, 15, 46, 0, 15, 46, 76], luma.Select(s => (int)s));
        Assert.Equal([179, 128, 179, 255], cr.Select(s => (int)s));
    }

    // Cancelled while rows 4 and 5 are converted, the call returns before row 6.
    [Theory]
    [InlineData("Rgb8", false)]
    [InlineData("Gray8", false)]
    [InlineData("Rgba8", true)]
    public void A_conversion_cancelled_midway_stops_within_two_rows(string formatName, bool alpha)
    {
        const int Side = 11;
        PixelFormat format = formatName switch
        {
            "Rgb8" => PixelFormat.Rgb8,
            "Gray8" => PixelFormat.Gray8,
            _ => PixelFormat.Rgba8,
        };
        using PixelBuffer source = PixelBuffer.Allocate(Side, Side, format);
        ushort[] samples = Unfilled(Side * Side);
        ushort[] cb = Unfilled(6 * 6);
        ushort[] cr = Unfilled(6 * 6);
        using var cancellation = new CancellationTokenSource();
        var checks = new List<(string Id, long Row)>();
        CodecCheckpoints.Hook = (id, row) =>
        {
            checks.Add((id, row));
            if (row == 4)
                cancellation.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
            {
                if (alpha)
                    RgbToYuv.ConvertAlpha(source, 8, samples, Side, cancellation.Token);
                else
                    RgbToYuv.Convert(
                        source,
                        new RgbToYuvSettings(8, 1, 1, 6, true),
                        samples,
                        Side,
                        cb,
                        cr,
                        6,
                        cancellation.Token
                    );
            });
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }

        string checkpoint = alpha ? "heif.encode-alpha-band" : "heif.encode-band";
        Assert.Equal([(checkpoint, 0), (checkpoint, 2), (checkpoint, 4)], checks);
        Assert.DoesNotContain(Unwritten, samples[..(6 * Side)]);
        Assert.Equal(-1, samples.AsSpan(6 * Side).IndexOfAnyExcept(Unwritten));
        int chromaRows = formatName == "Rgb8" ? 3 : 0;
        foreach (ushort[] chroma in (ushort[][])[cb, cr])
        {
            Assert.DoesNotContain(Unwritten, chroma[..(chromaRows * 6)]);
            Assert.Equal(-1, chroma.AsSpan(chromaRows * 6).IndexOfAnyExcept(Unwritten));
        }
    }

    // expected is the reference plane, whose rows are expectedStride samples; the last column and row it repeats equal
    // their neighbours.
    private static void AssertPlane(
        ReadOnlySpan<ushort> expected,
        int expectedStride,
        ushort[] actual,
        int stride,
        int width,
        int height
    )
    {
        for (int y = 0; y * expectedStride < expected.Length; y++)
        {
            ReadOnlySpan<ushort> want = expected.Slice(y * expectedStride, expectedStride);
            Span<ushort> have = actual.AsSpan(y * stride, stride);
            if (y >= height)
            {
                Assert.Equal(expected.Slice((height - 1) * expectedStride, expectedStride), want);
                Assert.Equal(-1, have.IndexOfAnyExcept(Unwritten));
                continue;
            }

            Assert.Equal(want[..width], have[..width]);
            Assert.Equal(-1, want[width..].IndexOfAnyExcept(want[width - 1]));
            Assert.Equal(-1, have[width..].IndexOfAnyExcept(Unwritten));
        }
    }

    private static ushort[] Unfilled(int length)
    {
        var samples = new ushort[length];
        Array.Fill(samples, Unwritten);
        return samples;
    }

    private static PixelBuffer Source(string name)
    {
        using IByteSource file = ByteSource.FromFile(
            VerificationAssets.Path(Path.Combine("conformance", "avif-encode", "sources", $"{name}.png"))
        );
        return CodecRegistry.CreateDefault().DecodeToBuffer(file);
    }
}
