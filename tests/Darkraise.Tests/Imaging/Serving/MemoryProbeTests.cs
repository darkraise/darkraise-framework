using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.Imaging.Tests.Codecs.Jbig2;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Serving;

// Spec section 4's measure (A8) and the decoder table it fills: serving-memory.json holds each format's allowance,
// divisor and null-frame behaviour, measured by Measure_serving_memory and checked here against fresh probe runs.
// Each probe is a child process of up to about 1.5 GB; run beside the suite's parallel classes, two of them took the
// capped core run past its 6 GB.
[Collection(ServingMemoryGroup.Name)]
[Trait("Category", "ServingMemory")]
public sealed class MemoryProbeTests
{
    private const long Mib = 1024 * 1024;
    private const long Slack = 64 * 1024;
    private const long ShareSlack = 4 * Mib;

    [Fact]
    public void Calibration_counts_rentals_once_and_sees_plain_arrays()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        MemoryProbeResult result = MemoryProbeRunner.Run("calibrate");

        Assert.Equal("ok", result.Outcome);
        Assert.InRange(result.DetailNumber("byteRentPeak"), Mib - Slack, Mib + Slack);
        Assert.InRange(result.DetailNumber("byteAfterReturn"), -Slack, Slack);
        Assert.InRange(result.DetailNumber("uintRentPeak"), Mib - Slack, Mib + Slack);
        Assert.InRange(result.DetailNumber("uintAfterReturn"), -Slack, Slack);
        Assert.True(result.DetailNumber("plainPeak") >= 8 * Mib, $"plain array peak {result.DetailNumber("plainPeak")}");
    }

    public static TheoryData<string> DecodeVariants => [.. Variants.Keys];

    private static readonly string[] AnimatedIds = ["gif", "png", "webp"];

    public static TheoryData<string> AnimatedFormats => [.. AnimatedIds];

    [Theory]
    [MemberData(nameof(DecodeVariants))]
    public void Decode_peaks_fit_the_share(string variant)
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        Variant v = Variants[variant];
        JsonObject row = DecoderRow(v.FormatId);
        long divisor = (long)row["divisor"]!;
        long units = (long?)row["unitsPerByte"] ?? 1;
        using var temp = new TempDirectory();
        string file = v.Write(temp.Path, v.Width, v.Height);

        MemoryProbeResult result = Probe(file, divisor, units);

        Assert.Equal("ok", result.Outcome);
        long required = result.DetailNumber("required");
        long held = divisor * required / units;
        long share = held + ShareSlack;
        Assert.Equal(share, result.DetailNumber("share"));
        long rowBytes = result.DetailNumber("storedWidth") * result.DetailNumber("bytesPerPixel");
        long allowance = (long)row["fixedBytes"]! + (long)row["rowMultiple"]! * rowBytes;
        long sourceBytes = result.DetailNumber("sourceBytes");
        // The allowance is fitted to one run's peaks, and runs of the same file differ by some 15 KiB.
        long bound = held + allowance + sourceBytes + Slack;
        Assert.True(
            result.Peak <= bound,
            $"{variant}: peak {result.Peak} above required x divisor / units {held} + allowance {allowance} + source {sourceBytes} + slack {Slack}"
        );
    }

    [Theory]
    [MemberData(nameof(AnimatedFormats))]
    public void Decoders_stop_at_a_null_frame(string formatId)
    {
        JsonObject row = DecoderRow(formatId);
        JsonObject recorded = row["nullFrame"]!.AsObject();
        using var temp = new TempDirectory();
        string file = WriteAnimation(temp.Path, formatId, frames: 20, side: 64);

        NullFrameRun run = NullFrame(file);

        Assert.Equal((long)recorded["framesDecoded"]!, run.FramesDecoded);
        Assert.Equal((long)recorded["charged"]!, run.ChargedAtTwo);
        if ((bool)row["stopsAtNullFrame"]!)
        {
            Assert.Equal(2, run.FramesDecoded);
            Assert.True(run.ChargedAtTwo <= run.ChargedAtOne + 2 * run.PerFrame + 4096, $"{formatId} charged {run.ChargedAtTwo}");
        }
        else
        {
            Assert.Equal(20, run.FramesDecoded);
        }
    }

    // Writes tests/assets/verification/serving-memory.json from fresh probe runs (Task 1, step 3.4). Opt-in: it runs
    // every fit size of every variant. A format keeps its committed divisor and units, which no probe run measures, and the
    // allowance is fitted beside them, as Decode_peaks_fit_the_share checks it.
    [Fact]
    public void Measure_serving_memory()
    {
        string? output = Environment.GetEnvironmentVariable("DARKRAISE_SERVING_MEMORY_OUT");
        Assert.SkipUnless(output is not null, "Set DARKRAISE_SERVING_MEMORY_OUT to the file to write.");
        using var temp = new TempDirectory();
        var decoders = new JsonObject();
        foreach (IGrouping<string, KeyValuePair<string, Variant>> format in Variants.GroupBy(p => p.Value.FormatId))
        {
            long fixedBytes = 0;
            long rowMultiple = 0;
            long divisor = Committed(format.Key, "divisor");
            long units = Committed(format.Key, "unitsPerByte");
            var measured = new JsonObject();
            foreach ((string name, Variant v) in format)
            {
                var points = new List<(long RowBytes, long Excess)>();
                var sizes = new JsonArray();
                foreach (int quarter in (int[])[1, 2, 3])
                {
                    string file = v.Write(temp.Path, v.Width * quarter / 4, v.Height * quarter / 4);
                    MemoryProbeResult r = Probe(file, divisor, units);
                    Assert.Equal("ok", r.Outcome);
                    long rowBytes = r.DetailNumber("storedWidth") * r.DetailNumber("bytesPerPixel");
                    long excess = r.Peak - divisor * r.DetailNumber("required") / units - r.DetailNumber("sourceBytes");
                    points.Add((rowBytes, excess));
                    sizes.Add(
                        new JsonObject
                        {
                            ["width"] = r.DetailNumber("storedWidth"),
                            ["required"] = r.DetailNumber("required"),
                            ["peak"] = r.Peak,
                        }
                    );
                }
                long slope = 0;
                for (int i = 1; i < points.Count; i++)
                {
                    double s = (double)(points[i].Excess - points[i - 1].Excess) / (points[i].RowBytes - points[i - 1].RowBytes);
                    slope = Math.Max(slope, (long)Math.Ceiling(s));
                }
                long fixedHere = points.Max(p => p.Excess - slope * p.RowBytes);
                rowMultiple = Math.Max(rowMultiple, slope);
                fixedBytes = Math.Max(fixedBytes, fixedHere);
                measured[name] = sizes;
            }
            var row = new JsonObject
            {
                ["fixedBytes"] = (Math.Max(0, fixedBytes) + 4095) / 4096 * 4096,
                ["rowMultiple"] = rowMultiple,
                ["divisor"] = divisor,
                ["measured"] = measured,
            };
            if (units != 1)
                row.Insert(3, "unitsPerByte", units);
            if (AnimatedIds.Contains(format.Key))
            {
                NullFrameRun run = NullFrame(WriteAnimation(temp.Path, format.Key, frames: 20, side: 64));
                row["stopsAtNullFrame"] = run.FramesDecoded == 2;
                row["nullFrame"] = new JsonObject
                {
                    ["framesDecoded"] = run.FramesDecoded,
                    ["charged"] = run.ChargedAtTwo,
                    ["chargedAtOne"] = run.ChargedAtOne,
                    ["chargedAtTwenty"] = run.ChargedAtTwenty,
                };
            }
            else
            {
                row["stopsAtNullFrame"] = false;
            }
            decoders[format.Key] = row;
        }
        var document = new JsonObject { ["decoders"] = decoders };
        File.WriteAllText(output!, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private static readonly IFormatProvider Culture = System.Globalization.CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, Variant> Variants = new()
    {
        ["jpeg-progressive"] = new("jpeg", 6000, 4000, PixelFormat.Rgb8, new JpegEncoderOptions { Progressive = true }),
        ["jpeg-baseline"] = new("jpeg", 4000, 3000, PixelFormat.Rgb8, new JpegEncoderOptions()),
        ["png-interlaced"] = new("png", 2048, 1536, PixelFormat.Rgba8, new PngEncoderOptions { Interlace = true }),
        ["png"] = new("png", 2048, 1536, PixelFormat.Rgb8, new PngEncoderOptions()),
        ["webp-lossless"] = new("webp", 1024, 768, PixelFormat.Rgba8, new WebPEncoderOptions { Lossless = true }),
        ["webp-lossy"] = new("webp", 2048, 1536, PixelFormat.Rgba8, new WebPEncoderOptions()),
        ["gif-animated"] = new("gif", 1024, 768, PixelFormat.Rgba8, new GifEncoderOptions(), Frames: 4),
        ["bmp"] = new("bmp", 2048, 1536, PixelFormat.Rgba8, new BmpEncoderOptions()),
        ["ico"] = new("ico", 256, 256, PixelFormat.Rgba8, new IcoEncoderOptions()),
        ["cur"] = new("cur", 256, 256, PixelFormat.Rgba8, new CurEncoderOptions()),
        ["tga"] = new("tga", 2048, 1536, PixelFormat.Rgba8, new TgaEncoderOptions()),
        ["pnm"] = new("pnm", 2048, 1536, PixelFormat.Rgb8, new PnmEncoderOptions()),
        ["qoi"] = new("qoi", 2048, 1536, PixelFormat.Rgba8, new QoiEncoderOptions()),
        ["avif"] = new("avif", 1024, 768, PixelFormat.Rgb8, new AvifEncoderOptions { Speed = 9 }),
        ["heic"] = new("heic", 4032, 3024, PixelFormat.Rgb8, new EncoderOptions(), Probe: "serving/heic-probe"),
        ["jpeg2000"] = new("jpeg2000", 2048, 1536, PixelFormat.Rgb8, new Jpeg2000EncoderOptions()),
        ["jpeg2000-lossy"] = new(
            "jpeg2000",
            2048,
            1536,
            PixelFormat.Rgb8,
            new Jpeg2000EncoderOptions { CompressionRatios = [10] }
        ),
        ["jpeg2000-tiled"] = new("jpeg2000", 2048, 1536, PixelFormat.Rgb8, new Jpeg2000EncoderOptions { TileSize = 512 }),
        ["tiff-lzw"] = new("tiff", 2048, 1536, PixelFormat.Rgb8, new TiffEncoderOptions()),
        ["tiff-deflate"] = new(
            "tiff",
            2048,
            1536,
            PixelFormat.Rgba16,
            new TiffEncoderOptions { Compression = TiffCompression.Zip }
        ),
        ["tiff-tiled"] = new("tiff", 2048, 1536, PixelFormat.Rgb8, new EncoderOptions(), Writer: TiledTiff),
        ["tiff-jpeg"] = new(
            "tiff",
            2048,
            1536,
            PixelFormat.Rgb8,
            new EncoderOptions(),
            Writer: image => JpegTiff(image, new JpegEncoderOptions())
        ),
        ["tiff-jpeg-progressive"] = new(
            "tiff",
            2048,
            1536,
            PixelFormat.Rgb8,
            new EncoderOptions(),
            Writer: image => JpegTiff(image, new JpegEncoderOptions { Progressive = true })
        ),
        ["tiff-jpeg-tile"] = new(
            "tiff",
            2048,
            1536,
            PixelFormat.Rgb8,
            new EncoderOptions(),
            Writer: image => JpegTiff(image, new JpegEncoderOptions { Progressive = true }, tiled: true)
        ),
        ["jbig2-blank"] = new("jbig2", 4200, 1024, PixelFormat.Rgb8, new EncoderOptions(), Writer: BlankJbig2),
        ["jbig2-generic"] = new("jbig2", 2480, 3508, PixelFormat.Rgb8, new EncoderOptions(), Writer: GenericJbig2),
        ["jbig2-symbols"] = new("jbig2", 2480, 3508, PixelFormat.Rgb8, new EncoderOptions(), Writer: SymbolsJbig2),
        ["jbig2-contexts"] = new("jbig2", 2480, 3508, PixelFormat.Rgb8, new EncoderOptions(), Writer: ContextsJbig2),
    };

    // Uncompressed tiles of 256 x 256 pixels, which the encoder does not write; the decoder holds a row of them.
    private static byte[] TiledTiff(PixelBuffer image)
    {
        const int Side = 256;
        int bytesPerPixel = image.Format.BytesPerPixel(0);
        var tiles = new List<byte[]>();
        for (int top = 0; top < image.Height; top += Side)
        {
            for (int left = 0; left < image.Width; left += Side)
            {
                var tile = new byte[Side * Side * bytesPerPixel];
                int width = Math.Min(Side, image.Width - left) * bytesPerPixel;
                for (int y = 0; y < Side && top + y < image.Height; y++)
                    image.GetRow(0, top + y).Slice(left * bytesPerPixel, width).CopyTo(tile.AsSpan(y * Side * bytesPerPixel));
                tiles.Add(tile);
            }
        }

        var file = new TiffTestFile();
        file.Add(file.Page(image.Width, 1, samples: bytesPerPixel, photometric: 2))
            .Remove(257)
            .Long(257, (uint)image.Height)
            .Long(322, Side)
            .Long(323, Side)
            .Segments(tiles, tiles: true);
        return file.Build();
    }

    // One strip, or one tile, of 4:2:0 JPEG (compression 7) in YCbCr, which the encoder does not write; the decoder holds
    // the whole decoded segment. A progressive segment's coefficient store comes beside it, which the TIFF codec holds
    // against what the page's charge left of the limit, and a tile's decoded samples beside the page's band, a whole row
    // of tiles, which it counts against the same limit, so the row keeps divisor 1. Every side the probe writes is a
    // multiple of 16, as a tile's is.
    private static byte[] JpegTiff(PixelBuffer image, JpegEncoderOptions options, bool tiled = false)
    {
        using var jpeg = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("jpeg", [new EncodeFrame(image)], jpeg, options);
        var file = new TiffTestFile();
        TiffTestDirectory page = file.Add(file.Page(image.Width, 1, samples: 3, photometric: 6))
            .Remove(257)
            .Long(257, (uint)image.Height)
            .Remove(259)
            .Short(259, 7)
            .Remove(278)
            .Short(530, 2, 2);
        if (tiled)
            page.Long(322, (uint)image.Width).Long(323, (uint)image.Height).Segments([jpeg.ToArray()], tiles: true);
        else
            page.Long(278, (uint)image.Height).Strip(jpeg.ToArray());
        return file.Build();
    }

    // A page of the image's size without a segment to decode, which leaves the band of rows it is delivered in.
    private static byte[] BlankJbig2(PixelBuffer image) =>
        Jbig2TestStream.File(Jbig2TestStream.PageInformation(0, 1, (uint)image.Width, (uint)image.Height));

    // A page of the image's size under one arithmetic region of it, both of which the decoder holds.
    private static byte[] GenericJbig2(PixelBuffer image)
    {
        (uint width, uint height) = ((uint)image.Width, (uint)image.Height);
        return Jbig2TestStream.File(
            Jbig2TestStream.PageInformation(0, 1, width, height),
            Jbig2TestStream.Segment(
                1,
                38,
                1,
                [],
                Jbig2TestStream.Region(width, height, 0, 0, Jbig2TestStream.Or),
                [0, 3, 0xFF, 0xFD, 0xFF, 2, 0xFE, 0xFE, 0xFE],
                [0]
            )
        );
    }

    // The page with a Huffman dictionary of symbols of one pixel, one for every 256 of its own. In a class of the height 1
    // the first is 1 wide and the others change that by 0; their collective bitmap comes uncoded, and two runs export all.
    private static byte[] SymbolsJbig2(PixelBuffer image)
    {
        int count = image.Width * image.Height / 256;
        byte[] coded =
        [
            .. Jbig2CodedBits.Bytes("0" + "10" + new string('0', count - 1) + "111111" + "00000"),
            .. new byte[(count + 7) / 8],
            .. Jbig2CodedBits.Bytes("00000" + "110" + Jbig2CodedBits.Binary((uint)count - 272, 16)),
        ];
        return Jbig2TestStream.File(
            Jbig2TestStream.PageInformation(0, 1, (uint)image.Width, (uint)image.Height),
            Jbig2TestStream.Symbols(1, 1, [], (uint)count, (uint)count, coded)
        );
    }

    // The page with dictionaries that hold no symbol and leave the 65,536 states of their contexts, one for as many pixels.
    private static byte[] ContextsJbig2(PixelBuffer image)
    {
        int count = image.Width * image.Height / 65_536;
        byte[] fields = [2, 0, 3, 0xFF, 0xFD, 0xFF, 2, 0xFE, 0xFE, 0xFE];
        return Jbig2TestStream.File([
            Jbig2TestStream.PageInformation(0, 1, (uint)image.Width, (uint)image.Height),
            .. Enumerable
                .Range(1, count)
                .Select(number => Jbig2TestStream.Segment((uint)number, 0, 1, [], fields, new byte[8], [0])),
        ]);
    }

    private static MemoryProbeResult Probe(string file, long divisor, long units) =>
        MemoryProbeRunner.Run(
            "decode",
            "--source",
            file,
            "--divisor",
            divisor.ToString(Culture),
            "--units-per-byte",
            units.ToString(Culture)
        );

    private static long Committed(string formatId, string value)
    {
        JsonNode table = JsonNode.Parse(File.ReadAllText(VerificationAssets.Path("serving-memory.json")))!;
        return (long?)table["decoders"]?[formatId]?[value] ?? 1;
    }

    private static JsonObject DecoderRow(string formatId)
    {
        JsonNode table = JsonNode.Parse(File.ReadAllText(VerificationAssets.Path("serving-memory.json")))!;
        return table["decoders"]![formatId]!.AsObject();
    }

    private static NullFrameRun NullFrame(string file)
    {
        MemoryProbeResult one = MemoryProbeRunner.Run("decode", "--source", file, "--frames", "--stop-after", "1");
        MemoryProbeResult two = MemoryProbeRunner.Run("decode", "--source", file, "--frames", "--stop-after", "2");
        MemoryProbeResult all = MemoryProbeRunner.Run("decode", "--source", file, "--frames", "--stop-after", "20");
        Assert.Equal("ok", two.Outcome);
        long c1 = one.DetailNumber("charged");
        long c20 = all.DetailNumber("charged");
        return new NullFrameRun(two.DetailNumber("framesDecoded"), c1, two.DetailNumber("charged"), c20, (c20 - c1) / 19);
    }

    private static string WriteAnimation(string directory, string formatId, int frames, int side)
    {
        EncoderOptions options = formatId switch
        {
            "gif" => new GifEncoderOptions(),
            "png" => new PngEncoderOptions(),
            _ => new WebPEncoderOptions { Lossless = true },
        };
        return new Variant(formatId, side, side, PixelFormat.Rgba8, options, frames).Write(directory, side, side);
    }

    private sealed record NullFrameRun(
        long FramesDecoded,
        long ChargedAtOne,
        long ChargedAtTwo,
        long ChargedAtTwenty,
        long PerFrame
    );

    private sealed record Variant(
        string FormatId,
        int Width,
        int Height,
        PixelFormat Format,
        EncoderOptions Options,
        int Frames = 1,
        string? Probe = null,
        Func<PixelBuffer, byte[]>? Writer = null
    )
    {
        private static readonly string[] Extensions = ["jpeg:jpg", "pnm:ppm"];

        // A format the probe cannot encode reads its committed inputs (Probe, a folder of the verification assets),
        // one file per fit size; a layout the encoder does not write comes from Writer.
        public string Write(string directory, int width, int height)
        {
            if (Probe is not null)
            {
                string committed = VerificationAssets.Path($"{Probe}/{FormatId}-{width}x{height}.{FormatId}");
                Assert.True(File.Exists(committed), $"no probe input {committed}");
                return committed;
            }

            string extension =
                Extensions.FirstOrDefault(e => e.StartsWith(FormatId + ":", StringComparison.Ordinal))?[(FormatId.Length + 1)..]
                ?? FormatId;
            string path = System.IO.Path.Combine(
                directory,
                $"{FormatId}-{Options.GetHashCode():x8}-{width}x{height}-{Frames}.{extension}"
            );
            var frames = new List<EncodeFrame>();
            for (int f = 0; f < Frames; f++)
                frames.Add(new EncodeFrame(Fill(width, height, Format, f), TimeSpan.FromMilliseconds(100)));
            if (Writer is not null)
                File.WriteAllBytes(path, Writer(frames[0].Buffer));
            else
            {
                using FileStream stream = File.Create(path);
                CodecRegistry.CreateDefault().Encode(FormatId, frames, stream, Options);
            }
            foreach (EncodeFrame frame in frames)
                frame.Buffer.Dispose();
            return path;
        }

        // A smooth gradient with a little deterministic texture, shifted per frame.
        private static PixelBuffer Fill(int width, int height, PixelFormat format, int frame)
        {
            var buffer = PixelBuffer.Allocate(width, height, format);
            int channels = format.BytesPerPixel(0);
            for (int y = 0; y < height; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    int texture = (int)(unchecked((uint)(x * 7 + y * 13 + frame * 5) * 2654435761u) >> 28);
                    row[x * channels] = (byte)(x * 255 / Math.Max(1, width - 1) + texture);
                    row[x * channels + 1] = (byte)(y * 255 / Math.Max(1, height - 1) + frame * 9);
                    row[x * channels + 2] = (byte)((x + y) * 255 / Math.Max(1, width + height - 2) ^ texture);
                    if (channels == 4)
                        row[x * channels + 3] = (byte)(255 - (x + frame) % 64);
                }
            }
            return buffer;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "darkraise-memory-probe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
