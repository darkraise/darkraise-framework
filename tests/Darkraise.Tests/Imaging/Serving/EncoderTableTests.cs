using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing.Memory;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

[Collection(ServingMemoryGroup.Name)]
public sealed class EncoderTableTests
{
    private const long MinimumTick = 4096;
    private const double ResolutionBytesPerPixel = 4;
    private const int StillSide = 512;
    private const int FrameSide = 256;
    private const int FrameCount = 10;
    private const int MaximumRemeasures = 2;
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    public static TheoryData<string> Rows() => [.. ServingEncoderTable.MeasuredRows.Select(row => row.Name)];

    [Theory]
    [MemberData(nameof(Rows))]
    public void Rows_cover_their_measurements(string name)
    {
        // The table holds Release measures: the Debug JIT allocates more per encode and takes minutes per row.
        Assert.SkipWhen(
            IsDebugBuild,
            "Encoder working bytes are measured in Release: run tools/test.sh --project core -c Release EncoderTableTests"
        );
        EncoderRow row = ServingEncoderTable.MeasuredRows.Single(r => r.Name == name);
        EncoderCost cost = ServingEncoderTable.For(row.FormatId, row.Options);
        IImageCodec codec = Codecs.Find(row.FormatId, CodecCapabilities.Encode)!;

        List<(string Case, double Working, double Encoded)> measures = MeasureAll(codec, row);
        // The meter's poller can fall behind a busy host and miss a peak, never invent one, so a row that looks more
        // than twice its measure is measured again and each case keeps its highest reading (a measure has varied
        // between 35 and 64 bytes per pixel from run to run).
        for (int retry = 0; retry < MaximumRemeasures && !Tight(cost, measures); retry++)
        {
            List<(string Case, double Working, double Encoded)> again = MeasureAll(codec, row);
            measures =
            [
                .. measures.Zip(again, (a, b) => (a.Case, Math.Max(a.Working, b.Working), Math.Max(a.Encoded, b.Encoded))),
            ];
        }

        string report = string.Join("; ", measures.Select(m => $"{m.Case}: working {m.Working:F3}, encoded {m.Encoded:F3}"));
        double working = measures.Max(m => m.Working);
        double encoded = measures.Max(m => m.Encoded);
        Assert.True(
            cost.WorkingBytesPerPixel >= working && cost.EncodedBytesPerPixel >= encoded,
            $"{name} ({cost}) is below a measure: {report}"
        );
        // Working bytes of 4 per pixel or less, about 1 MiB here, are under the in-process meter's resolution.
        Assert.True(Tight(cost, measures), $"{name} ({cost}) is more than twice its largest measure: {report}");
    }

    private static bool IsDebugBuild =>
        typeof(ImageServer).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    private static List<(string Case, double Working, double Encoded)> MeasureAll(IImageCodec codec, EncoderRow row)
    {
        var measures = new List<(string Case, double Working, double Encoded)>
        {
            Still(codec, row, "photograph", Photograph),
            Still(codec, row, "noise", Noise),
        };
        if (codec is IPushEncodingCodec)
            measures.Add(Animation(codec, row));
        return measures;
    }

    private static bool Tight(EncoderCost cost, List<(string Case, double Working, double Encoded)> measures)
    {
        double working = measures.Max(m => m.Working);
        double encoded = measures.Max(m => m.Encoded);
        return (cost.WorkingBytesPerPixel <= ResolutionBytesPerPixel || cost.WorkingBytesPerPixel <= 2 * working)
            && cost.EncodedBytesPerPixel <= 2 * encoded;
    }

    // One frame, RGBA for noise and RGB for the opaque photograph where the codec takes it, encoded as Serving encodes a still.
    private static (string, double, double) Still(IImageCodec codec, EncoderRow row, string label, Action<PixelBuffer, int> fill)
    {
        PixelFormat preferred = label == "noise" ? PixelFormat.Rgba8 : PixelFormat.Rgb8;
        PixelFormat format = codec.EncodeFormats.Contains(preferred)
            ? preferred
            : codec.EncodeFormats.Single(f => f == PixelFormat.Rgb8 || f == PixelFormat.Rgba8);
        using PixelBuffer image = PixelBuffer.Allocate(StillSide, StillSide, format);
        fill(image, 1);
        (long working, long encoded) = Measure(output =>
        {
            Codecs.Encode(row.FormatId, [new EncodeFrame(image)], output, row.Options, TestContext.Current.CancellationToken);
            return 0;
        });
        double pixels = (double)StillSide * StillSide;
        return (label, working / pixels, encoded / pixels);
    }

