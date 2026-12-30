using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw;
using PngFixture = Darkraise.Imaging.Testing.PngFixture;
using VerificationAssets = Darkraise.Imaging.Testing.VerificationAssets;

namespace Darkraise.Tests.Benchmarks;

public sealed class BenchRowsTests
{
    [Theory]
    [InlineData("1x1", "3f01269eb95c3d4d")]
    [InlineData("2x1", "9bfaa312fda5b0ac")]
    [InlineData("1x2", "ebd620e313523dbc")]
    [InlineData("1x1+2x1", "599ea55aef04d894")]
    public void Checksum_matches_the_known_answers(string images, string expected)
    {
        List<PixelBuffer> buffers = [.. images.Split('+').Select(Image)];
        try
        {
            Assert.Equal(expected, Checksum.Of(buffers));
        }
        finally
        {
            foreach (PixelBuffer buffer in buffers)
                buffer.Dispose();
        }
    }

    [Fact]
    public void Checksum_refuses_a_format_other_than_rgba8()
    {
        using var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Rgb8);

        var error = Assert.Throws<InvalidDataException>(() => Checksum.Of([buffer]));

        Assert.StartsWith("checksum needs RGBA 8-bit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Time_runs_warmup_untimed_then_returns_one_positive_time_per_pass()
    {
        int count = 0;
        void Pass()
        {
            count++;
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(start).TotalMilliseconds <= 1) { }
        }

        double[] times = BenchProtocol.Time(2, 3, Pass);

        Assert.Equal(3, times.Length);
        Assert.All(times, time => Assert.True(time > 1, $"pass took {time} ms"));
        Assert.Equal(5, count);
        Assert.Throws<ArgumentOutOfRangeException>(() => BenchProtocol.Time(0, 0, Pass));
        Assert.Throws<ArgumentOutOfRangeException>(() => BenchProtocol.Time(-1, 1, Pass));
    }

    [Fact]
    public void Decode_row_times_every_pass_and_checksums_the_rgba8_decode()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = Inputs(registry);

        RowResult result = PngDecodeRow.Run(registry, inputs, 1, 3);

