using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using ChannelOrder = Darkraise.Imaging.Pixels.ChannelOrder;
using ColorModel = Darkraise.Imaging.Pixels.ColorModel;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using SampleType = Darkraise.Imaging.Pixels.SampleType;

namespace Darkraise.Imaging.Tests.Codecs.Pnm;

// PNM, PAM and PFM decoding on hand-built files. Expected samples are worked out by hand: a sample v of maxval m is
// delivered as (v x full + m / 2) / m, where full is 255 for a maxval up to 255 and 65,535 above it; a PBM bit of 1
// is black, the sample 0; a PFM's floats are delivered as stored, its last stored row first.
public sealed class PnmDecodeTests
{
    private const string Truncated = "pnm.truncated";
    private const string CorruptSample = "pnm.corrupt-sample";

    private static readonly PnmCodec Codec = new();

    private static readonly PixelFormat GrayFloat = new(ColorModel.Gray, SampleType.Float32);
    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);

    // A file and what it decodes to: the samples in delivery order, whatever their type.
    private sealed record Image(byte[] File, PixelFormat Format, int Width, int Height, double[] Samples);

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(
        byte[] file,
        DecodeLimits? limits = null,
        CancellationToken ct = default
    )
    {
        var sink = new MemoryPixelSink();
        var request = new DecodeRequest { Limits = limits ?? DecodeLimits.Default };
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), request, sink, ct);
        return (info, sink);
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    private static double[] Samples(MemoryPixelSink sink) =>
        sink.Header!.Format.SampleType switch
        {
            SampleType.UInt8 => [.. sink.Pixels.Select(v => (double)v)],
            SampleType.UInt16 => [.. MemoryMarshal.Cast<byte, ushort>(sink.Pixels).ToArray().Select(v => (double)v)],
            _ => [.. MemoryMarshal.Cast<byte, float>(sink.Pixels).ToArray().Select(v => (double)v)],
        };

    // The image decodes whole, without a warning, and Identify describes it as the decode does.
    private static ImageInfo Decodes(Image image)
    {
        var (info, sink) = Decode(image.File);
        ImageInfo identified = Identify(image.File);

        Assert.Equal(image.Format, sink.Header!.Format);
        Assert.Equal((image.Width, image.Height), (sink.Size.Width, sink.Size.Height));
        Assert.Equal(image.Samples, Samples(sink));
        Assert.Equal(image.Height, sink.RowsWritten);
        Assert.Empty(info.Warnings);
        Assert.Empty(identified.Warnings);
        Assert.Equal(("pnm", image.Width, image.Height, image.Format, (int?)1), Shape(info));
        Assert.Equal(Shape(info), Shape(identified));
        Assert.Equal(info.BitsPerSample, identified.BitsPerSample);
        return info;
    }

    private static (string, int, int, PixelFormat, int?) Shape(ImageInfo info) =>
        (info.FormatId, info.Width, info.Height, info.PixelFormat, info.FrameCount);

    private static void Refused<TException>(byte[] file)
        where TException : Exception
    {
        Assert.Throws<TException>(() => Identify(file));
        var sink = new MemoryPixelSink();
        Assert.Throws<TException>(() => Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default));
        Assert.Null(sink.Header);
    }

    // The positions the hook receives for one checkpoint id. With cancelAtCall above 0 the token is cancelled inside
    // that call, and the run must then end with OperationCanceledException.
    private static List<long> Positions(string id, Action<CancellationToken> run, int cancelAtCall = 0)
    {
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != id)
                return;
            seen.Add(position);
            if (seen.Count == cancelAtCall)
                cts.Cancel();
        };
        try
        {
            if (cancelAtCall == 0)
                run(cts.Token);
            else
                Assert.Throws<OperationCanceledException>(() => run(cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        return seen;
    }

    private static Image Form(string name) =>
        name switch
        {
            // List N (a): a 1 is black, and plain bits need no whitespace between them. Register row 35: a plain file
            // may end with its last digit.
            "p1" => new(PnmFiles.Text("P1\n3 1\n101"), PixelFormat.Gray8, 3, 1, [0, 255, 0]),
            "p4" => new(
                PnmFiles.File("P4\n9 1\n", 0x80, 0x80),
                PixelFormat.Gray8,
                9,
                1,
                [0, 255, 255, 255, 255, 255, 255, 255, 0]
            ),
            // The bits that pad a row to a byte are no pixels: 101 then 010, each with five set padding bits.
            "p4-padding" => new(PnmFiles.File("P4\n3 2\n", 0xBF, 0x5F), PixelFormat.Gray8, 3, 2, [0, 255, 0, 255, 0, 255]),
            "p2" => new(PnmFiles.Text("P2 2 1 15\n0 15"), PixelFormat.Gray8, 2, 1, [0, 255]),
            "p2-comment" => new(PnmFiles.Text("P2 2 1 255\n1 # two follows\n2\n"), PixelFormat.Gray8, 2, 1, [1, 2]),
            "p5" => new(PnmFiles.File("P5 2 2 255\n", 9, 8, 7, 6), PixelFormat.Gray8, 2, 2, [9, 8, 7, 6]),
            "p5-1023" => new(PnmFiles.File("P5 1 1 1023\n", 0x02, 0x00), PixelFormat.Gray16, 1, 1, [32800]),
            "p3" => new(PnmFiles.Text("P3 2 1 255\n1 2 3\n250 251 252\n"), PixelFormat.Rgb8, 2, 1, [1, 2, 3, 250, 251, 252]),
            "p6" => new(PnmFiles.File("P6 2 1 255\n", 1, 2, 3, 250, 251, 252), PixelFormat.Rgb8, 2, 1, [1, 2, 3, 250, 251, 252]),
            "p6-65535" => new(
                PnmFiles.File("P6 1 1 65535\n", 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC),
                PixelFormat.Rgb16,
                1,
                1,
                [0x1234, 0x5678, 0x9ABC]
            ),
            "p3-65535" => new(
                PnmFiles.Text("P3 1 1 65535\n4660 22136 39612\n"),
                PixelFormat.Rgb16,
                1,
                1,
                [0x1234, 0x5678, 0x9ABC]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    [Theory]
    [InlineData("p1")]
    [InlineData("p4")]
    [InlineData("p4-padding")]
    [InlineData("p2")]
    [InlineData("p2-comment")]
    [InlineData("p5")]
    [InlineData("p5-1023")]
    [InlineData("p3")]
    [InlineData("p6")]
    [InlineData("p6-65535")]
    [InlineData("p3-65535")]
    public void Plain_and_raw_forms_decode(string name) => Decodes(Form(name));

    [Theory]
    [InlineData(1, 1, 255)]
    [InlineData(7, 1, 36)]
    [InlineData(15, 7, 119)]
    [InlineData(255, 200, 200)]
    [InlineData(1023, 512, 32800)]
    [InlineData(65535, 40000, 40000)]
    public void Maxvals_scale_by_the_formula(int maxval, int sample, int result)
    {
        byte[] raster = maxval > 255 ? PnmFiles.Wide(sample) : [(byte)sample];
        PixelFormat format = maxval > 255 ? PixelFormat.Gray16 : PixelFormat.Gray8;

        Decodes(new(PnmFiles.File($"P5 1 1 {maxval}\n", raster), format, 1, 1, [result]));
        Decodes(new(PnmFiles.Text($"P2 1 1 {maxval}\n{sample}\n"), format, 1, 1, [result]));
        Decodes(new(PnmFiles.Pam(1, 1, 1, maxval, "GRAYSCALE", raster), format, 1, 1, [result]));
    }

    // A 2x1 PAM of the depth, its samples 10, 40, 70 and on (1,000, 10,000, 19,000 and on at 16 bits) in file order.
    private static Image PamOf(int depth, int maxval, string tupleType)
    {
        bool wide = maxval > 255;
        int[] stored = [.. Enumerable.Range(0, 2 * depth).Select(k => wide ? 1000 + (9000 * k) : 10 + (30 * k))];
        byte[] raster = wide ? PnmFiles.Wide(stored) : [.. stored.Select(v => (byte)v)];
        PixelFormat format = (depth, wide) switch
        {
            (1, false) => PixelFormat.Gray8,
            (2, false) => PixelFormat.GrayAlpha8,
            (3, false) => PixelFormat.Rgb8,
            (4, false) => PixelFormat.Rgba8,
            (1, true) => PixelFormat.Gray16,
            (2, true) => PixelFormat.GrayAlpha16,
            (3, true) => PixelFormat.Rgb16,
            _ => PixelFormat.Rgba16,
        };
        return new(PnmFiles.Pam(2, 1, depth, maxval, tupleType, raster), format, 2, 1, [.. stored.Select(v => (double)v)]);
    }

    // List N (c): the depth alone gives the format. Register row 36: a tuple type that needs more planes than the
    // depth, and BLACKANDWHITE with a maxval other than 1, decode by the depth too.
    [Theory]
    [InlineData("d1")]
    [InlineData("d2")]
    [InlineData("d3")]
    [InlineData("d4")]
    [InlineData("d1-16")]
    [InlineData("d2-16")]
    [InlineData("d3-16")]
    [InlineData("d4-16")]
    [InlineData("d1-named-rgb")]
    [InlineData("d2-named-rgb-alpha")]
    [InlineData("d3-named-grayscale")]
    [InlineData("d3-unknown-type")]
    [InlineData("d4-no-type")]
    [InlineData("blackandwhite")]
    [InlineData("blackandwhite-alpha")]
    [InlineData("blackandwhite-maxval-255")]
    [InlineData("depth-5")]
    public void Pam_depths_give_their_formats(string name)
    {
        switch (name)
        {
            case "d1":
                Decodes(PamOf(1, 255, "GRAYSCALE"));
                break;
            case "d2":
                Decodes(PamOf(2, 255, "GRAYSCALE_ALPHA"));
                break;
            case "d3":
                Decodes(PamOf(3, 255, "RGB"));
                break;
            case "d4":
                Decodes(PamOf(4, 255, "RGB_ALPHA"));
                break;
            case "d1-16":
                Decodes(PamOf(1, 65535, "GRAYSCALE"));
                break;
            case "d2-16":
                Decodes(PamOf(2, 65535, "GRAYSCALE_ALPHA"));
                break;
            case "d3-16":
                Decodes(PamOf(3, 65535, "RGB"));
                break;
            case "d4-16":
                Decodes(PamOf(4, 65535, "RGB_ALPHA"));
                break;
            case "d1-named-rgb":
                Decodes(PamOf(1, 255, "RGB"));
                break;
            case "d2-named-rgb-alpha":
                Decodes(PamOf(2, 65535, "RGB_ALPHA"));
                break;
            case "d3-named-grayscale":
                Decodes(PamOf(3, 255, "GRAYSCALE"));
                break;
            case "d3-unknown-type":
                Decodes(PamOf(3, 65535, "CMY"));
                break;
            case "d4-no-type":
                Decodes(PamOf(4, 255, ""));
                break;
            case "blackandwhite":
                Decodes(new(PnmFiles.Pam(2, 1, 1, 1, "BLACKANDWHITE", 0, 1), PixelFormat.Gray8, 2, 1, [0, 255]));
                break;
            case "blackandwhite-alpha":
                Decodes(
                    new(
                        PnmFiles.Pam(2, 1, 2, 1, "BLACKANDWHITE_ALPHA", 1, 0, 0, 1),
                        PixelFormat.GrayAlpha8,
                        2,
                        1,
                        [255, 0, 0, 255]
                    )
                );
                break;
            case "blackandwhite-maxval-255":
                Decodes(new(PnmFiles.Pam(2, 1, 1, 255, "BLACKANDWHITE", 7, 200), PixelFormat.Gray8, 2, 1, [7, 200]));
                break;
            case "depth-5":
                Refused<UnsupportedFormatException>(PnmFiles.Pam(1, 1, 5, 255, "RGB_ALPHA", 1, 2, 3, 4, 5));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    // A PAM header is lines in any order, with comments and blank lines; each of the four numbers is given once.
    [Theory]
    [InlineData("reordered", false)]
    [InlineData("no-width", true)]
    [InlineData("no-endhdr", true)]
    [InlineData("endhdr-cut", true)]
    [InlineData("depth-0", true)]
    [InlineData("maxval-0", true)]
    [InlineData("maxval-65536", true)]
    [InlineData("width-twice", true)]
    [InlineData("unknown-line", true)]
    [InlineData("width-not-a-number", true)]
    public void Pam_headers_are_lines_in_any_order(string name, bool malformed)
    {
        byte[] file = name switch
        {
            "reordered" => PnmFiles.File(
                "P7\n# written by hand\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\n\n  HEIGHT 1\r\nDEPTH 4\nWIDTH 1\n# the end\nENDHDR\n",
                1,
                2,
                3,
                4
            ),
            "no-width" => PnmFiles.File("P7\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nENDHDR\n", 1),
            "no-endhdr" => PnmFiles.Text("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\n"),
            "endhdr-cut" => PnmFiles.Text("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nENDHDR"),
            "depth-0" => PnmFiles.Pam(1, 1, 0, 255, "", 1),
            "maxval-0" => PnmFiles.Pam(1, 1, 1, 0, "", 1),
            "maxval-65536" => PnmFiles.Pam(1, 1, 1, 65536, "", 1, 1),
            "width-twice" => PnmFiles.File("P7\nWIDTH 1\nWIDTH 1\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nENDHDR\n", 1),
            "unknown-line" => PnmFiles.File("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nCOLOUR 1\nENDHDR\n", 1),
            "width-not-a-number" => PnmFiles.File("P7\nWIDTH 1x\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nENDHDR\n", 1),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        if (malformed)
            Refused<MalformedFileException>(file);
        else
            Decodes(new(file, PixelFormat.Rgba8, 1, 1, [1, 2, 3, 4]));
    }

    // List N (d) and register rows 37 and 45: the file stores its bottom row first, the sign of the scale gives the
    // byte order and its size multiplies nothing.
    [Theory]
    [InlineData("little")]
    [InlineData("big")]
    [InlineData("scale-2.5")]
    [InlineData("scale-exponent")]
    [InlineData("gray")]
    [InlineData("gray-big")]
    [InlineData("scale-0")]
    [InlineData("scale-negative-0")]
    [InlineData("scale-nan")]
    [InlineData("scale-inf")]
    [InlineData("scale-negative-inf")]
    [InlineData("scale-word")]
    public void Pfm_rows_come_out_top_down_as_stored(string name)
    {
        float[] stored = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
        double[] delivered = [7, 8, 9, 10, 11, 12, 1, 2, 3, 4, 5, 6];
        float[] grayStored = [0.25f, 0.5f, -3f, 1e10f];
        double[] grayDelivered = [-3f, 1e10f, 0.25f, 0.5f];
        Image? image = name switch
        {
            "little" => new(PnmFiles.Pfm(true, 2, 2, "-1.0", false, stored), RgbFloat, 2, 2, delivered),
            "big" => new(PnmFiles.Pfm(true, 2, 2, "1.0", true, stored), RgbFloat, 2, 2, delivered),
            "scale-2.5" => new(PnmFiles.Pfm(true, 2, 2, "-2.5", false, stored), RgbFloat, 2, 2, delivered),
            "scale-exponent" => new(PnmFiles.Pfm(true, 2, 2, "1e3", true, stored), RgbFloat, 2, 2, delivered),
            "gray" => new(PnmFiles.Pfm(false, 2, 2, "-1.0", false, grayStored), GrayFloat, 2, 2, grayDelivered),
            "gray-big" => new(PnmFiles.Pfm(false, 2, 2, "1", true, grayStored), GrayFloat, 2, 2, grayDelivered),
            _ => null,
        };
        if (image is not null)
        {
            Assert.Equal(32, Decodes(image).BitsPerSample);
            return;
        }

        string scale = name switch
        {
            "scale-0" => "0",
            "scale-negative-0" => "-0.0",
            "scale-nan" => "nan",
            "scale-inf" => "inf",
            "scale-negative-inf" => "-inf",
            "scale-word" => "little",
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        Refused<MalformedFileException>(PnmFiles.Pfm(true, 2, 2, scale, false, stored));
    }

    // Register row 38: a header is read from the first 65,536 bytes, and one that is longer is refused.
    [Theory]
    [InlineData("comments")]
    [InlineData("one-line")]
    [InlineData("comment-after-a-number")]
    [InlineData("comment-ends-the-header")]
    [InlineData("long-comment")]
    [InlineData("zero-width")]
    [InlineData("zero-height")]
    [InlineData("maxval-0")]
    [InlineData("maxval-65536")]
    [InlineData("cut")]
    [InlineData("cut-magic")]
    [InlineData("cut-after-maxval")]
    [InlineData("cut-in-comment")]
    [InlineData("size-not-a-number")]
    [InlineData("negative-width")]
    [InlineData("number-runs-into-text")]
    [InlineData("magic-p8")]
    [InlineData("magic-without-whitespace")]
    [InlineData("pf-cut")]
    [InlineData("empty")]
    [InlineData("sniff")]
    public void Headers_take_comments_and_any_whitespace(string name)
    {
        byte[] pixels = [1, 2, 3, 4, 5, 6];
        double[] samples = [1, 2, 3, 4, 5, 6];
        switch (name)
        {
            case "comments":
                Decodes(new(PnmFiles.File("P6\n# a comment\n2\t1\r\n255\n", pixels), PixelFormat.Rgb8, 2, 1, samples));
                return;
            case "one-line":
                Decodes(new(PnmFiles.File("P6 2 1 255 ", pixels), PixelFormat.Rgb8, 2, 1, samples));
                return;
            case "comment-after-a-number":
                Decodes(
                    new(PnmFiles.File("P6 # the size\n2 1 # and the maxval\n255\n", pixels), PixelFormat.Rgb8, 2, 1, samples)
                );
                return;
            // A comment that follows the last number ends the header with its line end.
            case "comment-ends-the-header":
                Decodes(new(PnmFiles.File("P6 2 1 255# no space\n", pixels), PixelFormat.Rgb8, 2, 1, samples));
                return;
            case "sniff":
                foreach (string magic in new[] { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "PF", "Pf" })
                foreach (char space in " \t\n\r\v\f")
                    Assert.True(Codec.Sniff(PnmFiles.Text(magic + space)), $"{magic} then byte {(int)space}");
                Assert.Equal(3, Codec.SniffLength);
                Assert.False(Codec.Sniff("P8 "u8));
                Assert.False(Codec.Sniff("P6X"u8));
                Assert.False(Codec.Sniff("P0 "u8));
                Assert.False(Codec.Sniff("Pg "u8));
                Assert.False(Codec.Sniff("p6 "u8));
                Assert.False(Codec.Sniff("P6"u8));
                Assert.False(Codec.Sniff([]));
                return;
        }

        byte[] file = name switch
        {
            "long-comment" => PnmFiles.File("P6\n#" + new string('c', 70_000) + "\n2 1\n255\n", pixels),
            "zero-width" => PnmFiles.File("P6 0 1 255\n", pixels),
            "zero-height" => PnmFiles.File("P6 2 0 255\n", pixels),
            "maxval-0" => PnmFiles.File("P6 2 1 0\n", pixels),
            "maxval-65536" => PnmFiles.File("P6 1 1 65536\n", pixels),
            "cut" => PnmFiles.Text("P6 2"),
            "cut-magic" => PnmFiles.Text("P5"),
            "cut-after-maxval" => PnmFiles.Text("P6 2 1 255"),
            "cut-in-comment" => PnmFiles.Text("P6 2 1 # the maxval never comes"),
            "size-not-a-number" => PnmFiles.File("P6\ntwo 1\n255\n", pixels),
            "negative-width" => PnmFiles.File("P6\n-2 1\n255\n", pixels),
            "number-runs-into-text" => PnmFiles.File("P6 2 1 255x", pixels),
            "magic-p8" => PnmFiles.File("P8 2 1 255\n", pixels),
            "magic-without-whitespace" => PnmFiles.File("P62 1 255\n", pixels),
            "pf-cut" => PnmFiles.Text("Pf\n1 1\n"),
            "empty" => [],
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        Refused<MalformedFileException>(file);
    }

    // List N (e).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Data_after_the_first_image_is_ignored(bool plain)
    {
        byte[] file = plain
            ? PnmFiles.Text("P3 1 1 255\n1 2 3\nP3 1 1 255\n7 8 9\n")
            : PnmFiles.File("P6 1 1 255\n", [1, 2, 3, .. PnmFiles.File("P6 1 1 255\n", 7, 8, 9)]);

        Decodes(new(file, PixelFormat.Rgb8, 1, 1, [1, 2, 3]));
    }

    // A damaged file, what it decodes to, and its one warning: the code, the offset the message names, and whether
    // the header and the file's length alone establish it, so that Identify reports it too.
    private sealed record Damaged(Image Image, string Code, long At, bool Structural);

    private static Damaged Cut(byte[] file, PixelFormat format, int width, int height, double[] samples, bool structural) =>
        new(new(file, format, width, height, samples), Truncated, file.Length, structural);

    private static Damaged Corrupt(byte[] file, PixelFormat format, int width, double[] samples, long at) =>
        new(new(file, format, width, 1, samples), CorruptSample, at, false);

    // Register rows 39 and 40. A pixel is kept when the file holds every byte or token of it; a token that is no
    // number reads as 0 and a sample above the maxval as the maxval.
    private static Damaged DamagedCase(string name) =>
        name switch
        {
            "raw-p6" => Cut(
                PnmFiles.File("P6 2 2 255\n", 1, 2, 3, 4, 5, 6),
                PixelFormat.Rgb8,
                2,
                2,
                [1, 2, 3, 4, 5, 6, 0, 0, 0, 0, 0, 0],
                true
            ),
            "raw-p6-in-pixel" => Cut(
                PnmFiles.File("P6 2 2 255\n", 1, 2, 3, 4, 5, 6, 7, 8),
                PixelFormat.Rgb8,
                2,
                2,
                [1, 2, 3, 4, 5, 6, 0, 0, 0, 0, 0, 0],
                true
            ),
            "raw-p5-in-sample" => Cut(
                PnmFiles.File("P5 3 1 1023\n", 0x03, 0xFF, 0x02, 0x00, 0x01),
                PixelFormat.Gray16,
                3,
                1,
                [65535, 32800, 0],
                true
            ),
            // The second row holds one of its two bytes: eight white pixels, and two that are missing.
            "raw-p4-in-row" => Cut(
                PnmFiles.File("P4 10 2\n", 0xFF, 0xC0, 0x00),
                PixelFormat.Gray8,
                10,
                2,
                [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0],
                true
            ),
            "raw-p7" => Cut(
                PnmFiles.Pam(2, 1, 4, 255, "RGB_ALPHA", 1, 2, 3, 4, 5, 6),
                PixelFormat.Rgba8,
                2,
                1,
                [1, 2, 3, 4, 0, 0, 0, 0],
                true
            ),
            "raw-no-raster" => Cut(PnmFiles.Text("P5\n2 2\n255\n"), PixelFormat.Gray8, 2, 2, [0, 0, 0, 0], true),
            "plain-p2" => Cut(PnmFiles.Text("P2 2 2 255\n10 20\n"), PixelFormat.Gray8, 2, 2, [10, 20, 0, 0], false),
            "plain-p3-in-pixel" => Cut(PnmFiles.Text("P3 2 1 255\n1 2 3 4\n"), PixelFormat.Rgb8, 2, 1, [1, 2, 3, 0, 0, 0], false),
            "plain-p1" => Cut(PnmFiles.Text("P1\n3 2\n101\n1\n"), PixelFormat.Gray8, 3, 2, [0, 255, 0, 0, 0, 0], false),
            "plain-in-comment" => Cut(PnmFiles.Text("P2 2 1 255\n5 # and then"), PixelFormat.Gray8, 2, 1, [5, 0], false),
            // The one float the file holds is the bottom row.
            "pf" => Cut(PnmFiles.Pfm(false, 1, 2, "-1.0", false, 0.25f), GrayFloat, 1, 2, [0, 0.25], true),
            "pf-in-row" => Cut(PnmFiles.Pfm(true, 1, 2, "1.0", true, 1, 2, 3, 4, 5), RgbFloat, 1, 2, [0, 0, 0, 1, 2, 3], true),
            "pf-in-pixel" => Cut(PnmFiles.Pfm(true, 2, 1, "-1.0", false, 1, 2, 3, 4), RgbFloat, 2, 1, [1, 2, 3, 0, 0, 0], true),
            "corrupt-p2" => Corrupt(PnmFiles.Text("P2 3 1 255\n10 x 300"), PixelFormat.Gray8, 3, [10, 0, 255], 14),
            "corrupt-p2-once" => Corrupt(PnmFiles.Text("P2 3 1 255\nx 12y 999\n"), PixelFormat.Gray8, 3, [0, 0, 255], 11),
            "corrupt-p3-above" => Corrupt(
                PnmFiles.Text("P3 2 1 15\n1 2 3 4 16 6\n"),
                PixelFormat.Rgb8,
                2,
                [17, 34, 51, 68, 255, 102],
                18
            ),
            "corrupt-p2-huge" => Corrupt(
                PnmFiles.Text("P2 2 1 255\n7 99999999999999999999999\n"),
                PixelFormat.Gray8,
                2,
                [7, 255],
                13
            ),
            "corrupt-p5-above" => Corrupt(PnmFiles.File("P5 3 1 100\n", 0, 200, 100), PixelFormat.Gray8, 3, [0, 255, 255], 12),
            "corrupt-p5-wide-above" => Corrupt(
                PnmFiles.File("P5 2 1 1000\n", 0x03, 0xE8, 0xFF, 0xFF),
                PixelFormat.Gray16,
                2,
                [65535, 65535],
                14
            ),
            // A plain bit that is another digit reads as 1, and one that is no digit as 0.
            "corrupt-p1" => Corrupt(PnmFiles.Text("P1\n4 1\n0x91"), PixelFormat.Gray8, 4, [255, 255, 0, 0], 8),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    [Theory]
    [InlineData("raw-p6")]
    [InlineData("raw-p6-in-pixel")]
    [InlineData("raw-p5-in-sample")]
    [InlineData("raw-p4-in-row")]
    [InlineData("raw-p7")]
    [InlineData("raw-no-raster")]
    [InlineData("plain-p2")]
    [InlineData("plain-p3-in-pixel")]
    [InlineData("plain-p1")]
    [InlineData("plain-in-comment")]
    [InlineData("pf")]
    [InlineData("pf-in-row")]
    [InlineData("pf-in-pixel")]
    [InlineData("corrupt-p2")]
    [InlineData("corrupt-p2-once")]
    [InlineData("corrupt-p3-above")]
    [InlineData("corrupt-p2-huge")]
    [InlineData("corrupt-p5-above")]
    [InlineData("corrupt-p5-wide-above")]
    [InlineData("corrupt-p1")]
    public void Cut_and_corrupt_samples_recover(string name)
    {
        Damaged damaged = DamagedCase(name);
        Image image = damaged.Image;

        var (info, sink) = Decode(image.File);
        ImageInfo identified = Identify(image.File);

        Assert.Equal(image.Format, sink.Header!.Format);
        Assert.Equal(image.Samples, Samples(sink));
        Assert.Equal(image.Height, sink.RowsWritten);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(damaged.Code, warning.Code);
        Assert.Contains($"at byte {damaged.At}", warning.Message, StringComparison.Ordinal);
        Assert.Equal(Shape(info), Shape(identified));
        if (damaged.Structural)
            Assert.Equal(warning, Assert.Single(identified.Warnings));
        else
            Assert.Empty(identified.Warnings);
    }

    [Fact]
    public void A_file_may_be_corrupt_and_cut()
    {
        var (info, sink) = Decode(PnmFiles.Text("P2 2 2 255\nx 5 300\n"));

        Assert.Equal([0, 5, 255, 0], Samples(sink));
        Assert.Equal([CorruptSample, Truncated], info.Warnings.Select(w => w.Code));
    }

    [Theory]
    [InlineData("P6 70000 1 255\n", 0, 2_147_483_648, true)]
    [InlineData("P6 1 70000 255\n", 0, 2_147_483_648, true)]
    [InlineData("P6 60000 60000 255\n", 0, 2_147_483_648, true)]
    [InlineData("P6 99999999999 1 255\n", 0, 2_147_483_648, true)]
    [InlineData("P6 100 100 255\n", 30_000, 29_999, false)]
    [InlineData("P3 100 100 255\n", 0, 29_999, false)]
    [InlineData("P7\nWIDTH 100\nHEIGHT 100\nDEPTH 4\nMAXVAL 65535\nENDHDR\n", 0, 79_999, false)]
    [InlineData("PF\n100 100\n-1.0\n", 0, 119_999, false)]
    public void Limits_are_checked_before_allocation(
        string header,
        int rasterBytes,
        long maxDecompressedBytes,
        bool identifyRefuses
    )
    {
        byte[] file = PnmFiles.File(header, new byte[rasterBytes]);
        var limits = DecodeLimits.Default with { MaxDecompressedBytes = maxDecompressedBytes };
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            if (identifyRefuses)
                Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(ByteSource.FromMemory(file), limits, default));
            else
                Assert.Equal(100, Codec.Identify(ByteSource.FromMemory(file), limits, default).Width);
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, sink, default)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 65_536, $"A buffer of {largest} bytes was acquired.");
    }

    // The charge is the bytes delivered: one or two a sample, four a float.
    [Theory]
    [InlineData("P4 100 100\n", 10_000)]
    [InlineData("P5 100 100 255\n", 10_000)]
    [InlineData("P5 100 100 1023\n", 20_000)]
    [InlineData("P3 100 100 255\n", 30_000)]
    [InlineData("P6 100 100 65535\n", 60_000)]
    [InlineData("Pf\n100 100\n1.0\n", 40_000)]
    [InlineData("PF\n100 100\n1.0\n", 120_000)]
    public void Delivered_bytes_are_charged_by_the_pixel_format(string header, long delivered)
    {
        byte[] file = PnmFiles.Text(header);

        Assert.Equal(100, Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered }).Sink.RowsWritten);
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered - 1 })
        );
    }

    [Fact]
    public void Cancellation_is_checked_per_band_and_per_megabyte()
    {
        byte[] raw = PnmFiles.File("P5 1 600 255\n", new byte[600]);
        // The raster is 3,145,728 spaces and one digit; positions count from the first space.
        byte[] plain = [.. PnmFiles.Text("P2 1 1 255\n"), .. Enumerable.Repeat((byte)' ', 3 * 1_048_576), (byte)'7'];
        void DecodeRaw(CancellationToken ct) => Decode(raw, ct: ct);
        void DecodePlain(CancellationToken ct) => Decode(plain, ct: ct);
        void IdentifyRaw(CancellationToken ct) => Codec.Identify(ByteSource.FromMemory(raw), DecodeLimits.Default, ct);

        Assert.Equal([0, 256, 512], Positions(CodecCheckpoints.PnmBand, DecodeRaw));
        Assert.Equal(2, Positions(CodecCheckpoints.PnmBand, DecodeRaw, cancelAtCall: 2).Count);
        Assert.Single(Positions(CodecCheckpoints.PnmHeader, IdentifyRaw));
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => IdentifyRaw(cancelled.Token));
        }
        Assert.Single(Positions(CodecCheckpoints.PnmHeader, DecodeRaw));
        Assert.Empty(Positions(CodecCheckpoints.PnmToken, DecodeRaw));
        Assert.Equal([1_048_576, 2_097_152, 3_145_728], Positions(CodecCheckpoints.PnmToken, DecodePlain));
        Assert.Equal(2, Positions(CodecCheckpoints.PnmToken, DecodePlain, cancelAtCall: 2).Count);
        Assert.Equal([7], Samples(Decode(plain).Sink));
    }

    // Spec section 3: Identify reads the header, which lies in the first 65,536 bytes.
    [Fact]
    public void Identify_reads_only_the_header()
    {
        byte[] file = PnmFiles.File("P6 1000 1000 255\n", new byte[3_000_000]);
        using var source = new RecordingByteSource(ByteSource.FromMemory(file));

        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, default);

        Assert.Equal((1000, 1000), (info.Width, info.Height));
        Assert.Empty(info.Warnings);
        Assert.NotEmpty(source.Reads);
        Assert.All(source.Reads, read => Assert.True(read.Offset + read.Count <= 65_536, $"read at {read.Offset}"));
    }

    // A PFM stores its bottom row first, so each band is one block of the file read backwards.
    [Fact]
    public void A_bottom_up_PFM_decodes_band_by_band()
    {
        const int Width = 2;
        const int Height = 600;
        float[] stored = [.. Enumerable.Range(0, Width * Height).Select(k => (float)k)];
        double[] expected =
        [
            .. Enumerable.Range(0, Width * Height).Select(k => (double)(((Height - 1 - (k / Width)) * Width) + (k % Width))),
        ];

        foreach (bool bigEndian in new[] { false, true })
        {
            var (info, sink) = Decode(PnmFiles.Pfm(false, Width, Height, bigEndian ? "1.0" : "-1.0", bigEndian, stored));

            Assert.Empty(info.Warnings);
            Assert.Equal(256, sink.LargestWrite);
            Assert.Equal(expected, Samples(sink));
        }
    }

    // A thousand colour floats a row leave 87 whole rows in a band of 1 MiB, and 26 rows for the last band.
    [Fact]
    public void A_wide_bottom_up_PFM_decodes_band_by_band()
    {
        const int Height = 200;
        const int Row = 3000;
        float[] stored = [.. Enumerable.Range(0, Row * Height).Select(k => (float)k)];
        double[] expected =
        [
            .. Enumerable.Range(0, Row * Height).Select(k => (double)(((Height - 1 - (k / Row)) * Row) + (k % Row))),
        ];

        var (info, sink) = Decode(PnmFiles.Pfm(true, 1000, Height, "1.0", true, stored));

        Assert.Empty(info.Warnings);
        Assert.Equal(87, sink.LargestWrite);
        Assert.Equal(expected, Samples(sink));
    }

    // A plain raster is one stream of tokens that the bands share, read through a buffer the tokens do not line up
    // with.
    [Fact]
    public void A_plain_file_decodes_band_by_band()
    {
        const int Width = 300;
        const int Height = 300;
        string[] separators = [" ", "\n", "\t", "  ", "\r\n", " # c\n"];
        var text = new System.Text.StringBuilder("P3 300 300 1023\n");
        var expected = new double[Width * Height * 3];
        for (int k = 0; k < expected.Length; k++)
        {
            int sample = (k * 7919) % 1024;
            expected[k] = ((sample * 65535) + 511) / 1023;
            text.Append(sample).Append(separators[k % separators.Length]);
        }

        var (info, sink) = Decode(PnmFiles.Text(text.ToString()));

        Assert.Empty(info.Warnings);
        Assert.Equal(PixelFormat.Rgb16, sink.Header!.Format);
        Assert.Equal(256, sink.LargestWrite);
        Assert.Equal(expected, Samples(sink));
    }

    [Fact]
    public void A_raw_file_decodes_band_by_band()
    {
        const int Height = 600;
        int[] stored = [.. Enumerable.Range(0, Height).Select(y => y * 100)];

        var (info, sink) = Decode(PnmFiles.File("P5 1 600 65535\n", PnmFiles.Wide(stored)));

        Assert.Empty(info.Warnings);
        Assert.Equal(256, sink.LargestWrite);
        Assert.Equal([.. stored.Select(v => (double)v)], Samples(sink));
    }

    // The files hold no raster: what the header alone makes the decode acquire is a band of at most 256 rows and 1 MiB,
    // or of one row where a row is longer.
    [Theory]
    [InlineData("P5 1000 600 255\n", 256, 256_000)]
    [InlineData("P4 40000 100\n", 26, 1_040_000)]
    [InlineData("P3 3000 100 65535\n", 58, 1_044_000)]
    [InlineData("PF\n1000 200\n1.0\n", 87, 1_044_000)]
    [InlineData("P6 400000 3 255\n", 1, 1_200_000)]
    public void A_band_holds_at_most_one_mebibyte(string header, int bandRows, int bandBytes)
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxWidth = 400_000 };
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            var (info, sink) = Decode(PnmFiles.Text(header), limits);

            Assert.Equal(info.Height, sink.RowsWritten);
            Assert.Equal(bandRows, sink.LargestWrite);
            Assert.Equal(bandBytes, largest);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
    }

    // The depth reported is the source's: a bit for a bitmap, the bits its maxval needs, 32 for a float.
    [Theory]
    [InlineData("P4 1 1\n", 1)]
    [InlineData("P1 1 1\n", 1)]
    [InlineData("P5 1 1 1\n", 1)]
    [InlineData("P5 1 1 15\n", 4)]
    [InlineData("P5 1 1 255\n", 8)]
    [InlineData("P5 1 1 1023\n", 10)]
    [InlineData("P6 1 1 65535\n", 16)]
    [InlineData("Pf\n1 1\n-1.0\n", 32)]
    public void Bits_per_sample_follow_the_source(string header, int bits) =>
        Assert.Equal(bits, Identify(PnmFiles.Text(header)).BitsPerSample);

    [Fact]
    public void The_codec_describes_itself()
    {
        Assert.Equal("pnm", Codec.Format.Id);
        Assert.Equal([".pnm", ".pbm", ".pgm", ".ppm", ".pam", ".pfm"], Codec.Format.Extensions);
        Assert.Equal(
            [
                "image/x-portable-anymap",
                "image/x-portable-bitmap",
                "image/x-portable-graymap",
                "image/x-portable-pixmap",
                "image/x-portable-arbitrarymap",
                "image/x-portable-floatmap",
            ],
            Codec.Format.MimeTypes
        );
        Assert.True(Codec.Capabilities.HasFlag(CodecCapabilities.Decode));
        Assert.False(Codec.Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode));
        Assert.Equal(MetadataSupport.None, Codec.MetadataSupport);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(Array.Empty<byte>()),
                new DecodeRequest { Frame = 1 },
                new MemoryPixelSink(),
                default
            )
        );
    }
}
