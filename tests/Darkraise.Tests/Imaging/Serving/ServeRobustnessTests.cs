using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Serving;

// AllocationHook and the pool events are process-wide.
[Collection(ServingMemoryGroup.Name)]
public sealed class ServeRobustnessTests
{
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();
    private static readonly Lazy<byte[]> Photo = new(() => Jpeg(1600, 1200));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum ServeStep
    {
        Decode,
        Resize,
        Encode,
    }

    [Theory]
    [InlineData(ServeStep.Decode, "jpeg")]
    [InlineData(ServeStep.Decode, "webp")]
    [InlineData(ServeStep.Decode, "png")]
    [InlineData(ServeStep.Resize, "jpeg")]
    [InlineData(ServeStep.Resize, "webp")]
    [InlineData(ServeStep.Resize, "png")]
    [InlineData(ServeStep.Encode, "jpeg")]
    [InlineData(ServeStep.Encode, "webp")]
    [InlineData(ServeStep.Encode, "png")]
    [InlineData(ServeStep.Encode, "avif")]
    [InlineData(ServeStep.Encode, "heic")]
    public void Cancel_within_one_row(ServeStep step, string format)
    {
        // The photo is encoded on first use: under the encoder's row hook its rows would count as the serve's.
        byte[] photo = Photo.Value;
        using var cts = new CancellationTokenSource();
        var buffers = new List<PixelBuffer>();
        int seen = 0;
        int afterCancel = 0;
        // Cancels at the step's row and counts the rows the step reaches after that.
        void Row(int rows, int at)
        {
            if (cts.IsCancellationRequested)
            {
                afterCancel++;
                return;
            }
            seen += rows;
            if (seen >= at)
                cts.Cancel();
        }

        var decoding = new RowHookJpeg(rows => Row(rows, 100));
        CodecRegistry codecs = step == ServeStep.Decode ? decoding.Registry() : Codecs;
        Action<int, int, int>? resized = step == ServeStep.Resize ? (output, _, rows) => Row(output == 0 ? rows : 0, 50) : null;
        using IDisposable seams = ServingTestSeams.Observe(buffers.Add, resized);
        // AVIF counts superblocks: the hook is told each one before its token check, so cancelling when superblock 4 is
        // announced stops the encoder after superblock 3, before superblock 5 begins. HEIC counts coding tree units, and
        // its hook follows the token check: a unit that cancels is coded to its end, and the next is never announced.
        int encodeAt = format is "avif" or "heic" ? 5 : 30;
        using IDisposable encoderHook = step == ServeStep.Encode ? EncoderRows(format, () => Row(1, encodeAt)) : Nothing.Instance;
        using IByteSource source = ByteSource.FromMemory(photo);
        var destinations = new[] { new MemoryStream(), new MemoryStream() };
        var request = new ServeRequest { Outputs = [Output(format, 1024, destinations[0]), Output("qoi", 128, destinations[1])] };

        Assert.ThrowsAny<OperationCanceledException>(() => ImageServer.Serve(source, request, codecs, cts.Token));

        Assert.True(cts.IsCancellationRequested, "The serve ended before the step reached its row.");
        Assert.InRange(afterCancel, 0, format is "avif" or "heic" ? 0 : 1);
        Assert.NotEmpty(buffers);
        foreach (PixelBuffer buffer in buffers)
            Assert.Throws<ObjectDisposedException>(() => buffer.GetStride(0));
        Assert.All(destinations, destination => Assert.Equal(0, destination.Length));
    }

