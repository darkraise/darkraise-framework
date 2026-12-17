using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing.Memory;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

[Collection(ServingMemoryGroup.Name)]
[Trait("Category", "ServingMemory")]
public sealed class EncoderTableTests
{
    private const long MinimumTick = 4096;

    // The in-process meter does not resolve working bytes below about 1 MiB.
    private const long ResolutionBytes = 1 << 20;
    private const int StillSide = 512;

    // A row of at most 8 working bytes per pixel is within twice the resolution at 512x512: it is measured at 2048.
    private const int SmallRowSide = 2048;
    private const int IconSide = 256;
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
        MeasuredPlatform.SkipUnlessLinuxX64();
        Assert.SkipWhen(
            MeasuredPlatform.IsDebugBuild,
            "Encoder working bytes are measured in Release: run tools/test.sh --project core -c Release EncoderTableTests"
        );
        EncoderRow row = ServingEncoderTable.MeasuredRows.Single(r => r.Name == name);
        EncoderCost cost = ServingEncoderTable.For(row.FormatId, row.Options);
        IImageCodec codec = Codecs.Find(row.FormatId, CodecCapabilities.Encode)!;
        int side = StillSideFor(row.FormatId, cost);

        List<(string Case, double Working, double Encoded)> measures = MeasureAll(codec, row, side);
        // The meter's poller can fall behind a busy host and miss a peak, never invent one, so a row that looks more
        // than twice its measure is measured again and each case keeps its highest reading (a measure has varied
        // between 35 and 64 bytes per pixel from run to run).
        for (int retry = 0; retry < MaximumRemeasures && !Tight(cost, measures, side); retry++)
        {
            List<(string Case, double Working, double Encoded)> again = MeasureAll(codec, row, side);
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
        // Working bytes under the in-process meter's resolution at this side cannot show a row overstated.
        Assert.True(Tight(cost, measures, side), $"{name} ({cost}) is more than twice its largest measure: {report}");
    }

    private static int StillSideFor(string formatId, EncoderCost cost) =>
        formatId is "ico" or "cur" ? IconSide
        : cost.WorkingBytesPerPixel * StillSide * StillSide <= 2 * ResolutionBytes ? SmallRowSide
        : StillSide;

    private static List<(string Case, double Working, double Encoded)> MeasureAll(IImageCodec codec, EncoderRow row, int side)
    {
        PixelFormat rgb = PreferredOr(codec, row, PixelFormat.Rgb8);
        PixelFormat rgba = PreferredOr(codec, row, PixelFormat.Rgba8);
        var measures = new List<(string Case, double Working, double Encoded)>
        {
            Still(codec, row, "photograph", rgb, side, Photograph),
            Still(codec, row, "noise", rgba, side, Noise),
        };
        // Serving keeps the source's sample type through the colour step, so a 16-bit or float source reaches the
        // encoder in its widest format.
        PixelFormat widest = WidestAccepted(codec, row);
        if (widest.BytesPerPixel(0) > rgba.BytesPerPixel(0))
            measures.Add(Still(codec, row, $"noise {widest}", widest, side, Noise));
        if (codec is IPushEncodingCodec)
            measures.Add(Animation(codec, row));
        return measures;
    }

    // The preferred format when the row's options accept it, else the other 8-bit RGB form.
    private static PixelFormat PreferredOr(IImageCodec codec, EncoderRow row, PixelFormat preferred) =>
        new[] { preferred, PixelFormat.Rgb8, PixelFormat.Rgba8 }.First(f => codec.EncodeFormats.Contains(f) && Accepts(row, f));

    // The encode format with the most bytes per pixel that the row's options accept (plain PNM refuses PAM and PFM).
    private static PixelFormat WidestAccepted(IImageCodec codec, EncoderRow row) =>
        codec.EncodeFormats.Where(f => f.PlaneCount == 1).OrderByDescending(f => f.BytesPerPixel(0)).First(f => Accepts(row, f));

    private static bool Accepts(EncoderRow row, PixelFormat format)
    {
        using PixelBuffer probe = PixelBuffer.Allocate(8, 8, format);
        try
        {
            Codecs.Encode(
                row.FormatId,
                [new EncodeFrame(probe)],
                Stream.Null,
                row.Options,
                TestContext.Current.CancellationToken
            );
            return true;
        }
        catch (CodecFaultException fault) when (fault.InnerException is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool Tight(EncoderCost cost, List<(string Case, double Working, double Encoded)> measures, int side)
    {
        double working = measures.Max(m => m.Working);
        double encoded = measures.Max(m => m.Encoded);
        return (cost.WorkingBytesPerPixel * side * side <= ResolutionBytes || cost.WorkingBytesPerPixel <= 2 * working)
            && cost.EncodedBytesPerPixel <= 2 * encoded;
    }

    // One frame of side x side pixels, encoded as Serving encodes a still.
    private static (string, double, double) Still(
        IImageCodec codec,
        EncoderRow row,
        string label,
        PixelFormat format,
        int side,
        Action<PixelBuffer, int> fill
    )
    {
        using PixelBuffer image = PixelBuffer.Allocate(side, side, format);
        fill(image, 1);
        (long working, long encoded) = Measure(output =>
        {
            Codecs.Encode(row.FormatId, [new EncodeFrame(image)], output, row.Options, TestContext.Current.CancellationToken);
            return 0;
        });
        double pixels = (double)side * side;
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
        long retained = encode(output);
        // An unknown pool fails the measure: its rentals would be left out of the row. The encoders rent only on the
        // calling thread; the test host's own timers rent from pools of their own on other threads.
        int? unknown = meter.UnknownPoolOn(Environment.CurrentManagedThreadId);
        Assert.True(unknown is null, $"an encode rented from pool {unknown}, which the meter does not know");
        return (meter.Peak - before - retained, output.Length);
    }

    // Random samples; float samples are random values in [0, 1], since random bits would be NaN or infinite.
    private static void Noise(PixelBuffer image, int seed)
    {
        var random = new Random(seed);
        SampleType sample = image.Format.SampleType;
        for (int y = 0; y < image.Height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            if (sample == SampleType.Float32)
            {
                foreach (ref float value in MemoryMarshal.Cast<byte, float>(row))
                    value = random.NextSingle();
            }
            else if (sample == SampleType.Float16)
            {
                foreach (ref Half value in MemoryMarshal.Cast<byte, Half>(row))
                    value = (Half)random.NextSingle();
            }
            else
            {
                random.NextBytes(row);
            }
        }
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