    // Ten noise frames through the codec's push session from one reused buffer, as Serving's animated output pushes
    // them. The encoded bytes a session retains are charged to the output's cap, so they are not working bytes.
    private static (string, double, double) Animation(IImageCodec codec, EncoderRow row)
    {
        using PixelBuffer frame = PixelBuffer.Allocate(FrameSide, FrameSide, PixelFormat.Rgba8);
        (long working, long encoded) = Measure(output =>
        {
            long retained = 0;
            using IPushEncodeSession session = ((IPushEncodingCodec)codec).BeginPush(
                output,
                row.Options,
                TestContext.Current.CancellationToken
            );
            for (int i = 0; i < FrameCount; i++)
            {
                Noise(frame, i + 2);
                retained = Math.Max(retained, session.Add(new EncodeFrame(frame, TimeSpan.FromMilliseconds(100))));
            }
            session.Finish();
            return retained;
        });
        double pixels = (double)FrameSide * FrameSide;
        return ("animation", working / pixels, encoded / (pixels * FrameCount));
    }

    // Runs the encode twice into streams that keep nothing; encode returns the encoded bytes it retained in memory. The
    // first run builds the tables an encoder makes once per process, which are no encode's working bytes, and counts
    // the bytes the encode allocates. The second is measured with a sample at least once per 1/256 of that count, so a
    // streaming encoder's small row buffers are seen without a full collection every few kilobytes of a large encode.
    // Working bytes are the peak of the live-bytes measure less what was live and rented before, less the retained
    // encoded bytes, which Serving charges to the output's cap.
    private static (long Working, long Encoded) Measure(Func<Stream, long> encode)
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        encode(new CountingStream());
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var output = new CountingStream();
        using var meter = new LiveBytesMeter(Math.Max(MinimumTick, allocated / 256) * 32);
        meter.Reset();
        long before = meter.Current();
        // A pool of an unknown element type is not counted. It is another component's: the engine rents only from
        // the shared pools the meter learns.
        long retained = encode(output);
        return (meter.Peak - before - retained, output.Length);
    }

    private static void Noise(PixelBuffer image, int seed)
    {
        var random = new Random(seed);
        for (int y = 0; y < image.Height; y++)
            random.NextBytes(image.GetRow(0, y));
    }

    // Photo-like content: smooth shading with soft edges, a few hard edges and light sensor-like grain, opaque.
    private static void Photograph(PixelBuffer image, int seed)
    {
        var random = new Random(seed);
        int channels = image.Format.BytesPerPixel(0);
        for (int y = 0; y < image.Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < image.Width; x++)
            {
                double shade = 0.5 + (0.3 * Math.Sin(x / 41.0) * Math.Cos(y / 57.0));
                bool window = x is > 300 and < 420 && y is > 80 and < 260;
                double r = window ? 0.85 : shade;
                double g = window ? 0.8 : (0.4 + (0.35 * Math.Sin((x + y) / 73.0)));
                double b = window ? 0.7 : (0.3 + (0.25 * Math.Cos(y / 29.0)) + (x > y ? 0.1 : 0));
                Span<byte> pixel = row.Slice(x * channels, channels);
                pixel[0] = Channel(r, random);
                pixel[1] = Channel(g, random);
                pixel[2] = Channel(b, random);
                if (channels == 4)
                    pixel[3] = 255;
            }
        }
    }

    private static byte Channel(double value, Random random) =>
        (byte)Math.Clamp((int)Math.Round((value * 255) + random.Next(-6, 7)), 0, 255);

    // Counts what an encoder writes and keeps none of it, so the output's bytes are not read as working bytes.
    private sealed class CountingStream : Stream
    {
        private long _length;
        private long _position;

        public override bool CanRead => false;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _position += buffer.Length;
            _length = Math.Max(_length, _position);
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => _length + offset,
            };

        public override void SetLength(long value) => _length = value;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }
    }
}
