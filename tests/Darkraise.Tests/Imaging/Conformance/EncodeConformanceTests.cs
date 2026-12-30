using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.WebP;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class EncodeConformanceTests
{
    private const string Format = "jpeg-encode";
    private const string PngFormat = "png-encode";
    private const string GifFormat = "gif-encode";
    private const string WebPFormat = "webp-encode";
    private static readonly string[] SimpleFormats =
    [
        "bmp-encode",
        "ico-encode",
        "tga-encode",
        "pnm-encode",
        "qoi-encode",
        "tiff-encode",
    ];

    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );
    private static readonly Lazy<VerificationAssets> Assets = new(VerificationAssets.Locate);
    private static readonly Lazy<string> FormatDirectory = new(() =>
        VerificationAssets.Path(Path.Combine("conformance", Format))
    );
    private static readonly Lazy<EncodeConformanceManifest> Manifest = new(() =>
        EncodeConformanceManifest.Load(FormatDirectory.Value)
    );
    private static readonly Lazy<string> PngDirectory = new(() =>
        VerificationAssets.Path(Path.Combine("conformance", PngFormat))
    );
    private static readonly Lazy<PngEncodeCorpus> PngCorpus = new(() => PngEncodeCorpus.Load(PngDirectory.Value));
    private static readonly Lazy<string> GifDirectory = new(() =>
        VerificationAssets.Path(Path.Combine("conformance", GifFormat))
    );
    private static readonly Lazy<GifEncodeCorpus> GifCorpus = new(() => GifEncodeCorpus.Load(GifDirectory.Value));
    private static readonly Lazy<string> WebPDirectory = new(() =>
        VerificationAssets.Path(Path.Combine("conformance", WebPFormat))
    );
    private static readonly Lazy<WebPEncodeCorpus> WebPCorpus = new(() => WebPEncodeCorpus.Load(WebPDirectory.Value));
    private static readonly Lazy<Dictionary<string, SimpleEncodeCorpus>> SimpleCorpora = new(() =>
        SimpleFormats.ToDictionary(f => f, f => SimpleEncodeCorpus.Load(SimpleDirectory(f)))
    );
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        Manifest.Value.Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{Format}/{c.Id}" });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Encodes_byte_identical(string id)
    {
        var row = Manifest.Value.Cases.First(c => c.Id == id);
        var gate = Assets.Value.Register.ById($"conformance.{Format}").Gate;
        var blocks = row.Metadata;
        string?[] metadataFiles = [blocks?.Exif, blocks?.Xmp, blocks?.Icc, blocks?.Iptc];
        if (PreCheck(gate, FormatDirectory.Value, [row.Source, row.Expected, .. metadataFiles.OfType<string>()]) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }

        using var source = ReadSource(Path.Combine(FormatDirectory.Value, row.Source), row.Orientation);
        var options = new JpegEncoderOptions
        {
            Quality = row.Quality,
            Subsampling = row.Subsampling switch
            {
                "4:4:4" => ChromaSubsampling.Y444,
                "4:2:2" => ChromaSubsampling.Y422,
                _ => ChromaSubsampling.Y420,
            },
            OptimizeHuffman = row.Mode == "optimized",
            Progressive = row.Mode == "progressive",
            Metadata = blocks is null
                ? null
                : new ImageMetadata(
                    IccProfile: ReadBlock(blocks.Icc),
                    Exif: ReadBlock(blocks.Exif),
                    Xmp: ReadBlock(blocks.Xmp),
                    Iptc: ReadBlock(blocks.Iptc)
                ),
        };
        using var output = new MemoryStream();
        Registry.Encode("jpeg", [new EncodeFrame(source)], output, options);

        byte[] actual = output.ToArray();
        byte[] expected = File.ReadAllBytes(Path.Combine(FormatDirectory.Value, row.Expected));
        int length = Math.Min(actual.Length, expected.Length);
        int offset = actual.AsSpan(0, length).CommonPrefixLength(expected.AsSpan(0, length));
        if (offset < length || actual.Length != expected.Length)
            Assert.Fail(
                $"{row.Id}: the encode is {actual.Length} bytes, the reference {expected.Length}; they first differ at offset {offset}"
            );
    }

    public static IEnumerable<TheoryDataRow<string>> PngCases() =>
        PngCorpus.Value.Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{PngFormat}/{c.Id}" });

    [Theory]
    [MemberData(nameof(PngCases))]
    public void Png_encodes_to_its_recorded_hash(string id)
    {
        var row = PngCorpus.Value.Cases.First(c => c.Id == id);
        string directory = PngDirectory.Value;
        var gate = Assets.Value.Register.ById($"conformance.{PngFormat}").Gate;
        string[] files =
        [
            $"{row.Source}-0.pam",
            .. PngEncodeCorpus.FrameFiles(directory, row.Source),
            .. new[] { row.Icc, row.Exif, row.Xmp }.OfType<string>(),
        ];
        if (PreCheck(gate, directory, files) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }
        Assert.NotNull(row.Sha256);
        Assert.NotNull(row.HashMode);

        byte[] actual = PngEncodeCorpus.Encode(directory, row, Registry);

        string hash = PngEncodeCorpus.Hash(actual, row.HashMode);
        if (hash == row.Sha256)
            return;
        string recorded = Path.Combine(directory, row.Output);
        string detail = "";
        if (File.Exists(recorded) && !IsPointer(recorded))
        {
            byte[] expected = File.ReadAllBytes(recorded);
            int length = Math.Min(actual.Length, expected.Length);
            int offset = actual.AsSpan(0, length).CommonPrefixLength(expected.AsSpan(0, length));
            detail =
                $"; the encode is {actual.Length} bytes, the recorded output {expected.Length}, first differing at offset {offset}";
        }
        Assert.Fail($"{row.Id}: {row.HashMode} hash {hash}, recorded {row.Sha256}{detail}");
    }

    public static IEnumerable<TheoryDataRow<string>> GifCases() =>
        GifCorpus.Value.Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{GifFormat}/{c.Id}" });

    [Theory]
    [MemberData(nameof(GifCases))]
    public void Gif_encodes_to_its_recorded_hash(string id)
    {
        var corpus = GifCorpus.Value;
        var row = corpus.Cases.First(c => c.Id == id);
        var source = corpus.SourceOf(row);
        string directory = GifDirectory.Value;
        var gate = Assets.Value.Register.ById($"conformance.{GifFormat}").Gate;
        if (PreCheck(gate, directory, [.. source.Frames, .. new[] { source.Icc, source.Xmp }.OfType<string>()]) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }

        byte[] actual = corpus.Encode(directory, row, Registry);

        string hash = GifEncodeCorpus.Hash(actual);
        if (hash == row.Sha256)
            return;
        string recorded = Path.Combine(directory, row.Output);
        string detail = "";
        if (File.Exists(recorded) && !IsPointer(recorded))
        {
            byte[] expected = File.ReadAllBytes(recorded);
            int length = Math.Min(actual.Length, expected.Length);
            int offset = actual.AsSpan(0, length).CommonPrefixLength(expected.AsSpan(0, length));
            detail =
                $"; the encode is {actual.Length} bytes, the recorded output {expected.Length}, first differing at offset {offset}";
        }
        Assert.Fail($"{row.Id}: hash {hash}, recorded {row.Sha256}{detail}");
    }

    public static IEnumerable<TheoryDataRow<string>> BmpCases() => SimpleCases("bmp-encode");

    public static IEnumerable<TheoryDataRow<string>> IcoCases() => SimpleCases("ico-encode");

    public static IEnumerable<TheoryDataRow<string>> TgaCases() => SimpleCases("tga-encode");

    public static IEnumerable<TheoryDataRow<string>> PnmCases() => SimpleCases("pnm-encode");

    public static IEnumerable<TheoryDataRow<string>> QoiCases() => SimpleCases("qoi-encode");

    public static IEnumerable<TheoryDataRow<string>> TiffCases() => SimpleCases("tiff-encode");

    [Theory]
    [MemberData(nameof(BmpCases))]
    public void Bmp_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("bmp-encode", id);

    [Theory]
    [MemberData(nameof(IcoCases))]
    public void Ico_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("ico-encode", id);

    [Theory]
    [MemberData(nameof(TgaCases))]
    public void Tga_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("tga-encode", id);

    [Theory]
    [MemberData(nameof(PnmCases))]
    public void Pnm_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("pnm-encode", id);

    [Theory]
    [MemberData(nameof(QoiCases))]
    public void Qoi_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("qoi-encode", id);

    // generate.py tiff-encode found libtiff reading every one of these outputs without a message.
    [Theory]
    [MemberData(nameof(TiffCases))]
    public void Tiff_encodes_to_its_recorded_hash(string id) => SimpleEncodesToItsRecordedHash("tiff-encode", id);

    private static string SimpleDirectory(string format) => VerificationAssets.Path(Path.Combine("conformance", format));

    private static IEnumerable<TheoryDataRow<string>> SimpleCases(string format) =>
        SimpleCorpora.Value[format].Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{format}/{c.Id}" });

    // The corpus keeps no output file, only its hash: a mismatch is found in the output generate.py writes.
    private static void SimpleEncodesToItsRecordedHash(string format, string id)
    {
        var corpus = SimpleCorpora.Value[format];
        var row = corpus.Cases.First(c => c.Id == id);
        if (row.Pending is { } pending)
            Assert.Skip(pending);
        string directory = SimpleDirectory(format);
        var gate = Assets.Value.Register.ById($"conformance.{format}").Gate;
        if (PreCheck(gate, directory, [.. corpus.Files(row)]) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }
        Assert.NotNull(row.Sha256);

        byte[] actual = corpus.Encode(directory, row, Registry);

        string hash = SimpleEncodeCorpus.Hash(actual, row.HashMode);
        Assert.True(hash == row.Sha256, $"{row.Id}: hash {hash} of {actual.Length} bytes, recorded {row.Sha256}");
    }

    public static IEnumerable<TheoryDataRow<string>> WebPCases() =>
        WebPCorpus.Value.Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{WebPFormat}/{c.Id}" });

    [Theory]
    [MemberData(nameof(WebPCases))]
    public void WebP_encodes_to_its_recorded_hash(string id)
    {
        var row = WebPCorpus.Value.Cases.First(c => c.Id == id);
        if (row.Pending is { } pending)
            Assert.Skip(pending);
        string directory = WebPDirectory.Value;
        var gate = Assets.Value.Register.ById($"conformance.{WebPFormat}").Gate;
        if (PreCheck(gate, directory, [.. row.Files]) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }

        var macroblocks = new List<WebPMacroblockStart>();
        byte[] actual = WebPEncodeCorpus.WithMacroblocks(
            () => WebPEncodeCorpus.Encode(directory, row, TestContext.Current.CancellationToken),
            macroblocks
        );

        string hash = WebPEncodeCorpus.Hash(actual);
        if (hash == row.Sha256)
            return;
        string recorded = Path.Combine(directory, row.Output);
        string detail =
            File.Exists(recorded) && !IsPointer(recorded)
                ? $"; {WebPEncodeCorpus.MismatchReport(id, File.ReadAllBytes(recorded), actual, ArtifactDirectory(), macroblocks)}"
                : "";
        Assert.Fail($"{row.Id}: hash {hash}, recorded {row.Sha256}{detail}");
    }

    [Fact]
    public void WebP_mismatch_report()
    {
        var still = new WebPStreamBuilder().Vp8L(5, 3, dataBytes: 24);
        byte[] expected = still.Build();
        var chunk = still.Find("VP8L");
        int changed = (int)chunk.Data + 9;
        byte[] actual = (byte[])expected.Clone();
        actual[changed] ^= 0x40;
        string artifacts = Directory.CreateTempSubdirectory("darkraise-webp-report-").FullName;
        try
        {
            string report = WebPEncodeCorpus.MismatchReport("still", expected, actual, artifacts);

            Assert.Equal($"first difference at byte {changed} in chunk VP8L at {chunk.Header}", report);
            Assert.Equal(actual, File.ReadAllBytes(Path.Combine(artifacts, "still.managed.webp")));
            Assert.Equal(expected, File.ReadAllBytes(Path.Combine(artifacts, "still.expected.webp")));

            var animation = new WebPStreamBuilder()
                .Vp8X(5, 3, animation: true)
                .Anim(0)
                .BeginAnmf(0, 0, 5, 3, 100)
                .Vp8L(5, 3, dataBytes: 24)
                .EndAnmf();
            byte[] animated = animation.Build();
            var inner = animation.Find("VP8L");
            byte[] shorter = animated[..(int)(inner.Data + 4)];
            Assert.Equal(
                $"first difference at byte {inner.Data + 4} in chunk VP8L at {inner.Header}",
                WebPEncodeCorpus.MismatchReport("anim", animated, shorter, artifacts)
            );
            Assert.Equal(
                "first difference at byte 4 in chunk RIFF at 0",
                WebPEncodeCorpus.MismatchReport("header", expected, [.. expected[..4], 0xFF, .. expected[5..]], artifacts)
            );
        }
        finally
        {
            Directory.Delete(artifacts, recursive: true);
        }
    }

    // A lossy encode and a copy with one byte of its token partition flipped: the report names the partition and the
    // macroblock whose recorded start is the last at or before that byte, for the final pass of StatLoop's methods
    // (effort 2) and of the token loop (effort 4).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WebP_mismatch_names_macroblock(int effort)
    {
        const int Width = 64,
            Height = 48;
        using var buffer = EnginePixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        for (int y = 0; y < Height; y++)
        {
            Span<byte> line = buffer.GetRow(0, y);
            for (int x = 0; x < Width; x++)
            {
                int noise = (x * 37 + y * 101 + x * y) % 23;
                line[4 * x] = (byte)(x * 4 + noise);
                line[4 * x + 1] = (byte)(y * 5 + 2 * noise);
                line[4 * x + 2] = (byte)((x ^ y) * 3);
                line[4 * x + 3] = 255;
            }
        }
        var macroblocks = new List<WebPMacroblockStart>();
        byte[] managed = WebPEncodeCorpus.WithMacroblocks(
            () =>
            {
                using var output = new MemoryStream();
                new WebPCodec().Encode(
                    [new EncodeFrame(buffer, TimeSpan.Zero)],
                    output,
                    new WebPEncoderOptions { Effort = effort },
                    CancellationToken.None
                );
                return output.ToArray();
            },
            macroblocks
        );
        Assert.Equal(Enumerable.Range(0, 12), macroblocks.Select(m => m.Macroblock));
        Assert.All(macroblocks, m => Assert.Equal(0, m.Partition));

        // RIFF and the VP8 chunk header, then the 10-byte frame header and partition 0.
        int size0 = (managed[20] | managed[21] << 8 | managed[22] << 16) >> 5 & 0x7ffff;
        int first = 20 + 10 + size0;
        int changed = first + (managed.Length - first) * 2 / 3;
        byte[] flipped = (byte[])managed.Clone();
        flipped[changed] ^= 0x10;
        int covering = macroblocks.Last(m => m.Offset <= changed - first).Macroblock;
        Assert.InRange(covering, 1, 11);
        string artifacts = Directory.CreateTempSubdirectory("darkraise-webp-report-").FullName;
        try
        {
            Assert.Equal(
                $"first difference at byte {changed} in chunk VP8  at 12, partition 0, macroblock {covering}",
                WebPEncodeCorpus.MismatchReport("lossy", flipped, managed, artifacts, macroblocks)
            );
            Assert.Equal(
                "first difference at byte 30 in chunk VP8  at 12",
                WebPEncodeCorpus.MismatchReport(
                    "lossy",
                    [.. managed[..30], (byte)(managed[30] ^ 1), .. managed[31..]],
                    managed,
                    artifacts,
                    macroblocks
                )
            );
        }
        finally
        {
            Directory.Delete(artifacts, recursive: true);
        }
    }

    // DARKRAISE_ENCODE_ARTIFACTS, or a new temporary directory, which the mismatch keeps for inspection.
    private static string ArtifactDirectory() =>
        Environment.GetEnvironmentVariable("DARKRAISE_ENCODE_ARTIFACTS") is { Length: > 0 } named
            ? named
            : Directory.CreateTempSubdirectory("darkraise-webp-encode-").FullName;

    [Fact]
    public void Png_inflated_hash_ignores_the_deflate_bytes()
    {
        using var buffer = EnginePixelBuffer.Allocate(5, 3, PixelFormat.Rgba8);
        for (int y = 0; y < 3; y++)
        {
            var line = buffer.GetRow(0, y);
            for (int i = 0; i < line.Length; i++)
                line[i] = (byte)((i * 7) + y);
        }
        var options = new Darkraise.Imaging.Codecs.Png.PngEncoderOptions();
        using var output = new MemoryStream();
        Registry.Encode("png", [new EncodeFrame(buffer)], output, options);
        byte[] png = output.ToArray();
        byte[] stored = Restore(png);

        Assert.NotEqual(PngEncodeCorpus.Hash(png, "file"), PngEncodeCorpus.Hash(stored, "file"));
        Assert.Equal(PngEncodeCorpus.Hash(png, "inflated"), PngEncodeCorpus.Hash(stored, "inflated"));
        Assert.Equal(64, PngEncodeCorpus.Hash(png, "inflated").Length);
        Assert.Throws<ArgumentException>(() => PngEncodeCorpus.Hash(png, "deflated"));
    }

    // The same PNG with its IDAT data stored uncompressed; the IDAT CRC is left zero, which neither hash reads.
    private static byte[] Restore(byte[] png)
    {
        using var result = new MemoryStream();
        result.Write(png, 0, 8);
        int at = 8;
        while (at < png.Length)
        {
            int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            if (type != "IDAT")
            {
                result.Write(png, at, length + 12);
                at += length + 12;
                continue;
            }
            using var inflated = new MemoryStream();
            using (
                var zlib = new System.IO.Compression.ZLibStream(
                    new MemoryStream(png, at + 8, length),
                    System.IO.Compression.CompressionMode.Decompress
                )
            )
                zlib.CopyTo(inflated);
            using var deflated = new MemoryStream();
            using (
                var zlib = new System.IO.Compression.ZLibStream(
                    deflated,
                    System.IO.Compression.CompressionLevel.NoCompression,
                    leaveOpen: true
                )
            )
                zlib.Write(inflated.ToArray());
            byte[] body = [.. "IDAT"u8, .. deflated.ToArray()];
            var number = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, body.Length - 4);
            result.Write(number);
            result.Write(body);
            result.Write(new byte[4]);
            at += length + 12;
        }
        return result.ToArray();
    }

    // ConformanceRunner.Evaluate's gate and file checks: an unselected gate skips, a missing or unfetched file skips
    // when no gate is selected and fails when one is.
    private static ConformanceVerdict? PreCheck(AssetGate gate, string directory, string[] files)
    {
        if (Gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (Gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        foreach (string file in files)
        {
            string path = Path.Combine(directory, file);
            if (!File.Exists(path))
                return Gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"corpus not generated: {file}")
                    : new ConformanceVerdict.Skip($"corpus not generated: {file}");
            if (IsPointer(path))
                return Gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"LFS object missing: {file}")
                    : new ConformanceVerdict.Skip($"LFS object not fetched: {file}");
        }
        return null;
    }

    private static byte[]? ReadBlock(string? file) =>
        file is null ? null : File.ReadAllBytes(Path.Combine(FormatDirectory.Value, file));

    private static bool IsPointer(string path)
    {
        using var stream = File.OpenRead(path);
        var prefix = new byte[PointerPrefix.Length];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        return read == prefix.Length && prefix.AsSpan().SequenceEqual(PointerPrefix);
    }

    private static EnginePixelBuffer ReadSource(string path, int orientation)
    {
        var pam = PamFile.Read(path, out string tuple);
        var format = tuple == "GRAYSCALE" ? PixelFormat.Gray8 : PixelFormat.Rgb8;
        var buffer = EnginePixelBuffer.Allocate(pam.Width, pam.Height, format);
        buffer.Orientation = orientation;
        for (int y = 0; y < pam.Height; y++)
        {
            Span<byte> line = buffer.GetRow(0, y);
            for (int x = 0; x < pam.Width; x++)
            for (int c = 0; c < pam.Channels; c++)
                line[(x * pam.Channels) + c] = (byte)pam.SampleAt(x, y, c);
        }
        return buffer;
    }
}