        Assert.Equal(3, result.PassesMs.Length);
        Assert.All(result.PassesMs, time => Assert.True(time > 0, $"pass took {time} ms"));
        Assert.Null(result.BytesOut);
        Assert.Equal(DecodedChecksum(registry, inputs), result.Checksum);
    }

    [Fact]
    public void Encode_row_checksum_equals_the_decode_checksum()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = Inputs(registry);

        RowResult result = PngEncodeRow.Run(registry, inputs, 1, 3);

        Assert.Equal(3, result.PassesMs.Length);
        Assert.All(result.PassesMs, time => Assert.True(time > 0, $"pass took {time} ms"));
        Assert.NotNull(result.BytesOut);
        Assert.Equal(2, result.BytesOut.Length);
        Assert.All(result.BytesOut, size => Assert.True(size > 0));
        Assert.Equal(PngDecodeRow.Run(registry, inputs, 0, 1).Checksum, result.Checksum);
    }

    [Fact]
    public async Task Png_encode_auto_row_is_declared_and_runs()
    {
        using (JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath())))
        {
            JsonElement row = Assert.Single(
                table.RootElement.GetProperty("rows").EnumerateArray(),
                r => r.GetProperty("id").GetString() == "png.encode.auto"
            );
            Assert.Equal("benchmark.png", row.GetProperty("corpus").GetString());
            Assert.Equal("png", row.GetProperty("native").GetString());
            Assert.Equal("encode", row.GetProperty("operation").GetString());
            Assert.Equal("exact", row.GetProperty("compare").GetString());
            Assert.Empty(row.GetProperty("options").EnumerateObject());
            Assert.Equal(2.0, row.GetProperty("bar").GetDouble());
            Assert.False(row.GetProperty("gated").GetBoolean());
        }

        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = [Inputs(registry)[0]];
        BenchRow registered = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "png.encode.auto");
        Assert.False(registered.TakesOptions);

        RowResult result = await registered.RunAsync(inputs, "{}", 0, 1, TextWriter.Null);

        Assert.Single(result.PassesMs);
        Assert.Equal(PngDecodeRow.Run(registry, inputs, 0, 1).Checksum, result.Checksum);
        Assert.NotNull(result.BytesOut);
        long automatic = EncodedLength(registry, inputs[0], new PngEncoderOptions());
        Assert.Equal([automatic], result.BytesOut);
        Assert.NotEqual(EncodedLength(registry, inputs[0], PngEncodeRow.Options), automatic);
    }

    [Fact]
    public async Task Gif_rows_are_declared_and_run()
    {
        using (JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath())))
        {
            foreach (string id in new[] { "gif.decode", "gif.encode" })
            {
                JsonElement row = Assert.Single(
                    table.RootElement.GetProperty("rows").EnumerateArray(),
                    r => r.GetProperty("id").GetString() == id
                );
                Assert.Equal("benchmark.gif", row.GetProperty("corpus").GetString());
                Assert.Equal("gif", row.GetProperty("native").GetString());
                Assert.Equal(id[4..], row.GetProperty("operation").GetString());
                Assert.Equal("exact", row.GetProperty("compare").GetString());
                Assert.Empty(row.GetProperty("options").EnumerateObject());
                Assert.Equal(2.0, row.GetProperty("bar").GetDouble());
                Assert.False(row.GetProperty("gated").GetBoolean());
            }
            Assert.True(table.RootElement.GetProperty("natives").TryGetProperty("gif", out _));
        }

        // Three different frames of 64 colours, the last with a transparent pixel, so the encode is exact.
        var frames = new List<PixelBuffer>();
        try
        {
            for (int k = 0; k < 3; k++)
            {
                var frame = PixelBuffer.Allocate(32, 24, PixelFormat.Rgba8);
                for (int y = 0; y < 24; y++)
                {
                    Span<byte> line = frame.GetRow(0, y);
                    for (int x = 0; x < 32; x++)
                    {
                        line[x * 4] = (byte)(x % 8 * 32);
                        line[(x * 4) + 1] = (byte)(y % 8 * 32);
                        line[(x * 4) + 2] = (byte)(k * 100);
                        line[(x * 4) + 3] = (byte)(k == 2 && x == 5 && y == 7 ? 0 : 255);
                    }
                }
                if (k == 2)
                    frame.GetRow(0, 7).Slice(5 * 4, 3).Clear();
                frames.Add(frame);
            }
            byte[] gif;
            using (var stream = new MemoryStream())
            {
                new GifCodec().Encode(
                    frames.Select(f => new EncodeFrame(f, TimeSpan.FromMilliseconds(50))).ToList(),
                    stream,
                    new GifEncoderOptions(),
                    CancellationToken.None
                );
                gif = stream.ToArray();
            }
            List<byte[]> inputs = [gif];
            string expected = Checksum.Of(frames);
            Assert.NotEqual(Checksum.Of([frames[0]]), expected);

            BenchRow decode = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "gif.decode");
            BenchRow encode = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "gif.encode");
            Assert.False(decode.TakesOptions);
            Assert.False(encode.TakesOptions);
            RowResult decoded = await decode.RunAsync(inputs, "{}", 0, 1, TextWriter.Null);
            RowResult encoded = await encode.RunAsync(inputs, "{}", 0, 1, TextWriter.Null);

            Assert.Single(decoded.PassesMs);
            Assert.Equal(expected, decoded.Checksum);
            Assert.Null(decoded.BytesOut);
            Assert.Single(encoded.PassesMs);
            Assert.Equal(expected, encoded.Checksum);
            Assert.NotNull(encoded.BytesOut);
            Assert.True(Assert.Single(encoded.BytesOut) > 0);
        }
        finally
        {
            foreach (PixelBuffer frame in frames)
                frame.Dispose();
        }
    }

    [Fact]
    public async Task WebP_rows_are_declared_and_run()
    {
        string[] ids =
        [
            "webp.decode.lossy",
            "webp.decode.lossless",
            "webp.decode.alpha",
            "webp.decode.anim",
            "webp.encode.lossy",
            "webp.encode.lossless",
        ];
        using (JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath())))
        {
            JsonElement[] rows = [.. table.RootElement.GetProperty("rows").EnumerateArray()];
            foreach (string id in ids)
            {
                JsonElement row = Assert.Single(rows, r => r.GetProperty("id").GetString() == id);
                Assert.Equal("benchmark.webp", row.GetProperty("corpus").GetString());
                Assert.Equal("webp", row.GetProperty("native").GetString());
                Assert.Equal(id[5..], row.GetProperty("operation").GetString());
                Assert.Equal("exact", row.GetProperty("compare").GetString());
                string[] options =
                [
                    .. row.GetProperty("options").EnumerateObject().Select(o => $"{o.Name}={o.Value.GetInt32()}"),
                ];
                string[] wanted = id.Contains(".encode.", StringComparison.Ordinal) ? ["quality=75", "effort=4"] : [];
                Assert.Equal(wanted, options);
                Assert.Equal(2.0, row.GetProperty("bar").GetDouble());
                Assert.False(row.GetProperty("gated").GetBoolean());
            }
            JsonElement native = table.RootElement.GetProperty("natives").GetProperty("webp");
            Assert.Equal("tools/benchmarks/webp_bench.c", native.GetProperty("source").GetString());
            Assert.True(native.GetProperty("lossy").GetBoolean());
        }

        // One file of each kind; every row must read only its own.
        using PixelBuffer opaque = WebPFrame(0, alpha: false);
        using PixelBuffer translucent = WebPFrame(1, alpha: true);
        using PixelBuffer second = WebPFrame(2, alpha: false);
        byte[] lossy = WebPEncode([opaque], lossless: false);
        byte[] lossless = WebPEncode([opaque], lossless: true);
        byte[] alpha = WebPEncode([translucent], lossless: false);
        byte[] anim = WebPEncode([opaque, second], lossless: true);
        Assert.Equal(
            [WebPInputKind.Lossy, WebPInputKind.Lossless, WebPInputKind.Alpha, WebPInputKind.Anim],
            new[] { lossy, lossless, alpha, anim }.Select(WebPInputs.KindOf)
        );
        List<byte[]> inputs = [anim, alpha, lossless, lossy];

        var registry = CodecRegistry.CreateDefault();
        string Decoded(byte[] file)
        {
            using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(file), target: PixelFormat.Rgba8);
            return Checksum.Of([buffer]);
        }

        string[] expected =
        [
            Decoded(lossy),
            Checksum.Of([opaque]),
            Decoded(alpha),
            Checksum.Of([opaque, second]),
            Decoded(lossy),
            Checksum.Of([opaque]),
        ];
        Assert.Equal(Checksum.Of([opaque]), Decoded(lossless));
        Assert.Equal(4, expected[..4].Distinct().Count());

        for (int i = 0; i < ids.Length; i++)
        {
            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == ids[i]);
            bool encode = ids[i].Contains(".encode.", StringComparison.Ordinal);
            Assert.Equal(encode, row.TakesOptions);
            RowResult result = await row.RunAsync(inputs, encode ? """{"quality":75,"effort":4}""" : "{}", 0, 1, TextWriter.Null);
            Assert.Single(result.PassesMs);
            Assert.Equal(expected[i], result.Checksum);
            if (encode)
            {
                Assert.NotNull(result.BytesOut);
                Assert.Equal(
                    [(long)(ids[i].EndsWith("lossy", StringComparison.Ordinal) ? lossy : lossless).Length],
                    result.BytesOut
                );
            }
            else
            {
                Assert.Null(result.BytesOut);
            }
        }

        Assert.Throws<BenchUsageException>(() => WebPEncodeRow.Options("{}", lossless: false));
        Assert.Throws<BenchUsageException>(() => WebPEncodeRow.Options("""{"quality":75,"effort":7}""", lossless: false));
    }

    // One small file of each coding, from the commit gate's corpus; every row must read only its own.
    internal static string[] Jbig2Files =>
        [
            .. new[] { "jbig2enc-symbol", "suite-bitmap-mmr", "jbig2enc-generic" }.Select(name =>
                VerificationAssets.Path($"conformance/jbig2/cases/{name}.jb2")
            ),
        ];

    [Fact]
    public async Task Jbig2_rows_are_declared_and_run()
    {
        (string Id, string File, string Operation)[] rows =
        [
            ("jbig2.generic", "jbig2enc-generic.jb2", "decode.generic"),
            ("jbig2.symbol", "jbig2enc-symbol.jb2", "decode.symbol"),
            ("jbig2.mmr", "suite-bitmap-mmr.jb2", "decode.mmr"),
        ];
        using JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath()));
        var registry = CodecRegistry.CreateDefault();
        byte[][] inputs = [.. Jbig2Files.Select(File.ReadAllBytes)];
        foreach ((string id, string file, string operation) in rows)
        {
            JsonElement declared = Assert.Single(
                table.RootElement.GetProperty("rows").EnumerateArray(),
                r => r.GetProperty("id").GetString() == id
            );
            Assert.Equal("benchmark.jbig2", declared.GetProperty("corpus").GetString());
            Assert.Equal("pdfium", declared.GetProperty("native").GetString());
            Assert.Equal(operation, declared.GetProperty("operation").GetString());
            Assert.Equal("exact", declared.GetProperty("compare").GetString());
            Assert.Empty(declared.GetProperty("options").EnumerateObject());
            Assert.Equal(2.0, declared.GetProperty("bar").GetDouble());

            string path = VerificationAssets.Path("conformance/jbig2/cases/" + file);
            using PixelBuffer page = registry.DecodeToBuffer(
                ByteSource.FromMemory(File.ReadAllBytes(path)),
                target: PixelFormat.Rgba8
            );
            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == id);
            Assert.False(row.TakesOptions);
            RowResult result = await row.RunAsync(inputs, "{}", 0, 1, TextWriter.Null);

            Assert.Single(result.PassesMs);
            Assert.Null(result.BytesOut);
            Assert.Equal(Checksum.Of([page]), result.Checksum);
            Jbig2InputKind kind = Jbig2Inputs.KindOf(File.ReadAllBytes(path));
            byte[][] others = [.. inputs.Where(input => Jbig2Inputs.KindOf(input) != kind)];
            Assert.Equal(2, others.Length);
            await Assert.ThrowsAsync<InvalidDataException>(() => row.RunAsync(others, "{}", 0, 1, TextWriter.Null));
        }
    }

    // A small mosaic of the commit gate's corpus.
    internal static string RawFile =>
        Darkraise.Imaging.Testing.VerificationAssets.Path("conformance/raw-dng/cases/demosaic-rggb.dng");

    [Fact]
    public async Task The_raw_row_is_declared_and_runs()
    {
        using JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath()));
        JsonElement declared = Assert.Single(
            table.RootElement.GetProperty("rows").EnumerateArray(),
            r => r.GetProperty("id").GetString() == "raw.dng-ahd"
        );
        Assert.Equal("benchmark.raw", declared.GetProperty("corpus").GetString());
        Assert.Equal("libraw", declared.GetProperty("native").GetString());
        Assert.Equal("dng-ahd", declared.GetProperty("operation").GetString());
        Assert.Equal("self", declared.GetProperty("compare").GetString());
        Assert.Empty(declared.GetProperty("options").EnumerateObject());
        Assert.Equal(2.0, declared.GetProperty("bar").GetDouble());

        BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "raw.dng-ahd");
        Assert.False(row.TakesOptions);
        byte[] file = File.ReadAllBytes(RawFile);
        RowResult once = await row.RunAsync([file], "{}", 0, 2, TextWriter.Null);
        RowResult twice = await row.RunAsync([file, file], "{}", 0, 1, TextWriter.Null);

        Assert.Equal(2, once.PassesMs.Length);
        Assert.Null(once.BytesOut);
        Assert.Matches("^[0-9a-f]{16}$", once.Checksum);
        Assert.NotEqual(once.Checksum, twice.Checksum);
    }

    // A CR3, a RAF and a NEF of a few rows, in that order.
    internal static byte[][] RawVendorFiles() =>
        [
            RawVendorFile("crx", "canon-powershot-sx70-hs--three-levels"),
            RawVendorFile("fujifilm", "fujifilm-finepix-s5000"),
            RawVendorFile("nikon-sony", "nikon-1-v1"),
        ];

    private static byte[] RawVendorFile(string part, string id)
    {
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }

    [Fact]
    public async Task The_vendor_raw_rows_are_declared_and_read_their_own_files()
    {
        using JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath()));
        byte[][] files = RawVendorFiles();
        foreach ((string kind, byte[] file) in new[] { "cr3", "raf", "nef" }.Zip(files))
        {
            JsonElement declared = Assert.Single(
                table.RootElement.GetProperty("rows").EnumerateArray(),
                r => r.GetProperty("id").GetString() == "raw." + kind
            );
            Assert.Equal("benchmark.raw-vendor", declared.GetProperty("corpus").GetString());
            Assert.Equal("libraw", declared.GetProperty("native").GetString());
            Assert.Equal("decode." + kind, declared.GetProperty("operation").GetString());
            Assert.Equal("self", declared.GetProperty("compare").GetString());
            Assert.Empty(declared.GetProperty("options").EnumerateObject());
            Assert.Equal(2.0, declared.GetProperty("bar").GetDouble());

            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "raw." + kind);
            Assert.False(row.TakesOptions);
            RowResult all = await row.RunAsync(files, "{}", 0, 1, TextWriter.Null);
            RowResult one = await row.RunAsync([file], "{}", 0, 1, TextWriter.Null);

            Assert.Single(all.PassesMs);
            Assert.Null(all.BytesOut);
            Assert.Equal(one.Checksum, all.Checksum);
            byte[][] others = [.. files.Where(other => other != file)];
            await Assert.ThrowsAsync<InvalidDataException>(() => row.RunAsync(others, "{}", 0, 1, TextWriter.Null));
        }
    }

    [Fact]
    public async Task Simple_rows_are_declared_and_run()
    {
        string[] ids =
        [
            "bmp.decode",
            "bmp.encode",
            "tga.decode",
            "tga.encode",
            "pnm.decode",
            "pnm.encode",
            "qoi.decode",
            "qoi.encode",
        ];
        using (JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath())))
        {
            JsonElement[] rows = [.. table.RootElement.GetProperty("rows").EnumerateArray()];
            foreach (string id in ids)
            {
                JsonElement row = Assert.Single(rows, r => r.GetProperty("id").GetString() == id);
                Assert.Equal("benchmark.simple", row.GetProperty("corpus").GetString());
                Assert.Equal("simple", row.GetProperty("native").GetString());
                // run.py starts a native with the operation and wants its row named simple.<operation>.
                Assert.Equal($"{id[4..]}.{id[..3]}", row.GetProperty("operation").GetString());
                Assert.Equal("exact", row.GetProperty("compare").GetString());
                string[] options =
                [
                    .. row.GetProperty("options").EnumerateObject().Select(o => $"{o.Name}={o.Value.GetString()}"),
                ];
                Assert.Equal(id == "qoi.encode" ? ["checksum=bytes"] : [], options);
                Assert.Equal(2.0, row.GetProperty("bar").GetDouble());
                Assert.False(row.GetProperty("gated").GetBoolean());
            }
            Assert.Equal(111, rows.Count(r => !ids.Contains(r.GetProperty("id").GetString())));
            JsonElement native = table.RootElement.GetProperty("natives").GetProperty("simple");
            Assert.Equal("tools/benchmarks/simple_bench.c", native.GetProperty("source").GetString());
            Assert.False(native.TryGetProperty("lossy", out _));
        }

        // One image in the four formats; every row must read only its own file.
        using PixelBuffer image = WebPFrame(0, alpha: false);
        byte[][] files = SimpleFiles(image);
        Assert.Equal(
            [SimpleFormat.Bmp, SimpleFormat.Tga, SimpleFormat.Pnm, SimpleFormat.Qoi],
            files.Select(SimpleInputs.FormatOf)
        );
        Assert.Equal(4, files.Select(file => file.Length).Distinct().Count());
        List<byte[]> inputs = [files[3], files[2], files[1], files[0]];
        string expected = Checksum.Of([image]);
        string[] formats = ["bmp", "tga", "pnm", "qoi"];

        foreach (string id in ids)
        {
            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == id);
            Assert.Equal(id == "qoi.encode", row.TakesOptions);
            RowResult result = await row.RunAsync(inputs, "{}", 0, 1, TextWriter.Null);
            Assert.Single(result.PassesMs);
            Assert.Equal(expected, result.Checksum);
            if (id.EndsWith(".encode", StringComparison.Ordinal))
            {
                Assert.NotNull(result.BytesOut);
                Assert.Equal([(long)files[Array.IndexOf(formats, id[..3])].Length], result.BytesOut);
            }
            else
            {
                Assert.Null(result.BytesOut);
            }
        }

        BenchRow qoi = Assert.Single(BenchCommand.DefaultRows, r => r.Id == "qoi.encode");
        RowResult bytes = await qoi.RunAsync(inputs, """{"checksum":"bytes"}""", 0, 1, TextWriter.Null);
        ulong hash = 0xcbf29ce484222325;
        foreach (byte b in files[3])
            hash = unchecked((hash ^ b) * 0x100000001b3);
        Assert.Equal(hash.ToString("x16", CultureInfo.InvariantCulture), bytes.Checksum);
        Assert.NotEqual(expected, bytes.Checksum);
        Assert.NotNull(bytes.BytesOut);
        Assert.Equal([(long)files[3].Length], bytes.BytesOut);
        Assert.False(QoiEncodeRow.ChecksumsBytes("{}"));
        Assert.Throws<BenchUsageException>(() => QoiEncodeRow.ChecksumsBytes("""{"checksum":"pixels"}"""));
        Assert.Throws<BenchUsageException>(() => QoiEncodeRow.ChecksumsBytes("""{"checksum":"bytes","more":1}"""));

        foreach (SimpleFormat format in Enum.GetValues<SimpleFormat>())
            Assert.Same(files[(int)format], Assert.Single(SimpleInputs.Select(inputs, format)));
        InvalidDataException none = Assert.Throws<InvalidDataException>(() =>
            SimpleInputs.Select([files[0], files[2], files[3]], SimpleFormat.Tga)
        );
        Assert.Equal("no tga input", none.Message);
    }

    // One image as benchmark.simple holds a photograph: a 24-bit BMP, a 24-bit run-length TGA with a top-left origin,
    // a raw PPM and a 3-channel sRGB QOI, in that order.
    internal static byte[][] SimpleFiles(PixelBuffer rgba)
    {
        using var rgb = PixelBuffer.Allocate(rgba.Width, rgba.Height, PixelFormat.Rgb8);
        PixelConverter.ConvertRows(
            PixelFormat.Rgba8,
            rgba.GetPlane(0).Span,
            rgba.GetStride(0),
            PixelFormat.Rgb8,
            rgb.GetPlane(0).Span,
            rgb.GetStride(0),
            rgba.Width,
            rgba.Height
        );
        var registry = CodecRegistry.CreateDefault();
        byte[] Encode(string id, PixelBuffer frame, EncoderOptions options)
        {
            using var stream = new MemoryStream();
            registry.Encode(id, [new EncodeFrame(frame)], stream, options);
            return stream.ToArray();
        }

        return
        [
            Encode("bmp", rgba, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }),
            Encode("tga", rgba, new TgaEncoderOptions { Kind = TgaKind.TrueColor24, Rle = true }),
            Encode("pnm", rgb, new PnmEncoderOptions { Format = PnmFormat.Ppm }),
            Encode("qoi", rgb, new QoiEncoderOptions()),
        ];
    }

    // A 24x16 opaque gradient, or one with a transparent pixel; seed varies the colours.
    private static PixelBuffer WebPFrame(int seed, bool alpha)
    {
        var frame = PixelBuffer.Allocate(24, 16, PixelFormat.Rgba8);
        for (int y = 0; y < 16; y++)
        {
            Span<byte> line = frame.GetRow(0, y);
            for (int x = 0; x < 24; x++)
            {
                line[x * 4] = (byte)((x * 10) + (seed * 40));
                line[(x * 4) + 1] = (byte)(y * 15);
                line[(x * 4) + 2] = (byte)((x + y) * 5);
                line[(x * 4) + 3] = (byte)(alpha && x == 3 && y == 5 ? 0 : 255);
            }
        }
        return frame;
    }

    private static byte[] WebPEncode(IEnumerable<PixelBuffer> frames, bool lossless)
    {
        using var stream = new MemoryStream();
        new WebPCodec().Encode(
            [.. frames.Select(f => new EncodeFrame(f, TimeSpan.FromMilliseconds(100)))],
            stream,
            new WebPEncoderOptions
            {
                Lossless = lossless,
                Quality = 75,
                Effort = 4,
            },
            CancellationToken.None
        );
        return stream.ToArray();
    }

    [Fact]
    public void Rows_refuse_a_16_bit_input()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = [Encode(registry, PixelBuffer.Allocate(2, 2, PixelFormat.Rgba16))];

        var decode = Assert.Throws<InvalidDataException>(() => PngDecodeRow.Run(registry, inputs, 1, 1));
        var encode = Assert.Throws<InvalidDataException>(() => PngEncodeRow.Run(registry, inputs, 1, 1));

        Assert.Equal("input 0: only 8-bit samples are supported", decode.Message);
        Assert.Equal("input 0: only 8-bit samples are supported", encode.Message);
    }

    [Fact]
    public void Encode_DifferentEncoder_GivesDifferentChecksum()
    {
        var registry = CodecRegistry.CreateDefault();
        byte[] rgb = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 170, 180];
        byte[] grey = [5, 200, 77, 255];
        List<byte[]> inputs = [Fixture(3, 2, colorType: 2, rgb), Fixture(2, 2, colorType: 0, grey)];
        byte[] rgbAsRgba = [.. rgb.Chunk(3).SelectMany(p => new byte[] { p[0], p[1], p[2], 255 })];
        byte[] greyAsRgba = [.. grey.SelectMany(g => new byte[] { g, g, g, 255 })];

        RowResult plain = PngEncodeRow.Run(registry, inputs, 0, 1);
        RowResult altered = PngEncodeRow.Run(
            registry,
            inputs,
            0,
            1,
            (buffer, stream) =>
            {
                using PixelBuffer copy = Copy(buffer);
                copy.GetRow(0, 0)[0] ^= 0xFF;
                registry.Encode("png", [new EncodeFrame(copy)], stream, PngEncodeRow.Options);
            }
        );

        Assert.Equal(Fnv1a((3, 2, rgbAsRgba), (2, 2, greyAsRgba)), plain.Checksum);
        Assert.Equal(Fnv1a((3, 2, Flipped(rgbAsRgba)), (2, 2, Flipped(greyAsRgba))), altered.Checksum);
        Assert.NotEqual(plain.Checksum, altered.Checksum);
        Assert.NotNull(plain.BytesOut);
        Assert.Equal([.. inputs.Select(input => IndependentEncodeLength(registry, input))], plain.BytesOut);
    }

    private static byte[] Fixture(int width, int height, int colorType, byte[] samples)
    {
        int rowBytes = samples.Length / height;
        byte[] raw = [.. Enumerable.Range(0, height).SelectMany(y => samples.Skip(y * rowBytes).Take(rowBytes).Prepend((byte)0))];
        return PngFixture.File(
            PngFixture.Ihdr(width, height, 8, colorType),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(raw)),
            PngFixture.Iend()
        );
    }

    private static byte[] Flipped(byte[] pixels)
    {
        byte[] copy = [.. pixels];
        copy[0] ^= 0xFF;
        return copy;
    }

    private static PixelBuffer Copy(PixelBuffer source)
    {
        var copy = PixelBuffer.Allocate(source.Width, source.Height, source.Format);
        for (int y = 0; y < source.Height; y++)
            source.GetRow(0, y)[..(source.Width * 4)].CopyTo(copy.GetRow(0, y));
        return copy;
    }

    private static long EncodedLength(CodecRegistry registry, byte[] input, PngEncoderOptions options)
    {
        using var source = ByteSource.FromMemory(input);
        using PixelBuffer decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
        using var stream = new MemoryStream();
        registry.Encode("png", [new EncodeFrame(decoded)], stream, options);
        return stream.Length;
    }

    [Fact]
    public async Task Orm_rows_are_declared_and_managed()
    {
        string[] ids =
        [
            .. new[] { "coldstart", "bykey", "list", "list-tracked", "page", "projection", "insert" }.Select(op =>
                "data.postgres.orm." + op
            ),
        ];
        using (JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(RowsJsonPath())))
        {
            JsonElement[] rows = [.. table.RootElement.GetProperty("rows").EnumerateArray()];
            foreach (string id in ids)
            {
                JsonElement row = Assert.Single(rows, r => r.GetProperty("id").GetString() == id);
                Assert.False(row.TryGetProperty("managed", out _), id);
            }
        }

        var listed = new StringWriter();
        Assert.Equal(0, BenchCommand.Run(["list"], listed, TextWriter.Null));
        string[] lines = listed.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.All(ids, id => Assert.Contains(id, lines));

        // The bykey runner's check, fed by a cache tagged with a context type of this test only: a miss in a warm-up pass
        // passes, a miss in a timed pass fails the row naming it.
        string context = "Darkraise.Tests.Benchmarks.Orm" + Guid.NewGuid().ToString("N");
        var cache = new Darkraise.Data.Query.QueryCache(context);
        using Darkraise.Data.Testing.Query.QueryShop shop = Darkraise.Data.Testing.Query.QueryShop.Offline();
        using var counters = new QueryCacheCounters(context);
        int age = 0;
        Func<Task> Lookup(Darkraise.Data.Query.TerminalOperator terminal) =>
            () =>
            {
                age++;
                cache.GetOrAdd(
                    shop.Patrons.Where(p => p.Age > age).Expression,
                    terminal,
                    static (_, _) => new Darkraise.Data.Query.QueryText("SELECT 1", [], new object(), null),
                    out _
                );
                return Task.CompletedTask;
            };

        TimedPasses timed = await counters.TimeAsync(
            1,
            2,
            () => Task.CompletedTask,
            Lookup(Darkraise.Data.Query.TerminalOperator.ToList)
        );
        Assert.Equal(2, timed.PassesMs.Length);
        Assert.Equal((2L, 1L), counters.Read());

        int pass = 0;
        Func<Task> missesOnTheSecondTimedPass = () =>
            Lookup(++pass == 3 ? Darkraise.Data.Query.TerminalOperator.Count : Darkraise.Data.Query.TerminalOperator.ToList)();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            counters.TimeAsync(1, 2, () => Task.CompletedTask, missesOnTheSecondTimedPass)
        );
        Assert.Equal(
            "timed pass 2 recorded 1 query cache miss(es): every timed lookup must find its SQL text in the cache",
            failure.Message
        );
    }

    private static string RowsJsonPath()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json");
    }

    private static long IndependentEncodeLength(CodecRegistry registry, byte[] input) =>
        EncodedLength(registry, input, PngEncodeRow.Options);

    private static string Fnv1a(params (int Width, int Height, byte[] Rgba)[] images)
    {
        ulong hash = 0xcbf29ce484222325;
        foreach ((int width, int height, byte[] rgba) in images)
        {
            byte[] header = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(header, width);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
            foreach (byte b in header.Concat(rgba))
                hash = unchecked((hash ^ b) * 0x100000001b3);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Dataset_rows_are_deterministic()
    {
        for (int i = 0; i < BenchDataset.RowCount; i++)
        {
            BenchCustomer a = BenchDataset.Row(i);
            BenchCustomer b = BenchDataset.Row(i);
            Assert.Equal(i + 1, a.Id);
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Email, b.Email);
            Assert.Equal(a.Country, b.Country);
            Assert.Equal(a.IsActive, b.IsActive);
            Assert.Equal(a.Visits, b.Visits);
            Assert.Equal(a.Balance, b.Balance);
            Assert.Equal(a.Score, b.Score);
            Assert.Equal(a.Created, b.Created);
            Assert.Equal(a.ExternalId, b.ExternalId);
            Assert.Equal(a.Notes, b.Notes);
        }
    }

    [Fact]
    public void Dataset_values_meet_the_generator_rules()
    {
        Assert.Equal(BenchDataset.CountryCount, BenchDataset.Countries.Count);
        Assert.All(BenchDataset.Countries, country => Assert.Equal(2, country.Length));
        int active = 0;
        for (int i = 0; i < BenchDataset.RowCount; i++)
        {
            BenchCustomer row = BenchDataset.Row(i);
            AssertText(row.Name, 64);
            AssertText(row.Email, 128);
            Assert.Contains(row.Country, BenchDataset.Countries);
            Assert.True(double.IsFinite(row.Score));
            Assert.False(double.IsNegative(row.Score) && row.Score == 0, "negative zero");
            Assert.Equal(DateTimeKind.Utc, row.Created.Kind);
            Assert.Equal(0, row.Created.Ticks % TimeSpan.TicksPerMillisecond);
            Assert.True(row.Balance.Scale <= 2, $"scale {row.Balance.Scale}");
            Assert.True(Math.Abs(row.Balance) < 10_000_000_000_000_000m);
            if ((i + 1) % 3 == 0)
                Assert.Null(row.Notes);
            else
                AssertText(row.Notes!, 256);
            if (row.IsActive)
                active++;
        }

        Assert.Equal(7_500, active);
    }

    [Fact]
    public void Every_fixed_page_is_full()
    {
        var activeByCountry = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < BenchDataset.RowCount; i++)
        {
            BenchCustomer row = BenchDataset.Row(i);
            if (row.IsActive)
                activeByCountry[row.Country] = activeByCountry.GetValueOrDefault(row.Country) + 1;
        }

        for (int i = 0; i < 100; i++)
        {
            (string country, int page) = BenchDataset.Page(i);
            Assert.Contains(country, BenchDataset.Countries);
            Assert.True(page >= 0, $"page {page}");
            Assert.True(
                activeByCountry.GetValueOrDefault(country) >= (page + 1) * 50,
                $"Page({i}) = ({country}, {page}) is not full"
            );
        }
    }

    [Fact]
    public void Keys_and_starts_are_in_range()
    {
        for (int i = 0; i < 1000; i++)
            Assert.InRange(BenchDataset.Key(i), 1, 10_000);
        for (int i = 0; i < 20; i++)
            Assert.InRange(BenchDataset.Start(i), 1, 9_001);
        for (int b = 0; b < 10; b++)
        {
            for (int k = 0; k < 100; k++)
                Assert.Equal(b * 100 + k + 1, BenchDataset.InsertRow(b, k).Id);
        }
    }

    [Fact]
    public void Row_checksum_matches_the_spec_bytes()
    {
        var checksum = new RowChecksum();
        checksum.Add((long?)null);
        checksum.Add((int?)null);
        checksum.Add((bool?)null);
        checksum.Add((double?)null);
        checksum.Add((decimal?)null);
        checksum.Add((string?)null);
        checksum.Add((DateTime?)null);
        checksum.Add((Guid?)null);
        checksum.Add((byte[]?)null);
        checksum.Add(long.MinValue);
        checksum.Add(7);
        checksum.Add(true);
        checksum.Add(-0.25);
        checksum.Add(1.50m);
        checksum.Add("ü€");
        checksum.Add(new DateTime(638000000000000000L, DateTimeKind.Utc));
        checksum.Add(new Guid("00112233-4455-6677-8899-aabbccddeeff"));

        byte[][] expected =
        [
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x00],
            [0x01, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
            [0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x07],
            [0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01],
            [0x01, 0xBF, 0xD0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
            [0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0F],
            [0x01, 0x00, 0x00, 0x00, 0x05, 0xC3, 0xBC, 0xE2, 0x82, 0xAC],
            [0x01, 0x08, 0xDA, 0xA1, 0x9E, 0xA6, 0xB3, 0x00, 0x00],
            [0x01, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF],
        ];
        ulong hash = 0xcbf29ce484222325;
        foreach (byte b in expected.SelectMany(bytes => bytes))
            hash = unchecked((hash ^ b) * 0x100000001b3);

        Assert.Equal(hash.ToString("x16", CultureInfo.InvariantCulture), checksum.ToHex());
    }

    [Fact]
    public void Row_checksum_mixes_an_array_eight_bytes_at_a_time()
    {
        var checksum = new RowChecksum();
        checksum.Add([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);

        ulong hash = 0xcbf29ce484222325;
        foreach (ulong part in new ulong[] { 1, 0, 0, 0, 10, 0x0807060504030201, 9, 10 })
            hash = unchecked((hash ^ part) * 0x100000001b3);
        Assert.Equal(hash.ToString("x16", CultureInfo.InvariantCulture), checksum.ToHex());
    }

    [Fact]
    public void Blobs_differ_and_have_the_size_of_the_row()
    {
        BenchBlob[] blobs = [.. Enumerable.Range(0, BenchDataset.BlobCount).Select(BenchDataset.Blob)];

        Assert.Equal(16, blobs.Length);
        Assert.Equal(Enumerable.Range(1, 16).Select(id => (long)id), blobs.Select(blob => blob.Id));
        Assert.All(blobs, blob => Assert.Equal(64 * 1024, blob.Content.Length));
        Assert.Equal(16, blobs.Select(blob => Convert.ToHexString(blob.Content)).Distinct().Count());
    }

    [Fact]
    public void Row_checksum_is_value_canonical()
    {
        Assert.Equal(Single((ref RowChecksum c) => c.Add(1.5m)), Single((ref RowChecksum c) => c.Add(1.50m)));
        string utc = Single((ref RowChecksum c) => c.Add(new DateTime(638000000000000000L, DateTimeKind.Utc)));
        Assert.Equal(utc, Single((ref RowChecksum c) => c.Add(new DateTime(638000000000000000L, DateTimeKind.Local))));
        Assert.Equal(utc, Single((ref RowChecksum c) => c.Add(new DateTime(638000000000000000L, DateTimeKind.Unspecified))));
        Assert.NotEqual(Single((ref RowChecksum c) => c.Add((long?)null)), Single((ref RowChecksum c) => c.Add(0L)));
    }

    [Fact]
    public void Dataset_checksum_regression()
    {
        var all = new RowChecksum();
        for (int i = 0; i < BenchDataset.RowCount; i++)
            all.AddCustomer(BenchDataset.Row(i));
        Assert.Equal("979e29c14393087e", all.ToHex());

        Assert.Equal("1c4f1861aea113b5", RowChecksum.Expected("orm.coldstart", "{}"));
        Assert.Equal("1f8ff63530e3bdb9", RowChecksum.Expected("orm.bykey", "{\"lookups\":1000}"));
        Assert.Equal("9b37cfcd06ffc4ff", RowChecksum.Expected("orm.list", ListOptions));
        Assert.Equal("9b37cfcd06ffc4ff", RowChecksum.Expected("orm.list-tracked", ListOptions));
        Assert.Equal("492083709727f3b3", RowChecksum.Expected("orm.page", "{\"pageSize\":50,\"pages\":100}"));
        Assert.Equal("460304a72b2d303d", RowChecksum.Expected("orm.projection", ListOptions));
        Assert.Equal("38a0a2de2f97c5a4", RowChecksum.Expected("orm.insert", InsertOptions));
        Assert.Equal("56dd32974ffa72d8", RowChecksum.Expected("orm.update", InsertOptions));
        Assert.Equal("a74e029953876a6a", RowChecksum.Expected("orm.projection-wide", ListOptions));
        Assert.Equal("40f1406a63eb752d", RowChecksum.Expected("orm.blob", "{\"rows\":16,\"queries\":20}"));
        Assert.Equal("1f8ff63530e3bdb9", RowChecksum.Expected("driver.bykey", "{\"lookups\":1000}"));
        Assert.Equal("9b37cfcd06ffc4ff", RowChecksum.Expected("driver.list", ListOptions));
        Assert.Equal("38a0a2de2f97c5a4", RowChecksum.Expected("driver.insert", InsertOptions));

        Assert.NotEqual(RowChecksum.Expected("orm.list", ListOptions), RowChecksum.Expected("orm.projection", ListOptions));
        var bykey = new RowChecksum();
        for (int i = 0; i < 1000; i++)
            bykey.AddCustomer(BenchDataset.Row((int)BenchDataset.Key(i) - 1));
        Assert.Equal(bykey.ToHex(), RowChecksum.Expected("orm.bykey", "{\"lookups\":1000}"));
    }

    [Fact]
    public void Row_checksum_does_not_allocate()
    {
        BenchCustomer row = BenchDataset.Row(1);
        var checksum = new RowChecksum();
        checksum.AddCustomer(row);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            checksum.AddCustomer(row);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(before, after);
    }

    private const string ListOptions = "{\"rows\":1000,\"queries\":20}";
    private const string InsertOptions = "{\"batch\":100,\"batches\":10}";

    private delegate void ChecksumStep(ref RowChecksum checksum);

    private static string Single(ChecksumStep step)
    {
        var checksum = new RowChecksum();
        step(ref checksum);
        return checksum.ToHex();
    }

    private static void AssertText(string value, int maxLength)
    {
        Assert.NotNull(value);
        Assert.InRange(value.Length, 1, maxLength);
        Assert.Equal(value.Trim(), value);
        foreach (char c in value)
            Assert.False(char.IsSurrogate(c), $"surrogate in {value}");
    }

    private static List<byte[]> Inputs(CodecRegistry registry) =>
        [Encode(registry, Generated(7, 5, varyAlpha: false)), Encode(registry, Generated(16, 16, varyAlpha: true))];

    private static PixelBuffer Generated(int width, int height, bool varyAlpha)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                for (int channel = 0; channel < 3; channel++)
                    row[(x * 4) + channel] = (byte)((x * 31) + (y * 17) + (channel * 7));
                row[(x * 4) + 3] = varyAlpha ? (byte)((x * 13) + y) : (byte)255;
            }
        }

        return buffer;
    }

    private static byte[] Encode(CodecRegistry registry, PixelBuffer buffer)
    {
        using (buffer)
        {
            using var stream = new MemoryStream();
            // Forced, so a fixture keeps its RGBA form and depth now that default options choose the smallest form.
            var options = new PngEncoderOptions
            {
                ColorType = PngColorType.Rgba,
                BitDepth = buffer.Format.SampleType == SampleType.UInt16 ? 16 : 8,
            };
            registry.Encode("png", [new EncodeFrame(buffer)], stream, options);
            return stream.ToArray();
        }
    }

    private static string DecodedChecksum(CodecRegistry registry, List<byte[]> inputs)
    {
        List<PixelBuffer> decoded = [];
        try
        {
            foreach (byte[] input in inputs)
            {
                using var source = ByteSource.FromMemory(input);
                decoded.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8));
            }

            return Checksum.Of(decoded);
        }
        finally
        {
            foreach (PixelBuffer buffer in decoded)
                buffer.Dispose();
        }
    }

    private static PixelBuffer Image(string size) =>
        size switch
        {
            "1x1" => Filled(1, 1, [0x01, 0x02, 0x03, 0x04]),
            "2x1" => Filled(2, 1, [0x0a, 0x14, 0x1e, 0x28, 0x32, 0x3c, 0x46, 0x50]),
            "1x2" => Filled(1, 2, [0x0a, 0x14, 0x1e, 0x28, 0x32, 0x3c, 0x46, 0x50]),
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null),
        };

    private static PixelBuffer Filled(int width, int height, byte[] bytes)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            bytes.AsSpan(y * width * 4, width * 4).CopyTo(buffer.GetRow(0, y));
        return buffer;
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchTimingCollectionDefinition
{
    public const string Name = "BenchTiming";
}