    [Fact]
    public void A_cancellation_during_the_write_step_completes_every_destination()
    {
        using var cts = new CancellationTokenSource();
        var first = new CancelOnWrite(cts);
        var second = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(Photo.Value);
        var request = new ServeRequest { Outputs = [Output("qoi", 1024, first), Output("qoi", 1024, second)] };

        ServeResult result = ImageServer.Serve(source, request, Codecs, cts.Token);

        Assert.True(cts.IsCancellationRequested);
        Assert.True(first.Writes > 1, "the first output fits one chunk, so the copy never saw the cancellation");
        Assert.Equal(result.Outputs[0].BytesWritten, first.Length);
        Assert.Equal(result.Outputs[1].BytesWritten, second.Length);
        Assert.Equal(first.ToArray(), second.ToArray());
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Cancel_within_100ms()
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(4096, 3072));
        string[] formats = ["jpeg", "webp", "png", "gif", "avif"];
        var destinations = formats.Select(_ => new MemoryStream()).ToArray();
        // The budget is not what this test is about: five 2048-pixel outputs need more than the default.
        var request = new ServeRequest
        {
            Outputs =
            [
                .. formats.Select(
                    (format, i) =>
                        Output(format, 2048, destinations[i]) with
                        {
                            Encoder = format == "avif" ? new AvifEncoderOptions { Speed = 6 } : null,
                        }
                ),
            ],
            MemoryBudget = 3L << 29,
        };
        using var cts = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        TimeSpan requested = TimeSpan.Zero;
        using CancellationTokenRegistration registration = cts.Token.Register(() => requested = clock.Elapsed);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        Assert.ThrowsAny<OperationCanceledException>(() => ImageServer.Serve(source, request, Codecs, cts.Token));

