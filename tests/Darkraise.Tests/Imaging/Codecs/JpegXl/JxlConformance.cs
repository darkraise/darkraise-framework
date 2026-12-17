using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D16's runner: a corpus row decoded into Float32, turned to its displayed orientation and compared with djxl's
// reference frame by frame, the peak and the largest per-channel RMSE within the row's limits. Each area's theory
// lists its rows through Rows(area).
internal static class JxlConformance
{
    public static TheoryData<string, string> Rows(string area)
    {
        var rows = new TheoryData<string, string>();
        foreach (var (corpus, row) in JxlCorpus.InArea(area))
            rows.Add(corpus.Name, JxlCorpus.Id(row));
        return rows;
    }

    public static void Check(string corpusName, string id)
    {
        var corpus = JxlCorpus.Load(corpusName);
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == id);
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);
        var icc = corpus.Read(row, "reference.icc");
        var reference = NpyReader.Read(corpus.PathOf(row, "reference_image.npy"));
        var limits = row.GetProperty("frames").EnumerateArray().ToArray();
        int frames = reference.Shape[0];
        Assert.Equal(limits.Length, frames);

        var codec = new JpegXlCodec();
        var token = TestContext.Current.CancellationToken;
        using IByteSource source = ByteSource.FromMemory(file.Data);
        var sink = new FloatSink();
        codec.Decode(source, new DecodeRequest(), sink, token);
        byte[] delivered = Assert.IsType<byte[]>(sink.Header!.IccProfile);
        if (JxlProfileComparison.WrittenByLibjxl0112(icc.Data!))
            Assert.Equal(icc.Data, delivered);
        else
        {
            // Owner choice 1: a reference an older libjxl synthesised is compared tag by tag.
            string? difference = JxlProfileComparison.CompareTagByTag(delivered, icc.Data!);
            Assert.True(difference is null, $"{id}: {difference}");
        }

        var extra = codec.DecodeExtraChannels(source, new DecodeRequest(), token);
        try
        {
            Compare(sink, extra, reference, 0, limits[0]);
        }
        finally
        {
            foreach (var channel in extra)
                channel.Dispose();
        }
    }

    // The reference holds the colour channels, then every extra channel in the file's order. The delivered rows hold
    // the colour channels and, as their last channel, alpha or (for CMYK) black, which must equal that channel's plane
    // from DecodeExtraChannels; the other extra channels are compared through their planes.
    private static void Compare(
        FloatSink sink,
        IReadOnlyList<JpegXlExtraChannel> extra,
        NpyArray reference,
        int frame,
        JsonElement limit
    )
    {
        int height = reference.Shape[1];
        int width = reference.Shape[2];
        int channels = reference.Shape[3];
        var header = sink.Header!;
        int stored = header.Format.ChannelCount;
        bool fourth = header.Format.AlphaMode != AlphaMode.None || header.Format.ColorModel == ColorModel.Cmyk;
        int colors = fourth ? stored - 1 : stored;
        Assert.Equal(channels, colors + extra.Count);
        var planes = extra
            .Select(channel => MemoryMarshal.Cast<byte, float>(channel.Pixels.GetPlane(0).Span).ToArray())
            .ToArray();
        if (fourth)
        {
            var kind = header.Format.ColorModel == ColorModel.Cmyk ? JpegXlExtraChannelType.Black : JpegXlExtraChannelType.Alpha;
            int ec = extra.ToList().FindIndex(channel => channel.Info.Type == kind);
            for (int i = 0; i < planes[ec].Length; i++)
                Assert.Equal(planes[ec][i], sink.Samples[(i * stored) + colors]);
        }

        bool swapped = header.Orientation >= 5;
        Assert.Equal(swapped ? header.Size.Height : header.Size.Width, width);
        Assert.Equal(swapped ? header.Size.Width : header.Size.Height, height);

        double peak = 0;
        var squares = new double[channels];
        int frameBase = frame * height * width * channels;
        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                var (x, y) = Stored(header.Orientation, dx, dy, header.Size.Width, header.Size.Height);
                int at = (y * header.Size.Width) + x;
                for (int c = 0; c < channels; c++)
                {
                    double decoded = c < colors ? sink.Samples[(at * stored) + c] : planes[c - colors][at];
                    double difference = decoded - reference.Samples[frameBase + (((dy * width) + dx) * channels) + c];
                    peak = Math.Max(peak, Math.Abs(difference));
                    squares[c] += difference * difference;
                }
            }
        }

        double rms = squares.Max(sum => Math.Sqrt(sum / (width * height)));
        Assert.True(
            peak <= limit.GetProperty("peak_error").GetDouble() && rms <= limit.GetProperty("rms_error").GetDouble(),
            $"frame {frame}: peak {peak}, rms {rms}, limits {limit}"
        );
    }

    // The stored pixel shown at (dx, dy) under an EXIF orientation.
    private static (int X, int Y) Stored(int orientation, int dx, int dy, int width, int height) =>
        orientation switch
        {
            2 => (width - 1 - dx, dy),
            3 => (width - 1 - dx, height - 1 - dy),
            4 => (dx, height - 1 - dy),
            5 => (dy, dx),
            6 => (dy, height - 1 - dx),
            7 => (width - 1 - dy, height - 1 - dx),
            8 => (width - 1 - dy, dx),
            _ => (dx, dy),
        };

    // Chooses the Float32 form of the image's colour model and keeps every row.
    private sealed class FloatSink : IFormatChoosingSink
    {
        public ImageHeader? Header { get; private set; }

        public float[] Samples { get; private set; } = [];

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            available.Single(format => format.SampleType == SampleType.Float32);

        public void Begin(ImageHeader header)
        {
            Header = header;
            Samples = new float[header.Extent.Width * header.Extent.Height * header.Format.ChannelCount];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int rowFloats = Header!.Extent.Width * Header.Format.ChannelCount;
            for (int r = 0; r < rowCount; r++)
                MemoryMarshal
                    .Cast<byte, float>(rows.Slice(r * stride, rowFloats * 4))
                    .CopyTo(Samples.AsSpan((y + r) * rowFloats, rowFloats));
        }
    }
}
