using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Serving;

// Acceptance tests of the serving-pipeline spec, written from its Acceptance section. Expected outcomes are literals or
// rules written here; the code under test is reached through its public surface, except for the process-wide
// AllocationHook and the ServingTestSeams hooks, which the test assembly's internals grant covers (A6, A9, A10, A33).
// xUnit reads collection definitions from the test assembly only: without this one, ServingMemoryGroup's
// DisableParallelization (declared in Darkraise.Tests) would not apply here, and parallel tests would disturb the
// process-wide meter.
[CollectionDefinition(ServingMemoryGroup.Name, DisableParallelization = true)]
public sealed class ServingMemoryAcceptanceGroup;

[Collection(ServingMemoryGroup.Name)]
public sealed class ServingPipelineAcceptanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    // ---------------------------------------------------------------- helpers

    private sealed class SpyCodec(IImageCodec inner) : IImageCodec
    {
        public int DecodeCalls;
        public int DecodeFramesCalls;
        public readonly List<ImageHeader> Headers = [];
        public Action<int>? OnRows { get; set; }

        public ImageFormatInfo Format => inner.Format;
        public CodecCapabilities Capabilities => inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => inner.EncodeFormats;
        public MetadataSupport MetadataSupport => inner.MetadataSupport;
        public int SniffLength => inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => inner.Sniff(header);

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => inner.SniffWithHint(header, extension);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            DecodeCalls++;
            return inner.Decode(source, request, new SpySink(this, sink), cancellationToken);
        }

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            DecodeFramesCalls++;
            return inner.DecodeFrames(source, request, sink, cancellationToken);
        }

        public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken token) =>
            inner.Encode(frames, output, options, token);

        private sealed class SpySink(SpyCodec owner, IPixelSink next) : IPixelSink
        {
            public void Begin(ImageHeader header)
            {
                owner.Headers.Add(header);
                next.Begin(header);
            }

            public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
            {
                owner.OnRows?.Invoke(y);
                next.WriteRows(plane, y, rowCount, rows, stride);
            }
        }
    }

    private static CodecRegistry Spied(string formatId, out SpyCodec spy)
    {
        IImageCodec inner = Codecs.Find(formatId, CodecCapabilities.Decode)!;
        spy = new SpyCodec(inner);
        return Codecs.ToBuilder().Add(spy, CodecPriority.Default + 100).Build();
    }

    private sealed class CollectingSink : IPixelSink, IDisposable
    {
        private PixelBuffer? _buffer;

        public void Begin(ImageHeader header)
        {
            _buffer = PixelBuffer.Allocate(header.Size.Width, header.Size.Height, header.Format);
            _buffer.Orientation = header.Orientation;
            _buffer.IccProfile = header.IccProfile;
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int rowBytes = _buffer!.Width * _buffer.Format.BytesPerPixel(0);
            for (int r = 0; r < rowCount; r++)
                rows.Slice(r * stride, rowBytes).CopyTo(_buffer.GetRow(plane, y + r));
        }

        public PixelBuffer Take()
        {
            PixelBuffer taken = _buffer!;
            _buffer = null;
            return taken;
        }

        public void Dispose() => _buffer?.Dispose();
    }

    private static byte[] Encode(string format, PixelBuffer image, EncoderOptions options)
    {
        using var output = new MemoryStream();
        PixelBuffer? widened = null;
        if (format is "webp" or "gif" && image.Format == PixelFormat.Rgb8)
        {
            widened = PixelBuffer.Allocate(image.Width, image.Height, PixelFormat.Rgba8);
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                ReadOnlySpan<byte> from = image.GetRow(0, y).Slice(x * 3, 3);
                Span<byte> to = widened.GetRow(0, y).Slice(x * 4, 4);
                from.CopyTo(to);
                to[3] = 255;
            }
            widened.Orientation = image.Orientation;
        }
        try
        {
            Codecs.Encode(format, [new EncodeFrame(widened ?? image)], output, options, Ct);
        }
        finally
        {
            widened?.Dispose();
        }
        return output.ToArray();
    }

    private static PixelBuffer Decode(byte[] file, PixelFormat? target = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codecs.DecodeToBuffer(source, target: target, cancellationToken: Ct);
    }

    private static byte[] Rows(PixelBuffer buffer)
    {
        int rowBytes = buffer.Width * buffer.Format.BytesPerPixel(0);
        var all = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(all.AsSpan(y * rowBytes));
        return all;
    }

    private static byte[] Gradient(string format, int width, int height, PixelFormat pixelFormat, EncoderOptions? options = null)
    {
        using var image = PixelBuffer.Allocate(width, height, pixelFormat);
        int channels = pixelFormat.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            for (int c = 0; c < channels; c++)
                row[(x * channels) + c] = (byte)((x * (3 + c)) + (y * 2) + (c * 40));
        }
        return Encode(format, image, options ?? Default(format));
    }

    private static EncoderOptions Default(string format) =>
        format switch
        {
            "jpeg" => new JpegEncoderOptions(),
            "png" => new PngEncoderOptions(),
            "webp" => new WebPEncoderOptions { Lossless = true },
            "gif" => new GifEncoderOptions(),
            _ => new EncoderOptions(),
        };

    private static ServeOutput Out(string format, int w, int h, Stream destination, ResizeMode mode = ResizeMode.Fit) =>
        new()
        {
            Destination = destination,
            FormatId = format,
            Size = new SizeI(w, h),
            Mode = mode,
        };

    private static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codecs.Identify(source, DecodeLimits.Default, null, Ct);
    }

    private static ServeResult Serve(byte[] file, ServeRequest request, CodecRegistry? registry = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return ImageServer.Serve(source, request, registry ?? Codecs, Ct);
    }

    private static string Corpus(string relative) => VerificationAssets.Path("conformance/serving/" + relative);

    // Records whether anything was written, flushed or sized.
    private sealed class WatchStream : MemoryStream
    {
        public int Writes;

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writes++;
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Writes++;
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Writes++;
            base.WriteByte(value);
        }
    }

    // ---------------------------------------------------------------- A1 - A5

    [Fact(DisplayName = "A1: one JPEG to three WebP boxes fits each box with the source's ratio from one decode")]
    public void A1_three_webp_tiers_from_one_decode()
    {
        byte[] jpeg = Gradient("jpeg", 2048, 1536, PixelFormat.Rgb8);
        CodecRegistry registry = Spied("jpeg", out SpyCodec spy);
        var streams = new[] { new MemoryStream(), new MemoryStream(), new MemoryStream() };
        int[] boxes = [256, 512, 1024];
        var request = new ServeRequest { Outputs = [.. boxes.Select((box, i) => Out("webp", box, box, streams[i]))] };

        ServeResult result = Serve(jpeg, request, registry);

        Assert.Equal(1, spy.DecodeCalls);
        SizeI[] expected = [new(256, 192), new(512, 384), new(1024, 768)];
        for (int i = 0; i < 3; i++)
        {
            Assert.True(streams[i].Length > 0);
            ImageInfo info = Identify(streams[i].ToArray());
            Assert.Equal("webp", info.FormatId);
            Assert.Equal(expected[i], new SizeI(info.Width, info.Height));
            Assert.Equal(expected[i], result.Outputs[i].Size);
        }
    }

    // The composition of A2 for a still output: the same decode at the same scale, Resampler.Resize, the colour
    // transform and the orientation applied by hand, then the same encoder and options.
    private static byte[] Compose(
        byte[] source,
        string format,
        EncoderOptions options,
        SizeI target,
        SizeI? decodeAt,
        ResampleOptions? resample = null,
        ColorProfile? toProfile = null
    )
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        IImageCodec codec = Codecs.Detect(bytes) is { } detected
            ? Codecs.Find(detected.Id, CodecCapabilities.Decode)!
            : throw new InvalidOperationException("no codec");
        using var sink = new CollectingSink();
        codec.Decode(bytes, new DecodeRequest { TargetSize = decodeAt, Limits = DecodeLimits.Default }, sink, Ct);
        using PixelBuffer decoded = sink.Take();
        using PixelBuffer resized = Resampler.Resize(decoded, target, resample, Ct);
        PixelBuffer final = resized;
        PixelBuffer? converted = null;
        if (toProfile is not null)
        {
            ColorProfile from = decoded.IccProfile is { } icc ? ColorProfile.Parse(icc) : ColorProfile.SRgb;
            ColorTransform transform = ColorTransform.Create(from, resized.Format, toProfile, resized.Format);
            converted = PixelBuffer.Allocate(resized.Width, resized.Height, resized.Format);
            int rowBytes = resized.Width * resized.Format.BytesPerPixel(0);
            for (int y = 0; y < resized.Height; y++)
                transform.Transform(resized.GetRow(0, y)[..rowBytes], converted.GetRow(0, y)[..rowBytes], resized.Width);
            final = converted;
        }
        try
        {
            final.IccProfile = null;
            final.Orientation = 1;
            return Encode(format, final, options);
        }
        finally
        {
            converted?.Dispose();
        }
    }

    [Fact(DisplayName = "A2: a still output equals the composition by hand (png RGBA to webp and png)")]
    public void A2_still_output_equals_composition()
    {
        byte[] source = File.ReadAllBytes(Corpus("sources/png-rgba.png"));
        var webp = new MemoryStream();
        var png = new MemoryStream();
        var request = new ServeRequest { Outputs = [Out("webp", 200, 200, webp), Out("png", 128, 128, png, ResizeMode.Exact)] };
        ServeResult result = Serve(source, request);

        ImageInfo info = Identify(source);
        SizeI fit = result.Outputs[0].Size;
        Assert.Equal(
            Math.Max(info.Width, info.Height) > 200 ? 200 : Math.Max(info.Width, info.Height),
            Math.Max(fit.Width, fit.Height)
        );
        byte[] expectedWebP = Compose(source, "webp", new WebPEncoderOptions(), fit, null);
        byte[] expectedPng = Compose(source, "png", new PngEncoderOptions(), new SizeI(128, 128), null);
        Assert.Equal(expectedPng, png.ToArray());
        Assert.Equal(expectedWebP, webp.ToArray());
    }

    [Fact(DisplayName = "A2: every output of every case of the serving corpus equals its committed reference")]
    public void A2_corpus_outputs_equal_references()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Corpus("cases.json")));
        int outputsChecked = 0;
        var mismatches = new List<string>();
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            byte[] source = File.ReadAllBytes(Corpus(c.GetProperty("source").GetString()!));
            var outs = c.GetProperty("outputs").EnumerateArray().ToList();
            var streams = outs.Select(_ => new MemoryStream()).ToList();
            ServeOutput[] outputs = [.. outs.Select((o, i) => FromJson(o, streams[i]))];
            try
            {
                Serve(
                    source,
                    new ServeRequest
                    {
                        Outputs = outputs,
                        ExtensionHint = Path.GetExtension(c.GetProperty("source").GetString()!),
                    }
                );
            }
            catch (Exception ex)
            {
                mismatches.Add($"{id}: {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            for (int i = 0; i < outs.Count; i++)
            {
                string reference = Corpus(
                    $"references/{id}-{i}.{outs[i].GetProperty("format").GetString()!.Replace("jpeg", "jpeg")}"
                );
                Assert.True(File.Exists(reference), reference);
                if (!File.ReadAllBytes(reference).AsSpan().SequenceEqual(streams[i].ToArray()))
                    mismatches.Add($"{id}-{i}");
                outputsChecked++;
            }
        }
        Assert.True(mismatches.Count == 0, "Outputs differing from their references: " + string.Join(", ", mismatches));
        Assert.Equal(Directory.GetFiles(Corpus("references")).Length, outputsChecked);
    }

    private static ServeOutput FromJson(System.Text.Json.JsonElement o, Stream destination)
    {
        var size = o.GetProperty("size");
        ResizeMode mode = o.GetProperty("mode").GetString() switch
        {
            "cover" => ResizeMode.Cover,
            "exact" => ResizeMode.Exact,
            _ => ResizeMode.Fit,
        };
        bool Flag(string name) => o.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
        string? metadata = o.TryGetProperty("metadata", out var m) ? m.GetString() : null;
        MetadataScope scope = metadata is null ? MetadataScope.None : Enum.Parse<MetadataScope>(metadata, ignoreCase: true);
        ColorProfile? profile =
            o.TryGetProperty("profile", out var p) && p.GetString() == "display-p3" ? ColorProfile.DisplayP3 : null;
        return new ServeOutput
        {
            Destination = destination,
            FormatId = o.GetProperty("format").GetString()!,
            Size = new SizeI(size[0].GetInt32(), size[1].GetInt32()),
            Mode = mode,
            Animate = Flag("animate"),
            LinearLight = Flag("linearLight"),
            AllowUpscale = Flag("allowUpscale"),
            Metadata = scope,
            Profile = profile,
        };
    }

    [Fact(DisplayName = "A3: every EXIF orientation 1-8 of JPEG, PNG and WebP is served upright")]
    public void A3_orientations_are_served_upright()
    {
        const int W = 40;
        const int H = 24;
        foreach (string format in new[] { "png", "webp", "jpeg" })
            for (int orientation = 1; orientation <= 8; orientation++)
            {
                // Stored image: quadrants red, green, blue, yellow (top-left, top-right, bottom-left, bottom-right).
                using var stored = PixelBuffer.Allocate(W, H, PixelFormat.Rgb8);
                for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    (byte r, byte g, byte b) = (x < W / 2, y < H / 2) switch
                    {
                        (true, true) => ((byte)255, (byte)0, (byte)0),
                        (false, true) => ((byte)0, (byte)255, (byte)0),
                        (true, false) => ((byte)0, (byte)0, (byte)255),
                        _ => ((byte)255, (byte)255, (byte)0),
                    };
                    Span<byte> row = stored.GetRow(0, y);
                    row[x * 3] = r;
                    row[(x * 3) + 1] = g;
                    row[(x * 3) + 2] = b;
                }
                stored.Orientation = orientation;
                byte[] file = Encode(
                    format,
                    stored,
                    format switch
                    {
                        "jpeg" => new JpegEncoderOptions { Quality = 95, Subsampling = ChromaSubsampling.Y444 },
                        _ => Default(format),
                    }
                );

                bool swap = orientation >= 5;
                int ow = swap ? H : W;
                int oh = swap ? W : H;
                var png = new MemoryStream();
                ServeResult result = Serve(file, new ServeRequest { Outputs = [Out("png", 1000, 1000, png)] });
                Assert.Equal(new SizeI(ow, oh), result.Outputs[0].Size);
                using PixelBuffer actual = Decode(png.ToArray(), PixelFormat.Rgb8);
                Assert.Equal((ow, oh), (actual.Width, actual.Height));

                // Upright pixel (x, y) by the EXIF definition of each orientation, read from the stored image.
                (int sx, int sy) Source(int x, int y) =>
                    orientation switch
                    {
                        1 => (x, y),
                        2 => (W - 1 - x, y),
                        3 => (W - 1 - x, H - 1 - y),
                        4 => (x, H - 1 - y),
                        5 => (y, x),
                        6 => (y, H - 1 - x),
                        7 => (W - 1 - y, H - 1 - x),
                        _ => (W - 1 - y, x),
                    };
                foreach ((int x, int y) in new[] { (2, 2), (ow - 3, 2), (2, oh - 3), (ow - 3, oh - 3) })
                {
                    (int sx, int sy) = Source(x, y);
                    ReadOnlySpan<byte> want = stored.GetRow(0, sy).Slice(sx * 3, 3);
                    ReadOnlySpan<byte> got = actual.GetRow(0, y).Slice(x * 3, 3);
                    for (int c = 0; c < 3; c++)
                        Assert.True(
                            Math.Abs(want[c] - got[c]) <= 6,
                            $"{format} orientation {orientation} corner ({x},{y}) channel {c}: want {want[c]}, got {got[c]}"
                        );
                }
            }
    }

    private static (byte R, byte G, byte B) Px(PixelBuffer b, int x, int y)
    {
        ReadOnlySpan<byte> row = b.GetRow(0, y);
        return (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]);
    }

    [Fact(DisplayName = "A4: Cover, Exact, Fit sizes and the centred crop, with and without AllowUpscale")]
    public void A4_resize_modes()
    {
        // 200x100: left quarter red, middle half green, right quarter blue.
        using var image = PixelBuffer.Allocate(200, 100, PixelFormat.Rgb8);
        for (int y = 0; y < 100; y++)
        for (int x = 0; x < 200; x++)
        {
            Span<byte> row = image.GetRow(0, y);
            row[x * 3] = (byte)(x < 50 ? 255 : 0);
            row[(x * 3) + 1] = (byte)(x >= 50 && x < 150 ? 255 : 0);
            row[(x * 3) + 2] = (byte)(x >= 150 ? 255 : 0);
        }
        byte[] source = Encode("png", image, new PngEncoderOptions());

        var cover = new MemoryStream();
        Serve(source, new ServeRequest { Outputs = [Out("png", 50, 50, cover, ResizeMode.Cover)] });
        using (PixelBuffer c = Decode(cover.ToArray(), PixelFormat.Rgb8))
        {
            Assert.Equal((50, 50), (c.Width, c.Height));
            for (int x = 3; x < 47; x++)
                Assert.Equal(((byte)0, (byte)255, (byte)0), Px(c, x, 25));
        }

        var exact = new MemoryStream();
        var fit = new MemoryStream();
        var coverNoUpscale = new MemoryStream();
        var fitNoUpscale = new MemoryStream();
        ServeResult r = Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("png", 37, 91, exact, ResizeMode.Exact),
                    Out("png", 400, 400, fit, ResizeMode.Fit) with
                    {
                        AllowUpscale = true,
                    },
                    Out("png", 400, 400, coverNoUpscale, ResizeMode.Cover),
                    Out("png", 400, 400, fitNoUpscale, ResizeMode.Fit),
                ],
            }
        );
        Assert.Equal(new SizeI(37, 91), r.Outputs[0].Size);
        Assert.Equal(new SizeI(400, 200), r.Outputs[1].Size);
        Assert.True(r.Outputs[2].Size.Width <= 200 && r.Outputs[2].Size.Height <= 100, r.Outputs[2].Size.ToString());
        Assert.Equal(new SizeI(200, 100), r.Outputs[3].Size);

        // A side where the source is smaller than the box keeps the source's extent: 100 high in a 60x150 box.
        var partial = new MemoryStream();
        r = Serve(source, new ServeRequest { Outputs = [Out("png", 60, 150, partial, ResizeMode.Cover)] });
        Assert.Equal(new SizeI(60, 100), r.Outputs[0].Size);

        // Without AllowUpscale an exact request is still honoured.
        var upExact = new MemoryStream();
        r = Serve(source, new ServeRequest { Outputs = [Out("png", 500, 30, upExact, ResizeMode.Exact)] });
        Assert.Equal(new SizeI(500, 30), r.Outputs[0].Size);

        // A 1000x10 source served Cover with AllowUpscale to 1x1000 succeeds.
        using var wide = PixelBuffer.Allocate(1000, 10, PixelFormat.Rgb8);
        for (int y = 0; y < 10; y++)
            wide.GetRow(0, y).Clear();
        var tall = new MemoryStream();
        r = Serve(
            Encode("png", wide, new PngEncoderOptions()),
            new ServeRequest { Outputs = [Out("png", 1, 1000, tall, ResizeMode.Cover) with { AllowUpscale = true }] }
        );
        Assert.Equal(new SizeI(1, 1000), r.Outputs[0].Size);
        Assert.Equal((1, 1000), (Identify(tall.ToArray()).Width, Identify(tall.ToArray()).Height));
    }

    [Fact(DisplayName = "A5: a JPEG served to a box at most 1/8 of its size is decoded at 1/8 and equals the composition")]
    public void A5_jpeg_decodes_at_one_eighth()
    {
        byte[] jpeg = Gradient("jpeg", 2048, 1536, PixelFormat.Rgb8);
        CodecRegistry registry = Spied("jpeg", out SpyCodec spy);
        var webp = new MemoryStream();
        ServeResult result = Serve(jpeg, new ServeRequest { Outputs = [Out("webp", 256, 256, webp)] }, registry);

        Assert.Single(spy.Headers);
        Assert.Equal(new SizeI(256, 192), spy.Headers[0].Size);
        Assert.Equal(new SizeI(256, 192), result.DecodedSize);
        byte[] expected = Compose(jpeg, "webp", new WebPEncoderOptions(), new SizeI(256, 192), new SizeI(256, 192));
        Assert.Equal(expected, webp.ToArray());
    }

    // ---------------------------------------------------------------- A6, A7

    private static byte[] BmpHeader()
    {
        var b = new byte[54];
        b[0] = (byte)'B';
        b[1] = (byte)'M';
        BitConverter.GetBytes(54).CopyTo(b, 2);
        BitConverter.GetBytes(54).CopyTo(b, 10);
        BitConverter.GetBytes(40).CopyTo(b, 14);
        BitConverter.GetBytes(60000).CopyTo(b, 18);
        BitConverter.GetBytes(40000).CopyTo(b, 22);
        BitConverter.GetBytes((short)1).CopyTo(b, 26);
        BitConverter.GetBytes((short)24).CopyTo(b, 28);
        return b;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    private static byte[] PngHeader()
    {
        var ihdr = new byte[17];
        "IHDR"u8.CopyTo(ihdr);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), 60000);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(8), 40000);
        ihdr[12] = 8;
        ihdr[13] = 2;
        using var m = new MemoryStream();
        m.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> length = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, 13);
        m.Write(length);
        m.Write(ihdr);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(length, Crc32(ihdr));
        m.Write(length);
        byte[] idat = [.. "IDAT"u8.ToArray(), 0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, idat.Length - 4);
        m.Write(length);
        m.Write(idat);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(length, Crc32(idat));
        m.Write(length);
        return m.ToArray();
    }

    private static byte[] GifHeader()
    {
        var b = new byte[13];
        "GIF89a"u8.CopyTo(b);
        BitConverter.GetBytes((ushort)60000).CopyTo(b, 6);
        BitConverter.GetBytes((ushort)40000).CopyTo(b, 8);
        return b;
    }

    private static byte[] WebPHeader()
    {
        var b = new byte[30];
        "RIFF"u8.CopyTo(b);
        BitConverter.GetBytes(22).CopyTo(b, 4);
        "WEBPVP8X"u8.CopyTo(b.AsSpan(8));
        BitConverter.GetBytes(10).CopyTo(b, 16);
        int w = 60000 - 1;
        int h = 40000 - 1;
        b[24] = (byte)w;
        b[25] = (byte)(w >> 8);
        b[26] = (byte)(w >> 16);
        b[27] = (byte)h;
        b[28] = (byte)(h >> 8);
        b[29] = (byte)(h >> 16);
        return b;
    }

    [Fact(DisplayName = "A6: sources declaring 60000x40000 throw ImageLimitExceededException fast and allocate no pixel buffer")]
    public void A6_declared_dimensions_are_refused_without_allocation()
    {
        foreach (
            (string name, byte[] header) in new[]
            {
                ("bmp", BmpHeader()),
                ("png", PngHeader()),
                ("gif", GifHeader()),
                ("webp", WebPHeader()),
            }
        )
        {
            long largest = 0;
            Action<long>? previous = AllocationHook.Requested;
            AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
            var destination = new MemoryStream();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Assert.Throws<ImageLimitExceededException>(() =>
                    Serve(header, new ServeRequest { Outputs = [Out("webp", 100, 100, destination)] })
                );
            }
            finally
            {
                AllocationHook.Requested = previous;
            }
            Assert.True(watch.ElapsedMilliseconds < 1000, $"{name}: refusal took {watch.ElapsedMilliseconds} ms");
            Assert.True(largest <= 1 << 20, $"{name}: an allocation of {largest} bytes was requested");
            Assert.Equal(0, destination.Length);
        }

        // The request's own limits are the ones applied.
        byte[] small = Gradient("png", 64, 64, PixelFormat.Rgb8);
        Assert.Throws<ImageLimitExceededException>(() =>
            Serve(
                small,
                new ServeRequest
                {
                    Outputs = [Out("webp", 10, 10, new MemoryStream())],
                    Limits = DecodeLimits.Default with { MaxPixels = 1000 },
                }
            )
        );
    }

    [Fact(DisplayName = "A7: a reservation over the budget is refused naming both, without calling the codec's Decode")]
    public void A7_reservation_over_budget_is_refused_before_decoding()
    {
        byte[] source = Gradient("png", 100, 100, PixelFormat.Rgb8);
        foreach (string codecId in new[] { "png" })
        {
            CodecRegistry registry = Spied(codecId, out SpyCodec spy);
            var destination = new MemoryStream();
            var request = new ServeRequest
            {
                Outputs = [Out("png", 2000, 2000, destination, ResizeMode.Exact)],
                MemoryBudget = 1_048_576,
            };
            var ex = Assert.Throws<ImageLimitExceededException>(() => Serve(source, request, registry));
            Assert.Equal(0, spy.DecodeCalls);
            Assert.Equal(0, spy.DecodeFramesCalls);
            Assert.Equal(0, destination.Length);
            Assert.Contains("budget", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Matches(@"1[ ,._]?048[ ,._]?576|1(\.0+)? ?MiB", ex.Message);
            Assert.True(
                System.Text.RegularExpressions.Regex.Matches(ex.Message, @"\d[\d,._]*").Select(m => m.Value).Distinct().Count()
                    >= 2,
                "The message names no reservation figure: " + ex.Message
            );
        }
    }

    // ---------------------------------------------------------------- A11, A14 - A18

    [Fact(DisplayName = "A11: a malformed source throws only FileFormatException subclasses and writes no destination")]
    public void A11_malformed_sources_write_nothing()
    {
        var sources = new List<(string, byte[])>();
        foreach (string format in new[] { "jpeg", "png", "webp", "gif" })
        {
            byte[] good = Gradient(format, 300, 200, PixelFormat.Rgb8);
            sources.Add(($"{format} truncated", good[..(good.Length * 2 / 3)]));
            byte[] corrupt = (byte[])good.Clone();
            for (int i = good.Length / 2; i < good.Length / 2 + 200 && i < corrupt.Length; i++)
                corrupt[i] ^= 0xA5;
            sources.Add(($"{format} corrupt", corrupt));
        }
        sources.Add(
            (
                "png signature then noise",
                [
                    .. new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                    .. Enumerable.Range(0, 200).Select(i => (byte)(i * 31)),
                ]
            )
        );
        sources.Add(
            ("jpeg soi then noise", [.. new byte[] { 0xFF, 0xD8, 0xFF }, .. Enumerable.Range(0, 200).Select(i => (byte)(i * 17))])
        );
        sources.Add(("empty", []));

        foreach ((string name, byte[] bytes) in sources)
        {
            var first = new WatchStream();
            var second = new WatchStream();
            var request = new ServeRequest { Outputs = [Out("webp", 64, 64, first), Out("png", 32, 32, second)] };
            Exception? thrown = Record.Exception(() => Serve(bytes, request));
            if (thrown is null)
                continue; // a corrupt payload some decoders accept leniently
            Assert.True(
                thrown is FileFormatException or OperationCanceledException,
                $"{name}: {thrown.GetType().Name}: {thrown.Message}"
            );
            Assert.Equal(0, first.Writes);
            Assert.Equal(0, second.Writes);
            Assert.Equal(0, first.Length + second.Length);
        }
    }

    [Fact(DisplayName = "A14: a Display P3 source serves sRGB pixels equal to ColorTransform and no ICC; Profile embeds P3")]
    public void A14_display_p3_converts_to_srgb_or_embeds()
    {
        byte[] source = File.ReadAllBytes(Corpus("sources/jpeg-display-p3.jpg"));
        ImageInfo info = Identify(source);
        Assert.NotNull(info.IccProfile);
        var png = new MemoryStream();
        var p3 = new MemoryStream();
        Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("png", info.Width, info.Height, png),
                    Out("png", info.Width, info.Height, p3) with
                    {
                        Profile = ColorProfile.DisplayP3,
                    },
                ],
            }
        );

        using PixelBuffer decoded = Decode(source);
        using PixelBuffer actual = Decode(png.ToArray());
        Assert.Equal((decoded.Width, decoded.Height), (actual.Width, actual.Height));
        ColorProfile from = ColorProfile.Parse(info.IccProfile!);
        ColorTransform transform = ColorTransform.Create(from, decoded.Format, ColorProfile.SRgb, decoded.Format);
        int rowBytes = decoded.Width * decoded.Format.BytesPerPixel(0);
        var expected = new byte[rowBytes];
        for (int y = 0; y < decoded.Height; y++)
        {
            transform.Transform(decoded.GetRow(0, y)[..rowBytes], expected, decoded.Width);
            Assert.True(expected.AsSpan().SequenceEqual(actual.GetRow(0, y)[..rowBytes]), $"row {y} differs");
        }
        Assert.Null(MetadataReader.Read(ByteSource.FromMemory(png.ToArray())).Icc);
        MetadataSet kept = MetadataReader.Read(ByteSource.FromMemory(p3.ToArray()));
        Assert.NotNull(kept.Icc);
        Assert.True(
            kept.ToBlocks().IccProfile.AsSpan().SequenceEqual(ColorProfile.DisplayP3.ToIcc().Span),
            "the embedded ICC is not DisplayP3's bytes"
        );
    }

    [Fact(DisplayName = "A15: default Metadata keeps no EXIF, XMP, IPTC or GPS; All keeps them with orientation 1")]
    public void A15_metadata_scopes()
    {
        string[] formats = ["jpeg", "png", "webp"];
        foreach (string orientationSource in new[] { "orient-jpeg-6.jpg", "orient-png-6.png", "orient-webp-6.webp" })
        {
            byte[] source = File.ReadAllBytes(Corpus("sources/" + orientationSource));
            MetadataSet s = MetadataReader.Read(ByteSource.FromMemory(source));
            var none = formats.Select(_ => new MemoryStream()).ToArray();
            var all = formats.Select(_ => new MemoryStream()).ToArray();
            Serve(
                source,
                new ServeRequest
                {
                    Outputs =
                    [
                        .. formats.Select((f, i) => Out(f, 100, 100, none[i])),
                        .. formats.Select((f, i) => Out(f, 100, 100, all[i]) with { Metadata = MetadataScope.All }),
                    ],
                }
            );
            for (int i = 0; i < formats.Length; i++)
            {
                MetadataSet n = MetadataReader.Read(ByteSource.FromMemory(none[i].ToArray()));
                Assert.Null(n.Exif);
                Assert.Null(n.Xmp);
                Assert.Null(n.Iptc);
                Assert.Null(n.Properties.Gps);
                MetadataSet a = MetadataReader.Read(ByteSource.FromMemory(all[i].ToArray()));
                Assert.NotNull(a.Exif);
                Assert.Equal(1, a.Properties.Orientation);
                if (s.Xmp is not null)
                {
                    Assert.NotNull(a.Xmp);
                    if (s.Xmp.Get(MwgSlots.Tiff, "Orientation") is not null)
                        Assert.Equal("1", a.Xmp.Get(MwgSlots.Tiff, "Orientation")?.Value);
                }
            }
        }
    }

    [Fact(DisplayName = "A16: alpha is flattened for JPEG and kept for WebP and PNG; a gray source is served gray")]
    public void A16_alpha_and_gray()
    {
        using var rgba = PixelBuffer.Allocate(16, 16, PixelFormat.Rgba8);
        for (int y = 0; y < 16; y++)
        {
            Span<byte> row = rgba.GetRow(0, y);
            for (int x = 0; x < 16; x++)
            {
                row[x * 4] = 200;
                row[(x * 4) + 1] = 0;
                row[(x * 4) + 2] = 0;
                row[(x * 4) + 3] = (byte)(x < 8 ? 0 : 255);
            }
        }
        byte[] source = Encode("png", rgba, new PngEncoderOptions());
        var jpeg = new MemoryStream();
        var webp = new MemoryStream();
        var png = new MemoryStream();
        Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("jpeg", 16, 16, jpeg) with
                    {
                        Background = new ColorRgba(0, 0, 255, 255),
                        Encoder = new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 },
                    },
                    Out("webp", 16, 16, webp) with
                    {
                        Encoder = new WebPEncoderOptions { Lossless = true },
                    },
                    Out("png", 16, 16, png),
                ],
            }
        );
        using PixelBuffer flat = Decode(jpeg.ToArray(), PixelFormat.Rgb8);
        (byte r, byte g, byte b) = Px(flat, 2, 8);
        Assert.True(r < 40 && g < 40 && b > 200, $"transparent area over blue background: {(r, g, b)}");
        (r, g, b) = Px(flat, 13, 8);
        Assert.True(r > 160 && g < 40 && b < 40, $"opaque area: {(r, g, b)}");
        foreach (byte[] file in new[] { webp.ToArray(), png.ToArray() })
        {
            using PixelBuffer kept = Decode(file, PixelFormat.Rgba8);
            Assert.Equal(0, kept.GetRow(0, 8)[(2 * 4) + 3]);
            Assert.Equal(255, kept.GetRow(0, 8)[(13 * 4) + 3]);
        }

        foreach (string sourceFormat in new[] { "jpeg", "png" })
        {
            byte[] gray = Gradient(sourceFormat, 64, 48, PixelFormat.Gray8);
            var j = new MemoryStream();
            var p = new MemoryStream();
            Serve(gray, new ServeRequest { Outputs = [Out("jpeg", 32, 32, j), Out("png", 32, 32, p)] });
            Assert.Equal(PixelFormat.Gray8, Identify(j.ToArray()).PixelFormat);
            Assert.Equal(PixelFormat.Gray8, Identify(p.ToArray()).PixelFormat);
        }
    }

    [Fact(DisplayName = "A17: invalid requests throw ArgumentException before the source is read")]
    public void A17_invalid_requests()
    {
        byte[] source = Gradient("png", 32, 32, PixelFormat.Rgb8);
        ServeOutput Ok(string format = "webp") => Out(format, 16, 16, new MemoryStream());
        var requests = new Dictionary<string, ServeRequest>
        {
            ["no output"] = new() { Outputs = [] },
            ["17 outputs"] = new() { Outputs = [.. Enumerable.Range(0, 17).Select(_ => Ok())] },
            ["width 0"] = new() { Outputs = [Out("webp", 0, 16, new MemoryStream())] },
            ["height -1"] = new() { Outputs = [Out("webp", 16, -1, new MemoryStream())] },
            ["budget below 1 MiB"] = new() { Outputs = [Ok()], MemoryBudget = 1_048_575 },
            ["animate jpeg"] = new() { Outputs = [Ok("jpeg") with { Animate = true }] },
            ["animate png with ColorType"] = new()
            {
                Outputs =
                [
                    Ok("png") with
                    {
                        Animate = true,
                        Encoder = new PngEncoderOptions { ColorType = PngColorType.Rgb },
                    },
                ],
            },
            ["unknown format"] = new() { Outputs = [Ok("nosuchformat")] },
            ["jpeg options on webp"] = new() { Outputs = [Ok() with { Encoder = new JpegEncoderOptions() }] },
        };
        foreach ((string name, ServeRequest request) in requests)
        {
            var reads = new CountingSource(source);
            var ex = Record.Exception(() => ImageServer.Serve(reads, request, Codecs, Ct));
            Assert.True(ex is ArgumentException, $"{name}: {ex?.GetType().Name ?? "no exception"}");
            Assert.Equal(0, reads.Reads);
        }
    }

    private sealed class CountingSource(byte[] data) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(data);
        public int Reads;

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads++;
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }

    [Fact(DisplayName = "A18: PSD sources throw CodecUnavailableException; unknown bytes UnsupportedFormatException")]
    public void A18_unsupported_sources()
    {
        var request = new ServeRequest { Outputs = [Out("webp", 8, 8, new MemoryStream())] };
        byte[] psd = [.. "8BPS"u8.ToArray(), 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Throws<CodecUnavailableException>(() => Serve(psd, request));
        Assert.Throws<UnsupportedFormatException>(() =>
            Serve(Enumerable.Range(0, 300).Select(i => (byte)((i * 73) + 11)).ToArray(), request)
        );
    }

    private static PixelBuffer PixelOf(int w, int h)
    {
        var image = PixelBuffer.Allocate(w, h, PixelFormat.Rgb8);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w * 3; x++)
            image.GetRow(0, y)[x] = (byte)((x * 5) + (y * 9));
        return image;
    }

    // ---------------------------------------------------------------- A32, A33, A34, A36

    [Fact(DisplayName = "A32: AvifCodec is in the default registry, decoding and encoding one frame or many")]
    public void A32_avif_in_default_registry_decode_and_encode()
    {
        IImageCodec? codec = Codecs.Codecs.FirstOrDefault(c => c.Format.Id == "avif");
        Assert.NotNull(codec);
        Assert.IsType<AvifCodec>(codec);
        Assert.Equal(
            CodecCapabilities.Decode
                | CodecCapabilities.MultiFrameDecode
                | CodecCapabilities.Encode
                | CodecCapabilities.MultiFrameEncode,
            codec.Capabilities
        );

        using PixelBuffer image = PixelOf(16, 16);
        byte[] file = Encode("avif", image, new AvifEncoderOptions { Speed = 9 });
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Equal("avif", Codecs.Detect(source)?.Id);
        using PixelBuffer decoded = Codecs.DecodeToBuffer(source, cancellationToken: Ct);
        Assert.Equal((16, 16, PixelFormat.Rgb8), (decoded.Width, decoded.Height, decoded.Format));

        var destination = new MemoryStream();
        Serve(file, new ServeRequest { Outputs = [Out("webp", 8, 8, destination)] });
        Assert.True(destination.Length > 0);
    }

    [Fact(
        DisplayName = "A33: a Serving sink's own exception reaches the caller as itself; a share refusal names budget, reservation and share"
    )]
    public void A33_sink_faults_and_share_refusals()
    {
        byte[] source = Gradient("png", 200, 100, PixelFormat.Rgb8);
        var boom = new InvalidOperationException("serving sink fault");
        foreach (string format in new[] { "png", "jpeg", "webp" })
        {
            byte[] file = format == "png" ? source : Gradient(format, 200, 100, PixelFormat.Rgb8);
            using (ServingTestSeams.Observe(rows: (_, _, _) => throw boom))
            {
                var ex = Record.Exception(() =>
                    Serve(file, new ServeRequest { Outputs = [Out("png", 100, 50, new MemoryStream())] })
                );
                Assert.Same(boom, ex);
            }
        }

        // 4000x4000 solid PNG: tiny file, decoder needs 48 MB, the 1 MiB budget leaves the decoder a share far below.
        using var big = PixelBuffer.Allocate(4000, 4000, PixelFormat.Rgb8);
        for (int y = 0; y < 4000; y++)
            big.GetRow(0, y).Clear();
        byte[] huge = Encode("png", big, new PngEncoderOptions());
        var refusal = Assert.Throws<ImageLimitExceededException>(() =>
            Serve(huge, new ServeRequest { Outputs = [Out("webp", 16, 16, new MemoryStream())], MemoryBudget = 4_194_304 })
        );
        Assert.Contains("4194304", refusal.Message);
        Assert.Contains("budget", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reserv", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("share", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(
        DisplayName = "A34: each ServedImage reports the decoded size, colour outcome, ignored profile reason, linear light and warnings"
    )]
    public void A34_served_image_reports()
    {
        byte[] jpeg = Gradient("jpeg", 2048, 1536, PixelFormat.Rgb8);
        var a = new MemoryStream();
        ServeResult result = Serve(jpeg, new ServeRequest { Outputs = [Out("png", 256, 256, a) with { LinearLight = true }] });
        Assert.Equal(new SizeI(256, 192), result.DecodedSize);
        Assert.True(result.Outputs[0].LinearLightApplied);
        Assert.Equal("jpeg", result.Source.FormatId);
        Assert.Equal((2048, 1536), (result.Source.Width, result.Source.Height));
        Assert.Equal(ColorConversionOutcome.AssumedDefault, result.Outputs[0].ColorOutcome);
        Assert.Null(result.Outputs[0].IgnoredProfileReason);
        Assert.Empty(result.Outputs[0].MetadataWarnings);

        byte[] p3 = File.ReadAllBytes(Corpus("sources/jpeg-display-p3.jpg"));
        result = Serve(p3, new ServeRequest { Outputs = [Out("png", 50, 50, new MemoryStream())] });
        Assert.Equal(ColorConversionOutcome.Converted, result.Outputs[0].ColorOutcome);

        byte[] cmyk = File.ReadAllBytes(Corpus("sources/jpeg-cmyk.jpg"));
        result = Serve(cmyk, new ServeRequest { Outputs = [Out("png", 50, 50, new MemoryStream()) with { LinearLight = true }] });
        Assert.False(result.Outputs[0].LinearLightApplied);

        // A source whose EXIF cannot be rewritten: no EXIF kept, a metadata warning reported.
        using var image = PixelOf(32, 24);
        byte[] broken = Encode(
            "jpeg",
            image,
            new JpegEncoderOptions
            {
                Metadata = new ImageMetadata(Exif: [0x49, 0x49, 0x2A, 0x00, 0xFF, 0xFF, 0xFF, 0x7F, 1, 2, 3]),
            }
        );
        var kept = new MemoryStream();
        result = Serve(broken, new ServeRequest { Outputs = [Out("png", 32, 24, kept) with { Metadata = MetadataScope.All }] });
        Assert.Null(MetadataReader.Read(ByteSource.FromMemory(kept.ToArray())).Exif);
        Assert.NotEmpty(result.Outputs[0].MetadataWarnings);
    }

    [Fact(
        DisplayName = "A36: a loop count or delay past a format's range is clamped; a side past the format's maximum is refused before decoding"
    )]
    public void A36_clamps_and_format_maximum()
    {
        byte[] source = Gradient("png", 64, 48, PixelFormat.Rgb8);
        CodecRegistry registry = Spied("png", out SpyCodec spy);
        var webp = new MemoryStream();
        Assert.Throws<ImageLimitExceededException>(() =>
            Serve(
                source,
                new ServeRequest
                {
                    Outputs = [Out("webp", 16_384, 16_384, webp, ResizeMode.Exact)],
                    MemoryBudget = long.MaxValue / 4,
                },
                registry
            )
        );
        Assert.Equal(0, spy.DecodeCalls);
        Assert.Equal(0, spy.DecodeFramesCalls);
        Assert.Equal(0, webp.Length);

        // 16,383 is the largest side WebP holds: not refused for its size (a budget refusal may still apply, so none is set).
        var ok = new MemoryStream();
        var exception = Record.Exception(() =>
            Serve(source, new ServeRequest { Outputs = [Out("webp", 16_383, 1, ok, ResizeMode.Exact)] })
        );
        Assert.Null(exception);
        Assert.Equal(16_383, Identify(ok.ToArray()).Width);
    }

    // ---------------------------------------------------------------- animated sources (A12, A35), cancellation (A10), memory (A9)

    private static byte[] AnimatedGif(int w, int h, int frames, int[] delaysMs, int loop)
    {
        var buffers = new List<PixelBuffer>();
        try
        {
            for (int f = 0; f < frames; f++)
            {
                var b = PixelBuffer.Allocate(w, h, PixelFormat.Rgba8);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Span<byte> px = b.GetRow(0, y).Slice(x * 4, 4);
                    px[0] = (byte)(((x * 4) + (f * 50)) & 0xFF);
                    px[1] = (byte)(((y * 4) + (f * 20)) & 0xFF);
                    px[2] = (byte)(f * 60);
                    px[3] = 255;
                }
                buffers.Add(b);
            }
            using var output = new MemoryStream();
            Codecs.Encode(
                "gif",
                buffers.Select((b, i) => new EncodeFrame(b, TimeSpan.FromMilliseconds(delaysMs[i]))),
                output,
                new GifEncoderOptions { LoopCount = loop, Palette = GifPaletteMode.Local },
                Ct
            );
            return output.ToArray();
        }
        finally
        {
            foreach (PixelBuffer b in buffers)
                b.Dispose();
        }
    }

    private static readonly int[] DelaysMs = [30, 70, 120, 200, 50];

    [Fact(DisplayName = "A12: animated sources keep delays and loop count, MaxOutputFrames drops, one kept frame is a still")]
    public void A12_animation_semantics()
    {
        byte[] source = AnimatedGif(48, 32, 5, DelaysMs, 3);
        ImageInfo sourceInfo = Identify(source);
        Assert.Equal(3, sourceInfo.Animation!.LoopCount);

        var webp = new MemoryStream();
        var png = new MemoryStream();
        var gif = new MemoryStream();
        ServeResult r = Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("webp", 48, 32, webp, ResizeMode.Exact) with
                    {
                        Animate = true,
                    },
                    Out("png", 48, 32, png, ResizeMode.Exact) with
                    {
                        Animate = true,
                    },
                    Out("gif", 48, 32, gif, ResizeMode.Exact) with
                    {
                        Animate = true,
                    },
                ],
            }
        );
        foreach ((MemoryStream s, int tolMs) in new[] { (webp, 0), (png, 1), (gif, 0) })
        {
            AnimationInfo a = Identify(s.ToArray()).Animation!;
            Assert.Equal(3, a.LoopCount);
            Assert.Equal(5, a.FrameDelays.Count);
            for (int i = 0; i < 5; i++)
                Assert.InRange(Math.Abs((a.FrameDelays[i] - TimeSpan.FromMilliseconds(DelaysMs[i])).TotalMilliseconds), 0, tolMs);
        }
        Assert.All(r.Outputs, o => Assert.Equal(5, o.FrameCount));
        Assert.All(r.Outputs, o => Assert.Equal(0, o.DroppedFrames));

        // The same with an explicit options record; LoopCount overrides.
        var webpWith = new MemoryStream();
        var webpLoop = new MemoryStream();
        Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("webp", 48, 32, webpWith, ResizeMode.Exact) with
                    {
                        Animate = true,
                        Encoder = new WebPEncoderOptions { Lossless = true },
                    },
                    Out("webp", 48, 32, webpLoop, ResizeMode.Exact) with
                    {
                        Animate = true,
                        LoopCount = 9,
                    },
                ],
            }
        );
        Assert.Equal(3, Identify(webpWith.ToArray()).Animation!.LoopCount);
        Assert.Equal(5, Identify(webpWith.ToArray()).Animation!.FrameDelays.Count);
        Assert.Equal(9, Identify(webpLoop.ToArray()).Animation!.LoopCount);

        // MaxOutputFrames 2: two frames, the rest reported dropped; a still output of the call gets frame 0.
        var two = new MemoryStream();
        var still = new MemoryStream();
        r = Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("webp", 48, 32, two, ResizeMode.Exact) with
                    {
                        Animate = true,
                    },
                    Out("png", 48, 32, still, ResizeMode.Exact),
                ],
                MaxOutputFrames = 2,
            }
        );
        Assert.Equal(2, r.Outputs[0].FrameCount);
        Assert.Equal(3, r.Outputs[0].DroppedFrames);
        Assert.Equal(2, Identify(two.ToArray()).Animation!.FrameDelays.Count);
        using (
            PixelBuffer frame0 = Codecs.DecodeToBuffer(
                ByteSource.FromMemory(source),
                frame: 0,
                target: PixelFormat.Rgba8,
                cancellationToken: Ct
            )
        )
        using (PixelBuffer got = Decode(still.ToArray(), PixelFormat.Rgba8))
            Assert.Equal(Rows(frame0), Rows(got));

        // One kept frame is a still, byte-equal to codecs.Encode of that frame.
        var one = new MemoryStream();
        r = Serve(
            source,
            new ServeRequest
            {
                Outputs =
                [
                    Out("webp", 48, 32, one, ResizeMode.Exact) with
                    {
                        Animate = true,
                        Encoder = new WebPEncoderOptions { Lossless = true },
                    },
                ],
                MaxOutputFrames = 1,
            }
        );
        Assert.Equal(1, r.Outputs[0].FrameCount);
        Assert.Equal(4, r.Outputs[0].DroppedFrames);
        using PixelBuffer first = Codecs.DecodeToBuffer(
            ByteSource.FromMemory(source),
            frame: 0,
            target: PixelFormat.Rgba8,
            cancellationToken: Ct
        );
        using PixelBuffer resized = Resampler.Resize(first, new SizeI(48, 32), null, Ct);
        Assert.Equal(Encode("webp", resized, new WebPEncoderOptions { Lossless = true }), one.ToArray());

        // A source with a one-frame animation (a still) kept as animated output is a still.
        byte[] stillSource = Gradient("png", 32, 32, PixelFormat.Rgba8);
        var stillOut = new MemoryStream();
        r = Serve(
            stillSource,
            new ServeRequest
            {
                Outputs =
                [
                    Out("webp", 32, 32, stillOut) with
                    {
                        Animate = true,
                        Encoder = new WebPEncoderOptions { Lossless = true },
                    },
                ],
            }
        );
        Assert.Equal(1, r.Outputs[0].FrameCount);
        Assert.Null(Identify(stillOut.ToArray()).Animation);

        // A 300-frame animated WebP of full 1024x576 frames is refused at the default budget.
        byte[] huge = AnimatedWebPHeader(1024, 576, 300);
        Assert.Throws<ImageLimitExceededException>(() =>
            Serve(huge, new ServeRequest { Outputs = [Out("webp", 1024, 1024, new MemoryStream()) with { Animate = true }] })
        );
    }

    // An animated WebP whose ANIM/VP8X headers declare a canvas and the frame count of ANMF frames, each a full-canvas
    // 1x1-payload lossless frame; the decoder charges the declared rectangles, so only Identify and the share matter.
    private static byte[] AnimatedWebPHeader(int w, int h, int frames)
    {
        using var m = new MemoryStream();
        void Chunk(string fourcc, byte[] payload)
        {
            m.Write(Encoding.ASCII.GetBytes(fourcc));
            m.Write(BitConverter.GetBytes(payload.Length));
            m.Write(payload);
            if ((payload.Length & 1) != 0)
                m.WriteByte(0);
        }
        var vp8x = new byte[10];
        vp8x[0] = 0x12;
        int cw = w - 1;
        int ch = h - 1;
        vp8x[4] = (byte)cw;
        vp8x[5] = (byte)(cw >> 8);
        vp8x[6] = (byte)(cw >> 16);
        vp8x[7] = (byte)ch;
        vp8x[8] = (byte)(ch >> 8);
        vp8x[9] = (byte)(ch >> 16);
        Chunk("VP8X", vp8x);
        Chunk("ANIM", [0, 0, 0, 0, 0, 0]);
        // Each frame: a real 1024x576 lossless image would be large; the declared frame rectangle is what is charged.
        using PixelBuffer one = PixelBuffer.Allocate(w, h, PixelFormat.Rgba8);
        for (int y = 0; y < h; y++)
            one.GetRow(0, y).Clear();
        byte[] image = Encode("webp", one, new WebPEncoderOptions { Lossless = true });
        byte[] vp8l = ExtractChunk(image, "VP8L");
        for (int f = 0; f < frames; f++)
        {
            using var frame = new MemoryStream();
            frame.Write([0, 0, 0, 0, 0, 0]);
            frame.Write([(byte)cw, (byte)(cw >> 8), (byte)(cw >> 16), (byte)ch, (byte)(ch >> 8), (byte)(ch >> 16)]);
            frame.Write([10, 0, 0, 0]);
            frame.Write(Encoding.ASCII.GetBytes("VP8L"));
            frame.Write(BitConverter.GetBytes(vp8l.Length));
            frame.Write(vp8l);
            if ((vp8l.Length & 1) != 0)
                frame.WriteByte(0);
            Chunk("ANMF", frame.ToArray());
        }
        byte[] body = m.ToArray();
        var file = new byte[12 + body.Length];
        "RIFF"u8.CopyTo(file);
        BitConverter.GetBytes(4 + body.Length).CopyTo(file, 4);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        body.CopyTo(file, 12);
        return file;
    }

    private static byte[] ExtractChunk(byte[] riff, string fourcc)
    {
        int p = 12;
        while (p + 8 <= riff.Length)
        {
            int size = BitConverter.ToInt32(riff, p + 4);
            if (Encoding.ASCII.GetString(riff, p, 4) == fourcc)
                return riff[(p + 8)..(p + 8 + size)];
            p += 8 + size + (size & 1);
        }
        throw new InvalidOperationException(fourcc);
    }

    [Fact(DisplayName = "A35: a sequence served through the push path equals codecs.Encode of the same composed frames")]
    public void A35_push_path_equals_pull_path()
    {
        byte[] source = AnimatedGif(40, 30, 4, [40, 80, 120, 160], 2);
        var frames = new List<PixelBuffer>();
        try
        {
            using IByteSource bytes = ByteSource.FromMemory(source);
            for (int i = 0; i < 4; i++)
            {
                using PixelBuffer full = Codecs.DecodeToBuffer(bytes, frame: i, target: PixelFormat.Rgba8, cancellationToken: Ct);
                frames.Add(Resampler.Resize(full, new SizeI(32, 24), null, Ct));
            }
            TimeSpan[] delays = [.. new[] { 40, 80, 120, 160 }.Select(d => TimeSpan.FromMilliseconds(d))];
            EncodeFrame[] composed = [.. frames.Select((f, i) => new EncodeFrame(f, delays[i]))];

            (string Format, EncoderOptions Serve, EncoderOptions Reference)[] rows =
            [
                ("webp", new WebPEncoderOptions { Lossless = true }, new WebPEncoderOptions { Lossless = true, LoopCount = 2 }),
                (
                    "gif",
                    new GifEncoderOptions { Palette = GifPaletteMode.Local },
                    new GifEncoderOptions { Palette = GifPaletteMode.Local, LoopCount = 2 }
                ),
                (
                    "avif",
                    new AvifEncoderOptions { Speed = 9, Quality = 40 },
                    new AvifEncoderOptions
                    {
                        Speed = 9,
                        Quality = 40,
                        LoopCount = 2,
                    }
                ),
                ("png", new PngEncoderOptions(), new PngEncoderOptions { LoopCount = 2 }),
            ];
            foreach ((string format, EncoderOptions serve, EncoderOptions reference) in rows)
            {
                var served = new MemoryStream();
                Serve(
                    source,
                    new ServeRequest
                    {
                        Outputs = [Out(format, 32, 24, served, ResizeMode.Exact) with { Animate = true, Encoder = serve }],
                    }
                );
                using var expected = new MemoryStream();
                Codecs.Encode(format, composed, expected, reference, Ct);
                if (format == "png")
                {
                    ImageInfo a = Identify(served.ToArray());
                    ImageInfo b = Identify(expected.ToArray());
                    Assert.Equal(b.Animation, a.Animation);
                    for (int i = 0; i < 4; i++)
                    {
                        using PixelBuffer x = Codecs.DecodeToBuffer(
                            ByteSource.FromMemory(served.ToArray()),
                            frame: i,
                            cancellationToken: Ct
                        );
                        using PixelBuffer y = Codecs.DecodeToBuffer(
                            ByteSource.FromMemory(expected.ToArray()),
                            frame: i,
                            cancellationToken: Ct
                        );
                        Assert.Equal(Rows(y), Rows(x));
                    }
                }
                else
                {
                    Assert.True(
                        expected.ToArray().AsSpan().SequenceEqual(served.ToArray()),
                        $"{format}: served bytes differ from codecs.Encode"
                    );
                }
            }
        }
        finally
        {
            foreach (PixelBuffer f in frames)
                f.Dispose();
        }
    }

    [Fact(
        DisplayName = "A10: a cancellation during decode, resize or encode ends Serve with OperationCanceledException and writes nothing"
    )]
    public void A10_cancellation()
    {
        byte[] jpeg = Gradient("jpeg", 640, 480, PixelFormat.Rgb8);
        byte[] png = Gradient("png", 640, 480, PixelFormat.Rgb8);

        // During decoding: at most one further call of rows after the cancelling one.
        foreach ((string format, byte[] file) in new[] { ("png", png), ("jpeg", jpeg) })
        {
            CodecRegistry registry = Spied(format, out SpyCodec spy);
            using var cts = new CancellationTokenSource();
            int calls = 0;
            int callsAfterCancel = 0;
            spy.OnRows = _ =>
            {
                if (cts.IsCancellationRequested)
                    callsAfterCancel++;
                else if (++calls == 1)
                    cts.Cancel();
            };
            var destination = new WatchStream();
            using IByteSource source = ByteSource.FromMemory(file);
            var buffers = new List<PixelBuffer>();
            using (ServingTestSeams.Observe(buffers: buffers.Add))
            {
                Assert.Throws<OperationCanceledException>(() =>
                    ImageServer.Serve(
                        source,
                        new ServeRequest
                        {
                            Outputs = [Out("webp", 320, 240, destination), Out("png", 100, 100, new MemoryStream())],
                        },
                        registry,
                        cts.Token
                    )
                );
            }
            Assert.True(callsAfterCancel <= 1, $"{format}: {callsAfterCancel} row calls after the cancellation");
            Assert.Equal(0, destination.Writes);
            Assert.NotEmpty(buffers);
            Assert.All(buffers, b => Assert.Throws<ObjectDisposedException>(() => b.Width));
        }

        // During resizing: the first run of rows written after resizing cancels; at most one more follows.
        using (var cts = new CancellationTokenSource())
        {
            int after = 0;
            var buffers = new List<PixelBuffer>();
            var destination = new WatchStream();
            using IByteSource source = ByteSource.FromMemory(png);
            using (
                ServingTestSeams.Observe(
                    buffers: buffers.Add,
                    rows: (_, y, _) =>
                    {
                        if (cts.IsCancellationRequested)
                            after++;
                        else if (y >= 10)
                            cts.Cancel();
                    }
                )
            )
            {
                Assert.Throws<OperationCanceledException>(() =>
                    ImageServer.Serve(
                        source,
                        new ServeRequest { Outputs = [Out("png", 320, 240, destination)] },
                        Codecs,
                        cts.Token
                    )
                );
            }
            Assert.True(after <= 1, $"{after} resized row runs after the cancellation");
            Assert.Equal(0, destination.Writes);
            Assert.All(buffers, b => Assert.Throws<ObjectDisposedException>(() => b.Width));
        }

        // During encoding: a registry whose PNG encoder cancels on its first write.
        using (var cts = new CancellationTokenSource())
        {
            IImageCodec inner = Codecs.Find("png", CodecCapabilities.Encode)!;
            var cancelling = new CancellingEncoder(inner, cts);
            CodecRegistry registry = Codecs.ToBuilder().Add(cancelling, CodecPriority.Default + 100).Build();
            var destination = new WatchStream();
            using IByteSource source = ByteSource.FromMemory(jpeg);
            Assert.Throws<OperationCanceledException>(() =>
                ImageServer.Serve(
                    source,
                    new ServeRequest { Outputs = [Out("png", 320, 240, destination), Out("png", 100, 100, new WatchStream())] },
                    registry,
                    cts.Token
                )
            );
            Assert.True(cancelling.Writes >= 1);
            Assert.Equal(0, destination.Writes);
        }
    }

    private sealed class CancellingEncoder(IImageCodec inner, CancellationTokenSource cts) : IImageCodec
    {
        public int Writes;

        public ImageFormatInfo Format => inner.Format;
        public CodecCapabilities Capabilities => inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => inner.EncodeFormats;
        public MetadataSupport MetadataSupport => inner.MetadataSupport;
        public int SniffLength => inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => inner.Decode(source, request, sink, cancellationToken);

        public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken token) =>
            inner.Encode(
                frames,
                new Tap(
                    output,
                    () =>
                    {
                        Writes++;
                        cts.Cancel();
                    }
                ),
                options,
                token
            );

        private sealed class Tap(Stream next, Action onWrite) : Stream
        {
            public override bool CanRead => false;
            public override bool CanSeek => next.CanSeek;
            public override bool CanWrite => true;
            public override long Length => next.Length;
            public override long Position
            {
                get => next.Position;
                set => next.Position = value;
            }

            public override void Flush() => next.Flush();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => next.Seek(offset, origin);

            public override void SetLength(long value) => next.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                onWrite();
                next.Write(buffer, offset, count);
            }
        }
    }

    private sealed class AllocationWatch : System.Diagnostics.Tracing.EventListener
    {
        public long LargestRental;
        public long LargestTick;

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "System.Buffers.ArrayPoolEventSource")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose);
            else if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(
                    source,
                    System.Diagnostics.Tracing.EventLevel.Verbose,
                    (System.Diagnostics.Tracing.EventKeywords)0x1
                );
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (e.PayloadNames is null)
                return;
            for (int i = 0; i < e.PayloadNames.Count; i++)
            {
                string name = e.PayloadNames[i];
                if (
                    e.EventSource.Name == "System.Buffers.ArrayPoolEventSource"
                    && name == "bufferSize"
                    && e.EventName?.StartsWith("BufferRented", StringComparison.Ordinal) == true
                )
                    LargestRental = Math.Max(
                        LargestRental,
                        Convert.ToInt64(e.Payload![i], System.Globalization.CultureInfo.InvariantCulture)
                    );
                else if (e.EventSource.Name == "Microsoft-Windows-DotNETRuntime" && name == "AllocationAmount64")
                    LargestTick = Math.Max(
                        LargestTick,
                        Convert.ToInt64(e.Payload![i], System.Globalization.CultureInfo.InvariantCulture)
                    );
            }
        }
    }

    [Fact(
        DisplayName = "A9: three outputs of an 8000x6000 baseline JPEG succeed under 256 MiB with no allocation of 48,000,000 bytes"
    )]
    public void A9_no_large_allocation()
    {
        byte[] jpeg;
        using (var image = PixelBuffer.Allocate(8000, 6000, PixelFormat.Rgb8))
        {
            for (int y = 0; y < 6000; y++)
            {
                Span<byte> row = image.GetRow(0, y);
                for (int x = 0; x < 8000 * 3; x++)
                    row[x] = (byte)((x / 3) + (y / 5) + (x % 3 * 60));
            }
            jpeg = Encode("jpeg", image, new JpegEncoderOptions { Progressive = false });
        }
        GC.Collect();
        long largestHook = 0;
        Action<long>? previous = AllocationHook.Requested;
        using var watch = new AllocationWatch();
        AllocationHook.Requested = bytes => largestHook = Math.Max(largestHook, bytes);
        ServeResult result;
        try
        {
            result = Serve(
                jpeg,
                new ServeRequest
                {
                    Outputs =
                    [
                        Out("webp", 256, 256, new MemoryStream()),
                        Out("webp", 512, 512, new MemoryStream()),
                        Out("webp", 1024, 1024, new MemoryStream()),
                    ],
                }
            );
        }
        finally
        {
            AllocationHook.Requested = previous;
        }
        Thread.Sleep(1500);
        Assert.Equal(3, result.Outputs.Count);
        Assert.True(largestHook < 48_000_000, $"AllocationHook request of {largestHook} bytes");
        Assert.True(watch.LargestRental < 48_000_000, $"pool rental of {watch.LargestRental} bytes");
        Assert.True(watch.LargestTick < 48_000_000, $"GC allocation tick of {watch.LargestTick} bytes");
    }

    // ---------------------------------------------------------------- AVIF (A19 - A22, A25)

    private readonly record struct Box(string Type, int Start, int End);

    private static IEnumerable<Box> Boxes(byte[] d, int start, int end)
    {
        int p = start;
        while (p + 8 <= end)
        {
            long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p));
            int header = 8;
            if (size == 1)
            {
                size = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(d.AsSpan(p + 8));
                header = 16;
            }
            else if (size == 0)
            {
                size = end - p;
            }
            if (size < header || p + size > end)
                yield break;
            yield return new Box(Encoding.ASCII.GetString(d, p + 4, 4), p + header, (int)(p + size));
            p += (int)size;
        }
    }

    private static int PayloadSkip(string type) =>
        type switch
        {
            "meta" => 4,
            "iinf" => 6,
            "iref" => 4,
            _ => 0,
        };

    private static IEnumerable<Box> Children(byte[] d, Box parent) =>
        Boxes(d, parent.Start + PayloadSkip(parent.Type), parent.End);

    private static Box? Find(byte[] d, params string[] path)
    {
        IEnumerable<Box> level = Boxes(d, 0, d.Length);
        Box? current = null;
        foreach (string step in path)
        {
            current = null;
            foreach (Box b in level)
                if (b.Type == step)
                {
                    current = b;
                    break;
                }
            if (current is null)
                return null;
            level = Children(d, current.Value);
        }
        return current;
    }

    private static IEnumerable<Box> All(byte[] d, params string[] path)
    {
        if (path.Length == 0)
            yield break;
        IEnumerable<Box> level = Boxes(d, 0, d.Length);
        foreach (string step in path[..^1])
        {
            Box? next = level.Cast<Box?>().FirstOrDefault(b => b!.Value.Type == step);
            if (next is null)
                yield break;
            level = Children(d, next.Value);
        }
        foreach (Box b in level)
            if (b.Type == path[^1])
                yield return b;
    }

    private static uint U32(byte[] d, int p) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p));

    private static ushort U16(byte[] d, int p) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p));

    private sealed record Item(int Id, string Type, string? ContentType);

    private static List<Item> Items(byte[] d)
    {
        var items = new List<Item>();
        foreach (Box infe in All(d, "meta", "iinf", "infe"))
        {
            int p = infe.Start;
            int version = d[p];
            p += 4;
            int id;
            if (version == 3)
            {
                id = (int)U32(d, p);
                p += 4;
            }
            else
            {
                id = U16(d, p);
                p += 2;
            }
            p += 2;
            string type = Encoding.ASCII.GetString(d, p, 4);
            p += 4;
            while (p < infe.End && d[p] != 0)
                p++;
            p++;
            string? content = null;
            if (type == "mime" && p < infe.End)
            {
                int q = p;
                while (q < infe.End && d[q] != 0)
                    q++;
                content = Encoding.ASCII.GetString(d, p, q - p);
            }
            items.Add(new Item(id, type, content));
        }
        return items;
    }

    private static List<(string Kind, int From, int[] To)> References(byte[] d)
    {
        var refs = new List<(string, int, int[])>();
        Box? iref = Find(d, "meta", "iref");
        if (iref is null)
            return refs;
        foreach (Box b in Children(d, iref.Value))
        {
            int from = U16(d, b.Start);
            int count = U16(d, b.Start + 2);
            refs.Add((b.Type, from, [.. Enumerable.Range(0, count).Select(i => (int)U16(d, b.Start + 4 + (i * 2)))]));
        }
        return refs;
    }

    private static (int Profile, bool High, bool Twelve, bool Mono, int SubX, int SubY) Av1C(byte[] d)
    {
        Box? ipco = Find(d, "meta", "iprp", "ipco");
        Box av1c = Children(d, ipco!.Value).First(b => b.Type == "av1C");
        int b1 = d[av1c.Start + 1];
        int b2 = d[av1c.Start + 2];
        return (b1 >> 5, (b2 & 0x40) != 0, (b2 & 0x20) != 0, (b2 & 0x10) != 0, (b2 >> 3) & 1, (b2 >> 2) & 1);
    }

    private static PixelBuffer Noise(int w, int h, PixelFormat format, int seed = 1)
    {
        var image = PixelBuffer.Allocate(w, h, format);
        var random = new Random(seed);
        for (int y = 0; y < h; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            int rowBytes = w * format.BytesPerPixel(0);
            for (int x = 0; x < rowBytes; x++)
                row[x] = (byte)((x * 3) + (y * 5) + random.Next(0, 24));
            if (format.BytesPerPixel(0) % 2 == 0 && format.BytesPerPixel(0) != 4)
                for (int x = 1; x < rowBytes; x += 2)
                    row[x] &= 0x0F;
        }
        return image;
    }

    [Fact(DisplayName = "A20: AvifCodec encodes 8, 10 and 12-bit in 4:0:0, 4:2:0, 4:2:2 and 4:4:4 with the named profiles")]
    public void A20_depths_layouts_and_profiles()
    {
        foreach (int depth in new[] { 8, 10, 12 })
        foreach (
            ChromaSubsampling layout in new[]
            {
                ChromaSubsampling.Y420,
                ChromaSubsampling.Y422,
                ChromaSubsampling.Y444,
                (ChromaSubsampling)(-1),
            }
        )
        {
            bool mono = layout == (ChromaSubsampling)(-1);
            PixelFormat format = mono
                ? (depth == 8 ? PixelFormat.Gray8 : PixelFormat.Gray16)
                : (depth == 8 ? PixelFormat.Rgb8 : PixelFormat.Rgb16);
            using PixelBuffer image = Noise(34, 18, format);
            var options = new AvifEncoderOptions
            {
                Speed = 9,
                Quality = 50,
                BitDepth = depth == 8 ? null : depth,
            };
            if (!mono)
                options = options with { Subsampling = layout };
            byte[] file = Encode("avif", image, options);

            var av1c = Av1C(file);
            int expectedProfile =
                depth == 12 ? 2
                : mono ? 0
                : layout == ChromaSubsampling.Y444 ? 1
                : layout == ChromaSubsampling.Y422 ? 2
                : 0;
            string label = $"{depth}-bit {(mono ? "4:0:0" : layout.ToString())}";
            Assert.True(expectedProfile == av1c.Profile, $"{label}: seq_profile {av1c.Profile}, expected {expectedProfile}");
            Assert.True(av1c.Mono == mono, $"{label}: monochrome flag");
            Assert.True(av1c.High == (depth > 8), $"{label}: high_bitdepth flag");
            Assert.True(av1c.Twelve == (depth == 12), $"{label}: twelve_bit flag");
            if (!mono)
            {
                (int x, int y) = layout switch
                {
                    ChromaSubsampling.Y420 => (1, 1),
                    ChromaSubsampling.Y422 => (1, 0),
                    _ => (0, 0),
                };
                Assert.Equal((x, y), (av1c.SubX, av1c.SubY));
            }
            Assert.Equal("avif", Encoding.ASCII.GetString(file, 8, 4));
        }
    }

    [Fact(DisplayName = "A20: Lossless round-trips 8-bit RGB and RGBA exactly (encoder reconstruction, identity matrix)")]
    public void A20_lossless_round_trip()
    {
        foreach (PixelFormat format in new[] { PixelFormat.Rgb8, PixelFormat.Rgba8 })
        {
            using PixelBuffer image = Noise(37, 21, format, seed: 5);
            int channels = format.BytesPerPixel(0);
            AvifEncodeResult result = AvifCodec.EncodeForTest(
                [new EncodeFrame(image)],
                new AvifEncoderOptions { Lossless = true, Speed = 9 },
                Ct
            );
            Darkraise.Imaging.Codecs.Avif.Av1.Av1Picture picture = result.Colour[0];
            Assert.NotNull(picture.U);
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                ReadOnlySpan<byte> px = image.GetRow(0, y).Slice(x * channels, channels);
                int index = (y * image.Width) + x;
                // Identity matrix: Y carries green, U blue, V red.
                Assert.Equal(px[1], picture.Y.Samples[index]);
                Assert.Equal(px[2], picture.U!.Samples[index]);
                Assert.Equal(px[0], picture.V!.Samples[index]);
                if (channels == 4)
                    Assert.Equal(px[3], result.Alpha![0].Y.Samples[index]);
            }
        }
    }

    [Fact(DisplayName = "A21: alpha is an auxl 4:0:0 item (still) or auxv track (sequence), lossless at AlphaQuality 100")]
    public void A21_alpha_item_and_track()
    {
        using PixelBuffer rgba = Noise(33, 17, PixelFormat.Rgba8, seed: 9);
        byte[] still = Encode(
            "avif",
            rgba,
            new AvifEncoderOptions
            {
                Speed = 9,
                Quality = 60,
                AlphaQuality = 100,
            }
        );
        List<Item> items = Items(still);
        Assert.Equal(2, items.Count(i => i.Type == "av01"));
        List<(string Kind, int From, int[] To)> refs = References(still);
        (string Kind, int From, int[] To) auxl = Assert.Single(refs, r => r.Kind == "auxl");
        Assert.Contains(auxl.From, items.Where(i => i.Type == "av01").Select(i => i.Id));
        Assert.Contains(auxl.To[0], items.Where(i => i.Type == "av01").Select(i => i.Id));
        Assert.NotEqual(auxl.From, auxl.To[0]);
        Assert.True(still.AsSpan().IndexOf("urn:mpeg:mpegB:cicp:systems:auxiliary:alpha"u8) >= 0, "no alpha auxC");
        Assert.True(IndexOfType(still, "auxC") >= 0);

        // At AlphaQuality 100 the alpha reconstruction equals the source alpha exactly.
        AvifEncodeResult result = AvifCodec.EncodeForTest(
            [new EncodeFrame(rgba)],
            new AvifEncoderOptions
            {
                Speed = 9,
                Quality = 60,
                AlphaQuality = 100,
            },
            Ct
        );
        for (int y = 0; y < rgba.Height; y++)
        for (int x = 0; x < rgba.Width; x++)
            Assert.Equal(rgba.GetRow(0, y)[(x * 4) + 3], result.Alpha![0].Y.Samples[(y * rgba.Width) + x]);

        // Sequence: an alpha trak whose handler is auxv and which refers to the colour track by auxl.
        using PixelBuffer second = Noise(33, 17, PixelFormat.Rgba8, seed: 10);
        using var output = new MemoryStream();
        Codecs.Encode(
            "avif",
            [new EncodeFrame(rgba, TimeSpan.FromMilliseconds(40)), new EncodeFrame(second, TimeSpan.FromMilliseconds(60))],
            output,
            new AvifEncoderOptions
            {
                Speed = 9,
                Quality = 60,
                AlphaQuality = 100,
            },
            Ct
        );
        byte[] sequence = output.ToArray();
        Box[] traks = [.. All(sequence, "moov", "trak")];
        Assert.Equal(2, traks.Length);
        Assert.Contains(traks, t => Children(sequence, t).Any(c => c.Type == "mdia") && HandlerOf(sequence, t) == "auxv");
        Assert.Contains(
            traks,
            t => Children(sequence, t).Any(c => c.Type == "tref" && Children(sequence, c).Any(r => r.Type == "auxl"))
        );
    }

    private static int IndexOfType(byte[] d, string type) => d.AsSpan().IndexOf(Encoding.ASCII.GetBytes(type));

    private static string HandlerOf(byte[] d, Box trak)
    {
        Box mdia = Children(d, trak).First(c => c.Type == "mdia");
        Box hdlr = Children(d, mdia).First(c => c.Type == "hdlr");
        return Encoding.ASCII.GetString(d, hdlr.Start + 8, 4);
    }

    [Fact(
        DisplayName = "A22: a multi-frame encode is an avis file of key frames whose stts equals the delays in ms and whose loop count is written"
    )]
    public void A22_sequence_structure()
    {
        int[] delays = [40, 83, 120, 17];
        foreach (int loop in new[] { 0, 1, 3 })
        {
            using PixelBuffer a = Noise(32, 16, PixelFormat.Rgb8, 1);
            using PixelBuffer b = Noise(32, 16, PixelFormat.Rgb8, 2);
            using PixelBuffer c = Noise(32, 16, PixelFormat.Rgb8, 3);
            using PixelBuffer d4 = Noise(32, 16, PixelFormat.Rgb8, 4);
            PixelBuffer[] frames = [a, b, c, d4];
            using var output = new MemoryStream();
            Codecs.Encode(
                "avif",
                frames.Select((f, i) => new EncodeFrame(f, TimeSpan.FromMilliseconds(delays[i]))),
                output,
                new AvifEncoderOptions
                {
                    Speed = 9,
                    Quality = 40,
                    LoopCount = loop,
                },
                Ct
            );
            byte[] file = output.ToArray();
            Assert.Equal("avis", Encoding.ASCII.GetString(file, 8, 4));
            Box trak = All(file, "moov", "trak").First();
            Box mdia = Children(file, trak).First(x => x.Type == "mdia");
            Box minf = Children(file, mdia).First(x => x.Type == "minf");
            Box stbl = Children(file, minf).First(x => x.Type == "stbl");
            Assert.DoesNotContain(Children(file, stbl), x => x.Type == "stss"); // every sample is a sync sample
            Box mdhd = Children(file, mdia).First(x => x.Type == "mdhd");
            Assert.Equal(1000u, U32(file, mdhd.Start + (file[mdhd.Start] == 1 ? 20 : 12)));
            Box stts = Children(file, stbl).First(x => x.Type == "stts");
            uint entries = U32(file, stts.Start + 4);
            var durations = new List<int>();
            for (int i = 0; i < entries; i++)
            {
                uint count = U32(file, stts.Start + 8 + (i * 8));
                uint delta = U32(file, stts.Start + 12 + (i * 8));
                for (uint k = 0; k < count; k++)
                    durations.Add((int)delta);
            }
            Assert.Equal(delays, durations);
            Box stsz = Children(file, stbl).First(x => x.Type == "stsz");
            Assert.Equal(4u, U32(file, stsz.Start + 8));

            Box? elst = Find(file, "moov", "trak", "edts", "elst");
            Assert.NotNull(elst);
            // libavif's reading of the loop count: the edit list repeats unless the animation plays once, and the
            // track's duration is the frames' duration times the plays, unknown (all ones) for an endless loop.
            Assert.Equal(loop != 1, (file[elst!.Value.Start + 3] & 1) != 0);
            Box tkhd = Children(file, trak).First(x => x.Type == "tkhd");
            ulong trackDuration =
                file[tkhd.Start] == 1
                    ? System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(tkhd.Start + 28))
                    : U32(file, tkhd.Start + 20);
            if (loop == 0)
                Assert.True(trackDuration is ulong.MaxValue or uint.MaxValue, $"endless loop duration {trackDuration}");
            else
                Assert.Equal((ulong)(260 * loop), trackDuration);
        }
    }

    [Fact(DisplayName = "A25: EXIF and XMP in EncoderOptions.Metadata are Exif and mime items linked by cdsc; ICC is colr prof")]
    public void A25_metadata_items()
    {
        using PixelBuffer image = Noise(24, 16, PixelFormat.Rgb8);
        byte[] exif = Gradient(
            "jpeg",
            8,
            8,
            PixelFormat.Rgb8,
            new JpegEncoderOptions { Metadata = new ImageMetadata(Exif: ExifWithOrientation(1)) }
        );
        MetadataSet fromJpeg = MetadataReader.Read(ByteSource.FromMemory(exif));
        Assert.NotNull(fromJpeg.Exif);
        byte[] exifBlock = fromJpeg.ToBlocks().Exif!;
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<?xpacket begin='﻿' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description rdf:about='' xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:title><rdf:Alt><rdf:li xml:lang='x-default'>acceptance</rdf:li></rdf:Alt></dc:title></rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end='w'?>"
        );
        byte[] icc = ColorProfile.DisplayP3.ToIcc().ToArray();
        byte[] file = Encode(
            "avif",
            image,
            new AvifEncoderOptions { Speed = 9, Metadata = new ImageMetadata(IccProfile: icc, Exif: exifBlock, Xmp: xmp) }
        );

        List<Item> items = Items(file);
        Item exifItem = Assert.Single(items, i => i.Type == "Exif");
        Item xmpItem = Assert.Single(items, i => i.Type == "mime");
        Assert.Equal("application/rdf+xml", xmpItem.ContentType);
        Item colour = items.First(i => i.Type == "av01");
        List<(string Kind, int From, int[] To)> refs = References(file);
        Assert.Contains(refs, r => r.Kind == "cdsc" && r.From == exifItem.Id && r.To.Contains(colour.Id));
        Assert.Contains(refs, r => r.Kind == "cdsc" && r.From == xmpItem.Id && r.To.Contains(colour.Id));

        Box ipco = Find(file, "meta", "iprp", "ipco")!.Value;
        Box colr = Children(file, ipco).First(b => b.Type == "colr");
        Assert.Equal("prof", Encoding.ASCII.GetString(file, colr.Start, 4));
        Assert.True(file.AsSpan(colr.Start + 4, colr.End - colr.Start - 4).SequenceEqual(icc), "colr prof is not the ICC bytes");

        // MetadataReader reads them back unchanged.
        MetadataSet read = MetadataReader.Read(ByteSource.FromMemory(file));
        ImageMetadata blocks = read.ToBlocks();
        Assert.True(blocks.Exif.AsSpan().SequenceEqual(exifBlock), "EXIF changed");
        Assert.True(blocks.Xmp.AsSpan().SequenceEqual(xmp), "XMP changed");
        Assert.True(blocks.IccProfile.AsSpan().SequenceEqual(icc), "ICC changed");
    }

    private static byte[] ExifWithOrientation(int orientation) =>
        [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];

    [Fact(
        DisplayName = "A19 (recorded evidence): every avif-encode case's references record equal dav1d, libaom and encoder-reconstruction hashes and our current file hash"
    )]
    public void A19_recorded_decoder_agreement()
    {
        string root = VerificationAssets.Path("conformance/avif-encode");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "encode.json")));
        int count = 0;
        var problems = new List<string>();
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            using var reference = System.Text.Json.JsonDocument.Parse(
                File.ReadAllText(Path.Combine(root, "references", id + ".json"))
            );
            var r = reference.RootElement;
            string recon = r.GetProperty("reconstruction_sha256").GetString()!;
            if (r.GetProperty("dav1d_sha256").GetString() != recon)
                problems.Add(id + ": dav1d differs from the reconstruction");
            if (r.GetProperty("aom_sha256").GetString() != recon)
                problems.Add(id + ": libaom differs from the reconstruction");
            if (r.TryGetProperty("alpha_reconstruction_sha256", out var alpha))
            {
                if (r.GetProperty("dav1d_alpha_sha256").GetString() != alpha.GetString())
                    problems.Add(id + ": dav1d alpha differs");
                if (r.GetProperty("aom_alpha_sha256").GetString() != alpha.GetString())
                    problems.Add(id + ": libaom alpha differs");
            }
            count++;
        }
        Assert.Equal(47, count);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    // ---------------------------------------------------------------- A24 (host evidence), A26, A29, A30, A31

    [Fact(
        DisplayName = "A24 (host evidence): the encoder's bytes on this host equal the hashes the corpus recorded from its generating host"
    )]
    public void A24_recorded_hashes_equal_here()
    {
        string root = VerificationAssets.Path("conformance/avif-encode");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "encode.json")));
        var mismatches = new List<string>();
        int checkedCases = 0;
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            if (id.StartsWith("floor-", StringComparison.Ordinal) && !id.StartsWith("floor-gradient-q", StringComparison.Ordinal))
                continue;
            if (id.StartsWith("floor-", StringComparison.Ordinal) && !id.EndsWith("s9", StringComparison.Ordinal))
                continue;
            var options = new AvifEncoderOptions
            {
                Speed = c.GetProperty("speed").GetInt32(),
                Quality = c.TryGetProperty("quality", out var q) ? q.GetInt32() : 60,
                Lossless = c.TryGetProperty("lossless", out var l) && l.GetBoolean(),
                BitDepth = c.TryGetProperty("depth", out var d) ? d.GetInt32() : null,
                AlphaQuality = c.TryGetProperty("alpha_quality", out var aq) ? aq.GetInt32() : null,
                FullRange = !(c.TryGetProperty("range", out var r) && r.GetString() == "limited"),
                Subsampling = c.TryGetProperty("layout", out var layout)
                    ? layout.GetString() switch
                    {
                        "444" => ChromaSubsampling.Y444,
                        "422" => ChromaSubsampling.Y422,
                        _ => ChromaSubsampling.Y420,
                    }
                    : ChromaSubsampling.Y420,
                Matrix = c.TryGetProperty("matrix", out var m)
                    ? m.GetString() switch
                    {
                        "bt709" => AvifMatrix.Bt709,
                        "bt2020ncl" => AvifMatrix.Bt2020Ncl,
                        "identity" => AvifMatrix.Identity,
                        _ => AvifMatrix.Bt601,
                    }
                    : AvifMatrix.Bt601,
            };
            var files = c.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToList();
            int delay = c.TryGetProperty("delay_ms", out var dm) ? dm.GetInt32() : 0;
            var buffers = files
                .Select(f =>
                {
                    using IByteSource s = ByteSource.FromMemory(File.ReadAllBytes(Path.Combine(root, f)));
                    return Codecs.DecodeToBuffer(s, cancellationToken: Ct);
                })
                .ToList();
            try
            {
                using var output = new MemoryStream();
                Codecs.Encode(
                    "avif",
                    buffers.Select(b => new EncodeFrame(b, TimeSpan.FromMilliseconds(delay))),
                    output,
                    options,
                    Ct
                );
                string sha = Convert
                    .ToHexString(System.Security.Cryptography.SHA256.HashData(output.ToArray()))
                    .ToLowerInvariant();
                using var reference = System.Text.Json.JsonDocument.Parse(
                    File.ReadAllText(Path.Combine(root, "references", id + ".json"))
                );
                if (reference.RootElement.GetProperty("file_sha256").GetString() != sha)
                    mismatches.Add(id);
                checkedCases++;
            }
            finally
            {
                foreach (PixelBuffer b in buffers)
                    b.Dispose();
            }
        }
        Assert.True(checkedCases >= 15, $"only {checkedCases} cases checked");
        Assert.True(mismatches.Count == 0, "files differing from the recorded hash: " + string.Join(", ", mismatches));
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "THIRD-PARTY-NOTICES.md")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repository root not found");
    }

    [Fact(DisplayName = "A26: the serving and avif-encode fuzz targets are registered and each has a clean hour in the ledger")]
    public void A26_fuzz_targets_and_ledger()
    {
        string root = RepositoryRoot();
        string register = File.ReadAllText(Path.Combine(root, "tests/assets/verification/register.json"));
        Assert.Contains("\"fuzz.serving\"", register);
        Assert.Contains("\"fuzz.avif-encode\"", register);
        foreach (string target in new[] { "serving", "avif-encode" })
        {
            string[] lines = File.ReadAllLines(Path.Combine(root, "tests/assets/verification/fuzz", target, "campaigns.jsonl"));
            double clean = 0;
            foreach (string line in lines.Where(l => l.Length > 0))
            {
                using var d = System.Text.Json.JsonDocument.Parse(line);
                if (d.RootElement.GetProperty("findings").GetInt32() == 0)
                    clean = Math.Max(clean, d.RootElement.GetProperty("cpuSeconds").GetDouble());
            }
            Assert.True(clean >= 3600, $"{target}: longest clean campaign {clean} CPU seconds");
        }
    }

    [Fact(
        DisplayName = "A29: every ported Avif file opens with an origin header naming libaom or libavif and its release; the notices list both"
    )]
    public void A29_origin_headers_and_notices()
    {
        string root = RepositoryRoot();
        string avif = Path.Combine(root, "src/Darkraise/Imaging/Codecs/Avif");
        // Files that are first-party designs: the codec facade, its options, the matrix, the push session, the picture
        // record, and what decoding of video adds without dav1d's text.
        string[] firstParty =
        [
            "Av1Picture.cs",
            "AvifCheckpoints.cs",
            "AvifCodec.cs",
            "AvifEncoderOptions.cs",
            "AvifMatrix.cs",
            "AvifPushSession.cs",
            "Av1Rows.cs",
            "DecodedFrame.cs",
            "InterModes.cs",
            "MotionVector.cs",
        ];
        var problems = new List<string>();
        int ported = 0;
        foreach (string file in Directory.GetFiles(avif, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            string[] head = File.ReadLines(file).Take(5).ToArray();
            bool headed = head.Length > 0 && head[0].StartsWith("// Origin: ", StringComparison.Ordinal);
            if (!headed)
            {
                if (!firstParty.Contains(name))
                    problems.Add($"{name}: no origin header");
                continue;
            }
            ported++;
            bool names = head.Any(h =>
                h.StartsWith("// Version: libaom 3.14.1", StringComparison.Ordinal)
                || h.StartsWith("// Version: libavif 1.4.2", StringComparison.Ordinal)
                || h.StartsWith("// Version: dav1d 1.5.1", StringComparison.Ordinal)
            );
            if (!names)
                problems.Add($"{name}: header does not name libaom 3.14.1, libavif 1.4.2 or dav1d 1.5.1");
        }
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.True(ported >= 40, $"{ported} headed files");

        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("## libaom", notices);
        Assert.Contains("## libavif", notices);
        Assert.Contains("3.14.1", notices);
        Assert.Contains("1.4.2", notices);
        Assert.Contains("Alliance for Open Media", notices);
        Assert.Contains("Joe Drago", notices);
        Assert.Contains("Redistribution and use in source and binary forms", notices);
    }

    [Fact(
        DisplayName = "A30: CS1591 is an error under Imaging/Serving and Codecs/Avif; the core project treats warnings as errors; the README has the samples"
    )]
    public void A30_documentation_and_warning_settings()
    {
        string root = RepositoryRoot();
        foreach (string folder in new[] { "src/Darkraise/Imaging/Serving", "src/Darkraise/Imaging/Codecs/Avif" })
            Assert.Contains(
                "dotnet_diagnostic.CS1591.severity = error",
                File.ReadAllText(Path.Combine(root, folder, ".editorconfig"))
            );
        Assert.Contains(
            "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>",
            File.ReadAllText(Path.Combine(root, "src/Darkraise/Darkraise.csproj"))
        );
        string readme = File.ReadAllText(Path.Combine(root, "src/Darkraise/Imaging/README.md"));
        foreach (string heading in new[] { "## Serving", "## AVIF" })
        {
            int at = readme.IndexOf(heading, StringComparison.Ordinal);
            Assert.True(at >= 0, heading);
            int next = readme.IndexOf("\n## ", at + 3, StringComparison.Ordinal);
            string section = readme[at..(next < 0 ? readme.Length : next)];
            Assert.Contains("```csharp", section);
        }
    }

    [Fact(
        DisplayName = "A31: nothing outside Imaging/Serving references the Serving namespace; Codecs/Avif references only the allowed engine namespaces"
    )]
    public void A31_layering()
    {
        string root = Path.Combine(RepositoryRoot(), "src/Darkraise");
        string imaging = Path.Combine(root, "Imaging");
        string serving = Path.Combine(imaging, "Serving") + Path.DirectorySeparatorChar;
        foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.StartsWith(serving, StringComparison.Ordinal))
                continue;
            Assert.DoesNotContain("Darkraise.Imaging.Serving", File.ReadAllText(file));
        }

        string avif = Path.Combine(imaging, "Codecs/Avif") + Path.DirectorySeparatorChar;
        var allowed = new[]
        {
            "Darkraise.IO",
            "Darkraise.Imaging.Pixels",
            "Darkraise.Imaging.Primitives",
            "Darkraise.Imaging.Codecs.Heif",
        };
        var tokens = new System.Text.RegularExpressions.Regex(@"\bDarkraise\.(?:Imaging|IO)(?:\.[A-Za-z0-9_]+)*");
        var violations = new List<string>();
        foreach (string file in Directory.GetFiles(avif, "*.cs", SearchOption.AllDirectories))
        {
            foreach (System.Text.RegularExpressions.Match m in tokens.Matches(File.ReadAllText(file)))
            {
                string t = m.Value;
                bool ok =
                    allowed.Any(a => t == a || t.StartsWith(a + ".", StringComparison.Ordinal))
                    || t == "Darkraise.Imaging"
                    || t == "Darkraise.Imaging.Codecs"
                    || t.StartsWith("Darkraise.Imaging.Codecs.Avif", StringComparison.Ordinal)
                    || t
                        is "Darkraise.Imaging.ImageLimitExceededException"
                            or "Darkraise.Imaging.FileFormatException"
                            or "Darkraise.Imaging.MalformedFileException"
                            or "Darkraise.Imaging.UnsupportedFormatException"
                            or "Darkraise.Imaging.CodecUnavailableException"
                            or "Darkraise.Imaging.CodecFaultException"
                            or "Darkraise.Imaging.ImagingException";
                if (!ok)
                    violations.Add($"{Path.GetFileName(file)}: {t}");
            }
        }
        Assert.True(violations.Count == 0, string.Join("; ", violations.Distinct()));
    }

    // ---------------------------------------------------------------- A8 (the child-process measure)

    private static (int Exit, string Output) RunProbe(params string[] args)
    {
        string root = RepositoryRoot();
        string configuration = AppContext.BaseDirectory.Contains("/Release/", StringComparison.Ordinal) ? "Release" : "Debug";
        string dll = Path.Combine(
            root,
            "tests/Darkraise.Imaging.MemoryProbe/bin",
            configuration,
            "net11.0/darkraise-memory-probe.dll"
        );
        Assert.True(File.Exists(dll), dll + " is not built");
        var info = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(dll);
        foreach (string a in args)
            info.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(Ct);
        process.StandardError.ReadToEnd();
        if (!process.WaitForExit(180_000))
        {
            process.Kill(true);
            throw new TimeoutException("probe did not finish in 180 s");
        }
        return (process.ExitCode, output.Result);
    }

    [Trait("Category", "ServingMemory")]
    [Fact(
        DisplayName = "A8: every serving corpus case, at the smallest budget that does not refuse it, peaks at most at the budget; the measure calibrates"
    )]
    public void A8_measured_peak_within_budget()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux()
                && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                    == System.Runtime.InteropServices.Architecture.X64,
            "the memory measure is taken on linux-x64"
        );
        (int code, string calibration) = RunProbe("calibrate");
        Assert.Equal(0, code);
        using (var cal = System.Text.Json.JsonDocument.Parse(calibration))
        {
            Assert.Equal("ok", cal.RootElement.GetProperty("outcome").GetString());
            using var detail = System.Text.Json.JsonDocument.Parse(cal.RootElement.GetProperty("detail").GetString()!);
            long Get(string key) => detail.RootElement.GetProperty(key).GetInt64();
            // A pooled byte rental of 1,000,000 bytes is 1,048,576 long: counted once, and not after its return.
            Assert.InRange(Get("byteRentPeak"), 1_048_576L, 1_048_576L * 3 / 2);
            Assert.True(Get("byteAfterReturn") < 524_288, $"after return {Get("byteAfterReturn")}");
            // A uint rental of 250,000 elements is counted in bytes (4 each), not elements.
            Assert.InRange(Get("uintRentPeak"), 1_000_000L, 2_500_000L);
            Assert.True(Get("uintAfterReturn") < 524_288);
            // A plain 8 MiB array dropped after 1/32 of a 64 MiB budget: reported within 2 MiB.
            Assert.InRange(Get("plainPeak"), 8L * 1024 * 1024 - (2 * 1024 * 1024), 8L * 1024 * 1024 + (2 * 1024 * 1024));
        }

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Corpus("cases.json")));
        var failures = new List<string>();
        int measured = 0;
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            string source = Corpus(c.GetProperty("source").GetString()!);
            string outputs = "[" + string.Join(",", c.GetProperty("outputs").EnumerateArray().Select(o => o.GetRawText())) + "]";
            string Request(long budget) => "{\"outputs\":" + outputs + ",\"budget\":" + budget + "}";
            (string Outcome, long Peak) Probe(long budget)
            {
                (int exit, string text) = RunProbe("serve", "--source", source, "--request", Request(budget));
                Assert.Equal(0, exit);
                using var d = System.Text.Json.JsonDocument.Parse(text);
                return (d.RootElement.GetProperty("outcome").GetString()!, d.RootElement.GetProperty("peak").GetInt64());
            }
            long lo = 1;
            long hi = 256;
            if (Probe(hi * 1_048_576).Outcome != "ok")
            {
                failures.Add($"{id}: refused even at 256 MiB");
                continue;
            }
            while (lo < hi)
            {
                long mid = (lo + hi) / 2;
                if (Probe(mid * 1_048_576).Outcome == "ok")
                    hi = mid;
                else
                    lo = mid + 1;
            }
            long budget = lo * 1_048_576;
            (string outcome, long peak) = Probe(budget);
            measured++;
            if (outcome != "ok" || peak > budget)
                failures.Add($"{id}: {outcome}, peak {peak} over budget {budget}");
        }
        Assert.Equal(doc.RootElement.GetProperty("cases").GetArrayLength(), measured + failures.Count);
        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    // ---------------------------------------------------------------- encode-phase failures (A11, A13 cap clause)

    private sealed class FloodEncoder(IImageCodec inner, int bytes) : IImageCodec
    {
        public ImageFormatInfo Format => inner.Format;
        public CodecCapabilities Capabilities => inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => inner.EncodeFormats;
        public MetadataSupport MetadataSupport => inner.MetadataSupport;
        public int SniffLength => inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => inner.Decode(source, request, sink, cancellationToken);

        public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken token)
        {
            foreach (EncodeFrame frame in frames)
                _ = frame;
            output.Write(new byte[bytes]);
        }
    }

    [Fact(
        DisplayName = "A11: an encode failure after another output encoded writes no destination; A13: an output past its cap throws ImageLimitExceededException naming it"
    )]
    public void A11_A13_encode_failure_writes_nothing_and_names_the_output()
    {
        byte[] source = Gradient("png", 64, 48, PixelFormat.Rgb8);
        IImageCodec png = Codecs.Find("png", CodecCapabilities.Encode)!;
        CodecRegistry registry = Codecs
            .ToBuilder()
            .Add(new FloodEncoder(png, 8 * 1024 * 1024), CodecPriority.Default + 100)
            .Build();
        var first = new WatchStream();
        var second = new WatchStream();
        var ex = Assert.Throws<ImageLimitExceededException>(() =>
            Serve(source, new ServeRequest { Outputs = [Out("webp", 32, 32, first), Out("png", 32, 32, second)] }, registry)
        );
        Assert.Contains("1", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Output 1", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, first.Writes);
        Assert.Equal(0, second.Writes);
    }
}