        TimeSpan latency = clock.Elapsed - requested;
        Assert.True(requested > TimeSpan.Zero, "The serve ended before the cancellation was requested.");
        Assert.True(
            latency <= TimeSpan.FromMilliseconds(100),
            $"The serve threw {latency.TotalMilliseconds:F0} ms after the request."
        );
        Assert.All(destinations, destination => Assert.Equal(0, destination.Length));
    }

    // The case above cancels during the decode; this one cancels inside an AVIF encode at speed 6, the slowest per
    // superblock.
    [Fact]
    [Trait("Category", "Timing")]
    public void Cancel_within_100ms_during_an_avif_encode()
    {
        using IByteSource source = ByteSource.FromMemory(Photo.Value);
        var destination = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs = [Output("avif", 1024, destination) with { Encoder = new AvifEncoderOptions { Speed = 6 } }],
        };
        using var cts = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        TimeSpan requested = TimeSpan.Zero;
        int superblocks = 0;
        Av1FrameEncoder.SuperblockHook = _ =>
        {
            if (++superblocks == 20)
            {
                requested = clock.Elapsed;
                cts.Cancel();
            }
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => ImageServer.Serve(source, request, Codecs, cts.Token));
        }
        finally
        {
            Av1FrameEncoder.SuperblockHook = null;
        }

        TimeSpan latency = clock.Elapsed - requested;
        Assert.True(requested > TimeSpan.Zero, "The encode ended before superblock 20.");
        Assert.True(
            latency <= TimeSpan.FromMilliseconds(100),
            $"The serve threw {latency.TotalMilliseconds:F0} ms after the request."
        );
        Assert.Equal(0, destination.Length);
    }

    [Theory]
    [InlineData("jpeg-truncated")]
    [InlineData("png-bad-crc")]
    [InlineData("webp-bad-chunk-size")]
    public void Malformed_sources_throw_file_format_exceptions(string name)
    {
        byte[] file = Malformed(name);
        using IByteSource source = ByteSource.FromMemory(file);
        var destinations = new[] { new MemoryStream(), new MemoryStream() };
        var request = new ServeRequest { Outputs = [Output("webp", 64, destinations[0]), Output("png", 32, destinations[1])] };

        Exception error = Record.Exception(() => ImageServer.Serve(source, request, Codecs, Ct))!;

        Assert.NotNull(error);
        Assert.IsAssignableFrom<FileFormatException>(error);
        Assert.IsNotType<CodecFaultException>(error);
        Assert.All(destinations, destination => Assert.Equal(0, destination.Length));
    }

    [Fact]
    public void Own_sink_faults_are_not_wrapped()
    {
        using IDisposable seams = ServingTestSeams.Observe(
            rows: (_, y, _) =>
            {
                if (y >= 10)
                    throw new InvalidOperationException("x");
            }
        );
        using IByteSource source = ByteSource.FromMemory(Photo.Value);
        var destination = new MemoryStream();
        var request = new ServeRequest { Outputs = [Output("webp", 256, destination)] };

        var error = Assert.Throws<InvalidOperationException>(() => ImageServer.Serve(source, request, Codecs, Ct));

        Assert.Equal("x", error.Message);
        Assert.Equal(0, destination.Length);
    }

    [Theory]
    [InlineData("psd", typeof(CodecUnavailableException))]
    [InlineData("random", typeof(UnsupportedFormatException))]
    public void Unsupported_sources(string kind, Type expected)
    {
        byte[] file = kind switch
        {
            "psd" => [.. "8BPS"u8, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            _ => RandomBytes(64),
        };
        using IByteSource source = ByteSource.FromMemory(file);
        var request = new ServeRequest { Outputs = [Output("webp", 64, new MemoryStream())] };

        Exception error = Record.Exception(() => ImageServer.Serve(source, request, Codecs, Ct))!;

        Assert.IsType(expected, error);
    }

    [Theory]
    [InlineData("bmp")]
    [InlineData("png")]
    [InlineData("gif")]
    [InlineData("webp")]
    public void Bombs_refused_by_header(string format)
    {
        byte[] file = Bomb(format, 60000, 40000);
        if (format == "bmp")
            Assert.Equal(54, file.Length);
        using IByteSource source = ByteSource.FromMemory(file);
        var request = new ServeRequest { Outputs = [Output("webp", 256, new MemoryStream())] };
        long largest = 0;
        Action<long>? previous = AllocationHook.Requested;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        var clock = Stopwatch.StartNew();
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, Codecs, Ct));
        }
        finally
        {
            AllocationHook.Requested = previous;
        }

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"The refusal took {clock.Elapsed.TotalMilliseconds:F0} ms.");
        Assert.InRange(largest, 0, 1_048_576);
    }

    [Trait("Category", "ServingMemory")]
    [Fact]
    public void Large_jpeg_has_no_huge_allocation()
    {
        const long Huge = 48_000_000;
        // A photo-like source: the source's bytes count against the budget, and a noisy 8000x6000 file would take the
        // share the decoder's whole-image check needs.
        byte[] file = Jpeg(8000, 6000, smooth: true);
        using IByteSource source = ByteSource.FromMemory(file);
        // A WebP output's encoder takes about 74 bytes per target pixel (ServingEncoderTable): a WebP output at 1024
        // already leaves the JPEG decoder's whole-image check, 144,000,000 bytes here, less than it needs, so only the
        // smallest output is WebP.
        (string Format, int Box)[] outputs = [("webp", 256), ("jpeg", 1024), ("jpeg", 2048)];
        var destinations = outputs.Select(_ => new MemoryStream(capacity: 4 << 20)).ToArray();
        var request = new ServeRequest
        {
            Outputs = [.. outputs.Select((output, i) => Output(output.Format, output.Box, destinations[i]))],
        };
        GC.Collect();
        GC.WaitForPendingFinalizers();

        long largestRequest = 0;
        ServeResult result;
        long largestRental;
        long largestTick;
        using (var ticks = new AllocationTicks())
        {
            using (var meter = new LiveBytesMeter(request.MemoryBudget))
            {
                Action<long>? previous = AllocationHook.Requested;
                AllocationHook.Requested = bytes =>
                {
                    largestRequest = Math.Max(largestRequest, bytes);
                    previous?.Invoke(bytes);
                };
                try
                {
                    result = ImageServer.Serve(source, request, Codecs, Ct);
                }
                finally
                {
                    AllocationHook.Requested = previous;
                }
                largestRental = meter.LargestRental;
            }
            largestTick = ticks.Flush();
        }

        Assert.Equal(3, result.Outputs.Count);
        Assert.Equal(new SizeI(2048, 1536), result.Outputs[2].Size);
        Assert.True(largestRequest < Huge, $"An AllocationHook request was {largestRequest} bytes.");
        Assert.True(largestRental < Huge, $"A pool rental was {largestRental} bytes.");
        Assert.True(largestTick < Huge, $"An allocation tick reported {largestTick} bytes.");
    }

    private static ServeOutput Output(string format, int box, Stream destination) =>
        new()
        {
            Destination = destination,
            FormatId = format,
            Size = new SizeI(box, box),
            Metadata = MetadataScope.None,
        };

    private static Restore EncoderRows(string format, Action row)
    {
        switch (format)
        {
            case "jpeg":
                JpegEncoder.RowHook = _ => row();
                return new Restore(() => JpegEncoder.RowHook = null);
            case "png":
                PngImageWriter.RowHook = _ => row();
                return new Restore(() => PngImageWriter.RowHook = null);
            case "webp":
                WebPCheckpoints.Hook = (checkpoint, _) =>
                {
                    if (checkpoint == WebPCheckpoint.EncodeRows)
                        row();
                };
                return new Restore(() => WebPCheckpoints.Hook = null);
            case "avif":
                Av1FrameEncoder.SuperblockHook = _ => row();
                return new Restore(() => Av1FrameEncoder.SuperblockHook = null);
            case "heic":
                HeicCheckpoints.Hook = (checkpoint, _) =>
                {
                    if (checkpoint == HeicCheckpoint.EncodeCtu)
                        row();
                };
                return new Restore(() => HeicCheckpoints.Hook = null);
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    private static byte[] Jpeg(int width, int height, bool smooth = false)
    {
        using var image = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < row.Length; x++)
                row[x] = smooth ? (byte)(((x / 3) + y) >> 5) : (byte)((x * 7) + (y * 3) + ((x * y) >> 9));
        }
        return Encode("jpeg", image, new JpegEncoderOptions());
    }

    private static byte[] Encode(string format, PixelBuffer image, EncoderOptions options)
    {
        using var output = new MemoryStream();
        Codecs.Encode(format, [new EncodeFrame(image)], output, options, Ct);
        return output.ToArray();
    }

    private static byte[] Malformed(string name)
    {
        using var image = PixelBuffer.Allocate(64, 48, PixelFormat.Rgba8);
        for (int y = 0; y < 48; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < row.Length; x++)
                row[x] = (byte)((x * 5) ^ (y * 11));
        }
        switch (name)
        {
            case "jpeg-truncated":
            {
                using PixelBuffer rgb = PixelBuffer.Allocate(64, 48, PixelFormat.Rgb8);
                byte[] jpeg = Encode("jpeg", rgb, new JpegEncoderOptions());
                // Cut inside the frame header: the start of frame marker is there, its components are not.
                int sof = IndexOfMarker(jpeg, 0xC0);
                return jpeg[..(sof + 8)];
            }
            case "png-bad-crc":
            {
                byte[] png = Encode("png", image, new PngEncoderOptions());
                png[29] ^= 0xFF; // IHDR's CRC
                return png;
            }
            default:
            {
                byte[] webp = Encode("webp", image, new WebPEncoderOptions { Lossless = false });
                // The first chunk's size, past the end of the file.
                BinaryPrimitives.WriteUInt32LittleEndian(webp.AsSpan(16), (uint)(webp.Length * 4));
                return webp;
            }
        }
    }

    private static int IndexOfMarker(byte[] jpeg, byte marker)
    {
        for (int i = 0; i + 1 < jpeg.Length; i++)
            if (jpeg[i] == 0xFF && jpeg[i + 1] == marker)
                return i;
        throw new InvalidOperationException($"No marker FF{marker:X2}.");
    }

    private static byte[] Bomb(string format, int width, int height)
    {
        switch (format)
        {
            case "bmp":
            {
                var bmp = new byte[54];
                "BM"u8.CopyTo(bmp);
                BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), 54);
                BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), 54);
                BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
                BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
                BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
                BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26), 1);
                BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28), 24);
                return bmp;
            }
            case "png":
            {
                var ihdr = new byte[13];
                BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
                BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
                ihdr[8] = 8;
                ihdr[9] = 2;
                // A few bytes of image data: the reader refuses a file without any before it looks at the size.
                byte[] idat = [0x78, 0x9C, 0x63, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01];
                return
                [
                    137,
                    80,
                    78,
                    71,
                    13,
                    10,
                    26,
                    10,
                    .. PngChunk("IHDR", ihdr),
                    .. PngChunk("IDAT", idat),
                    .. PngChunk("IEND", []),
                ];
            }
            case "gif":
            {
                var gif = new List<byte>("GIF89a"u8.ToArray());
                gif.AddRange(Le16(width));
                gif.AddRange(Le16(height));
                gif.AddRange([0, 0, 0]);
                gif.Add(0x2C);
                gif.AddRange([0, 0, 0, 0]);
                gif.AddRange(Le16(width));
                gif.AddRange(Le16(height));
                gif.AddRange([0, 2, 2, 0x4C, 0x01, 0, 0x3B]);
                return [.. gif];
            }
            default:
            {
                var vp8x = new byte[10];
                Le24(vp8x.AsSpan(4), width - 1);
                Le24(vp8x.AsSpan(7), height - 1);
                byte[] chunk = [.. "VP8X"u8, 10, 0, 0, 0, .. vp8x];
                var riff = new byte[12 + chunk.Length];
                "RIFF"u8.CopyTo(riff);
                BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4), (uint)(4 + chunk.Length));
                "WEBP"u8.CopyTo(riff.AsSpan(8));
                chunk.CopyTo(riff.AsSpan(12));
                return riff;
            }
        }
    }

    private static byte[] PngChunk(string type, byte[] data)
    {
        byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
        var chunk = new byte[4 + 4 + data.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        name.CopyTo(chunk.AsSpan(4));
        data.CopyTo(chunk.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc32.Compute(name, data));
        return chunk;
    }

    private static byte[] Le16(int value) => [(byte)value, (byte)(value >> 8)];

    private static void Le24(Span<byte> span, int value)
    {
        span[0] = (byte)value;
        span[1] = (byte)(value >> 8);
        span[2] = (byte)(value >> 16);
    }

    private static byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        new Random(20261211).NextBytes(bytes);
        bytes[0] = 0x00; // no signature begins with a zero byte followed by a one
        bytes[1] = 0x01;
        return bytes;
    }

    // Cancels the serve's token on its first write, after the write step has begun.
    private sealed class CancelOnWrite(CancellationTokenSource cts) : MemoryStream
    {
        public int Writes { get; private set; }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writes++;
            cts.Cancel();
            base.Write(buffer, offset, count);
        }
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();

        public void Dispose() { }
    }

    // JPEG decoding through a sink that reports each run of rows before passing it on.
    private sealed class RowHookJpeg(Action<int> rows) : IImageCodec
    {
        private readonly JpegCodec _inner = new();

        public ImageFormatInfo Format => _inner.Format;
        public CodecCapabilities Capabilities => _inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;
        public MetadataSupport MetadataSupport => _inner.MetadataSupport;
        public int SniffLength => _inner.SniffLength;

        public CodecRegistry Registry() => CodecRegistry.CreateDefault().ToBuilder().Add(this, CodecPriority.Default + 1).Build();

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => _inner.Decode(source, request, new Hooked(rows, sink), cancellationToken);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => _inner.Encode(frames, output, options, cancellationToken);

        private sealed class Hooked(Action<int> rows, IPixelSink inner) : IPixelSink
        {
            public void Begin(ImageHeader header) => inner.Begin(header);

            public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> data, int stride)
            {
                rows(rowCount);
                inner.WriteRows(plane, y, rowCount, data, stride);
            }
        }
    }

    // The largest object the runtime's allocation-tick events report. They reach the listener late, through the
    // EventPipe dispatcher, so Flush allocates a marker of a known size and waits for its tick.
    private sealed class AllocationTicks : EventListener
    {
        private const int MarkerBytes = 6_000_000;
        private readonly object _gate = new();
        private long _largest;
        private bool _markerSeen;
        private bool _flushing;

        public long Flush()
        {
            lock (_gate)
                _flushing = true;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(30))
            {
                byte[] marker = new byte[MarkerBytes];
                GC.KeepAlive(marker);
                Thread.Sleep(50);
                lock (_gate)
                {
                    if (_markerSeen)
                        return _largest;
                }
            }
            throw new TimeoutException("The allocation-tick event of the marker never arrived.");
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(eventSource, EventLevel.Verbose, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (
                eventData.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true
                || eventData.Payload is null
            )
                return;
            int at = eventData.PayloadNames?.IndexOf("ObjectSize") ?? -1;
            if (at < 0)
                at = eventData.PayloadNames?.IndexOf("AllocationAmount64") ?? -1;
            if (at < 0)
                return;
            long size = Convert.ToInt64(eventData.Payload[at], System.Globalization.CultureInfo.InvariantCulture);
            lock (_gate)
            {
                if (_flushing && size >= MarkerBytes && size < MarkerBytes + 1024)
                    _markerSeen = true;
                else
                    _largest = Math.Max(_largest, size);
            }
        }
    }
}
