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
        var info = codec.ReadInfo(source, DecodeLimits.Default, token);
        var collected = new FrameCollector();
        codec.DecodeFrames(source, new DecodeRequest(), collected, token);
        Assert.Equal(frames, collected.Frames.Count);
        // D4: alpha is delivered straight or premultiplied as the file's alpha channel is; alpha_premultiplied is the
        // only row of both corpora whose alpha is premultiplied (the generator checks the commit rows' jxlinfo).
        bool alpha = row.GetProperty("metadata")
            .GetProperty("extra_channel_type")
            .EnumerateArray()
            .Any(type => type.GetString() == "Alpha");
        bool premultiplied = row.GetProperty("features")
            .EnumerateArray()
            .Any(feature => feature.GetString() == "alpha-premultiplied");
        var alphaMode =
            !alpha ? AlphaMode.None
            : premultiplied ? AlphaMode.Premultiplied
            : AlphaMode.Straight;
        foreach (var frame in collected.Frames.Where(frame => frame.Header!.Format.ColorModel != ColorModel.Cmyk))
            Assert.Equal(alphaMode, frame.Header!.Format.AlphaMode);
        byte[] delivered = Assert.IsType<byte[]>(collected.Frames[0].Header!.IccProfile);
        if (JxlProfileComparison.WrittenByLibjxl0112(icc.Data!))
        {
            // D6: PQ and HLG curves come from Math.Pow, Log and Exp, whose last bit differs between runtimes' libm, so
            // their entries may differ by one unit; every other byte, and every other profile, is libjxl's exactly.
            if (info.ColorEncoding.TransferFunction is JpegXlTransferFunction.Pq or JpegXlTransferFunction.Hlg)
            {
                string? difference = JxlProfileComparison.Compare(delivered, icc.Data!);
                Assert.True(difference is null, $"{id}: {difference}");
            }
            else
                Assert.Equal(icc.Data, delivered);
        }
        else
        {
            // Owner choice 1: a reference an older libjxl synthesised is compared tag by tag.
            string? difference = JxlProfileComparison.CompareTagByTag(delivered, icc.Data!);
            Assert.True(difference is null, $"{id}: {difference}");
        }

        // The preview, which the suite compares against its own limit.
        var previewSink = new FloatSink();
        bool hasPreview = codec.DecodePreview(source, previewSink, DecodeLimits.Default, token);
        Assert.Equal(row.TryGetProperty("preview", out var previewLimit), hasPreview);
        if (hasPreview)
        {
            var previewReference = NpyReader.Read(corpus.PathOf(row, "reference_preview.npy"));
            Compare(previewSink, null, info, previewReference, 0, previewLimit);
        }

        for (int frame = 0; frame < frames; frame++)
        {
            var sink = collected.Frames[frame];
            // The planes of DecodeExtraChannels, for the first frame always (its delivered alpha or black must equal
            // its plane) and for a later one when the reference holds a channel the rows do not.
            bool fourth = Fourth(sink.Header!.Format);
            bool needed = frame == 0 || info.ExtraChannels.Count > (fourth ? 1 : 0);
            var extra = needed ? codec.DecodeExtraChannels(source, new DecodeRequest { Frame = frame }, token) : null;
            try
            {
                Compare(sink, extra, info, reference, frame, limits[frame]);
            }
            finally
            {
                foreach (var channel in extra ?? [])
                    channel.Dispose();
            }
        }
    }

    private static bool Fourth(PixelFormat format) => format.AlphaMode != AlphaMode.None || format.ColorModel == ColorModel.Cmyk;

    // The reference holds the colour channels, then every extra channel in the file's order. The delivered rows hold
    // the colour channels and, as their last channel, alpha or (for CMYK) black, which must equal that channel's plane
    // from DecodeExtraChannels; the other extra channels are compared through their planes. Without the planes (a
    // later frame whose only extra channel is the delivered one) the reference's extra channel is compared with the
    // rows. The suite's references leave spot colours unrendered (djxl --norender_spotcolors) and the codec renders
    // them (D4), so they are rendered into the reference's colour as SpotColorStage does first.
    private static void Compare(
        FloatSink sink,
        IReadOnlyList<JpegXlExtraChannel>? extra,
        JpegXlInfo info,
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
        bool fourth = Fourth(header.Format);
        int colors = fourth ? stored - 1 : stored;
        Assert.Equal(channels, colors + info.ExtraChannels.Count);
        var planes = extra
            ?.Select(channel => MemoryMarshal.Cast<byte, float>(channel.Pixels.GetPlane(0).Span).ToArray())
            .ToArray();
        if (fourth && planes is not null)
        {
            var kind = header.Format.ColorModel == ColorModel.Cmyk ? JpegXlExtraChannelType.Black : JpegXlExtraChannelType.Alpha;
            int ec = extra!.ToList().FindIndex(channel => channel.Info.Type == kind);
            for (int i = 0; i < planes[ec].Length; i++)
                Assert.Equal(planes[ec][i], sink.Samples[(i * stored) + colors]);
        }

        bool swapped = header.Orientation >= 5;
        Assert.Equal(swapped ? header.Size.Height : header.Size.Width, width);
        Assert.Equal(swapped ? header.Size.Width : header.Size.Height, height);

        int frameBase = frame * height * width * channels;
        var spots = info
            .ExtraChannels.Select((channel, ec) => (channel, ec))
            .Where(pair => pair.channel.Type == JpegXlExtraChannelType.SpotColor)
            .ToArray();
        double peak = 0;
        var squares = new double[channels];
        var expected = new float[channels];
        for (int dy = 0; dy < height; dy++)
        {
            for (int dx = 0; dx < width; dx++)
            {
                var (x, y) = Stored(header.Orientation, dx, dy, header.Size.Width, header.Size.Height);
                int at = (y * header.Size.Width) + x;
                int pixel = frameBase + (((dy * width) + dx) * channels);
                for (int c = 0; c < channels; c++)
                    expected[c] = reference.Samples[pixel + c];
                foreach (var (channel, ec) in spots)
                {
                    float mix = channel.SpotColor[3] * expected[colors + ec];
                    for (int c = 0; c < colors; c++)
                        expected[c] = (mix * channel.SpotColor[c]) + ((1.0f - mix) * expected[c]);
                }

                for (int c = 0; c < channels; c++)
                {
                    double decoded =
                        c < colors ? sink.Samples[(at * stored) + c]
                        : planes is not null ? planes[c - colors][at]
                        : sink.Samples[(at * stored) + colors];
                    double difference = decoded - expected[c];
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

    // A FloatSink per frame.
    private sealed class FrameCollector : IFrameSink
    {
        public List<FloatSink> Frames { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Assert.Equal(Frames.Count, index);
            Frames.Add(new FloatSink());
            return Frames[^1];
        }
    }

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