// GC.GetTotalAllocatedBytes is process-wide: a test beside it would add its allocations to the pass count.
[Collection(BenchTimingCollectionDefinition.Name)]
public sealed class BenchTimingTests
{
    [Fact]
    public async Task TimeAsync_counts_only_timed_passes()
    {
        int setups = 0;
        byte[]? held = null;
        TimedPasses timed = await BenchProtocol.TimeAsync(
            2,
            3,
            () =>
            {
                setups++;
                held = new byte[1_000_000];
                return Task.CompletedTask;
            },
            () =>
            {
                for (int i = 0; i < 10; i++)
                    held = new byte[1_000];
                return Task.CompletedTask;
            }
        );

        Assert.NotNull(held);
        Assert.Equal(3, timed.PassesMs.Length);
        Assert.Equal(5, setups);
        Assert.InRange(timed.AllocatedBytes, 30_000, 999_999);
        Assert.Equal(2, timed.WarmupMs.Length);

        var clock = Stopwatch.StartNew();
        var calls = new List<TimeSpan>();
        TimedPasses floored = await BenchProtocol.TimeAsync(
            1,
            1,
            null,
            async () =>
            {
                calls.Add(clock.Elapsed);
                await Task.Delay(10);
            },
            TimeSpan.FromMilliseconds(200)
        );

        Assert.Single(floored.PassesMs);
        Assert.True(calls.Count >= 2, $"{calls.Count} calls");
        Assert.True(calls[^1] >= TimeSpan.FromMilliseconds(200), $"first timed pass at {calls[^1]}");
        Assert.Equal(calls.Count - 1, floored.WarmupMs.Length);
        Assert.All(floored.WarmupMs, pass => Assert.InRange(pass, 5, clock.Elapsed.TotalMilliseconds));
    }

    [Fact]
    public async Task TimeAsync_reads_the_processor_time_at_the_end_of_each_warmup_pass()
    {
        double Used() => Environment.CpuUsage.TotalTime.TotalMilliseconds;
        double start = Used();
        TimedPasses timed = await BenchProtocol.TimeAsync(
            3,
            1,
            null,
            () =>
            {
                double from = Used();
                while (Used() - from < 20) { }
                return Task.CompletedTask;
            }
        );

        Assert.Equal(3, timed.WarmupCpuMs.Length);
        Assert.InRange(timed.WarmupCpuMs[0], start + 20, timed.WarmupCpuMs[1] - 20);
        Assert.InRange(timed.WarmupCpuMs[1], start + 40, timed.WarmupCpuMs[2] - 20);
        Assert.InRange(timed.WarmupCpuMs[2], start + 60, Used() - 20);
    }
}
