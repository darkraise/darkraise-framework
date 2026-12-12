using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.AotTests;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;
using TileFormat = Darkraise.Imaging.Primitives.TileFormat;
using TileIndex = Darkraise.Imaging.Primitives.TileIndex;

namespace Darkraise.Imaging.Tests;

// Acceptance QA tests for the WebP codec spec (docs/dforge/specs/2026-12-05-webp-codec-design.md), written from its
// Acceptance statements alone (A<n> -> a<n>_...). Hand-built files are assembled here, chunk by chunk, with a RIFF
// writer and a VP8L bitstream writer of this file, and the encoder's files are read back by a chunk lister of this
// file, so no test shares a reader or writer with the codec under test. The internal seams used are the ones the
// statements name: AllocationHook (A8), the bitstream decoder counter (A3) and the cancellation checkpoints (A9).

// A PAM of the conformance references (16-bit RGB_ALPHA, samples big-endian) or the encode sources (8-bit).
internal sealed record WpPam(int Width, int Height, int[] Samples, int MaxVal)
{
    public static WpPam Read(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
        Assert.True(end > 0 && bytes.AsSpan().StartsWith("P7\n"u8), $"{path}: not a PAM");
        var fields = Encoding
            .ASCII.GetString(bytes, 3, end - 3)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(p => p[0], p => p[1]);
        int width = int.Parse(fields["WIDTH"], CultureInfo.InvariantCulture);
        int height = int.Parse(fields["HEIGHT"], CultureInfo.InvariantCulture);
        int maxVal = int.Parse(fields["MAXVAL"], CultureInfo.InvariantCulture);
        Assert.Equal("4", fields["DEPTH"]);
        int bytesPer = maxVal > 255 ? 2 : 1;
        var samples = new int[width * height * 4];
        int at = end + 7;
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = bytesPer == 2 ? (bytes[at] << 8) | bytes[at + 1] : bytes[at];
            at += bytesPer;
        }
        Assert.Equal(bytes.Length, at);
        return new WpPam(width, height, samples, maxVal);
    }

    // The stored sample scaled to 8 bits.
    public Col At(int x, int y)
    {
        int o = ((y * Width) + x) * 4;
        int scale = MaxVal == 65535 ? 257 : 1;
        return new Col(Samples[o] / scale, Samples[o + 1] / scale, Samples[o + 2] / scale, Samples[o + 3] / scale);
    }

    public Fr ToFr() => Fr.Make(Width, Height, At);

    // The first pixel where the frame differs from the stored samples, or null.
    public string? Diff(Got frame)
    {
        if (frame.Width != Width || frame.Height != Height)
            return $"size {frame.Width}x{frame.Height}, reference {Width}x{Height}";
        int scale = MaxVal == 65535 ? 257 : 1;
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            Col got = frame.At(x, y);
            int o = ((y * Width) + x) * 4;
            int[] want = [Samples[o], Samples[o + 1], Samples[o + 2], Samples[o + 3]];
            int[] have = [got.R * scale, got.G * scale, got.B * scale, got.A * scale];
            if (!want.SequenceEqual(have))
                return $"pixel ({x},{y}): reference {string.Join(",", want)}, decoded {string.Join(",", have)}";
        }
        return null;
    }
}

internal readonly record struct WpChunk(string FourCc, int Offset, int Size, int Available)
{
    public int DataOffset => Offset + 8;
    public int End => Offset + 8 + Size + (Size & 1);
    public bool Complete => Available >= Size;
}

// A donor: a file of the conformance corpus whose image chunks are lifted into hand-built animations.
internal sealed record WpDonor(string Id, byte[] File, int Width, int Height, byte[][] ImageChunks, WpPam Reference)
{
    public Fr Frame => Reference.ToFr();
}

// A frame of a hand-built animation.
internal sealed record WpFrame(int X, int Y, int W, int H, int DurationMs, bool NoBlend, bool DisposeToBackground, byte[][] Sub)
{
    public static WpFrame Of(WpDonor d, int x = 0, int y = 0, int ms = 100, bool noBlend = true, bool dispose = false) =>
        new(x, y, d.Width, d.Height, ms, noBlend, dispose, d.ImageChunks);
}

internal static class WpQa
{
    public static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    public static readonly WebPCodec Codec = new();
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string RepoRoot() => GifQa.RepoRoot();

    public static string Dir(string name) => VerificationAssets.Path($"conformance/{name}");

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // ---- bytes ---------------------------------------------------------------------------------------------------

    public static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    public static byte[] Le16(int v) => [(byte)v, (byte)(v >> 8)];

    public static byte[] Le24(int v) => [(byte)v, (byte)(v >> 8), (byte)(v >> 16)];

    public static byte[] Le32(long v) => [(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];

    public static byte[] Chunk(string fourCc, byte[] payload) =>
        Cat(Encoding.ASCII.GetBytes(fourCc), Le32(payload.Length), payload, (payload.Length & 1) == 1 ? [0] : []);

    public static byte[] Riff(params byte[][] chunks)
    {
        byte[] body = Cat(chunks);
        return Cat("RIFF"u8.ToArray(), Le32(body.Length + 4), "WEBP"u8.ToArray(), body);
    }

    public static byte[] Vp8x(int flags, int width, int height) =>
        Chunk("VP8X", Cat([(byte)flags, 0, 0, 0], Le24(width - 1), Le24(height - 1)));

    public const int FlagIcc = 0x20,
        FlagAlpha = 0x10,
        FlagExif = 0x08,
        FlagXmp = 0x04,
        FlagAnim = 0x02;

    public static byte[] AnimChunk(long background, int loop) => Chunk("ANIM", Cat(Le32(background), Le16(loop)));

    public static byte[] Anmf(WpFrame f) =>
        Chunk(
            "ANMF",
            Cat(
                Le24(f.X / 2),
                Le24(f.Y / 2),
                Le24(f.W - 1),
                Le24(f.H - 1),
                Le24(f.DurationMs),
                [(byte)((f.NoBlend ? 2 : 0) | (f.DisposeToBackground ? 1 : 0))],
                Cat(f.Sub)
            )
        );

    public static byte[] Animation(
        int width,
        int height,
        IEnumerable<WpFrame> frames,
        int loop = 0,
        long background = 0,
        byte[][]? before = null,
        byte[][]? after = null,
        int flags = FlagAnim | FlagAlpha
    ) =>
        Riff(
            Cat(
                Vp8x(flags, width, height),
                Cat(before ?? []),
                AnimChunk(background, loop),
                Cat([.. frames.Select(Anmf)]),
                Cat(after ?? [])
            )
        );

    // ---- a lister of the chunks of a file (cut files list their last chunk with what is there) -------------------------

    public static List<WpChunk> TopChunks(byte[] file)
    {
        var list = new List<WpChunk>();
        int at = 12;
        while (at + 8 <= file.Length)
        {
            string cc = Encoding.ASCII.GetString(file, at, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            list.Add(new WpChunk(cc, at, size, Math.Min(size, file.Length - at - 8)));
            at += 8 + size + (size & 1);
        }
        return list;
    }

    // The sub-chunks of the ANMF chunk, after its 16-byte header.
    public static List<WpChunk> SubChunks(byte[] file, WpChunk anmf)
    {
        var list = new List<WpChunk>();
        int at = anmf.DataOffset + 16;
        int end = anmf.DataOffset + anmf.Size;
        while (at + 8 <= end)
        {
            string cc = Encoding.ASCII.GetString(file, at, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            list.Add(new WpChunk(cc, at, size, size));
            at += 8 + size + (size & 1);
        }
        return list;
    }

    public static byte[] Slice(byte[] file, WpChunk chunk) => file[chunk.Offset..Math.Min(file.Length, chunk.End)];

    // ---- donors --------------------------------------------------------------------------------------------------

    public static string CorpusDir => Dir("webp");

    public static ConformanceManifest Manifest => ConformanceManifest.Load(Path.Combine(CorpusDir, "manifest.json"));

    public static byte[] CaseBytes(string id) => File.ReadAllBytes(Path.Combine(CorpusDir, "cases", id + ".webp"));

    public static WpDonor Donor(string id)
    {
        ConformanceCase row = Manifest.Cases.Single(c => c.Id == id);
        Assert.Equal("decode", row.Outcome);
        byte[] file = File.ReadAllBytes(Path.Combine(CorpusDir, row.Input));
        WpPam pam = WpPam.Read(Path.Combine(CorpusDir, row.Reference!));
        byte[][] image = [.. TopChunks(file).Where(c => c.FourCc is "ALPH" or "VP8 " or "VP8L").Select(c => Slice(file, c))];
        return new WpDonor(id, file, pam.Width, pam.Height, image, pam);
    }

    // ---- decoding --------------------------------------------------------------------------------------------------

    public static Decoded DecodeAll(byte[] file, DecodeRequest? request = null, bool bgra = false, IImageCodec? codec = null)
    {
        var collector = new Collector { ChooseBgra = bgra };
        using var source = ByteSource.FromMemory(file);
        ImageInfo info = (codec ?? Codec).DecodeFrames(source, request ?? new DecodeRequest(), collector, Ct);
        return new Decoded(info, collector.Frames, collector.Events);
    }

    public static Decoded DecodeAllRegistry(byte[] file, DecodeRequest? request = null)
    {
        var collector = new Collector();
        using var source = ByteSource.FromMemory(file);
        ImageInfo info = Registry.DecodeFrames(source, request ?? new DecodeRequest(), collector, null, Ct);
        return new Decoded(info, collector.Frames, collector.Events);
    }

    public static ImageInfo Identify(byte[] file, DecodeLimits? limits = null)
    {
        using var source = ByteSource.FromMemory(file);
        return Codec.Identify(source, limits ?? DecodeLimits.Default, Ct);
    }

    public static ImageInfo IdentifyRegistry(byte[] file)
    {
        using var source = ByteSource.FromMemory(file);
        return Registry.Identify(source, null, null, Ct);
    }

    // Decode(Frame = n) into one sink; the sink gets its header from the codec.
    public static (ImageInfo Info, Got Frame) DecodeOneFull(
        byte[] file,
        int frame,
        DecodeLimits? limits = null,
        IImageCodec? codec = null
    )
    {
        var collector = new Collector();
        IPixelSink sink = collector.BeginFrame(frame, TimeSpan.Zero)!;
        using var source = ByteSource.FromMemory(file);
        ImageInfo info = (codec ?? Codec).Decode(
            source,
            new DecodeRequest { Frame = frame, Limits = limits ?? DecodeLimits.Default },
            sink,
            Ct
        );
        return (info, collector.Frames.Single());
    }

    public static Got DecodeOne(byte[] file, int frame, DecodeLimits? limits = null, IImageCodec? codec = null) =>
        DecodeOneFull(file, frame, limits, codec).Frame;

    public static Got DecodeOneRegistry(byte[] file, int frame)
    {
        var collector = new Collector();
        IPixelSink sink = collector.BeginFrame(frame, TimeSpan.Zero)!;
        using var source = ByteSource.FromMemory(file);
        Registry.Decode(source, new DecodeRequest { Frame = frame }, sink, null, Ct);
        return collector.Frames.Single();
    }

    public static bool IsTyped(Exception ex) =>
        ex is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException;

    public static string[] Codes(ImageInfo info) => [.. info.Warnings.Select(w => w.Code).Order(StringComparer.Ordinal)];

    public static void AssertFrame(Fr expected, Got actual, string what = "") => GifQa.AssertFrame(expected, actual, what);

    public static Fr Filled(int w, int h, Col c) => Fr.Make(w, h, (_, _) => c);

    // ---- encoding --------------------------------------------------------------------------------------------------

    public static byte[] Enc(
        IReadOnlyList<Fr> frames,
        WebPEncoderOptions? options = null,
        PixelFormat? format = null,
        IReadOnlyList<int>? delaysMs = null
    )
    {
        var buffers = new List<PixelBuffer>();
        try
        {
            foreach (Fr frame in frames)
                buffers.Add(GifQa.Buffer(frame, format ?? PixelFormat.Rgba8));
            using var output = new MemoryStream();
            Codec.Encode(
                buffers.Select((b, i) => new EncodeFrame(b, TimeSpan.FromMilliseconds(delaysMs?[i] ?? 100))),
                output,
                options ?? new WebPEncoderOptions(),
                Ct
            );
            return output.ToArray();
        }
        finally
        {
            foreach (PixelBuffer buffer in buffers)
                buffer.Dispose();
        }
    }

    // ---- a VP8L writer: no transform, no colour cache, simple prefix codes of one or two symbols per channel --------------

    private sealed class Bits
    {
        private readonly List<byte> _bytes = [];
        private ulong _acc;
        private int _count;

        public void Write(int value, int width)
        {
            _acc |= (ulong)(uint)value << _count;
            _count += width;
            while (_count >= 8)
            {
                _bytes.Add((byte)_acc);
                _acc >>= 8;
                _count -= 8;
            }
        }

        public byte[] Finish()
        {
            if (_count > 0)
                _bytes.Add((byte)_acc);
            return [.. _bytes];
        }
    }

    // A VP8L chunk whose pixels hold at most two distinct values in each of the four channels.
    public static byte[] Vp8L(int width, int height, Col[] px)
    {
        Assert.Equal(width * height, px.Length);
        int[][] values =
        [
            [.. px.Select(p => p.G).Distinct().Order()],
            [.. px.Select(p => p.R).Distinct().Order()],
            [.. px.Select(p => p.B).Distinct().Order()],
            [.. px.Select(p => p.A).Distinct().Order()],
        ];
        Assert.All(values, v => Assert.InRange(v.Length, 1, 2));
        var bits = new Bits();
        bits.Write(0x2f, 8);
        bits.Write(width - 1, 14);
        bits.Write(height - 1, 14);
        bits.Write(values[3].Any(a => a != 255) ? 1 : 0, 1);
        bits.Write(0, 3);
        bits.Write(0, 1);
        bits.Write(0, 1);
        bits.Write(0, 1);
        foreach (int[] channel in values)
        {
            bits.Write(1, 1);
            bits.Write(channel.Length - 1, 1);
            bits.Write(1, 1);
            bits.Write(channel[0], 8);
            if (channel.Length == 2)
                bits.Write(channel[1], 8);
        }
        bits.Write(1, 1);
        bits.Write(0, 1);
        bits.Write(1, 1);
        bits.Write(0, 8);
        foreach (Col p in px)
        {
            int[] channelValues = [p.G, p.R, p.B, p.A];
            for (int c = 0; c < 4; c++)
                if (values[c].Length == 2)
                    bits.Write(channelValues[c] == values[c][1] ? 1 : 0, 1);
        }
        return Chunk("VP8L", bits.Finish());
    }

    public static byte[] Vp8L(Fr frame) => Vp8L(frame.W, frame.H, frame.Px);

    // ---- the libwebp compositing rule, for the hand-computed expectations ---------------------------------------------

    public static Col BlendOver(Col src, Col dst)
    {
        if (src.A == 0)
            return dst;
        int dstFactor = (dst.A * (256 - src.A)) >> 8;
        int blendA = src.A + dstFactor;
        long scale = (1L << 24) / blendA;
        int Channel(int s, int d) => (int)((((long)s * src.A) + ((long)d * dstFactor)) * scale >> 24);
        return new Col(Channel(src.R, dst.R), Channel(src.G, dst.G), Channel(src.B, dst.B), blendA);
    }

    // Draws frame f at (x, y) on the canvas, blending or not.
    public static void Draw(Cv canvas, Fr f, int x, int y, bool blend)
    {
        for (int j = 0; j < f.H; j++)
        for (int i = 0; i < f.W; i++)
        {
            Col src = f.At(i, j);
            canvas.Set(x + i, y + j, blend ? BlendOver(src, canvas.At(x + i, y + j)) : src);
        }
    }

    public static string FileSha(byte[] data) => Sha256(data);
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    private static CancellationToken Ct => WpQa.Ct;
    private static WebPCodec Codec => WpQa.Codec;

    // ===== A1 / A2: the conformance corpora ==========================================================================

    private static ConformanceManifest Corpus => WpQa.Manifest;

    public static IEnumerable<TheoryDataRow<string>> CorpusCases() =>
        WpQa.Manifest.Cases.Select(c => new TheoryDataRow<string>(c.Id));

    // Where libwebp refuses a file, the decoder throws MalformedFileException, except for the rows of Ruling 17 (h).
    private static Type RefusalOf(string id) =>
        id.StartsWith("r17-h-", StringComparison.Ordinal) ? typeof(UnsupportedFormatException) : typeof(MalformedFileException);

    private static void AssertCaseDecodes(string directory, ConformanceCase row, string label)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(directory, row.Input));
        Assert.Null(row.Pending);

        if (row.Outcome == "refuse")
        {
            Exception? thrown = Record.Exception(() => WpQa.DecodeAllRegistry(file));
            if (thrown is UnsupportedFormatException && file.Length < Codec.SniffLength)
            {
                // Too short for the registry to name the format: the codec itself refuses it.
                Exception? direct = Record.Exception(() => WpQa.DecodeAll(file));
                Assert.True(direct?.GetType() == RefusalOf(row.Id), $"{label}: {direct?.GetType().Name ?? "no exception"}");
                return;
            }
            Assert.True(
                thrown is not null && thrown.GetType() == RefusalOf(row.Id),
                $"{label}: {thrown?.GetType().Name ?? "no exception"}"
            );
            return;
        }

        IReadOnlyList<string> references = row.Frames ?? [row.Reference!];
        Decoded decoded = WpQa.DecodeAllRegistry(file);
        Assert.Equal(references.Count, decoded.Frames.Count);
        Assert.Equal(references.Count, decoded.Info.FrameCount);

        for (int k = 0; k < references.Count; k++)
        {
            WpPam pam = WpPam.Read(Path.Combine(directory, references[k]));
            string? diff = pam.Diff(decoded.Frames[k]);
            Assert.True(diff is null, $"{label} frame {k}: {diff}");
        }

        if (row.Frames is not null)
        {
            Assert.NotNull(decoded.Info.Animation);
            Assert.Equal(row.LoopCount, decoded.Info.Animation!.LoopCount);
            Assert.Equal(row.DelayTicks!.Select(t => TimeSpan.FromTicks(t)), decoded.Info.Animation.FrameDelays);
            Assert.Equal(row.DelayTicks!.Select(t => TimeSpan.FromTicks(t)), decoded.Frames.Select(f => f.Delay));
        }
        else
        {
            Assert.Null(decoded.Info.Animation);
            Assert.Equal(TimeSpan.Zero, decoded.Frames[0].Delay);
        }

        Assert.Equal((row.Warnings ?? []).Order(StringComparer.Ordinal), decoded.WarningCodes.Order(StringComparer.Ordinal));

        for (int n = 0; n < references.Count; n++)
        {
            Got single = WpQa.DecodeOneRegistry(file, n);
            Assert.True(
                decoded.Frames[n].Data.AsSpan().SequenceEqual(single.Data),
                $"{label}: Decode(Frame = {n}) differs from DecodeFrames"
            );
        }
    }

    [Theory]
    [MemberData(nameof(CorpusCases))]
    public void a1_every_case_decodes_through_the_registry_to_the_libwebp_frames_at_zero_tolerance(string id) =>
        AssertCaseDecodes(WpQa.CorpusDir, Corpus.Cases.Single(c => c.Id == id), id);

    [Fact]
    public void a1_the_manifest_guard_passes_and_no_case_is_pending()
    {
        Assert.Equal("webp", Corpus.Format);
        Assert.NotEmpty(Corpus.Cases);
        Assert.All(Corpus.Cases, c => Assert.Null(c.Pending));
        string[] problems =
        [
            .. ConformanceManifestCheck
                .Check(VerificationAssets.LocateRoot(), WpQa.RepoRoot())
                .Where(p => p.StartsWith("conformance/webp/", StringComparison.Ordinal)),
        ];
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        Assert.DoesNotContain(
            "pending",
            File.ReadAllText(Path.Combine(WpQa.CorpusDir, "manifest.json")),
            StringComparison.Ordinal
        );
        Assert.Contains("libwebp 1.6.0", Corpus.Reference.Version, StringComparison.Ordinal);
    }

    public static IEnumerable<TheoryDataRow<string>> SuiteCases()
    {
        string path = Path.Combine(WpQa.Dir("webp-suite"), "manifest.json");
        return ConformanceManifest.Load(path).Cases.Select(c => new TheoryDataRow<string>(c.Id));
    }

    [Theory]
    [Trait("Category", "Corpus")]
    [MemberData(nameof(SuiteCases))]
    public void a2_every_suite_case_not_excluded_decodes_equal_to_libwebp_at_zero_tolerance(string id)
    {
        string directory = WpQa.Dir("webp-suite");
        ConformanceCase row = ConformanceManifest.Load(Path.Combine(directory, "manifest.json")).Cases.Single(c => c.Id == id);
        if (!File.Exists(Path.Combine(directory, row.Input)))
        {
            Assert.Skip($"conformance/webp-suite is generated and {row.Input} is not materialized here");
            return;
        }
        AssertCaseDecodes(directory, row, "suite/" + id);
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void a2_the_suite_lists_the_pinned_files_minus_the_excluded_ones()
    {
        string directory = WpQa.Dir("webp-suite");
        using JsonDocument source = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "source.json")));
        string[] pinned =
        [
            .. source
                .RootElement.GetProperty("suite")
                .GetProperty("files")
                .EnumerateObject()
                .Select(p => p.Name)
                .Where(n => n.EndsWith(".webp", StringComparison.Ordinal))
                .Select(n => n[..^5])
                .Order(StringComparer.Ordinal),
        ];
        string[] excluded =
        [
            .. source.RootElement.GetProperty("excluded").EnumerateArray().Select(e => e.GetProperty("id").GetString()!),
        ];
        Assert.Equal(131, pinned.Length);
        ConformanceManifest manifest = ConformanceManifest.Load(Path.Combine(directory, "manifest.json"));
        Assert.Equal(
            pinned.Except(excluded).Order(StringComparer.Ordinal),
            manifest.Cases.Select(c => c.Id).Order(StringComparer.Ordinal)
        );
        Assert.All(manifest.Cases, c => Assert.Null(c.Pending));
    }

    // ===== A3: Identify equals Decode and DecodeFrames, and decodes no bitstream =======================================

    public static IEnumerable<TheoryDataRow<string>> DecodableCases() =>
        WpQa.Manifest.Cases.Where(c => c.Outcome == "decode").Select(c => new TheoryDataRow<string>(c.Id));

    private static string[] StructuralCodes(IEnumerable<DecodeWarning> warnings) =>
        [.. warnings.Select(w => w.Code).Where(c => c is "webp.truncated")];

    private static void AssertSameDescription(string what, ImageInfo a, ImageInfo b)
    {
        Assert.True(a.FrameCount == b.FrameCount, $"{what}: FrameCount {a.FrameCount} vs {b.FrameCount}");
        Assert.True(Equals(a.Animation, b.Animation), $"{what}: Animation");
        Assert.True(a.PixelFormat == b.PixelFormat, $"{what}: PixelFormat");
        Assert.True(a.BitsPerSample == b.BitsPerSample, $"{what}: BitsPerSample");
        Assert.True((a.Width, a.Height) == (b.Width, b.Height), $"{what}: size");
        Assert.True(a.FormatId == b.FormatId, $"{what}: FormatId");
        Assert.True(a.Orientation == b.Orientation, $"{what}: Orientation {a.Orientation} vs {b.Orientation}");
        Assert.True(Same(a.IccProfile, b.IccProfile), $"{what}: ICC");
        Assert.True(Same(a.Exif, b.Exif), $"{what}: EXIF");
        Assert.True(Same(a.Xmp, b.Xmp), $"{what}: XMP");
        Assert.Equal(StructuralCodes(a.Warnings), StructuralCodes(b.Warnings));
    }

    private static bool Same(byte[]? a, byte[]? b) =>
        (a is null && b is null) || (a is not null && b is not null && a.AsSpan().SequenceEqual(b));

    [Theory]
    [MemberData(nameof(DecodableCases))]
    public void a3_identify_equals_decode_and_decode_frames_and_decodes_no_bitstream(string id)
    {
        byte[] file = WpQa.CaseBytes(id);
        WebPCodec.BitstreamDecodersCreated = 0;
        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(0, WebPCodec.BitstreamDecodersCreated);
        ImageInfo viaRegistry = WpQa.IdentifyRegistry(file);
        Assert.Equal(0, WebPCodec.BitstreamDecodersCreated);

        Decoded all = WpQa.DecodeAll(file);
        Assert.True(
            WebPCodec.BitstreamDecodersCreated > 0,
            "the decoder-construction counter never moved: a zero for Identify means nothing"
        );
        (ImageInfo one, _) = WpQa.DecodeOneFull(file, 0);

        AssertSameDescription($"{id} Identify/DecodeFrames", identified, all.Info);
        AssertSameDescription($"{id} Identify/Decode", identified, one);
        AssertSameDescription($"{id} Identify/registry", identified, viaRegistry);
        Assert.Equal(PixelFormat.Rgba8, identified.PixelFormat);
        Assert.Equal(8, identified.BitsPerSample);
        Assert.NotNull(identified.FrameCount);
        Assert.Equal(all.Frames.Count, identified.FrameCount);
    }

    [Fact]
    public void a3_identify_of_a_long_lossless_animation_constructs_no_bitstream_decoder()
    {
        WpDonor a = WpQa.Donor("lossless-cache4");
        WpDonor b = WpQa.Donor("lossless-predictor");
        byte[] file = WpQa.Animation(64, 64, Enumerable.Range(0, 6).Select(i => WpFrame.Of(i % 2 == 0 ? a : b)));
        WebPCodec.BitstreamDecodersCreated = 0;
        ImageInfo info = WpQa.Identify(file);
        Assert.Equal(6, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(0, WebPCodec.BitstreamDecodersCreated);
        _ = WpQa.DecodeAll(file);
        Assert.True(WebPCodec.BitstreamDecodersCreated >= 6);
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A4: ALPH filters, blend and dispose, the ANIM background =====================================================

    private static readonly byte[] Plane4x4 = [10, 20, 30, 40, 15, 25, 35, 45, 12, 22, 32, 42, 200, 100, 50, 25];

    // The plane above after each ALPH filter, computed by hand from RFC 9649's prediction rules: the first pixel of a row
    // is predicted from the pixel above it, the first row is predicted from the left, the first pixel from 0.
    public static IEnumerable<TheoryDataRow<int, byte[]>> AlphFilters() =>
        [
            new(0, Plane4x4),
            new(1, [10, 10, 10, 10, 5, 10, 10, 10, 253, 10, 10, 10, 188, 156, 206, 231]),
            new(2, [10, 10, 10, 10, 5, 5, 5, 5, 253, 253, 253, 253, 188, 78, 18, 239]),
            new(3, [10, 10, 10, 10, 5, 0, 0, 0, 253, 0, 0, 0, 188, 146, 196, 221]),
        ];

    private static byte[] AlphFile(WpDonor vp8, byte[] alphPayload) =>
        WpQa.Riff(WpQa.Vp8x(WpQa.FlagAlpha, vp8.Width, vp8.Height), WpQa.Chunk("ALPH", alphPayload), vp8.ImageChunks.Single());

    [Theory]
    [MemberData(nameof(AlphFilters))]
    public void a4_each_alph_filter_undone_on_a_hand_built_plane_gives_the_hand_computed_values(int filter, byte[] stored)
    {
        WpDonor donor = WpQa.Donor("size-4x4");
        Assert.Equal("VP8 ", Encoding.ASCII.GetString(donor.ImageChunks.Single(), 0, 4));
        byte[] file = AlphFile(donor, WpQa.Cat([(byte)(filter << 2)], stored));
        Got frame = WpQa.DecodeOne(file, 0);
        Assert.Equal(4, frame.Width);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            Col got = frame.At(x, y);
            Col rgb = donor.Reference.At(x, y);
            Assert.Equal(Plane4x4[(y * 4) + x], got.A);
            Assert.Equal((rgb.R, rgb.G, rgb.B), (got.R, got.G, got.B));
        }
    }

    // A wider plane, filtered here by the forward rule of each filter, so that gradient clipping and long rows are reached.
    private static byte[] ForwardFilter(byte[] plane, int w, int h, int filter)
    {
        var stored = new byte[plane.Length];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w) + x;
            int prediction;
            if (filter == 0)
                prediction = 0;
            else if (x == 0)
                prediction = y == 0 ? 0 : plane[i - w];
            else if (y == 0 || filter == 1)
                prediction = plane[i - 1];
            else if (filter == 2)
                prediction = plane[i - w];
            else
                prediction = Math.Clamp(plane[i - 1] + plane[i - w] - plane[i - w - 1], 0, 255);
            stored[i] = (byte)(plane[i] - prediction);
        }
        return stored;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void a4_each_alph_filter_undoes_to_a_wide_plane_with_extreme_steps(int filter)
    {
        WpDonor donor = WpQa.Donor("lossy-part1");
        int w = donor.Width,
            h = donor.Height;
        var plane = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            plane[(y * w) + x] = (byte)(((x * 37) + (y * 91) + (((x ^ y) & 3) * 70)) & 0xFF);
        byte[] file = AlphFile(donor, WpQa.Cat([(byte)(filter << 2)], ForwardFilter(plane, w, h, filter)));
        Got frame = WpQa.DecodeOne(file, 0);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            Assert.True(frame.At(x, y).A == plane[(y * w) + x], $"filter {filter} pixel ({x},{y})");
    }

    [Fact]
    public void a4_a_plane_held_as_a_vp8l_green_channel_gives_the_same_alpha_as_a_raw_one()
    {
        WpDonor donor = WpQa.Donor("size-8x8");
        Col[] plane = [.. Enumerable.Range(0, 64).Select(i => new Col(0, i % 5 == 0 ? 201 : 40, 0, 255))];
        byte[] vp8l = WpQa.Vp8L(8, 8, plane);
        byte[] stream = vp8l[(8 + 5)..];
        byte[] file = AlphFile(donor, WpQa.Cat([1], stream));
        Got frame = WpQa.DecodeOne(file, 0);
        for (int i = 0; i < 64; i++)
            Assert.Equal(plane[i].G, frame.At(i % 8, i / 8).A);
    }

    private sealed record Spec(Fr Image, int X, int Y, bool Blend, bool Dispose);

    private static List<Fr> Model(int width, int height, IReadOnlyList<Spec> frames)
    {
        var canvas = new Cv(width, height);
        var snapshots = new List<Fr>();
        for (int i = 0; i < frames.Count; i++)
        {
            if (i > 0 && frames[i - 1].Dispose)
                canvas.Fill(frames[i - 1].X, frames[i - 1].Y, frames[i - 1].Image.W, frames[i - 1].Image.H, Col.Clear);
            WpQa.Draw(canvas, frames[i].Image, frames[i].X, frames[i].Y, frames[i].Blend);
            snapshots.Add(Fr.Of(canvas));
        }
        return snapshots;
    }

    private static byte[] BuildAnimation(int width, int height, IReadOnlyList<Spec> frames, long background = 0, int loop = 0) =>
        WpQa.Animation(
            width,
            height,
            frames.Select(f => new WpFrame(f.X, f.Y, f.Image.W, f.Image.H, 100, !f.Blend, f.Dispose, [WpQa.Vp8L(f.Image)])),
            loop,
            background
        );

    private static readonly Col Blue128 = new(0, 0, 255, 128);
    private static readonly Col Green128 = new(0, 255, 0, 128);

    private static List<Spec> ThreeFrames(bool dispose0, bool blend1, bool dispose1, bool blend2) =>
        [
            new(WpQa.Filled(6, 4, Col.Red), 0, 0, false, dispose0),
            new(Fr.Make(4, 2, (i, j) => (i + j) % 2 == 0 ? Blue128 : Col.Clear), 2, 2, blend1, dispose1),
            new(WpQa.Filled(2, 2, Green128), 0, 0, blend2, false),
        ];

    public static IEnumerable<TheoryDataRow<bool, bool, bool, bool>> BlendDisposeCombinations() =>
        from d0 in new[] { false, true }
        from b1 in new[] { false, true }
        from d1 in new[] { false, true }
        from b2 in new[] { false, true }
        select new TheoryDataRow<bool, bool, bool, bool>(d0, b1, d1, b2);

    [Theory]
    [MemberData(nameof(BlendDisposeCombinations))]
    public void a4_each_blend_and_dispose_pair_on_hand_built_frames_gives_the_hand_computed_canvases(
        bool d0,
        bool b1,
        bool d1,
        bool b2
    )
    {
        List<Spec> specs = ThreeFrames(d0, b1, d1, b2);
        byte[] file = BuildAnimation(6, 4, specs, background: 0xFF00FF00);
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(3, decoded.Frames.Count);
        List<Fr> expected = Model(6, 4, specs);
        for (int k = 0; k < 3; k++)
            WpQa.AssertFrame(expected[k], decoded.Frames[k], $"frame {k}");

        // The hand-computed pixels. Frame 1 touches the right and the bottom edge of the canvas.
        Col redUnder = d0 ? Col.Clear : Col.Red;
        Col drawn11 = b1 ? (d0 ? Blue128 : new Col(126, 0, 127, 255)) : Blue128;
        Col other11 = b1 ? redUnder : Col.Clear;
        Got one = decoded.Frames[1];
        Assert.Equal(drawn11, one.At(2, 2));
        Assert.Equal(other11, one.At(3, 2));
        Assert.Equal(drawn11, one.At(5, 3));
        Assert.Equal(redUnder, one.At(0, 0));
        Assert.Equal(redUnder, one.At(1, 3));

        Got two = decoded.Frames[2];
        Col greenAtOrigin = b2 && !d0 ? new Col(126, 127, 0, 255) : Green128;
        Assert.Equal(greenAtOrigin, two.At(0, 0));
        Assert.Equal(greenAtOrigin, two.At(1, 1));
        Assert.Equal(d1 ? Col.Clear : drawn11, two.At(2, 2));
        Assert.Equal(d1 ? Col.Clear : drawn11, two.At(5, 3));
        Assert.Equal(redUnder, two.At(0, 3));
    }

    [Fact]
    public void a4_the_anim_background_colour_never_reaches_a_pixel()
    {
        // The first frame covers part of the canvas; the rest of every frame is transparent black whatever ANIM says.
        List<Spec> specs =
        [
            new(WpQa.Filled(4, 2, Col.Red), 2, 2, false, true),
            new(WpQa.Filled(2, 2, Col.Red), 0, 0, false, false),
        ];
        foreach (long background in new long[] { 0xFF00FF00, 0x80FFFFFF, 0xFFFF0000, 0x01020304 })
        {
            Decoded decoded = WpQa.DecodeAll(BuildAnimation(6, 4, specs, background));
            List<Fr> expected = Model(6, 4, specs);
            for (int k = 0; k < 2; k++)
                WpQa.AssertFrame(expected[k], decoded.Frames[k], $"background {background:X8} frame {k}");
            Assert.Equal(Col.Clear, decoded.Frames[0].At(0, 0));
            Assert.Equal(Col.Clear, decoded.Frames[1].At(5, 3));
        }
    }

    // ===== A5: a cut still and a cut animation ===========================================================================

    private static readonly string[] CutStills =
    [
        "r17-l-still-vp8-quarter",
        "r17-l-still-vp8-half",
        "r17-l-still-vp8-last",
        "warn-truncated-lossy",
        "warn-truncated-alpha",
        "r17-l-still-vp8l-quarter",
        "r17-l-still-vp8l-half",
        "r17-l-still-vp8l-last",
        "warn-truncated-lossless",
    ];

    public static IEnumerable<TheoryDataRow<string>> CutStillCases() => CutStills.Select(c => new TheoryDataRow<string>(c));

    [Theory]
    [MemberData(nameof(CutStillCases))]
    public void a5_a_still_cut_inside_its_bitstream_decodes_the_rows_libwebp_reports_the_rest_transparent_with_one_truncated(
        string id
    )
    {
        ConformanceCase row = Corpus.Cases.Single(c => c.Id == id);
        byte[] file = WpQa.CaseBytes(id);
        WpPam reference = WpPam.Read(Path.Combine(WpQa.CorpusDir, row.Reference!));
        string[] one = ["webp.truncated"];

        Assert.Equal(one, WpQa.Codes(WpQa.Identify(file)));
        Assert.Equal(one, WpQa.Codes(WpQa.IdentifyRegistry(file)));
        Decoded all = WpQa.DecodeAll(file);
        Assert.Equal(one, WpQa.Codes(all.Info));
        Assert.Single(all.Info.Warnings, w => w.Code == "webp.truncated");
        (ImageInfo single, Got frame) = WpQa.DecodeOneFull(file, 0);
        Assert.Equal(one, WpQa.Codes(single));
        Assert.Equal(1, all.Info.FrameCount);

        string? diff = reference.Diff(all.Frames[0]);
        Assert.True(diff is null, $"{id}: {diff}");
        Assert.True(frame.Data.AsSpan().SequenceEqual(all.Frames[0].Data), $"{id}: Decode differs from DecodeFrames");

        // The rows after the cut are transparent black, and the cut left some rows decoded and some not.
        int transparentRows = 0;
        for (int y = 0; y < frame.Height; y++)
        {
            bool blank = Enumerable.Range(0, frame.Width).All(x => frame.At(x, y) == Col.Clear);
            if (blank)
                transparentRows++;
        }
        if (!id.Contains("last", StringComparison.Ordinal))
            Assert.True(transparentRows >= 1, $"{id}: the cut left no row undecoded");
    }

    private static readonly string[] LossyFrames = ["lossy-part1", "lossy-part2", "lossy-part4", "lossy-part8"];

    private static byte[] FourFrameAnimation(out WpDonor[] donors, int loop = 2)
    {
        donors = [.. LossyFrames.Select(WpQa.Donor)];
        return WpQa.Animation(32, 112, donors.Select((d, i) => WpFrame.Of(d, ms: 100 * (i + 1))), loop);
    }

    [Fact]
    public void a5_a_four_frame_animation_cut_inside_frame_3_decodes_frames_0_to_2_with_one_truncated_everywhere()
    {
        byte[] whole = FourFrameAnimation(out WpDonor[] donors);
        List<WpChunk> top = WpQa.TopChunks(whole);
        WpChunk frame3 = top.Where(c => c.FourCc == "ANMF").ElementAt(3);
        WpChunk bitstream = WpQa.SubChunks(whole, frame3).Single();
        int cut = bitstream.DataOffset + (bitstream.Size / 2);
        byte[] file = whole[..cut];

        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(3, identified.FrameCount);
        Assert.NotNull(identified.Animation);
        Assert.Equal(2, identified.Animation!.LoopCount);
        Assert.Equal([100, 200, 300], identified.Animation.FrameDelays.Select(d => (int)d.TotalMilliseconds));
        Assert.Equal(["webp.truncated"], WpQa.Codes(identified));
        foreach (Decoded decoded in new[] { WpQa.DecodeAll(file), WpQa.DecodeAllRegistry(file) })
        {
            Assert.Equal(3, decoded.Frames.Count);
            Assert.Equal(3, decoded.Info.FrameCount);
            Assert.Equal(["webp.truncated"], WpQa.Codes(decoded.Info));
            for (int k = 0; k < 3; k++)
                WpQa.AssertFrame(donors[k].Frame, decoded.Frames[k], $"frame {k}");
        }
        for (int k = 0; k < 3; k++)
        {
            (ImageInfo info, Got frame) = WpQa.DecodeOneFull(file, k);
            Assert.Equal(["webp.truncated"], WpQa.Codes(info));
            WpQa.AssertFrame(donors[k].Frame, frame, $"Decode frame {k}");
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => WpQa.DecodeOne(file, 3));
    }

    [Fact]
    public void a5_the_truncated_warning_of_a_cut_animation_names_the_byte_offset_of_the_cut_chunk()
    {
        byte[] whole = FourFrameAnimation(out _);
        List<WpChunk> top = WpQa.TopChunks(whole);
        WpChunk frame3 = top.Where(c => c.FourCc == "ANMF").ElementAt(3);
        WpChunk bitstream = WpQa.SubChunks(whole, frame3).Single();
        byte[] file = whole[..(bitstream.DataOffset + (bitstream.Size / 2))];
        string message = WpQa.Identify(file).Warnings.Single().Message;
        string[] names =
        [
            frame3.Offset.ToString(CultureInfo.InvariantCulture),
            bitstream.Offset.ToString(CultureInfo.InvariantCulture),
        ];
        Assert.True(
            names.Any(n => message.Contains(n, StringComparison.Ordinal)),
            $"the message names neither the ANMF chunk's offset {names[0]} nor the VP8 chunk's {names[1]} (the input ends at byte {file.Length}): {message}"
        );
    }

    // ===== A6: a corrupt frame inside a complete ANMF chunk ===========================================================

    public static IEnumerable<TheoryDataRow<string, bool>> CorruptFrames() =>
        [
            new("r17-m-vp8l-invalid-code", false),
            new("r17-m-vp8l-invalid-code", true),
            new("r17-m-vp8l-short", false),
            new("r17-m-vp8l-short", true),
        ];

    [Theory]
    [MemberData(nameof(CorruptFrames))]
    public void a6_a_corrupt_frame_2_is_counted_draws_nothing_and_later_frames_decode(string corruptCase, bool disposeFrame1)
    {
        WpDonor[] good = [.. new[] { "lossy-part1", "lossy-part2", "lossy-part4" }.Select(WpQa.Donor)];
        byte[] bad = WpQa.CaseBytes(corruptCase);
        byte[] badChunk = WpQa.Slice(bad, WpQa.TopChunks(bad).Single(c => c.FourCc is "VP8L" or "VP8 "));
        int side = corruptCase.EndsWith("short", StringComparison.Ordinal) ? 0 : 1;
        int w = side == 0 ? 32 : 1,
            h = side == 0 ? 48 : 1;
        byte[] file = WpQa.Animation(
            32,
            112,
            [
                WpFrame.Of(good[0], ms: 100),
                WpFrame.Of(good[1], ms: 200, dispose: disposeFrame1),
                new WpFrame(0, 0, w, h, 300, true, false, [badChunk]),
                WpFrame.Of(good[2], ms: 400),
            ]
        );
        int anmf2 = WpQa.TopChunks(file).Where(c => c.FourCc == "ANMF").ElementAt(2).Offset;

        Fr afterFrame1 = disposeFrame1 ? WpQa.Filled(32, 112, Col.Clear) : good[1].Frame;
        foreach (Decoded decoded in new[] { WpQa.DecodeAll(file), WpQa.DecodeAllRegistry(file) })
        {
            Assert.Equal(4, decoded.Frames.Count);
            Assert.Equal(4, decoded.Info.FrameCount);
            WpQa.AssertFrame(good[0].Frame, decoded.Frames[0], "frame 0");
            WpQa.AssertFrame(good[1].Frame, decoded.Frames[1], "frame 1");
            WpQa.AssertFrame(afterFrame1, decoded.Frames[2], "frame 2");
            WpQa.AssertFrame(good[2].Frame, decoded.Frames[3], "frame 3");
            Assert.Equal(["webp.corrupt-frame-data"], WpQa.Codes(decoded.Info));
            string message = decoded.Info.Warnings.Single().Message;
            Assert.Contains("2", message, StringComparison.Ordinal);
            Assert.Contains(anmf2.ToString(CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
            Assert.Equal([100, 200, 300, 400], decoded.Info.Animation!.FrameDelays.Select(d => (int)d.TotalMilliseconds));
        }

        // Identify counts the frame and reads no bitstream, so it holds no corrupt-frame warning.
        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(4, identified.FrameCount);
        Assert.Empty(identified.Warnings);
        (ImageInfo single, Got frame2) = WpQa.DecodeOneFull(file, 2);
        WpQa.AssertFrame(afterFrame1, frame2, "Decode(Frame = 2)");
        Assert.Equal(["webp.corrupt-frame-data"], WpQa.Codes(single));
        WpQa.AssertFrame(good[2].Frame, WpQa.DecodeOne(file, 3), "Decode(Frame = 3)");
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A7: what is refused, what is dropped, what is kept =========================================================

    private static byte[] Header16(int w, int h, int ms = 100, bool noBlend = true) =>
        WpQa.Cat(WpQa.Le24(0), WpQa.Le24(0), WpQa.Le24(w - 1), WpQa.Le24(h - 1), WpQa.Le24(ms), [(byte)(noBlend ? 2 : 0)]);

    private static byte[] AnimationOf(int w, int h, params byte[][] anmfChunks) =>
        WpQa.Riff(WpQa.Vp8x(WpQa.FlagAnim | WpQa.FlagAlpha, w, h), WpQa.AnimChunk(0, 0), WpQa.Cat(anmfChunks));

    private static byte[] GoodAnmf(string donor, int ms = 100) => WpQa.Anmf(WpFrame.Of(WpQa.Donor(donor), ms: ms));

    private static void AssertRefused(string what, byte[] file, Type expected, bool alsoIdentify = false)
    {
        Exception? decode = Record.Exception(() => WpQa.DecodeAll(file));
        Assert.True(
            decode?.GetType() == expected,
            $"{what}: DecodeFrames threw {decode?.GetType().Name ?? "nothing"}, expected {expected.Name}"
        );
        Exception? one = Record.Exception(() => WpQa.DecodeOne(file, 0));
        Assert.True(
            one?.GetType() == expected,
            $"{what}: Decode threw {one?.GetType().Name ?? "nothing"}, expected {expected.Name}"
        );
        if (alsoIdentify)
        {
            Exception? identify = Record.Exception(() => WpQa.Identify(file));
            Assert.True(identify?.GetType() == expected, $"{what}: Identify threw {identify?.GetType().Name ?? "nothing"}");
        }
    }

    public static IEnumerable<TheoryDataRow<string>> MalformedCases() =>
        new[]
        {
            "r17-m-vp8l-invalid-code",
            "r17-m-vp8l-short",
            "r17-m-vp8-short",
            "r17-m-vp8-partition0-overrun",
            "r17-m-vp8-trim4",
            "r17-m-vp8-trim5",
            "r17-m-vp8-trim6",
            "r17-m-vp8-trim7",
            "r17-m-vp8-trim8",
            "r17-l-still-riff-header",
            "r17-l-still-vp8x",
            "r17-l-still-meta",
            "r17-l-still-alph",
            "r17-l-still-vp8-header",
            "r17-c-unknown-anmf-before",
            "r17-o-header-bad",
            "r17-o-short-payload",
            "r17-o-sub-overrun",
        }.Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(MalformedCases))]
    public void a7_the_recorded_refusals_fail_with_malformed_file(string id) =>
        AssertRefused(
            id,
            WpQa.CaseBytes(id),
            typeof(MalformedFileException),
            alsoIdentify: id.StartsWith("r17-o-", StringComparison.Ordinal)
        );

    [Fact]
    public void a7_input_not_starting_riff_webp_fails_with_malformed_file()
    {
        byte[] good = WpQa.CaseBytes("size-4x4");
        byte[] notRiff = [.. good];
        notRiff[3] = (byte)'X';
        byte[] notWebp = [.. good];
        notWebp[8] = (byte)'Q';
        AssertRefused("RIFX", notRiff, typeof(MalformedFileException), alsoIdentify: true);
        AssertRefused("WEBQ", notWebp, typeof(MalformedFileException), alsoIdentify: true);
        AssertRefused(
            "text",
            Encoding.ASCII.GetBytes("this is not a WebP file at all"),
            typeof(MalformedFileException),
            alsoIdentify: true
        );
        AssertRefused("empty", [], typeof(MalformedFileException), alsoIdentify: true);
        AssertRefused("RIFF only", "RIFF"u8.ToArray(), typeof(MalformedFileException), alsoIdentify: true);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(11)]
    [InlineData(12 + 8 + 4)]
    [InlineData(12 + 8 + 9)]
    public void a7_a_file_cut_off_inside_its_header_or_its_vp8x_fails_with_malformed_file(int length)
    {
        byte[] whole = WpQa.Riff(WpQa.Vp8x(WpQa.FlagAlpha, 4, 4), WpQa.Donor("size-4x4").ImageChunks.Single());
        AssertRefused($"cut at {length}", whole[..length], typeof(MalformedFileException), alsoIdentify: true);
    }

    [Fact]
    public void a7_a_walk_with_no_image_fails_with_malformed_file()
    {
        AssertRefused("VP8X only", WpQa.Riff(WpQa.Vp8x(WpQa.FlagExif, 4, 4)), typeof(MalformedFileException), alsoIdentify: true);
        AssertRefused(
            "EXIF only",
            WpQa.Riff(WpQa.Chunk("EXIF", [1, 2, 3, 4])),
            typeof(MalformedFileException),
            alsoIdentify: true
        );
        AssertRefused("WEBP only", WpQa.Riff(), typeof(MalformedFileException), alsoIdentify: true);
        AssertRefused(
            "animation without a frame",
            WpQa.Riff(WpQa.Vp8x(WpQa.FlagAnim, 4, 4), WpQa.AnimChunk(0, 0)),
            typeof(MalformedFileException),
            alsoIdentify: true
        );
    }

    [Theory]
    [InlineData("anmf-header", 0)]
    [InlineData("vp8-header", 1)]
    [InlineData("vp8-header-nine-bytes", 2)]
    public void a7_frame_0_cut_before_its_bitstream_header_is_complete_fails_with_malformed_file(string where, int variant)
    {
        byte[] whole = FourFrameAnimation(out _);
        WpChunk anmf0 = WpQa.TopChunks(whole).First(c => c.FourCc == "ANMF");
        WpChunk vp8 = WpQa.SubChunks(whole, anmf0).Single();
        int cut = variant switch
        {
            0 => anmf0.DataOffset + 10,
            1 => vp8.Offset + 4,
            _ => vp8.DataOffset + 9,
        };
        AssertRefused(where, whole[..cut], typeof(MalformedFileException), alsoIdentify: true);
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp8l")]
    public void a7_an_animation_whose_frame_0_is_corrupt_inside_a_complete_anmf_chunk_fails_with_malformed_file(string kind)
    {
        byte[] bad = WpQa.CaseBytes(kind == "vp8" ? "r17-m-vp8-partition0-overrun" : "r17-m-vp8l-short");
        byte[] chunk = WpQa.Slice(bad, WpQa.TopChunks(bad).Single(c => c.FourCc is "VP8L" or "VP8 "));
        byte[] file = AnimationOf(
            32,
            112,
            WpQa.Anmf(new WpFrame(0, 0, 32, 48, 100, true, false, [chunk])),
            GoodAnmf("lossy-part1")
        );
        AssertRefused(kind, file, typeof(MalformedFileException));
    }

    [Fact]
    public void a7_a_later_anmf_that_is_structurally_invalid_fails_with_malformed_file_and_identify_sees_it()
    {
        byte[] vp8 = WpQa.Donor("lossy-part1").ImageChunks.Single();
        byte[] first = GoodAnmf("lossy-part1");
        byte[] shortPayload = WpQa.Chunk("ANMF", new byte[10]);
        byte[] overrun = WpQa.Chunk("ANMF", WpQa.Cat(Header16(32, 112), "VP8 "u8.ToArray(), WpQa.Le32(5000), new byte[20]));
        byte[] badHeader = WpQa.Chunk("ANMF", WpQa.Cat(Header16(32, 112), WpQa.Chunk("VP8 ", new byte[10])));
        Assert.NotEmpty(vp8);
        foreach (
            (string name, byte[] chunk) in new[]
            {
                ("short payload", shortPayload),
                ("sub-chunk overrun", overrun),
                ("bad bitstream header", badHeader),
            }
        )
        {
            byte[] file = AnimationOf(32, 112, first, chunk, GoodAnmf("lossy-part2"));
            Exception? decode = Record.Exception(() => WpQa.DecodeAll(file));
            Assert.True(decode is MalformedFileException, $"{name}: DecodeFrames threw {decode?.GetType().Name ?? "nothing"}");
            Exception? identify = Record.Exception(() => WpQa.Identify(file));
            Assert.True(identify is MalformedFileException, $"{name}: Identify threw {identify?.GetType().Name ?? "nothing"}");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void a7_an_unknown_chunk_inside_an_anmf_before_its_bitstream_fails_with_malformed_file(int frame)
    {
        WpDonor donor = WpQa.Donor("lossy-part1");
        byte[] unknownFirst = WpQa.Chunk(
            "ANMF",
            WpQa.Cat(Header16(donor.Width, donor.Height), WpQa.Chunk("ZZZZ", [1, 2, 3]), donor.ImageChunks.Single())
        );
        byte[][] frames = frame == 0 ? [unknownFirst, GoodAnmf("lossy-part2")] : [GoodAnmf("lossy-part2"), unknownFirst];
        AssertRefused(
            $"unknown chunk in frame {frame}",
            AnimationOf(32, 112, frames),
            typeof(MalformedFileException),
            alsoIdentify: true
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void a7_a_later_anmf_with_no_bitstream_is_dropped_with_no_warning(bool withUnknownChunk)
    {
        WpDonor[] donors = [.. new[] { "lossy-part1", "lossy-part2" }.Select(WpQa.Donor)];
        byte[] empty = WpQa.Chunk("ANMF", WpQa.Cat(Header16(32, 112, 500), withUnknownChunk ? WpQa.Chunk("ZZZZ", [9]) : []));
        byte[] file = AnimationOf(32, 112, GoodAnmf("lossy-part1", 100), empty, GoodAnmf("lossy-part2", 300));
        Assert.Equal(3, WpQa.TopChunks(file).Count(c => c.FourCc == "ANMF"));

        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(2, identified.FrameCount);
        Assert.Empty(identified.Warnings);
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(2, decoded.Frames.Count);
        Assert.Empty(decoded.Info.Warnings);
        Assert.Equal([100, 300], decoded.Info.Animation!.FrameDelays.Select(d => (int)d.TotalMilliseconds));
        WpQa.AssertFrame(donors[0].Frame, decoded.Frames[0]);
        WpQa.AssertFrame(donors[1].Frame, decoded.Frames[1]);
    }

    [Fact]
    public void a7_a_later_anmf_whose_sides_differ_from_its_bitstream_decodes_at_the_bitstreams_size()
    {
        WpDonor first = WpQa.Donor("lossy-part1");
        WpDonor second = WpQa.Donor("lossy-part2");
        byte[] shrunk = WpQa.Chunk("ANMF", WpQa.Cat(Header16(10, 10), second.ImageChunks.Single()));
        byte[] file = AnimationOf(32, 112, WpQa.Anmf(WpFrame.Of(first)), shrunk);
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(2, decoded.Frames.Count);
        WpQa.AssertFrame(first.Frame, decoded.Frames[0], "frame 0");
        WpQa.AssertFrame(second.Frame, decoded.Frames[1], "frame 1 at the bitstream's size");
        Assert.Empty(decoded.Info.Warnings);
    }

    // The frame's rows above the first fully transparent row equal the reference's; the rest are transparent black.
    private static int AssertRowsThenTransparent(Got frame, Fr reference, string what)
    {
        Assert.Equal((reference.W, reference.H), (frame.Width, frame.Height));
        int firstBlank = -1;
        for (int y = 0; y < frame.Height; y++)
        {
            bool blank = Enumerable.Range(0, frame.Width).All(x => frame.At(x, y) == Col.Clear);
            if (blank && firstBlank < 0)
                firstBlank = y;
            for (int x = 0; x < frame.Width; x++)
            {
                Col expected = firstBlank >= 0 && y >= firstBlank ? Col.Clear : reference.At(x, y);
                Assert.True(
                    frame.At(x, y) == expected,
                    $"{what}: pixel ({x},{y}) is {frame.At(x, y)}, expected {expected} (first blank row {firstBlank})"
                );
            }
        }
        return firstBlank;
    }

    [Fact]
    public void a7_an_animation_cut_inside_frame_0s_image_data_decodes_one_partial_frame_with_truncated()
    {
        byte[] whole = FourFrameAnimation(out WpDonor[] donors, loop: 3);
        WpChunk anmf0 = WpQa.TopChunks(whole).First(c => c.FourCc == "ANMF");
        WpChunk vp8 = WpQa.SubChunks(whole, anmf0).Single();
        byte[] file = whole[..(vp8.DataOffset + (vp8.Size / 2))];

        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(1, identified.FrameCount);
        Assert.NotNull(identified.Animation);
        Assert.Equal(3, identified.Animation!.LoopCount);
        Assert.Equal(["webp.truncated"], WpQa.Codes(identified));

        foreach (Decoded decoded in new[] { WpQa.DecodeAll(file), WpQa.DecodeAllRegistry(file) })
        {
            Assert.Single(decoded.Frames);
            Assert.Equal(1, decoded.Info.FrameCount);
            Assert.NotNull(decoded.Info.Animation);
            Assert.Equal(["webp.truncated"], WpQa.Codes(decoded.Info));
            int blank = AssertRowsThenTransparent(decoded.Frames[0], donors[0].Frame, "frame 0");
            Assert.InRange(blank, 1, 111);
        }
        (ImageInfo single, Got frame) = WpQa.DecodeOneFull(file, 0);
        Assert.Equal(["webp.truncated"], WpQa.Codes(single));
        AssertRowsThenTransparent(frame, donors[0].Frame, "Decode");
    }

    [Fact]
    public void a7_a_still_followed_by_an_overrunning_exif_chunk_in_a_complete_file_decodes_with_no_warning()
    {
        WpDonor donor = WpQa.Donor("size-4x4");
        byte[] overrun = WpQa.Cat("EXIF"u8.ToArray(), WpQa.Le32(1000), new byte[10]);
        byte[] body = WpQa.Cat(WpQa.Vp8x(WpQa.FlagExif, donor.Width, donor.Height), donor.ImageChunks.Single(), overrun);
        byte[] file = WpQa.Cat("RIFF"u8.ToArray(), WpQa.Le32(body.Length + 4), "WEBP"u8.ToArray(), body);

        Decoded decoded = WpQa.DecodeAll(file);
        WpQa.AssertFrame(donor.Frame, Assert.Single(decoded.Frames));
        Assert.Empty(decoded.Info.Warnings);
        Assert.Null(decoded.Info.Exif);
        Assert.Empty(WpQa.Identify(file).Warnings);
        WpQa.AssertFrame(donor.Frame, WpQa.DecodeOne(file, 0));
    }

    [Fact]
    public void a7_a_vp8_inter_frame_a_vp8_version_above_3_and_a_vp8l_version_other_than_0_fail_with_unsupported_format()
    {
        byte[] lossy = WpQa.CaseBytes("size-4x4");
        Assert.Equal("VP8 ", Encoding.ASCII.GetString(lossy, 12, 4));
        byte[] inter = [.. lossy];
        inter[20] |= 1;
        byte[] version4 = [.. lossy];
        version4[20] = (byte)((version4[20] & ~0x0E) | (4 << 1));
        byte[] lossless = WpQa.CaseBytes("lossless-pal2");
        Assert.Equal("VP8L", Encoding.ASCII.GetString(lossless, 12, 4));
        byte[] vp8lVersion1 = [.. lossless];
        vp8lVersion1[24] |= 0x20;

        foreach (
            (string name, byte[] file) in new[]
            {
                ("inter frame", inter),
                ("VP8 version 4", version4),
                ("VP8L version 1", vp8lVersion1),
            }
        )
        {
            Exception? decode = Record.Exception(() => WpQa.DecodeAll(file));
            Assert.True(
                decode is UnsupportedFormatException,
                $"{name}: DecodeFrames threw {decode?.GetType().Name ?? "nothing"}"
            );
            Exception? one = Record.Exception(() => WpQa.DecodeOne(file, 0));
            Assert.True(one is UnsupportedFormatException, $"{name}: Decode threw {one?.GetType().Name ?? "nothing"}");
        }
        foreach (string id in new[] { "r17-h-vp8-inter", "r17-h-vp8-version-4", "r17-h-vp8l-version-1" })
            Assert.Throws<UnsupportedFormatException>(() => WpQa.DecodeAll(WpQa.CaseBytes(id)));
    }
}

// A VP8L writer for streams no encoder would write: a declared number of Huffman groups.
internal static class WpBits
{
    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];
        private ulong _acc;
        private int _count;

        public void Write(int value, int width)
        {
            _acc |= (ulong)(uint)value << _count;
            _count += width;
            while (_count >= 8)
            {
                _bytes.Add((byte)_acc);
                _acc >>= 8;
                _count -= 8;
            }
        }

        public byte[] Finish()
        {
            if (_count > 0)
                _bytes.Add((byte)_acc);
            return [.. _bytes];
        }
    }

    private static void OneSymbolCode(Writer w, int symbol)
    {
        w.Write(1, 1);
        w.Write(0, 1);
        w.Write(1, 1);
        w.Write(symbol, 8);
    }

    // A 1x1 VP8L image with an entropy image whose one pixel names Huffman group index `group`, so the file declares
    // group + 1 groups; the groups themselves are not written.
    public static byte[] DeclaringGroups(int group)
    {
        var w = new Writer();
        w.Write(0x2f, 8);
        w.Write(0, 14);
        w.Write(0, 14);
        w.Write(0, 1);
        w.Write(0, 3);
        w.Write(0, 1); // no transform
        w.Write(0, 1); // no colour cache
        w.Write(1, 1); // an entropy image
        w.Write(0, 3); // prefix bits 2
        w.Write(0, 1); // the entropy image has no colour cache
        OneSymbolCode(w, group & 0xFF); // green
        OneSymbolCode(w, group >> 8); // red
        OneSymbolCode(w, 0); // blue
        OneSymbolCode(w, 255); // alpha
        OneSymbolCode(w, 0); // distance
        return WpQa.Chunk("VP8L", w.Finish());
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A8: limits, before any allocation sized by the offending value ============================================

    private static (Exception? Thrown, long LargestRequest) Probe(Action action)
    {
        long largest = 0;
        Exception? thrown = null;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            action();
        }
        catch (Exception ex)
        {
            thrown = ex;
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        return (thrown, largest);
    }

    private static void AssertLimit(string what, byte[] file, DecodeLimits limits, long smallerThan, bool identifyToo = true)
    {
        (Exception? thrown, long largest) = Probe(() => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.True(
            thrown is ImageLimitExceededException,
            $"{what}: DecodeFrames threw {thrown?.GetType().Name ?? "nothing"}: {thrown?.Message}"
        );
        Assert.True(largest < smallerThan, $"{what}: decode requested {largest} bytes before refusing");
        if (!identifyToo)
            return;
        (thrown, largest) = Probe(() => WpQa.Identify(file, limits));
        Assert.True(
            thrown is ImageLimitExceededException,
            $"{what}: Identify threw {thrown?.GetType().Name ?? "nothing"}: {thrown?.Message}"
        );
        Assert.True(largest < smallerThan, $"{what}: Identify requested {largest} bytes before refusing");
    }

    private static byte[] Pixel1x1 => WpQa.Vp8L(1, 1, [Col.Red]);

    private static byte[] OneByOneFrames(int count, int canvas = 2) =>
        WpQa.Animation(
            canvas,
            canvas,
            Enumerable
                .Range(0, count)
                .Select(i => new WpFrame(0, 0, 1, 1, 10, true, false, [WpQa.Vp8L(1, 1, [new Col(i % 2 == 0 ? 255 : 0, 0, 0)])]))
        );

    [Fact]
    public void a8_a_frame_count_past_max_frames_is_refused_and_a_count_at_the_limit_is_not()
    {
        AssertLimit("6 frames, limit 5", OneByOneFrames(6), new DecodeLimits { MaxFrames = 5 }, 64 * 1024);
        var limits = new DecodeLimits { MaxFrames = 5 };
        Assert.Equal(5, WpQa.DecodeAll(OneByOneFrames(5), new DecodeRequest { Limits = limits }).Frames.Count);
        Assert.Equal(5, WpQa.Identify(OneByOneFrames(5), limits).FrameCount);
    }

    [Fact]
    public void a8_more_chunks_than_the_cap_of_four_per_frame_plus_1024_are_refused()
    {
        byte[] image = WpQa.Donor("size-4x4").ImageChunks.Single();
        byte[] Many(int count) =>
            WpQa.Riff(
                WpQa.Vp8x(0, 4, 4),
                WpQa.Cat([.. Enumerable.Range(0, count).Select(_ => WpQa.Chunk("ZZZZ", [1, 2]))]),
                image
            );
        var limits = new DecodeLimits { MaxFrames = 2 };
        AssertLimit("1,200 chunks, cap 1,032", Many(1_200), limits, 64 * 1024);
        Assert.Single(WpQa.DecodeAll(Many(1_000), new DecodeRequest { Limits = limits }).Frames);
        Assert.Equal(1, WpQa.Identify(Many(1_000), limits).FrameCount);
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("pixels")]
    public void a8_a_canvas_past_the_limits_is_refused_before_it_is_allocated(string which)
    {
        // A 5,000 x 5,000 canvas (100 MB of pixels) holding one 1x1 frame.
        byte[] file = WpQa.Animation(5_000, 5_000, [new WpFrame(0, 0, 1, 1, 10, true, false, [Pixel1x1])]);
        var limits = new DecodeLimits
        {
            MaxWidth = which == "width" ? 1_000 : 65_535,
            MaxHeight = which == "height" ? 1_000 : 65_535,
            MaxPixels = which == "pixels" ? 1_000_000 : 268_435_456,
        };
        AssertLimit("canvas " + which, file, limits, 1 << 20);
    }

    [Theory]
    [InlineData("width", "vp8l")]
    [InlineData("height", "vp8l")]
    [InlineData("pixels", "vp8l")]
    [InlineData("width", "vp8")]
    [InlineData("height", "vp8")]
    [InlineData("pixels", "vp8")]
    public void a8_a_still_past_the_limits_is_refused_before_it_is_decoded(string which, string kind)
    {
        // The header declares 4,000 x 4,000 and the data is absent.
        byte[] bitstream =
            kind == "vp8l"
                ? WpQa.Chunk("VP8L", WpQa.Cat([0x2f], WpQa.Le32(3_999 | (3_999 << 14)), new byte[8]))
                : WpQa.Chunk(
                    "VP8 ",
                    WpQa.Cat([0x50, 0x01, 0x00, 0x9D, 0x01, 0x2A], WpQa.Le16(4_000), WpQa.Le16(4_000), new byte[16])
                );
        byte[] file = WpQa.Riff(bitstream);
        var limits = new DecodeLimits
        {
            MaxWidth = which == "width" ? 1_000 : 65_535,
            MaxHeight = which == "height" ? 1_000 : 65_535,
            MaxPixels = which == "pixels" ? 1_000_000 : 268_435_456,
        };
        AssertLimit($"{kind} still, {which}", file, limits, 1 << 20);
    }

    [Fact]
    public void a8_a_decode_whose_buffers_pass_max_decompressed_bytes_is_refused_before_the_canvas_is_allocated()
    {
        foreach (string id in new[] { "lossless-cache4", "lossy-part1", "alpha-c1-fgrad", "vp8x-lossless-alpha" })
        {
            byte[] file = WpQa.CaseBytes(id);
            ImageInfo info = WpQa.Identify(file);
            long canvasBytes = (long)info.Width * info.Height * 4;
            var limits = new DecodeLimits { MaxDecompressedBytes = 1_000 };
            (Exception? thrown, long largest) = Probe(() => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
            Assert.True(thrown is ImageLimitExceededException, $"{id}: {thrown?.GetType().Name ?? "nothing"}");
            Assert.True(largest < canvasBytes, $"{id}: requested {largest} bytes, the canvas is {canvasBytes}");
            Assert.NotEmpty(
                WpQa.DecodeAll(file, new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 64 << 20 } }).Frames
            );
        }
    }

    [Fact]
    public void a8_a_vp8l_file_declaring_many_huffman_groups_is_refused_before_their_tables_are_built()
    {
        byte[] file = WpQa.Riff(WpBits.DeclaringGroups(40_000));
        var limits = new DecodeLimits { MaxDecompressedBytes = 16 << 20 };
        (Exception? thrown, long largest) = Probe(() => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.True(thrown is ImageLimitExceededException, $"threw {thrown?.GetType().Name ?? "nothing"}: {thrown?.Message}");
        Assert.True(largest < 16 << 20, $"requested {largest} bytes");

        // The same declaration with a handful of groups is a malformed file, not a limit.
        Exception? few = Record.Exception(() =>
            WpQa.DecodeAll(WpQa.Riff(WpBits.DeclaringGroups(3)), new DecodeRequest { Limits = limits })
        );
        Assert.True(few is MalformedFileException, $"{few?.GetType().Name ?? "nothing"}");
    }

    [Fact]
    public void a8_a_buffer_past_array_max_length_is_refused_under_raised_limits_without_allocating_it()
    {
        long canvasBytes = 20_000L * 40_000 * 4;
        Assert.True(canvasBytes > Array.MaxLength);
        byte[] file = WpQa.Animation(20_000, 40_000, [new WpFrame(0, 0, 1, 1, 10, true, false, [Pixel1x1])]);
        var limits = new DecodeLimits { MaxPixels = long.MaxValue, MaxDecompressedBytes = long.MaxValue };
        (Exception? thrown, long largest) = Probe(() => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.True(thrown is ImageLimitExceededException, $"threw {thrown?.GetType().Name ?? "nothing"}: {thrown?.Message}");
        Assert.True(largest < 1 << 20, $"requested {largest} bytes");
    }

    private static byte[] MetaFile(byte[]? icc, byte[]? exif, byte[]? xmp, params byte[][] extraAfter)
    {
        WpDonor donor = WpQa.Donor("size-4x4");
        int flags = (icc is null ? 0 : WpQa.FlagIcc) | (exif is null ? 0 : WpQa.FlagExif) | (xmp is null ? 0 : WpQa.FlagXmp);
        return WpQa.Riff(
            WpQa.Vp8x(flags, donor.Width, donor.Height),
            icc is null ? [] : WpQa.Chunk("ICCP", icc),
            donor.ImageChunks.Single(),
            exif is null ? [] : WpQa.Chunk("EXIF", exif),
            xmp is null ? [] : WpQa.Chunk("XMP ", xmp),
            WpQa.Cat(extraAfter)
        );
    }

    private static byte[] Repeated(int count, byte value) => [.. Enumerable.Repeat(value, count)];

    [Theory]
    [InlineData("icc")]
    [InlineData("exif")]
    [InlineData("xmp")]
    public void a8_each_metadata_kind_past_max_metadata_bytes_is_refused_before_a_buffer_of_its_size(string kind)
    {
        byte[] big = Repeated(3_000_000, 0x5A);
        byte[] file = kind switch
        {
            "icc" => MetaFile(big, null, null),
            "exif" => MetaFile(null, big, null),
            _ => MetaFile(null, null, big),
        };
        AssertLimit(kind, file, new DecodeLimits { MaxMetadataBytes = 1_000 }, 1 << 20);
    }

    [Fact]
    public void a8_icc_exif_and_xmp_together_past_max_metadata_bytes_are_refused_and_each_alone_is_not()
    {
        byte[] icc = Repeated(400, 0x11);
        byte[] exif = Repeated(400, 0x22);
        byte[] xmp = Repeated(400, 0x33);
        var limits = new DecodeLimits { MaxMetadataBytes = 1_000 };
        AssertLimit("all three", MetaFile(icc, exif, xmp), limits, 8_192);
        Assert.Equal(icc, WpQa.Identify(MetaFile(icc, null, null), limits).IccProfile);
        Assert.Equal(exif, WpQa.Identify(MetaFile(null, exif, null), limits).Exif);
        Assert.Equal(xmp, WpQa.Identify(MetaFile(null, null, xmp), limits).Xmp);
        Assert.Equal(icc, WpQa.Identify(MetaFile(icc, null, xmp), limits).IccProfile);
    }

    [Fact]
    public void a8_a_duplicate_xmp_chunk_is_skipped_with_no_allocation_over_one_kibibyte()
    {
        byte[] first = Repeated(100, (byte)'a');
        byte[] file = MetaFile(null, null, first, WpQa.Chunk("XMP ", Repeated(400_000, 0xFF)));
        var limits = new DecodeLimits { MaxMetadataBytes = 64 * 1024 * 1024 };

        (Exception? thrown, long largest) = Probe(() => Assert.Equal(first, WpQa.Identify(file, limits).Xmp));
        Assert.Null(thrown);
        Assert.True(largest <= 1_024, $"Identify requested {largest} bytes");

        // A lossless still: its bitstream is the chunk's own bytes, so nothing in a decode is sized by the duplicate.
        byte[] lossless = WpQa.Riff(
            WpQa.Vp8x(WpQa.FlagXmp, 4, 4),
            WpQa.Vp8L(WpQa.Filled(4, 4, new Col(10, 20, 30))),
            WpQa.Chunk("XMP ", first),
            WpQa.Chunk("XMP ", Repeated(400_000, 0xFF))
        );
        (thrown, largest) = Probe(() =>
            Assert.Equal(first, WpQa.DecodeAll(lossless, new DecodeRequest { Limits = limits }).Info.Xmp)
        );
        Assert.Null(thrown);
        Assert.True(largest < 100_000, $"a lossless still's decode requested {largest} bytes, the duplicate is 400,000");
    }

    [Fact]
    public void a8_decoding_a_lossy_still_with_a_duplicate_xmp_chunk_allocates_nothing_sized_by_the_duplicate()
    {
        byte[] first = Repeated(100, (byte)'a');
        byte[] file = MetaFile(null, null, first, WpQa.Chunk("XMP ", Repeated(400_000, 0xFF)));
        var limits = new DecodeLimits { MaxMetadataBytes = 64 * 1024 * 1024 };
        (Exception? thrown, long largest) = Probe(() =>
            Assert.Equal(first, WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }).Info.Xmp)
        );
        Assert.Null(thrown);
        Assert.True(largest < 100_000, $"decode requested {largest} bytes, the duplicate is 400,000");
    }

    private sealed class DiscardingFrames : IFrameSink
    {
        public int Frames { get; private set; }
        public int RowTotal { get; private set; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Frames++;
            return new Rows(this);
        }

        private sealed class Rows(DiscardingFrames owner) : IPixelSink
        {
            public void Begin(ImageHeader header) { }

            public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
                owner.RowTotal += rowCount;
        }
    }

    [Fact]
    public void a8_decode_of_frame_0_of_a_500_frame_file_succeeds_though_the_frames_together_pass_the_limit()
    {
        byte[] file = WpQa.Animation(
            10,
            10,
            Enumerable
                .Range(0, 500)
                .Select(i => new WpFrame(0, 0, 10, 10, 10, true, false, [WpQa.Vp8L(WpQa.Filled(10, 10, new Col(i % 256, 0, 0)))]))
        );
        // The canvas (400 bytes), frame 0's rectangle (400) and its working buffers (about 44,000 for the Huffman tables)
        // fit; 500 rectangles (200,000) do not.
        var limits = new DecodeLimits { MaxDecompressedBytes = 100_000 };
        Assert.Equal(500, WpQa.Identify(file, limits).FrameCount);
        Got first = WpQa.DecodeOne(file, 0, limits);
        WpQa.AssertFrame(WpQa.Filled(10, 10, new Col(0, 0, 0)), first);
        Assert.Throws<ImageLimitExceededException>(() => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
    }

    [Fact]
    public void a8_a_100_frame_1920_by_1080_lossless_animation_of_full_canvas_frames_decodes_under_the_default_limits()
    {
        byte[] file = WpQa.Animation(
            1_920,
            1_080,
            Enumerable
                .Range(0, 100)
                .Select(i => new WpFrame(
                    0,
                    0,
                    1_920,
                    1_080,
                    40,
                    true,
                    false,
                    [WpQa.Vp8L(1_920, 1_080, Enumerable.Repeat(new Col(i, 255 - i, i * 2), 1_920 * 1_080).ToArray())]
                ))
        );
        Assert.Equal(100, WpQa.Identify(file).FrameCount);
        var sink = new DiscardingFrames();
        using var source = ByteSource.FromMemory(file);
        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest(), sink, Ct);
        Assert.Equal(100, info.FrameCount);
        Assert.Equal(100, sink.Frames);
        Assert.Equal(100 * 1_080, sink.RowTotal);
        Assert.Empty(info.Warnings);
        // Frame 99, composited over the frames before it, is its own solid colour.
        Got last = WpQa.DecodeOne(file, 99);
        Assert.Equal(new Col(99, 156, 198), last.At(0, 0));
        Assert.Equal(new Col(99, 156, 198), last.At(1_919, 1_079));
    }

    [Fact]
    public void a8_max_frames_of_int_max_value_opens_every_corpus_case()
    {
        var limits = new DecodeLimits { MaxFrames = int.MaxValue };
        int opened = 0;
        foreach (ConformanceCase row in Corpus.Cases.Where(c => c.Outcome == "decode"))
        {
            byte[] file = WpQa.CaseBytes(row.Id);
            ImageInfo info = WpQa.Identify(file, limits);
            Decoded decoded = WpQa.DecodeAll(file, new DecodeRequest { Limits = limits });
            Assert.Equal(info.FrameCount, decoded.Frames.Count);
            Assert.Equal((row.Frames ?? [row.Reference!]).Count, decoded.Frames.Count);
            opened++;
        }
        Assert.True(opened > 100);
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A9: cancellation ==========================================================================================

    private static Dictionary<WebPCheckpoint, int> CountCheckpoints(Action<CancellationToken> run)
    {
        var counts = new Dictionary<WebPCheckpoint, int>();
        WebPCheckpoints.Hook = (kind, _) => counts[kind] = counts.GetValueOrDefault(kind) + 1;
        try
        {
            run(Ct);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
        return counts;
    }

    // Cancels the token inside the nth check point of `kind`; the operation must end with OperationCanceledException at the
    // very next check point, so no check point runs after the cancellation.
    private static void AssertCancelsAt(string what, WebPCheckpoint kind, int nth, Action<CancellationToken> run)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int seen = 0,
            after = 0;
        bool cancelled = false;
        WebPCheckpoints.Hook = (k, _) =>
        {
            if (cancelled)
            {
                after++;
                return;
            }
            if (k == kind && ++seen == nth)
            {
                cancelled = true;
                cts.Cancel();
            }
        };
        Exception? thrown;
        try
        {
            thrown = Record.Exception(() => run(cts.Token));
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
        Assert.True(cancelled, $"{what}: {kind} was reached {seen} times, never {nth}");
        Assert.True(
            thrown is OperationCanceledException,
            $"{what}: cancelled at {kind} #{nth}, the operation ended with {thrown?.GetType().Name ?? "no exception"}"
        );
        Assert.True(after == 0, $"{what}: {after} check points ran after the token was cancelled at {kind} #{nth}");
    }

    private static void AssertCancellableAt(
        string what,
        WebPCheckpoint kind,
        int minimumCount,
        Action<CancellationToken> run,
        params int[] nths
    )
    {
        int count = CountCheckpoints(run).GetValueOrDefault(kind);
        Assert.True(count >= minimumCount, $"{what}: {kind} ran {count} times, expected at least {minimumCount}");
        foreach (int nth in nths)
            AssertCancelsAt($"{what} #{nth}", kind, nth, run);
    }

    private static void DecodeEverything(byte[] file, CancellationToken token)
    {
        using var source = ByteSource.FromMemory(file);
        Codec.DecodeFrames(source, new DecodeRequest(), new Collector(), token);
    }

    private static void IdentifyOnly(byte[] file, CancellationToken token)
    {
        using var source = ByteSource.FromMemory(file);
        Codec.Identify(source, DecodeLimits.Default, token);
    }

    [Fact]
    public void a9_a_token_cancelled_during_the_walk_ends_it_at_the_next_check_point()
    {
        byte[] image = WpQa.Donor("size-4x4").ImageChunks.Single();
        byte[] chunks = WpQa.Riff(
            WpQa.Vp8x(0, 4, 4),
            WpQa.Cat([.. Enumerable.Range(0, 9_000).Select(_ => WpQa.Chunk("ZZZZ", [1, 2]))]),
            image
        );
        AssertCancellableAt("walk, 9,000 chunks, identify", WebPCheckpoint.Walk, 2, t => IdentifyOnly(chunks, t), 1, 2);
        AssertCancellableAt("walk, 9,000 chunks, decode", WebPCheckpoint.Walk, 2, t => DecodeEverything(chunks, t), 1);

        byte[] heavy = WpQa.Riff(
            WpQa.Vp8x(0, 4, 4),
            WpQa.Cat([.. Enumerable.Range(0, 12).Select(_ => WpQa.Chunk("ZZZZ", new byte[400_000]))]),
            image
        );
        AssertCancellableAt(
            "walk, 4.8 MB of unknown chunks, identify",
            WebPCheckpoint.Walk,
            3,
            t => IdentifyOnly(heavy, t),
            1,
            2
        );
        AssertCancellableAt("walk, 4.8 MB of unknown chunks, decode", WebPCheckpoint.Walk, 3, t => DecodeEverything(heavy, t), 1);
    }

    private static int RowsOf(Collector collector) => collector.Frames.Sum(f => f.RowsWritten);

    [Fact]
    public void a9_a_token_cancelled_inside_vp8_macroblock_rows_stops_before_the_next_row()
    {
        byte[] file = WpQa.CaseBytes("lossy-part1");
        AssertCancellableAt("VP8 rows", WebPCheckpoint.Vp8Row, 7, t => DecodeEverything(file, t), 1, 4);
        var collector = new Collector();
        AssertCancelsAt(
            "VP8 rows, output",
            WebPCheckpoint.Vp8Row,
            4,
            t =>
            {
                using var source = ByteSource.FromMemory(file);
                Codec.DecodeFrames(source, new DecodeRequest(), collector, t);
            }
        );
        Assert.True(RowsOf(collector) < 112, $"{RowsOf(collector)} of 112 rows were written");
    }

    [Fact]
    public void a9_a_token_cancelled_inside_vp8l_rows_and_transforms_stops_before_the_next_check()
    {
        byte[] file = WpQa.CaseBytes("lossless-cache4");
        AssertCancellableAt("VP8L rows", WebPCheckpoint.Vp8LRows, 4, t => DecodeEverything(file, t), 1, 2);
        var collector = new Collector();
        AssertCancelsAt(
            "VP8L rows, output",
            WebPCheckpoint.Vp8LRows,
            2,
            t =>
            {
                using var source = ByteSource.FromMemory(file);
                Codec.DecodeFrames(source, new DecodeRequest(), collector, t);
            }
        );
        Assert.True(RowsOf(collector) < 64, $"{RowsOf(collector)} of 64 rows were written");

        foreach (string id in new[] { "lossless-predictor", "lossless-crosscolor", "lossless-subgreen", "lossless-palette" })
        {
            byte[] transformed = WpQa.CaseBytes(id);
            int count = CountCheckpoints(t => DecodeEverything(transformed, t)).GetValueOrDefault(WebPCheckpoint.Vp8LTransform);
            Assert.True(count >= 2, $"{id}: the inverse transform checked the token {count} times");
            AssertCancelsAt($"{id} transform", WebPCheckpoint.Vp8LTransform, 1, t => DecodeEverything(transformed, t));
        }
    }

    [Fact]
    public void a9_a_token_cancelled_during_alph_unfiltering_stops_at_the_next_check()
    {
        string path = VerificationAssets.Path("benchmark/webp/images/kodim01-alpha.webp");
        if (!File.Exists(path) || new FileInfo(path).Length < 1_000)
        {
            Assert.Skip("benchmark.webp is not fetched here");
            return;
        }
        byte[] file = File.ReadAllBytes(path);
        Assert.True(WpQa.Identify(file).Height >= 512);
        AssertCancellableAt("ALPH rows", WebPCheckpoint.AlphaRows, 2, t => DecodeEverything(file, t), 1);
    }

    [Fact]
    public void a9_a_token_cancelled_during_compositing_stops_at_the_next_check()
    {
        byte[] file = FourFrameAnimation(out _);
        AssertCancellableAt("frame", WebPCheckpoint.Frame, 4, t => DecodeEverything(file, t), 1, 3);

        // Frames 1 and 2 are blended onto the canvas, 600 rows each: a blend checks the token every 256 rows.
        byte[] tall = WpQa.Animation(
            8,
            600,
            Enumerable
                .Range(0, 3)
                .Select(i => new WpFrame(
                    i == 0 ? 0 : 2,
                    0,
                    i == 0 ? 8 : 4,
                    600,
                    10,
                    false,
                    false,
                    [
                        WpQa.Vp8L(
                            i == 0 ? 8 : 4,
                            600,
                            Enumerable.Repeat(new Col(i * 90, 0, 0, 255), (i == 0 ? 8 : 4) * 600).ToArray()
                        ),
                    ]
                ))
        );
        int count = CountCheckpoints(t => DecodeEverything(tall, t)).GetValueOrDefault(WebPCheckpoint.Composite);
        Assert.True(count >= 6, $"compositing 3 frames of 600 rows checked the token {count} times");
        AssertCancelsAt("composite, tall", WebPCheckpoint.Composite, 2, t => DecodeEverything(tall, t));
        AssertCancelsAt("composite, tall, late", WebPCheckpoint.Composite, count - 1, t => DecodeEverything(tall, t));
    }

    private static void EncodeTo(IReadOnlyList<Fr> frames, WebPEncoderOptions options, Stream output, CancellationToken token)
    {
        var buffers = frames.Select(f => GifQa.Buffer(f, PixelFormat.Rgba8)).ToList();
        try
        {
            Codec.Encode(buffers.Select(b => new EncodeFrame(b, TimeSpan.FromMilliseconds(50))), output, options, token);
        }
        finally
        {
            foreach (PixelBuffer b in buffers)
                b.Dispose();
        }
    }

    private static Fr Noise(int w, int h, int seed) =>
        Fr.Make(
            w,
            h,
            (x, y) => new Col(((x * 29) + (y * 7) + seed) & 255, ((x * y) + (seed * 11)) & 255, ((x * 3) + (y * 41) ^ seed) & 255)
        );

    [Fact]
    public void a9_a_token_cancelled_in_each_encoder_pass_ends_the_encode_at_the_next_check_point()
    {
        Fr photo = Noise(64, 64, 3);
        AssertCancellableAt(
            "lossy rows",
            WebPCheckpoint.EncodeRows,
            4,
            t => EncodeTo([photo], new WebPEncoderOptions { Quality = 60, Effort = 4 }, new MemoryStream(), t),
            1,
            3
        );
        AssertCancellableAt(
            "lossless rows",
            WebPCheckpoint.EncodePixels,
            4,
            t => EncodeTo([photo], new WebPEncoderOptions { Lossless = true, Effort = 4 }, new MemoryStream(), t),
            1,
            2
        );

        Fr[] sprite =
        [
            .. Enumerable.Range(0, 4).Select(i => Fr.Make(32, 32, (x, y) => x / 8 == i && y / 8 == i ? Col.Red : Col.Blue)),
        ];
        foreach (bool lossless in new[] { false, true })
        {
            var options = new WebPEncoderOptions { Lossless = lossless, Effort = 3 };
            AssertCancellableAt(
                $"animation frames, lossless {lossless}",
                WebPCheckpoint.EncodeFrame,
                4,
                t => EncodeTo(sprite, options, new MemoryStream(), t),
                1,
                3
            );
            AssertCancellableAt(
                $"animation candidates, lossless {lossless}",
                WebPCheckpoint.EncodeCandidate,
                4,
                t => EncodeTo(sprite, options, new MemoryStream(), t),
                1,
                3
            );
            var output = new MemoryStream();
            AssertCancelsAt(
                $"animation output, lossless {lossless}",
                WebPCheckpoint.EncodeFrame,
                3,
                t => EncodeTo(sprite, options, output, t)
            );
            Assert.Equal(0, output.Length);
        }
    }

    // ===== A10: only the typed failures ==============================================================================

    private static DecodeLimits FuzzLimits =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 16,
            MaxDecompressedBytes = 67_108_864,
        };

    private static void RunAll(string name, byte[] file, List<string> failures, bool registry)
    {
        DecodeLimits limits = FuzzLimits;
        void Try(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (WpQa.IsTyped(ex)) { }
            catch (Exception ex)
            {
                failures.Add($"{name} {what}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Try("Identify", () => WpQa.Identify(file, limits));
        Try("DecodeFrames", () => WpQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Try(
            "Decode last",
            () =>
            {
                ImageInfo info = WpQa.Identify(file, limits);
                WpQa.DecodeOne(file, (info.FrameCount ?? 1) - 1, limits);
            }
        );
        if (!registry)
            return;
        Try(
            "registry Identify",
            () =>
            {
                using var source = ByteSource.FromMemory(file);
                WpQa.Registry.Identify(source, limits, null, Ct);
            }
        );
        Try("registry DecodeFrames", () => WpQa.DecodeAllRegistry(file, new DecodeRequest { Limits = limits }));
    }

    [Fact]
    public void a10_every_fuzz_seed_and_every_conformance_case_fails_only_with_a_typed_exception()
    {
        var failures = new List<string>();
        int files = 0;
        foreach (string part in new[] { "seeds", "corpus", "repros" })
        {
            string directory = VerificationAssets.Path($"fuzz/webp-decode/{part}");
            if (!Directory.Exists(directory))
                continue;
            foreach (
                string path in Directory
                    .EnumerateFiles(directory)
                    .Where(p => !Path.GetFileName(p).StartsWith('.'))
                    .Order(StringComparer.Ordinal)
            )
            {
                byte[] bytes = File.ReadAllBytes(path);
                // The corpus and repro files carry the target's selector byte first.
                RunAll($"{part}/{Path.GetFileName(path)}", part == "seeds" ? bytes : bytes[1..], failures, registry: false);
                files++;
            }
        }
        Assert.True(files >= 100, $"only {files} fuzz inputs found");
        foreach (ConformanceCase row in Corpus.Cases)
        {
            RunAll($"conformance/{row.Id}", WpQa.CaseBytes(row.Id), failures, registry: true);
            files++;
        }
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} of {files} inputs failed untyped:\n" + string.Join("\n", failures.Take(20))
        );
    }

    [Fact]
    public void a10_damaged_copies_of_corpus_files_fail_only_with_a_typed_exception()
    {
        var failures = new List<string>();
        string[] ids =
        [
            "lossy-q50-m4",
            "alpha-c1-fgrad",
            "lossless-cache4",
            "lossless-predictor",
            "anim-keyframes",
            "anim-blend1-dispose1",
            "meta-all",
            "vp8x-lossy-alpha",
        ];
        int runs = 0;
        foreach (string id in ids)
        {
            byte[] whole = WpQa.CaseBytes(id);
            int step = Math.Max(1, whole.Length / 70);
            for (int at = 0; at < whole.Length; at += step)
            {
                RunAll($"{id} cut at {at}", whole[..at], failures, registry: false);
                byte[] flipped = [.. whole];
                flipped[at] ^= 0xFF;
                RunAll($"{id} byte {at} inverted", flipped, failures, registry: false);
                byte[] zeroed = [.. whole];
                zeroed[at] = 0;
                RunAll($"{id} byte {at} zeroed", zeroed, failures, registry: false);
                runs += 3;
            }
        }
        Assert.True(runs > 1_000);
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} of {runs} damaged inputs failed untyped:\n" + string.Join("\n", failures.Take(20))
        );
    }

    // ===== A11: DecodeFrames and its sink =============================================================================

    [Fact]
    public void a11_decode_frames_from_frame_2_delivers_frames_2_onwards_only()
    {
        byte[] file = FourFrameAnimation(out WpDonor[] donors);
        Decoded decoded = WpQa.DecodeAll(file, new DecodeRequest { Frame = 2 });
        Assert.Equal([2, 3], decoded.Frames.Select(f => f.Index));
        WpQa.AssertFrame(donors[2].Frame, decoded.Frames[0]);
        WpQa.AssertFrame(donors[3].Frame, decoded.Frames[1]);
        Assert.Equal([TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(400)], decoded.Frames.Select(f => f.Delay));
        Assert.Equal(4, decoded.Info.FrameCount);
    }

    [Fact]
    public void a11_a_sink_returning_null_for_frame_3_ends_the_decode_with_only_frame_2_written()
    {
        byte[] file = FourFrameAnimation(out WpDonor[] donors);
        var collector = new Collector { StopAt = 3 };
        using var source = ByteSource.FromMemory(file);
        Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, collector, Ct);
        Assert.Equal(
            [
                "begin 2",
                "begin-pixels 2",
                .. collector.Events.Where(e => e.StartsWith("rows 2", StringComparison.Ordinal)),
                "begin 3",
            ],
            collector.Events
        );
        Got only = Assert.Single(collector.Frames);
        Assert.Equal(2, only.Index);
        Assert.Equal(112, only.RowsWritten);
        WpQa.AssertFrame(donors[2].Frame, only);
    }

    [Fact]
    public void a11_region_crops_every_delivered_frame()
    {
        byte[] file = FourFrameAnimation(out WpDonor[] donors);
        var region = new RectI(4, 5, 10, 20);
        Decoded decoded = WpQa.DecodeAll(file, new DecodeRequest { Region = region });
        Assert.Equal(4, decoded.Frames.Count);
        for (int k = 0; k < 4; k++)
        {
            Got got = decoded.Frames[k];
            Assert.Equal((10, 20), (got.Width, got.Height));
            Fr full = donors[k].Frame;
            WpQa.AssertFrame(Fr.Make(10, 20, (x, y) => full.At(x + 4, y + 5)), got, $"frame {k}");
        }
        // The same crop of a lossless animation with partial frames, where the cropped rows start inside a frame rectangle.
        WpDonor lossless = WpQa.Donor("lossless-cache4");
        byte[] partial = WpQa.Animation(80, 80, [WpFrame.Of(lossless, 8, 6), WpFrame.Of(lossless, 16, 14, noBlend: false)]);
        Decoded cropped = WpQa.DecodeAll(partial, new DecodeRequest { Region = new RectI(10, 10, 30, 30) });
        Decoded uncropped = WpQa.DecodeAll(partial);
        for (int k = 0; k < 2; k++)
        {
            Fr full = uncropped.Frames[k].ToFr();
            WpQa.AssertFrame(Fr.Make(30, 30, (x, y) => full.At(x + 10, y + 10)), cropped.Frames[k], $"partial frame {k}");
        }
    }

    [Theory]
    [InlineData("lossy-part1")]
    [InlineData("lossless-cache4")]
    [InlineData("alpha-c1-fgrad")]
    [InlineData("vp8x-lossy")]
    public void a11_a_still_reports_frame_count_1_no_animation_and_is_delivered_with_delay_zero(string id)
    {
        byte[] file = WpQa.CaseBytes(id);
        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(1, identified.FrameCount);
        Assert.Null(identified.Animation);
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(1, decoded.Info.FrameCount);
        Assert.Null(decoded.Info.Animation);
        Assert.Equal(TimeSpan.Zero, Assert.Single(decoded.Frames).Delay);
    }

    [Fact]
    public void a11_a_bgra8_choice_through_the_format_choosing_sink_receives_the_rgba8_rows_with_red_and_blue_swapped()
    {
        foreach (string id in new[] { "lossy-part1", "alpha-c1-fgrad", "lossless-cache4", "anim-blend1-dispose1" })
        {
            byte[] file = WpQa.CaseBytes(id);
            Decoded rgba = WpQa.DecodeAll(file);
            Decoded bgra = WpQa.DecodeAll(file, bgra: true);
            Assert.Equal(rgba.Frames.Count, bgra.Frames.Count);
            for (int k = 0; k < rgba.Frames.Count; k++)
            {
                Assert.Equal(PixelFormat.Rgba8, rgba.Frames[k].Header!.Format);
                Assert.Equal(PixelFormat.Bgra8, bgra.Frames[k].Header!.Format);
                byte[] a = rgba.Frames[k].Data,
                    b = bgra.Frames[k].Data;
                Assert.Equal(a.Length, b.Length);
                for (int i = 0; i < a.Length; i += 4)
                    Assert.True(
                        a[i] == b[i + 2] && a[i + 1] == b[i + 1] && a[i + 2] == b[i] && a[i + 3] == b[i + 3],
                        $"{id} frame {k} pixel {i / 4}"
                    );
            }
        }
    }

    // ===== A12: a frame at or past the frame count ====================================================================

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(1_000)]
    [InlineData(
        int.MaxValue,
        Skip = "register 2026-12-05-webp-codec row 19: the registry refuses a frame past MaxFrames as a limit"
    )]
    public void a12_a_frame_at_or_past_the_frame_count_is_an_argument_out_of_range_everywhere(int frame)
    {
        byte[] file = FourFrameAnimation(out _);
        Assert.Equal(4, WpQa.Identify(file).FrameCount);
        var wrong = new List<string>();
        void Open(string api, Action<IByteSource> action)
        {
            using var source = ByteSource.FromMemory(file);
            Exception? thrown = Record.Exception(() => action(source));
            if (thrown is not ArgumentOutOfRangeException)
                wrong.Add(
                    $"{api}: {thrown?.GetType().Name ?? "no exception"}{(thrown is null ? "" : " (" + thrown.Message + ")")}"
                );
        }
        Open(
            "CodecRegistry.Decode",
            s =>
                WpQa.Registry.Decode(
                    s,
                    new DecodeRequest { Frame = frame },
                    new Collector().BeginFrame(0, TimeSpan.Zero)!,
                    null,
                    Ct
                )
        );
        Open("CodecRegistry.DecodeToBuffer", s => WpQa.Registry.DecodeToBuffer(s, frame, null, null, null, Ct));
        Open("CodecRegistry.DecodeRegion", s => WpQa.Registry.DecodeRegion(s, frame, new RectI(0, 0, 4, 4), null, null, Ct));
        Open(
            "CodecRegistry.DecodeFrames",
            s => WpQa.Registry.DecodeFrames(s, new DecodeRequest { Frame = frame }, new Collector(), null, Ct)
        );
        Open(
            "WebPCodec.Decode",
            s => Codec.Decode(s, new DecodeRequest { Frame = frame }, new Collector().BeginFrame(0, TimeSpan.Zero)!, Ct)
        );
        Open("WebPCodec.DecodeFrames", s => Codec.DecodeFrames(s, new DecodeRequest { Frame = frame }, new Collector(), Ct));
        Assert.True(wrong.Count == 0, $"Frame {frame} of a 4-frame file: {string.Join("; ", wrong)}");
    }

    [Theory]
    [InlineData("lossy-part1")]
    [InlineData("lossless-cache4")]
    public void a12_frame_1_of_a_still_is_an_argument_out_of_range_and_the_last_frame_of_an_animation_is_not(string id)
    {
        byte[] still = WpQa.CaseBytes(id);
        using var source = ByteSource.FromMemory(still);
        Assert.Throws<ArgumentOutOfRangeException>(() => WpQa.Registry.DecodeToBuffer(source, 1, null, null, null, Ct));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(source, new DecodeRequest { Frame = 1 }, new Collector().BeginFrame(0, TimeSpan.Zero)!, Ct)
        );
        byte[] animation = FourFrameAnimation(out WpDonor[] donors);
        using var animated = ByteSource.FromMemory(animation);
        using PixelBuffer last = WpQa.Registry.DecodeToBuffer(animated, 3, null, null, null, Ct);
        Assert.Equal(32, last.Width);
        Assert.NotNull(donors);
    }

    // ===== A13: loop counts and delays, read and written ==============================================================

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(65_535)]
    public void a13_an_anim_loop_count_n_reads_back_as_n(int loop)
    {
        int[] delays = [0, 1, 7, 100, 16_777_215];
        byte[] file = WpQa.Animation(
            4,
            4,
            delays.Select(
                (d, i) => new WpFrame(0, 0, 4, 4, d, true, false, [WpQa.Vp8L(WpQa.Filled(4, 4, new Col(i * 50, 0, 0)))])
            ),
            loop
        );
        TimeSpan[] expected = [.. delays.Select(d => TimeSpan.FromMilliseconds(d))];
        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(loop, identified.Animation!.LoopCount);
        Assert.Equal(expected, identified.Animation.FrameDelays);
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(loop, decoded.Info.Animation!.LoopCount);
        Assert.Equal(expected, decoded.Info.Animation.FrameDelays);
        Assert.Equal(expected, decoded.Frames.Select(f => f.Delay));
    }

    private static (int Loop, int[] DurationsMs, int Frames) AnimFacts(byte[] file)
    {
        List<WpChunk> top = WpQa.TopChunks(file);
        WpChunk anim = top.Single(c => c.FourCc == "ANIM");
        int loop = file[anim.DataOffset + 4] | (file[anim.DataOffset + 5] << 8);
        int[] durations =
        [
            .. top.Where(c => c.FourCc == "ANMF")
                .Select(c => file[c.DataOffset + 12] | (file[c.DataOffset + 13] << 8) | (file[c.DataOffset + 14] << 16)),
        ];
        return (loop, durations, durations.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(65_535)]
    public void a13_a_loop_count_n_is_written_as_n_and_delays_are_written_in_whole_milliseconds_with_no_floor(int loop)
    {
        Fr[] frames = [.. Enumerable.Range(0, 4).Select(i => Noise(16, 16, i))];
        TimeSpan[] delays =
        [
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromMilliseconds(7),
            TimeSpan.FromTicks(29_999),
        ];
        var buffers = frames.Select(f => GifQa.Buffer(f, PixelFormat.Rgba8)).ToList();
        using var output = new MemoryStream();
        Codec.Encode(
            buffers.Select((b, i) => new EncodeFrame(b, delays[i])),
            output,
            new WebPEncoderOptions { Lossless = true, LoopCount = loop },
            Ct
        );
        buffers.ForEach(b => b.Dispose());
        byte[] file = output.ToArray();

        (int writtenLoop, int[] durations, _) = AnimFacts(file);
        Assert.Equal(loop, writtenLoop);
        Assert.Equal([0, 1, 7, 2], durations);
        ImageInfo info = WpQa.Identify(file);
        Assert.Equal(loop, info.Animation!.LoopCount);
        Assert.Equal([0, 1, 7, 2], info.Animation.FrameDelays.Select(d => (int)d.TotalMilliseconds));
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A14: ICC, EXIF, XMP and the orientation ====================================================================

    // A TIFF block with ImageDescription "abc" and, when asked, the orientation tag 0x0112.
    private static byte[] Tiff(int orientation, bool bigEndian = false, bool withOrientation = true)
    {
        byte[] U16(int v) => bigEndian ? [(byte)(v >> 8), (byte)v] : [(byte)v, (byte)(v >> 8)];
        byte[] U32(int v) =>
            bigEndian
                ? [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]
                : [(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];
        var bytes = new List<byte>();
        bytes.AddRange(bigEndian ? "MM"u8.ToArray() : "II"u8.ToArray());
        bytes.AddRange(U16(42));
        bytes.AddRange(U32(8));
        bytes.AddRange(U16(withOrientation ? 2 : 1));
        bytes.AddRange(U16(0x010E));
        bytes.AddRange(U16(2));
        bytes.AddRange(U32(4));
        bytes.AddRange("abc\0"u8.ToArray());
        if (withOrientation)
        {
            bytes.AddRange(U16(0x0112));
            bytes.AddRange(U16(3));
            bytes.AddRange(U32(1));
            bytes.AddRange(U16(orientation));
            bytes.AddRange(new byte[2]);
        }
        bytes.AddRange(U32(0));
        return [.. bytes];
    }

    // The value of tag 0x0112 in the first IFD of a TIFF block, or null.
    private static int? OrientationOf(byte[]? exif)
    {
        if (exif is null || exif.Length < 14)
            return null;
        bool big = exif[0] == 'M';
        int U16(int at) => big ? (exif[at] << 8) | exif[at + 1] : exif[at] | (exif[at + 1] << 8);
        int U32(int at) =>
            big
                ? (exif[at] << 24) | (exif[at + 1] << 16) | (exif[at + 2] << 8) | exif[at + 3]
                : exif[at] | (exif[at + 1] << 8) | (exif[at + 2] << 16) | (exif[at + 3] << 24);
        int ifd = U32(4);
        int count = U16(ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (U16(entry) == 0x0112)
                return U16(entry + 8);
        }
        return null;
    }

    private static byte[] IccBytes(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)((i * 7) + 3))];

    private static readonly byte[] XmpPacket = Encoding.UTF8.GetBytes(
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF/></x:xmpmeta>"
    );

    [Fact]
    public void a14_icc_exif_and_xmp_chunks_are_reported_byte_exact_and_the_orientation_is_tag_0x0112()
    {
        byte[] icc = IccBytes(301);
        foreach (
            (byte[] exif, int orientation) in new[]
            {
                (Tiff(6), 6),
                (Tiff(8, bigEndian: true), 8),
                (Tiff(1, withOrientation: false), 1),
            }
        )
        {
            byte[] file = MetaFile(icc, exif, XmpPacket);
            ImageInfo identified = WpQa.Identify(file);
            Decoded decoded = WpQa.DecodeAll(file);
            foreach (ImageInfo info in new[] { identified, decoded.Info })
            {
                Assert.Equal(icc, info.IccProfile);
                Assert.Equal(exif, info.Exif);
                Assert.Equal(XmpPacket, info.Xmp);
                Assert.Equal(orientation, info.Orientation);
            }
            Assert.Equal(icc, decoded.Frames[0].Header!.IccProfile);
        }
    }

    [Fact]
    public void a14_an_exif_chunk_with_the_exif_prefix_is_reported_without_its_six_bytes_and_a_file_without_exif_has_orientation_1()
    {
        byte[] tiff = Tiff(3);
        byte[] prefixed = [.. "Exif\0\0"u8.ToArray(), .. tiff];
        foreach (
            ImageInfo info in new[]
            {
                WpQa.Identify(MetaFile(null, prefixed, null)),
                WpQa.DecodeAll(MetaFile(null, prefixed, null)).Info,
            }
        )
        {
            Assert.Equal(tiff, info.Exif);
            Assert.Equal(3, info.Orientation);
        }
        ImageInfo plain = WpQa.Identify(WpQa.CaseBytes("size-4x4"));
        Assert.Equal(1, plain.Orientation);
        Assert.Null(plain.Exif);
        Assert.Null(plain.IccProfile);
        Assert.Null(plain.Xmp);
    }

    private static PixelBuffer BufferWithOrientation(Fr frame, int orientation)
    {
        PixelBuffer buffer = GifQa.Buffer(frame, PixelFormat.Rgba8);
        buffer.Orientation = orientation;
        return buffer;
    }

    private static byte[] EncodeBuffers(IReadOnlyList<PixelBuffer> buffers, WebPEncoderOptions options)
    {
        using var output = new MemoryStream();
        Codec.Encode(buffers.Select(b => new EncodeFrame(b, TimeSpan.FromMilliseconds(80))), output, options, Ct);
        return output.ToArray();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void a14_encoding_with_icc_exif_and_xmp_and_decoding_returns_them_with_orientation_tag_set_to_frame_0s(
        bool lossless,
        bool animated
    )
    {
        byte[] icc = IccBytes(1_001);
        byte[] exif = Tiff(1);
        var options = new WebPEncoderOptions
        {
            Lossless = lossless,
            Metadata = new ImageMetadata(IccProfile: icc, Exif: exif, Xmp: XmpPacket),
        };
        var buffers = new List<PixelBuffer> { BufferWithOrientation(Noise(24, 18, 1), 6) };
        if (animated)
            buffers.Add(BufferWithOrientation(Noise(24, 18, 2), 3));
        byte[] file = EncodeBuffers(buffers, options);
        buffers.ForEach(b => b.Dispose());

        byte[] expectedExif = Tiff(6);
        ImageInfo info = WpQa.Identify(file);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(XmpPacket, info.Xmp);
        Assert.Equal(expectedExif, info.Exif);
        Assert.Equal(6, OrientationOf(info.Exif));
        Assert.Equal(6, info.Orientation);
        ImageInfo decoded = WpQa.DecodeAll(file).Info;
        Assert.Equal(icc, decoded.IccProfile);
        Assert.Equal(XmpPacket, decoded.Xmp);
        Assert.Equal(expectedExif, decoded.Exif);

        // The chunks: ICCP before the image data, EXIF and XMP after it, no Exif prefix, the VP8X flags set.
        List<WpChunk> top = WpQa.TopChunks(file);
        string[] names = [.. top.Select(c => c.FourCc)];
        Assert.Equal("VP8X", names[0]);
        int flags = file[top[0].DataOffset];
        Assert.Equal(WpQa.FlagIcc | WpQa.FlagExif | WpQa.FlagXmp, flags & (WpQa.FlagIcc | WpQa.FlagExif | WpQa.FlagXmp));
        Assert.Equal(animated, (flags & WpQa.FlagAnim) != 0);
        int image = Array.FindIndex(names, n => n is "VP8 " or "VP8L" or "ANMF");
        Assert.True(
            Array.IndexOf(names, "ICCP") < image
                && Array.IndexOf(names, "EXIF") > image
                && Array.IndexOf(names, "XMP ") > Array.IndexOf(names, "EXIF")
        );
        WpChunk exifChunk = top.Single(c => c.FourCc == "EXIF");
        Assert.Equal(expectedExif, file[exifChunk.DataOffset..(exifChunk.DataOffset + exifChunk.Size)]);
    }

    [Fact]
    public void a14_an_orientation_without_exif_writes_a_minimal_exif_with_the_tag_and_orientation_1_writes_none()
    {
        using PixelBuffer rotated = BufferWithOrientation(Noise(8, 8, 4), 8);
        ImageInfo info = WpQa.Identify(EncodeBuffers([rotated], new WebPEncoderOptions()));
        Assert.Equal(8, info.Orientation);
        Assert.Equal(8, OrientationOf(info.Exif));
        using PixelBuffer upright = BufferWithOrientation(Noise(8, 8, 4), 1);
        ImageInfo plain = WpQa.Identify(EncodeBuffers([upright], new WebPEncoderOptions()));
        Assert.Null(plain.Exif);
        Assert.Equal(1, plain.Orientation);
    }

    private static DocumentRevision Revision(DocumentMetadata metadata)
    {
        var size = new SizeI(8, 8);
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            metadata
        );
    }

    private static async Task<(byte[] File, ExportResult Result)> ExportWebPAsync(
        DocumentMetadata metadata,
        MetadataPolicy policy,
        WebPOptions options
    )
    {
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), text: null);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-webpqa-{Guid.NewGuid():N}.webp");
        try
        {
            var settings = new ExportSettings("webp", options, Resize: null, policy, ExportColorMode.KeepWorkingProfile);
            ExportResult result = await service.ExportAsync(Revision(metadata), path, settings, null, Ct);
            return (await File.ReadAllBytesAsync(path, Ct), result);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a14_an_export_with_preserve_writes_exif_and_xmp_and_warns_for_iptc()
    {
        byte[] exif = Tiff(1);
        var metadata = new DocumentMetadata
        {
            ExifBlock = exif,
            XmpBlock = XmpPacket,
            IptcBlock = new byte[] { 0x1C, 0x02, 0x05, 0x00, 0x02, 0x41, 0x42 },
        };
        var (file, result) = await ExportWebPAsync(
            metadata,
            MetadataPolicy.Preserve,
            new WebPOptions(Lossless: true, Quality: 75)
        );

        ImageInfo info = WpQa.Identify(file);
        Assert.Equal(XmpPacket, info.Xmp);
        Assert.NotNull(info.Exif);
        Assert.Equal(1, OrientationOf(info.Exif));
        Assert.Equal(exif, info.Exif);
        var warning = Assert.Single(result.Warnings, w => w.Code == "export.metadata-not-carried");
        Assert.Contains("IPTC", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("EXIF", warning.Message, StringComparison.Ordinal);
    }

    // ===== A15 / A16 / A22: the encode corpus =========================================================================

    private sealed record EncodeCase(
        string Id,
        string[] Sources,
        int[]? DurationsMs,
        WebPEncoderOptions Options,
        string[] MetadataFiles,
        int Orientation,
        string Format,
        string Sha256
    );

    private static string EncodeDir => WpQa.Dir("webp-encode");

    private static List<EncodeCase> EncodeCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(EncodeDir, "encode.json")));
        var cases = new List<EncodeCase>();
        foreach (JsonElement c in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            JsonElement source = c.GetProperty("source");
            string[] sources =
                source.ValueKind == JsonValueKind.Array
                    ? [.. source.EnumerateArray().Select(s => s.GetString()!)]
                    : [source.GetString()!];
            JsonElement durations = c.GetProperty("durationsMs");
            JsonElement o = c.GetProperty("options");
            JsonElement metadata = c.GetProperty("metadata");
            string[] files =
                metadata.ValueKind == JsonValueKind.Object
                    ? new[] { "icc", "exif", "xmp" }.Select(k => metadata.GetProperty(k).GetString() ?? "").ToArray()
                    : Array.Empty<string>();
            Assert.False(c.TryGetProperty("pending", out _), c.GetProperty("id").GetString());
            cases.Add(
                new EncodeCase(
                    c.GetProperty("id").GetString()!,
                    sources,
                    durations.ValueKind == JsonValueKind.Array ? [.. durations.EnumerateArray().Select(d => d.GetInt32())] : null,
                    new WebPEncoderOptions
                    {
                        Lossless = o.GetProperty("lossless").GetBoolean(),
                        Quality = o.GetProperty("quality").GetInt32(),
                        Effort = o.GetProperty("effort").GetInt32(),
                        Exact = o.GetProperty("exact").GetBoolean(),
                        LoopCount = o.GetProperty("loopCount").GetInt32(),
                        MaxKeyframeDistance = o.GetProperty("maxKeyframeDistance").GetInt32(),
                    },
                    files,
                    c.GetProperty("orientation").GetInt32(),
                    c.GetProperty("format").GetString()!,
                    c.GetProperty("sha256").GetString()!
                )
            );
        }
        return cases;
    }

    private static Fr ReadSource(string relative) => WpPam.Read(Path.Combine(EncodeDir, relative)).ToFr();

    private static byte[] EncodeCorpusCase(EncodeCase row)
    {
        PixelFormat format = row.Format == "Bgra8" ? PixelFormat.Bgra8 : PixelFormat.Rgba8;
        var buffers = new List<PixelBuffer>();
        try
        {
            foreach (string source in row.Sources)
            {
                PixelBuffer buffer = GifQa.Buffer(ReadSource(source), format);
                buffer.Orientation = row.Orientation;
                buffers.Add(buffer);
            }
            ImageMetadata? metadata =
                row.MetadataFiles.Length == 0
                    ? null
                    : new ImageMetadata(
                        IccProfile: row.MetadataFiles[0].Length == 0
                            ? null
                            : File.ReadAllBytes(Path.Combine(EncodeDir, row.MetadataFiles[0])),
                        Exif: row.MetadataFiles[1].Length == 0
                            ? null
                            : File.ReadAllBytes(Path.Combine(EncodeDir, row.MetadataFiles[1])),
                        Xmp: row.MetadataFiles[2].Length == 0
                            ? null
                            : File.ReadAllBytes(Path.Combine(EncodeDir, row.MetadataFiles[2]))
                    );
            using var output = new MemoryStream();
            Codec.Encode(
                buffers.Select((b, i) => new EncodeFrame(b, TimeSpan.FromMilliseconds(row.DurationsMs?[i] ?? 0))),
                output,
                row.Options with
                {
                    Metadata = metadata,
                },
                Ct
            );
            return output.ToArray();
        }
        finally
        {
            buffers.ForEach(b => b.Dispose());
        }
    }

    public static IEnumerable<TheoryDataRow<string>> StillEncodeCases() =>
        EncodeCases().Where(c => c.Sources.Length == 1).Select(c => new TheoryDataRow<string>(c.Id));

    public static IEnumerable<TheoryDataRow<string>> AnimationEncodeCases() =>
        EncodeCases().Where(c => c.Sources.Length > 1).Select(c => new TheoryDataRow<string>(c.Id));

    private static void AssertEncodesToRecordedHash(string id)
    {
        EncodeCase row = EncodeCases().Single(c => c.Id == id);
        byte[] expected = File.ReadAllBytes(Path.Combine(EncodeDir, "references", id + ".webp"));
        Assert.Equal(row.Sha256, WpQa.Sha256(expected));
        byte[] managed = EncodeCorpusCase(row);
        int common = Math.Min(managed.Length, expected.Length);
        int firstDifference = managed.AsSpan(0, common).CommonPrefixLength(expected.AsSpan(0, common));
        Assert.True(
            WpQa.Sha256(managed) == row.Sha256,
            $"{id}: managed {managed.Length} bytes, libwebp {expected.Length}; first difference at byte {(managed.Length == expected.Length && firstDifference == common ? -1 : firstDifference)}"
        );
    }

    [Theory]
    [MemberData(nameof(StillEncodeCases))]
    public void a15_every_still_of_the_encode_corpus_encodes_to_the_bytes_of_libwebps_encode(string id) =>
        AssertEncodesToRecordedHash(id);

    [Theory]
    [MemberData(nameof(AnimationEncodeCases))]
    public void a16_every_animation_of_the_encode_corpus_encodes_to_the_bytes_of_libwebps_anim_encoder(string id) =>
        AssertEncodesToRecordedHash(id);

    [Fact]
    public void a15_the_corpus_covers_lossy_lossy_with_alpha_and_lossless_at_every_effort_exact_and_not_and_stays_within_its_caps()
    {
        List<EncodeCase> cases = EncodeCases();
        Assert.InRange(cases.Count, 100, 600);
        Assert.True(
            Directory.EnumerateFiles(EncodeDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
                <= 8 * 1024 * 1024
        );
        EncodeCase[] stills = [.. cases.Where(c => c.Sources.Length == 1)];
        foreach (bool lossless in new[] { false, true })
        foreach (int effort in Enumerable.Range(0, 7))
            Assert.Contains(
                stills,
                c =>
                    c.Options.Lossless == lossless
                    && c.Options.Effort == effort
                    && c.Sources[0].EndsWith("photo.pam", StringComparison.Ordinal)
            );
        foreach (bool lossless in new[] { false, true })
            Assert.Contains(
                stills,
                c => c.Options.Lossless == lossless && c.Sources[0].EndsWith("alpha.pam", StringComparison.Ordinal)
            );
        Assert.Contains(stills, c => c.Options.Exact);
        Assert.Contains(stills, c => !c.Options.Exact);
        foreach (int quality in new[] { 0, 25, 50, 75, 90, 100 })
            Assert.Contains(stills, c => c.Options.Quality == quality);
        foreach (int distance in new[] { 0, 1, 3 })
            Assert.Contains(cases.Where(c => c.Sources.Length > 1), c => c.Options.MaxKeyframeDistance == distance);
    }

    // ===== A17: lossless round trips ==================================================================================

    public static IEnumerable<TheoryDataRow<string, int, bool>> LosslessRoundTrips() =>
        from source in new[] { "photo", "alpha", "pal256", "pal2", "size-33x65" }
        from effort in Enumerable.Range(0, 7)
        from exact in new[] { false, true }
        select new TheoryDataRow<string, int, bool>(source, effort, exact);

    [Theory]
    [MemberData(nameof(LosslessRoundTrips))]
    public void a17_a_lossless_encode_decodes_to_the_input_except_the_colour_of_alpha_0_pixels_when_exact_is_false(
        string source,
        int effort,
        bool exact
    )
    {
        Fr input = ReadSource($"sources/{source}.pam");
        byte[] file = WpQa.Enc(
            [input],
            new WebPEncoderOptions
            {
                Lossless = true,
                Effort = effort,
                Exact = exact,
            }
        );
        Got decoded = WpQa.DecodeOne(file, 0);
        Assert.Equal((input.W, input.H), (decoded.Width, decoded.Height));
        for (int y = 0; y < input.H; y++)
        for (int x = 0; x < input.W; x++)
        {
            Col want = input.At(x, y);
            Col got = decoded.At(x, y);
            if (!exact && want.A == 0)
                Assert.True(got.A == 0, $"{source} e{effort}: pixel ({x},{y}) alpha {got.A}");
            else
                Assert.True(want == got, $"{source} e{effort} exact {exact}: pixel ({x},{y}) {got}, expected {want}");
        }
    }

    [Fact]
    public void a17_transparent_pixels_of_a_lossless_encode_keep_their_colour_with_exact_and_may_lose_it_without()
    {
        Fr input = Fr.Make(16, 16, (x, y) => (x + y) % 3 == 0 ? new Col(200, 10, 90, 0) : new Col(x * 10, y * 10, 50));
        Got exact = WpQa.DecodeOne(WpQa.Enc([input], new WebPEncoderOptions { Lossless = true, Exact = true }), 0);
        WpQa.AssertFrame(input, exact, "exact");
        Got plain = WpQa.DecodeOne(WpQa.Enc([input], new WebPEncoderOptions { Lossless = true }), 0);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            Col want = input.At(x, y);
            if (want.A == 255)
                Assert.Equal(want, plain.At(x, y));
            else
                Assert.Equal(0, plain.At(x, y).A);
        }
    }

    [Fact]
    public void a17_the_corpus_outputs_together_use_each_of_the_four_transforms_the_colour_cache_and_an_entropy_image_of_more_than_one_group()
    {
        int transforms = 0,
            maxCacheBits = 0,
            maxGroups = 0,
            lossless = 0;
        var seen = new List<(int Transforms, int Cache, int Groups)>();
        Vp8LDecoder.StructureHook = (t, c, g) => seen.Add((t, c, g));
        try
        {
            foreach (
                string path in Directory
                    .EnumerateFiles(Path.Combine(EncodeDir, "references"), "*.webp")
                    .Order(StringComparer.Ordinal)
            )
            {
                byte[] file = File.ReadAllBytes(path);
                if (!WpQa.TopChunks(file).Any(c => c.FourCc == "VP8L"))
                    continue;
                if (WpQa.TopChunks(file).Any(c => c.FourCc == "ANMF"))
                    continue;
                lossless++;
                WpQa.DecodeAll(file);
            }
        }
        finally
        {
            Vp8LDecoder.StructureHook = null;
        }
        foreach ((int t, int c, int g) in seen)
        {
            transforms |= t;
            maxCacheBits = Math.Max(maxCacheBits, c);
            maxGroups = Math.Max(maxGroups, g);
        }
        Assert.True(lossless > 20, $"{lossless} lossless stills");
        Assert.Equal(15, transforms);
        Assert.True(maxCacheBits > 0, "no corpus output uses the colour cache");
        Assert.True(maxGroups > 1, "no corpus output has an entropy image of more than one group");
    }

    // ===== A19: animation frame optimisation ==========================================================================

    private static Fr Background(int w, int h) =>
        Fr.Make(w, h, (x, y) => new Col((x * 5) & 255, (y * 9) & 255, ((x ^ y) * 13) & 255));

    private static Fr SpriteAt(Fr background, int x0, int y0) =>
        Fr.Make(
            background.W,
            background.H,
            (x, y) => x >= x0 && x < x0 + 10 && y >= y0 && y < y0 + 10 ? new Col(255, 255, 0) : background.At(x, y)
        );

    private sealed record Rect(int X, int Y, int W, int H, bool NoBlend, bool DisposeBackground, int Ms);

    private static List<Rect> AnmfRects(byte[] file) =>
        [
            .. WpQa.TopChunks(file)
                .Where(c => c.FourCc == "ANMF")
                .Select(c =>
                {
                    int d = c.DataOffset;
                    int U24(int at) => file[at] | (file[at + 1] << 8) | (file[at + 2] << 16);
                    return new Rect(
                        U24(d) * 2,
                        U24(d + 3) * 2,
                        U24(d + 6) + 1,
                        U24(d + 9) + 1,
                        (file[d + 15] & 2) != 0,
                        (file[d + 15] & 1) != 0,
                        U24(d + 12)
                    );
                }),
        ];

    [Fact]
    public void a19_a_sprite_moving_on_a_static_background_encodes_frames_1_on_as_rectangles_smaller_than_the_canvas_and_decodes_back()
    {
        Fr background = Background(64, 48);
        Fr[] frames = [.. Enumerable.Range(0, 6).Select(i => SpriteAt(background, 4 + (i * 8), 6 + (i * 5)))];
        byte[] file = WpQa.Enc(frames, new WebPEncoderOptions { Lossless = true });
        List<Rect> rects = AnmfRects(file);
        Assert.Equal(6, rects.Count);
        Assert.Equal(6, WpQa.Identify(file).FrameCount);
        Assert.All(rects.Skip(1), r => Assert.True(r.W * r.H < 64 * 48, $"{r.W}x{r.H}"));
        Decoded decoded = WpQa.DecodeAll(file);
        Assert.Equal(6, decoded.Frames.Count);
        for (int k = 0; k < 6; k++)
            WpQa.AssertFrame(frames[k], decoded.Frames[k], $"frame {k}");
    }

    [Fact]
    public void a19_two_identical_consecutive_frames_come_back_as_one_frame_whose_delay_is_their_sum()
    {
        Fr background = Background(32, 32);
        Fr a = SpriteAt(background, 2, 2),
            b = SpriteAt(background, 12, 12);
        byte[] file = WpQa.Enc([a, a, b], new WebPEncoderOptions { Lossless = true }, delaysMs: [100, 200, 50]);
        ImageInfo info = WpQa.Identify(file);
        Assert.Equal(2, info.FrameCount);
        Assert.Equal([300, 50], info.Animation!.FrameDelays.Select(d => (int)d.TotalMilliseconds));
        Decoded decoded = WpQa.DecodeAll(file);
        WpQa.AssertFrame(a, decoded.Frames[0]);
        WpQa.AssertFrame(b, decoded.Frames[1]);
        Assert.Equal([300, 50], AnmfRects(file).Select(r => r.Ms));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public void a19_max_keyframe_distance_n_leaves_no_run_of_more_than_n_minus_1_frames_between_full_canvas_frames_written_without_blending(
        int distance
    )
    {
        Fr background = Background(48, 40);
        Fr[] frames = [.. Enumerable.Range(0, 10).Select(i => SpriteAt(background, 2 + (i * 3), 4 + (i * 2)))];
        byte[] file = WpQa.Enc(frames, new WebPEncoderOptions { Lossless = true, MaxKeyframeDistance = distance });
        List<Rect> rects = AnmfRects(file);
        Assert.Equal(10, rects.Count);
        List<int> keyframes =
        [
            .. Enumerable.Range(0, rects.Count).Where(i => rects[i].W == 48 && rects[i].H == 40 && rects[i].NoBlend),
        ];
        Assert.Contains(0, keyframes);
        for (int i = 1; i < keyframes.Count; i++)
            Assert.True(
                keyframes[i] - keyframes[i - 1] - 1 <= distance - 1,
                $"keyframes {keyframes[i - 1]} and {keyframes[i]} with MaxKeyframeDistance {distance}"
            );
        Assert.True(rects.Count - keyframes[^1] - 1 <= distance - 1, "the tail of the animation");
        Decoded decoded = WpQa.DecodeAll(file);
        for (int k = 0; k < 10; k++)
            WpQa.AssertFrame(frames[k], decoded.Frames[k], $"frame {k}");
    }

    // ===== A20: the options and the refusals ==========================================================================

    [Theory]
    [InlineData("Quality", -1)]
    [InlineData("Quality", 101)]
    [InlineData("Effort", -1)]
    [InlineData("Effort", 7)]
    [InlineData("LoopCount", -1)]
    [InlineData("LoopCount", 65_536)]
    [InlineData("MaxKeyframeDistance", -1)]
    public void a20_options_outside_their_range_are_refused_with_argument_out_of_range(string property, int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            property switch
            {
                "Quality" => new WebPEncoderOptions { Quality = value },
                "Effort" => new WebPEncoderOptions { Effort = value },
                "LoopCount" => new WebPEncoderOptions { LoopCount = value },
                _ => new WebPEncoderOptions { MaxKeyframeDistance = value },
            }
        );
    }

    [Fact]
    public void a20_the_boundaries_of_the_ranges_and_the_defaults_are_accepted()
    {
        var edge = new WebPEncoderOptions
        {
            Quality = 0,
            Effort = 0,
            LoopCount = 0,
            MaxKeyframeDistance = 0,
        };
        var other = new WebPEncoderOptions
        {
            Quality = 100,
            Effort = 6,
            LoopCount = 65_535,
            MaxKeyframeDistance = int.MaxValue,
        };
        Assert.Equal((0, 0, 0, 0), (edge.Quality, edge.Effort, edge.LoopCount, edge.MaxKeyframeDistance));
        Assert.Equal((100, 6, 65_535, int.MaxValue), (other.Quality, other.Effort, other.LoopCount, other.MaxKeyframeDistance));
        var defaults = new WebPEncoderOptions();
        Assert.Equal(
            (false, 75, 4, false, 0, 0),
            (
                defaults.Lossless,
                defaults.Quality,
                defaults.Effort,
                defaults.Exact,
                defaults.LoopCount,
                defaults.MaxKeyframeDistance
            )
        );
    }

    private static void AssertRefusesWithNothingWritten(string what, Func<IEnumerable<EncodeFrame>> frames)
    {
        using var output = new MemoryStream();
        Exception? thrown = Record.Exception(() => Codec.Encode(frames(), output, new WebPEncoderOptions(), Ct));
        Assert.True(thrown is ArgumentException, $"{what}: threw {thrown?.GetType().Name ?? "nothing"}");
        Assert.True(output.Length == 0, $"{what}: {output.Length} bytes were written");
    }

    [Fact]
    public void a20_encode_refuses_an_empty_sequence_a_mismatched_frame_a_wrong_format_a_huge_side_and_a_bad_delay_writing_nothing()
    {
        AssertRefusesWithNothingWritten("empty", () => []);
        using PixelBuffer a = GifQa.Buffer(Noise(8, 8, 1), PixelFormat.Rgba8);
        using PixelBuffer otherSize = GifQa.Buffer(Noise(9, 8, 2), PixelFormat.Rgba8);
        using PixelBuffer otherFormat = GifQa.Buffer(Noise(8, 8, 3), PixelFormat.Bgra8);
        using PixelBuffer gray = PixelBuffer.Allocate(8, 8, PixelFormat.Gray8);
        using PixelBuffer rgb16 = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba16);
        using PixelBuffer wide = PixelBuffer.Allocate(16_384, 1, PixelFormat.Rgba8);
        using PixelBuffer tall = PixelBuffer.Allocate(1, 16_384, PixelFormat.Rgba8);
        AssertRefusesWithNothingWritten("another size, second", () => [new EncodeFrame(a), new EncodeFrame(otherSize)]);
        AssertRefusesWithNothingWritten(
            "another size, fourth",
            () => [new EncodeFrame(a), new EncodeFrame(a), new EncodeFrame(a), new EncodeFrame(otherSize)]
        );
        AssertRefusesWithNothingWritten("another format", () => [new EncodeFrame(a), new EncodeFrame(otherFormat)]);
        AssertRefusesWithNothingWritten("Gray8", () => [new EncodeFrame(gray)]);
        AssertRefusesWithNothingWritten("Rgba16", () => [new EncodeFrame(rgb16)]);
        AssertRefusesWithNothingWritten("width 16,384", () => [new EncodeFrame(wide)]);
        AssertRefusesWithNothingWritten("height 16,384", () => [new EncodeFrame(tall)]);
        AssertRefusesWithNothingWritten("negative delay", () => [new EncodeFrame(a, TimeSpan.FromMilliseconds(-1))]);
        AssertRefusesWithNothingWritten(
            "delay over 16,777,215 ms",
            () => [new EncodeFrame(a, TimeSpan.FromMilliseconds(16_777_216))]
        );
        AssertRefusesWithNothingWritten(
            "delay over, third frame",
            () => [new EncodeFrame(a), new EncodeFrame(a), new EncodeFrame(a, TimeSpan.FromMilliseconds(16_777_216))]
        );

        // The boundaries encode.
        using var ok = new MemoryStream();
        using PixelBuffer second = GifQa.Buffer(Noise(8, 8, 9), PixelFormat.Rgba8);
        Codec.Encode(
            [new EncodeFrame(a, TimeSpan.FromMilliseconds(16_777_215)), new EncodeFrame(second, TimeSpan.Zero)],
            ok,
            new WebPEncoderOptions { Lossless = true },
            Ct
        );
        Assert.Equal([16_777_215, 0], WpQa.Identify(ok.ToArray()).Animation!.FrameDelays.Select(d => (int)d.TotalMilliseconds));
        using var widest = new MemoryStream();
        using PixelBuffer limit = GifQa.Buffer(Fr.Make(16_383, 1, (x, _) => new Col(x & 255, 0, 0)), PixelFormat.Rgba8);
        Codec.Encode([new EncodeFrame(limit)], widest, new WebPEncoderOptions { Lossless = true }, Ct);
        Assert.Equal(16_383, WpQa.Identify(widest.ToArray()).Width);
    }

    // ===== A21: a buffer rewritten between frames ====================================================================

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void a21_an_animation_encoded_from_one_rewritten_buffer_decodes_back_to_the_frames_as_they_were_when_pulled(
        bool lossless
    )
    {
        Fr[] frames = [.. Enumerable.Range(0, 5).Select(i => Noise(20, 14, i * 17))];
        var options = new WebPEncoderOptions { Lossless = lossless, Effort = 2 };
        using PixelBuffer shared = PixelBuffer.Allocate(20, 14, PixelFormat.Rgba8);
        IEnumerable<EncodeFrame> Rewriting()
        {
            for (int i = 0; i < frames.Length; i++)
            {
                GifQa.Fill(shared, frames[i], PixelFormat.Rgba8);
                yield return new EncodeFrame(shared, TimeSpan.FromMilliseconds(40));
                GifQa.Fill(shared, Filled(20, 14, new Col(1, 2, 3, 255)), PixelFormat.Rgba8);
            }
        }
        using var output = new MemoryStream();
        Codec.Encode(Rewriting(), output, options, Ct);
        byte[] fromOne = output.ToArray();
        Decoded decoded = WpQa.DecodeAll(fromOne);
        Assert.Equal(5, decoded.Frames.Count);
        if (lossless)
            for (int i = 0; i < 5; i++)
                WpQa.AssertFrame(frames[i], decoded.Frames[i], $"frame {i}");
        Assert.Equal(WpQa.Sha256(WpQa.Enc(frames, options, delaysMs: [40, 40, 40, 40, 40])), WpQa.Sha256(fromOne));
    }

    private static Fr Filled(int w, int h, Col c) => WpQa.Filled(w, h, c);
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    public const string WebPBase = "5e166392d";

    // The epic's end: "test(imaging): take the gif-decode fix-wave campaign", the auto/webp-codec tip, second parent of
    // 92f3510b2 (Merge branch 'auto/webp-codec').
    public const string WebPEnd = "7863eb97279862ff56f56f82cd2327a95e505e23";

    // ===== A18: size and SSIM against libwebp on the 24 photographs =====================================================

    private static double LumaOf(Col c) => (0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B);

    // Mean SSIM over 8x8 windows (stride 4) of the BT.601 luma, K1 0.01, K2 0.03, L 255.
    private static double MeanLumaSsim(Fr a, Fr b)
    {
        Assert.Equal((a.W, a.H), (b.W, b.H));
        double[] x = [.. a.Px.Select(LumaOf)];
        double[] y = [.. b.Px.Select(LumaOf)];
        const double c1 = 0.01 * 255 * 0.01 * 255,
            c2 = 0.03 * 255 * 0.03 * 255;
        double total = 0;
        int windows = 0;
        for (int top = 0; top + 8 <= a.H; top += 4)
        for (int left = 0; left + 8 <= a.W; left += 4)
        {
            double sx = 0,
                sy = 0,
                sxx = 0,
                syy = 0,
                sxy = 0;
            for (int j = 0; j < 8; j++)
            for (int i = 0; i < 8; i++)
            {
                double p = x[((top + j) * a.W) + left + i],
                    q = y[((top + j) * a.W) + left + i];
                sx += p;
                sy += q;
                sxx += p * p;
                syy += q * q;
                sxy += p * q;
            }
            double mx = sx / 64,
                my = sy / 64;
            double vx = (sxx / 64) - (mx * mx),
                vy = (syy / 64) - (my * my),
                cov = (sxy / 64) - (mx * my);
            total += ((2 * mx * my) + c1) * ((2 * cov) + c2) / (((mx * mx) + (my * my) + c1) * (vx + vy + c2));
            windows++;
        }
        return total / windows;
    }

    private static Fr PngFrame(string path)
    {
        using IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(path));
        using PixelBuffer buffer = WpQa.Registry.DecodeToBuffer(source, 0, null, PixelFormat.Rgba8, null, WpQa.Ct);
        return Fr.Make(
            buffer.Width,
            buffer.Height,
            (x, y) =>
            {
                ReadOnlySpan<byte> row = buffer.GetRow(0, y);
                return new Col(row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]);
            }
        );
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void a18_on_the_24_benchmark_photographs_the_managed_encodes_are_within_the_size_ratios_of_libwebps_at_equal_or_better_ssim()
    {
        string images = VerificationAssets.Path("benchmark/webp/images");
        string pngs = VerificationAssets.Path("benchmark/png/images");
        string[] names = [.. Enumerable.Range(1, 24).Select(n => $"kodim{n:00}")];
        if (
            new FileInfo(Path.Combine(images, "kodim01-lossy.webp")).Length < 1_000
            || new FileInfo(Path.Combine(pngs, "kodim01.png")).Length < 1_000
        )
        {
            Assert.Skip("benchmark.webp is not fetched here");
            return;
        }

        var rows = new (long Lossy, long RefLossy, long Lossless, long RefLossless, double Ssim, double RefSsim)[names.Length];
        Parallel.For(
            0,
            names.Length,
            new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = WpQa.Ct },
            i =>
            {
                string name = names[i];
                Fr source = PngFrame(Path.Combine(pngs, name + ".png"));
                byte[] refLossy = File.ReadAllBytes(Path.Combine(images, name + "-lossy.webp"));
                byte[] refLossless = File.ReadAllBytes(Path.Combine(images, name + "-lossless.webp"));
                byte[] lossy = WpQa.Enc([source], new WebPEncoderOptions { Quality = 75, Effort = 4 });
                byte[] lossless = WpQa.Enc(
                    [source],
                    new WebPEncoderOptions
                    {
                        Lossless = true,
                        Quality = 75,
                        Effort = 4,
                    }
                );
                double ssim = MeanLumaSsim(source, WpQa.DecodeOne(lossy, 0).ToFr());
                double refSsim = MeanLumaSsim(source, WpQa.DecodeOne(refLossy, 0).ToFr());
                rows[i] = (lossy.Length, refLossy.Length, lossless.Length, refLossless.Length, ssim, refSsim);
            }
        );

        double lossyRatio = (double)rows.Sum(r => r.Lossy) / rows.Sum(r => r.RefLossy);
        double losslessRatio = (double)rows.Sum(r => r.Lossless) / rows.Sum(r => r.RefLossless);
        double ssim = rows.Average(r => r.Ssim),
            refSsim = rows.Average(r => r.RefSsim);
        Assert.True(lossyRatio <= 1.10, $"lossy total is {lossyRatio:F4} times libwebp's");
        Assert.True(ssim >= refSsim - 1e-12, $"mean SSIM {ssim:F6} against libwebp's {refSsim:F6}");
        Assert.True(losslessRatio <= 1.05, $"lossless total is {losslessRatio:F4} times libwebp's");
    }

    // ===== A22: the recorded hashes ==================================================================================

    [Fact]
    public void a22_every_encode_case_has_a_recorded_hash_equal_to_its_reference_file_and_the_aot_check_pins_its_hashes()
    {
        List<EncodeCase> cases = EncodeCases();
        string[] files =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(EncodeDir, "references"), "*.webp")
                .Select(Path.GetFileNameWithoutExtension)
                .Order(StringComparer.Ordinal)!,
        ];
        Assert.Equal([.. cases.Select(c => c.Id).Order(StringComparer.Ordinal)], files);
        foreach (EncodeCase row in cases)
            Assert.Equal(row.Sha256, WpQa.Sha256(File.ReadAllBytes(Path.Combine(EncodeDir, "references", row.Id + ".webp"))));
        Assert.Equal(cases.Count, cases.Select(c => c.Id).Distinct().Count());

        Check check = Assert.Single(
            CheckRegistry.All,
            c => c.Module == "Imaging/Codecs/WebP" && c.Name == "WebP encodes give pinned hashes"
        );
        using var context = new CheckContext();
        check.Run(context);
    }

    [Fact]
    public void a22_ci_runs_the_webp_encode_references_dispatch_and_the_aot_legs_at_the_pinned_widths()
    {
        string workflow = File.ReadAllText(Path.Combine(WpQa.RepoRoot(), ".github", "workflows", "ci.yml"));
        Assert.Contains("steps.value.outputs.format == 'webp-encode'", workflow, StringComparison.Ordinal);
        Assert.Contains("--expect v128 --minimum-expected-checks", workflow, StringComparison.Ordinal);
        Assert.Contains("--expect v128,v256", workflow, StringComparison.Ordinal);
        foreach (string rid in new[] { "win-x64", "linux-arm64", "osx-arm64" })
            Assert.Contains($"rid: {rid}", workflow, StringComparison.Ordinal);
        Assert.Contains("IlcInstructionSet=x86-64-v3", workflow, StringComparison.Ordinal);
    }

    // ===== A23: one codec on parallel threads ========================================================================

    [Fact]
    public void a23_one_codec_decoding_eight_corpus_files_on_parallel_threads_equals_decoding_them_one_by_one()
    {
        string[] ids =
        [
            "lossy-q50-m4",
            "lossy-part4",
            "alpha-c1-fgrad",
            "alpha-levels",
            "lossless-predictor",
            "lossless-cache10",
            "anim-blend1-dispose0",
            "anim-keyframes",
        ];
        byte[][] files = [.. ids.Select(WpQa.CaseBytes)];
        var shared = new WebPCodec();
        byte[][] serial = [.. files.Select(f => AllData(WpQa.DecodeAll(f, codec: shared)))];
        Assert.Contains(ids, id => id.StartsWith("anim", StringComparison.Ordinal));

        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        for (int round = 0; round < 30; round++)
        {
            Parallel.For(
                0,
                8,
                new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = WpQa.Ct },
                i =>
                {
                    byte[] data = AllData(WpQa.DecodeAll(files[i], codec: shared));
                    if (!data.AsSpan().SequenceEqual(serial[i]))
                        failures.Add($"round {round} file {ids[i]}");
                }
            );
        }
        Assert.Empty(failures);
    }

    private static byte[] AllData(Decoded decoded) => [.. decoded.Frames.SelectMany(f => f.Data)];

    // ===== A24: the webp-decode fuzz target ==========================================================================

    private static FuzzTarget WebPFuzz =>
        FuzzTargets.Find("webp-decode") ?? throw new InvalidOperationException("no webp-decode target");

    private static byte[] FuzzInput(byte selector, byte[] file) => [selector, .. file];

    [Fact]
    public void a24_the_target_decodes_every_frame_or_one_frame_by_its_selector_byte()
    {
        byte[] file = FourFrameAnimation(out _);
        var seenFrames = new HashSet<int>();
        for (int selector = 0; selector < 16; selector++)
        {
            var calls = new List<(string Kind, int Frame)>();
            WebPDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                WebPFuzz.Run(FuzzInput((byte)selector, file), new FuzzContext(WpQa.Ct));
            }
            finally
            {
                WebPDecodeTarget.RunHook = null;
            }
            var call = Assert.Single(calls);
            if (selector % 2 == 0)
            {
                Assert.Equal("frames", call.Kind);
            }
            else
            {
                Assert.Equal("frame", call.Kind);
                Assert.InRange(call.Frame, 0, 3);
                seenFrames.Add(call.Frame);
            }
        }
        Assert.True(seenFrames.Count >= 3, "the selector reaches several frames");
    }

    [Fact]
    public void a24_the_target_runs_under_the_limits_of_section_4_and_is_seeded_by_ci_from_the_corpus_and_the_worst_seed()
    {
        DecodeLimits limits = WebPDecodeTarget.Limits();
        Assert.InRange(limits.MaxFrames, 1, 16);
        Assert.Equal(GifDecodeTarget.Limits(), limits);
        Assert.Equal(16_384, limits.MaxWidth);
        Assert.Equal(16_384, limits.MaxHeight);
        string workflow = File.ReadAllText(Path.Combine(WpQa.RepoRoot(), ".github", "workflows", "ci.yml"));
        Assert.Contains("--seeds tests/assets/verification/conformance/webp/cases", workflow, StringComparison.Ordinal);
        Assert.Contains("--seeds tests/assets/verification/fuzz/webp-decode/seeds", workflow, StringComparison.Ordinal);
        string seeds = VerificationAssets.Path("fuzz/webp-decode/seeds");
        Assert.True(File.Exists(Path.Combine(seeds, "fuzz-worst.webp")));
        Assert.NotEmpty(Directory.EnumerateFiles(Path.Combine(WpQa.CorpusDir, "cases"), "*.webp"));
        Assert.Equal("webp-decode.dict", WebPFuzz.Dictionary);
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/webp-decode/webp-decode.dict")));
    }

    [Fact]
    public void a24_the_worst_case_seed_runs_in_under_two_seconds_and_passes_the_oracle()
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path("fuzz/webp-decode/seeds/fuzz-worst.webp"));
        var elapsed = new TimeSpan[2];
        foreach (byte selector in new byte[] { 0, 1 })
        {
            using var oracle = new FuzzOracle();
            var clock = Stopwatch.StartNew();
            FuzzVerdict verdict = oracle.Evaluate(WebPFuzz, FuzzInput(selector, seed), FuzzOracle.TheoryDeadline);
            clock.Stop();
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
            Assert.True(verdict.ExceptionType is null, $"selector {selector}: {verdict.ExceptionType}: {verdict.Message}");
            elapsed[selector] = clock.Elapsed;
        }
        Assert.SkipWhen(
            typeof(WebPCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The two-second bound holds for a Release build; this is a Debug build."
        );
        for (int selector = 0; selector < elapsed.Length; selector++)
            Assert.True(
                elapsed[selector] < TimeSpan.FromSeconds(2),
                $"selector {selector}: {elapsed[selector].TotalMilliseconds:F0} ms (not instrumented)"
            );
    }

    private sealed class DisagreeingCodec(WebPCodec inner) : IImageCodec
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
        ) => inner.Decode(source, request, sink, cancellationToken) with { FrameCount = 99 };

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => inner.DecodeFrames(source, request, sink, cancellationToken) with { FrameCount = 99 };

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => inner.Encode(frames, output, options, cancellationToken);
    }

    [Fact]
    public void a24_the_oracle_fails_an_input_whose_decode_disagrees_with_identify()
    {
        byte[] file = FourFrameAnimation(out _);
        FuzzTarget liar = WebPDecodeTarget.TargetFor(() => new DisagreeingCodec(new WebPCodec()));
        foreach (byte selector in new byte[] { 0, 1 })
        {
            using var oracle = new FuzzOracle();
            Assert.Equal(FuzzKind.Pass, oracle.Evaluate(WebPFuzz, FuzzInput(selector, file), FuzzOracle.ReplayDeadline).Kind);
            FuzzVerdict verdict = oracle.Evaluate(liar, FuzzInput(selector, file), FuzzOracle.ReplayDeadline);
            Assert.NotEqual(FuzzKind.Pass, verdict.Kind);
        }
    }

    private static bool HasCleanHour(string target)
    {
        string path = Path.Combine(WpQa.RepoRoot(), "tests", "assets", "verification", "fuzz", target, "campaigns.jsonl");
        if (!File.Exists(path))
            return false;
        foreach (string line in File.ReadAllLines(path).Where(l => l.Length > 0))
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            if (
                entry.RootElement.GetProperty("seconds").GetDouble() >= 61 * 60
                && entry.RootElement.GetProperty("findings").GetInt32() == 0
            )
                return true;
        }
        return false;
    }

    [Fact]
    public void a24_the_ledger_holds_a_clean_campaign_of_61_minutes_for_webp_decode_and_every_target_the_branch_changed_and_the_floor_is_met()
    {
        Assert.True(HasCleanHour("webp-decode"), "no clean ledger line of 61 minutes or more for webp-decode");
        // The targets the epic changed are read from its own range (WebPBase..WebPEnd): diffing the base against HEAD
        // would hold the webp epic to every later epic's targets. The ledger and the floor below read the current tree:
        // the ledger only grows, and the floor holds for the whole tree.
        string[] sources = [.. FuzzTargets.All.Where(t => !t.SelfTest).SelectMany(t => t.SourcePaths).Distinct()];
        string[]? own = GitQa.OwnPaths(WebPBase, WebPEnd, sources);
        if (own is null)
        {
            Assert.Skip("the epic's range is not in this clone");
            return;
        }
        Assert.NotEmpty(own);
        string? changed = GitQa.TryRun(["diff", "--name-only", WebPBase, WebPEnd, "--", .. own]);
        Assert.NotNull(changed);
        string[] paths = changed.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var touched = new List<string>();
        foreach (FuzzTarget target in FuzzTargets.All.Where(t => !t.SelfTest))
            if (target.SourcePaths.Any(s => paths.Any(p => p == s || p.StartsWith(s + "/", StringComparison.Ordinal))))
                touched.Add(target.Id);
        Assert.Contains("webp-decode", touched);
        foreach (string id in touched)
            Assert.True(
                HasCleanHour(id),
                $"no clean ledger line of 61 minutes or more for {id}, whose listed code the branch changed"
            );

        var start = new ProcessStartInfo("python3")
        {
            WorkingDirectory = WpQa.RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("tools/gates/fuzz_floor.py");
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("python3 is not installed");
            return;
        }
        using (process)
        {
            Assert.NotNull(process);
            string output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(120_000), "fuzz_floor.py did not finish");
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("fuzz floor: met", output, StringComparison.Ordinal);
        }
    }

    // ===== A25: the bench rows =======================================================================================

    [Fact]
    public void a25_the_bench_table_has_the_six_exact_webp_rows_against_a_webp_native_and_keeps_the_existing_rows()
    {
        string root = WpQa.RepoRoot();
        using JsonDocument table = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json"))
        );
        JsonElement rows = table.RootElement.GetProperty("rows");
        string[] ids =
        [
            "webp.decode.lossy",
            "webp.decode.lossless",
            "webp.decode.alpha",
            "webp.decode.anim",
            "webp.encode.lossy",
            "webp.encode.lossless",
        ];
        foreach (string id in ids)
        {
            JsonElement row = rows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            Assert.Equal("exact", row.GetProperty("compare").GetString());
            Assert.Equal("webp", row.GetProperty("native").GetString());
        }
        foreach (string id in ids.Where(i => i.Contains("encode", StringComparison.Ordinal)))
        {
            JsonElement options = rows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id).GetProperty("options");
            Assert.Equal(75, options.GetProperty("quality").GetInt32());
            Assert.Equal(4, options.GetProperty("effort").GetInt32());
        }
        Assert.True(table.RootElement.GetProperty("natives").TryGetProperty("webp", out JsonElement native));
        string natives = native.GetRawText();
        Assert.Contains("libwebp-1.6.0", natives, StringComparison.Ordinal);
        Assert.Contains("optimized-routines", natives, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(root, "tools", "benchmarks", "webp_bench.c")));
        string bench = File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "BenchCommand.cs"));
        string decodeRow = File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "Rows", "WebPDecodeRow.cs"));
        string encodeRow = File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "Rows", "WebPEncodeRow.cs"));
        foreach (string id in ids)
            Assert.True(
                decodeRow.Contains($"\"{id}\"", StringComparison.Ordinal)
                    || encodeRow.Contains($"\"{id}\"", StringComparison.Ordinal),
                $"no WebP row class declares {id}"
            );
        Assert.Contains("WebPDecodeRow.", bench, StringComparison.Ordinal);
        Assert.Contains("WebPEncodeRow.", bench, StringComparison.Ordinal);

        // The rows above are the epic's deliverable and must still be in the current tree. The old rows are compared at the
        // epic's end (WebPEnd), not in the current tree: a later epic may change a row.
        string? before = GitQa.TryShow(WebPBase, "tests/Darkraise.Benchmarks/rows.json");
        string? atEnd = GitQa.TryShow(WebPEnd, "tests/Darkraise.Benchmarks/rows.json");
        if (before is null || atEnd is null)
        {
            Assert.Skip("the epic's revisions are not in this clone");
            return;
        }
        using JsonDocument old = JsonDocument.Parse(before);
        using JsonDocument end = JsonDocument.Parse(atEnd);
        JsonElement endRows = end.RootElement.GetProperty("rows");
        foreach (JsonElement oldRow in old.RootElement.GetProperty("rows").EnumerateArray())
        {
            string id = oldRow.GetProperty("id").GetString()!;
            JsonElement current = endRows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            Assert.True(SameRowExceptPendingManaged(oldRow, current), $"{id}: {current.GetRawText()}");
        }
    }

    // A row may drop "managed": "pending" once darkraise-bench runs its Darkraise side; nothing else may change.
    private static bool SameRowExceptPendingManaged(JsonElement old, JsonElement current) =>
        old.EnumerateObject()
            .All(p =>
                p.Name == "managed" && p.Value.ValueEquals("pending") && !current.TryGetProperty("managed", out _)
                || current.TryGetProperty(p.Name, out JsonElement value) && JsonElement.DeepEquals(p.Value, value)
            ) && current.EnumerateObject().All(p => old.TryGetProperty(p.Name, out _));

    // ===== A26: the NativeAOT checks, run under the JIT here =========================================================

    [Fact]
    public void a26_the_webp_checks_exist_and_pass_under_the_check_host_with_both_simd_widths_expected_where_the_host_has_them()
    {
        Platform platform = Platform.Current();
        Check[] webp = [.. CheckRegistry.All.Where(c => c.Module == "Imaging/Codecs/WebP")];
        foreach (
            string name in new[]
            {
                "WebP identify reads a still and an animation",
                "WebP lossy, alpha, lossless and animated decode",
                "WebP encodes give pinned hashes",
            }
        )
            Assert.Contains(webp, c => c.Name == name);
        Assert.True(
            webp.Count(c => c.Name.StartsWith("simd ", StringComparison.Ordinal)) >= 5,
            "fewer than five SIMD kernel checks"
        );

        foreach (string expect in new[] { platform.Vector256 ? "v128,v256" : "v128" })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int exit = CheckHost.Run(
                ["--expect", expect, "--module", "Imaging/Codecs/WebP"],
                CheckRegistry.All,
                platform,
                output,
                error,
                () => DateTimeOffset.UtcNow
            );
            Assert.True(exit == 0, $"--expect {expect}: {output}{error}");
            foreach (Check check in webp)
                Assert.Contains(check.Name, output.ToString(), StringComparison.Ordinal);
        }
    }

    // ===== A27: no project, no native import, no warnings, no transcendental maths ===================================

    [Fact]
    public void a27_the_change_adds_no_project_to_src()
    {
        string root = WpQa.RepoRoot();
        string[] onDisk =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
                .Where(p => !p.Contains("/obj/", StringComparison.Ordinal) && !p.Contains("/bin/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
        ];
        string[] recorded =
        [
            .. File.ReadAllLines(Path.Combine(root, "tools", "gates", "src-projects.txt"))
                .Where(l => l.Length > 0)
                .Order(StringComparer.Ordinal),
        ];
        // The list matching the projects on disk holds for the whole current tree, so it reads the tree.
        Assert.Equal(recorded, onDisk);

        // What the epic added is judged over its own range (WebPBase..WebPEnd): diffing the base against the current tree
        // would judge every later epic's projects as this one's.
        string[]? added = GitQa.AddedSrcProjects(WebPBase, WebPEnd);
        if (added is null)
        {
            Assert.Skip("the epic's range is not in this clone");
            return;
        }
        Assert.Empty(added);
    }

    private static IEnumerable<string> WebPSources() =>
        Directory
            .EnumerateFiles(Path.Combine(WpQa.RepoRoot(), "src", "Darkraise", "Imaging", "Codecs", "WebP"), "*.cs")
            .Concat([
                Path.Combine(WpQa.RepoRoot(), "src", "Darkraise", "IO", "Compression", "BoolEncoder.LibWebP.cs"),
                Path.Combine(WpQa.RepoRoot(), "src", "Darkraise", "IO", "Compression", "HuffmanCodeBuilder.LibWebP.cs"),
            ]);

    [Fact]
    public void a27_the_webp_sources_import_no_native_code()
    {
        foreach (string path in WebPSources())
        {
            string text = File.ReadAllText(path);
            foreach (string token in new[] { "DllImport", "LibraryImport", "NativeLibrary", "extern " })
                Assert.True(!text.Contains(token, StringComparison.Ordinal), $"{Path.GetFileName(path)} contains {token}");
        }
        string project = File.ReadAllText(Path.Combine(WpQa.RepoRoot(), "src", "Darkraise", "Darkraise.csproj"));
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", project, StringComparison.Ordinal);
        Assert.Contains("<AnalysisLevel>latest-recommended</AnalysisLevel>", project, StringComparison.Ordinal);
    }

    private static readonly System.Text.RegularExpressions.Regex Transcendental = new(
        @"\b(Math|MathF|double|float|Double|Single|MathHelper)\s*\.\s*(Pow|Log|Log2|Log10|LogP1|Exp|Exp2|Exp10|ExpM1|Expm1|Cbrt|Sin|Cos|Tan|Sinh|Cosh|Tanh|Asin|Acos|Atan|Atan2|Asinh|Acosh|Atanh|SinCos|SinPi|CosPi|TanPi|Hypot|RootN|ScaleB|FusedMultiplyAdd|MultiplyAddEstimate|ReciprocalEstimate|ReciprocalSqrtEstimate|IEEERemainder)\b|\b(FusedMultiplyAdd|MultiplyAddEstimate)\s*\(|\bFma\s*\.|using\s+static\s+System\.(Math|MathF|Double|Single)\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant
    );

    private static string StripCommentsAndStrings(string source)
    {
        var builder = new StringBuilder();
        int i = 0;
        while (i < source.Length)
        {
            if (source.AsSpan(i).StartsWith("//", StringComparison.Ordinal))
            {
                while (i < source.Length && source[i] != '\n')
                    i++;
            }
            else if (source.AsSpan(i).StartsWith("/*", StringComparison.Ordinal))
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 2;
            }
            else if (source[i] == '"')
            {
                i++;
                while (i < source.Length && source[i] != '"')
                    i += source[i] == '\\' ? 2 : 1;
                i++;
            }
            else
            {
                builder.Append(source[i++]);
            }
        }
        return builder.ToString();
    }

    [Fact]
    public void a27_no_webp_source_calls_a_transcendental_or_fused_member_and_the_allowed_ones_are_not_flagged()
    {
        Assert.Matches(Transcendental, StripCommentsAndStrings("double x = Math.Pow(2, y);"));
        Assert.Matches(Transcendental, StripCommentsAndStrings("float x = MathF.Log2(y);"));
        Assert.Matches(Transcendental, StripCommentsAndStrings("var z = double.Exp(1);"));
        Assert.Matches(Transcendental, StripCommentsAndStrings("a = Math.FusedMultiplyAdd(a, b, c);"));
        Assert.Matches(Transcendental, StripCommentsAndStrings("a = Math.Cbrt(a);"));
        Assert.DoesNotMatch(
            Transcendental,
            StripCommentsAndStrings(
                "a = Math.Sqrt(a) + Math.Abs(b) + Math.Floor(c) + Math.Ceiling(d) + Math.Min(e, f) + Math.Max(g, h);"
            )
        );
        Assert.DoesNotMatch(Transcendental, StripCommentsAndStrings("// Math.Pow(2, y)\nvar s = \"Math.Log(x)\";"));

        var calls = new List<string>();
        foreach (string path in WebPSources())
        {
            string[] lines = StripCommentsAndStrings(File.ReadAllText(path)).Split('\n');
            for (int n = 0; n < lines.Length; n++)
                if (Transcendental.IsMatch(lines[n]))
                    calls.Add($"{Path.GetFileName(path)}:{n + 1}: {lines[n].Trim()}");
        }
        Assert.True(calls.Count == 0, string.Join("\n", calls));
    }

    // ===== A28: documentation =========================================================================================

    [Fact]
    public void a28_cs1591_is_an_error_over_the_codecs_folder_and_every_public_webp_member_has_an_xml_doc()
    {
        string root = WpQa.RepoRoot();
        string config = File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", ".editorconfig"));
        Assert.Contains("dotnet_diagnostic.CS1591.severity = error", config, StringComparison.Ordinal);

        System.Reflection.Assembly assembly = typeof(WebPCodec).Assembly;
        string xmlPath = Path.ChangeExtension(assembly.Location, ".xml");
        Assert.True(File.Exists(xmlPath), $"no documentation file at {xmlPath}");
        var documented = new HashSet<string>(
            System.Xml.Linq.XDocument.Load(xmlPath).Descendants("member").Select(m => (string)m.Attribute("name")!)
        );
        var missing = new List<string>();
        Type[] exported = [.. assembly.GetExportedTypes().Where(t => t.Namespace == "Darkraise.Imaging.Codecs.WebP")];
        Assert.Contains(typeof(WebPEncoderOptions), exported);
        Assert.Contains(typeof(WebPCodec), exported);
        foreach (Type type in exported)
        {
            if (!documented.Contains($"T:{type.FullName}"))
                missing.Add($"T:{type.FullName}");
            var flags =
                System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.DeclaredOnly;
            foreach (
                System.Reflection.PropertyInfo property in type.GetProperties(flags).Where(p => p.Name != "EqualityContract")
            )
                if (!documented.Contains($"P:{type.FullName}.{property.Name}"))
                    missing.Add($"P:{type.FullName}.{property.Name}");
            foreach (System.Reflection.FieldInfo field in type.GetFields(flags).Where(f => !f.IsSpecialName))
                if (!documented.Contains($"F:{type.FullName}.{field.Name}"))
                    missing.Add($"F:{type.FullName}.{field.Name}");
            foreach (System.Reflection.ConstructorInfo ctor in type.GetConstructors(flags))
                if (!documented.Any(d => d.StartsWith($"M:{type.FullName}.#ctor", StringComparison.Ordinal)))
                    missing.Add($"M:{type.FullName}.#ctor");
            foreach (
                System.Reflection.MethodInfo method in type.GetMethods(flags)
                    .Where(m =>
                        !m.IsSpecialName
                        && m.GetCustomAttributes(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false).Length
                            == 0
                    )
            )
                if (!documented.Any(d => d.StartsWith($"M:{type.FullName}.{method.Name}", StringComparison.Ordinal)))
                    missing.Add($"M:{type.FullName}.{method.Name}");
        }
        Assert.True(missing.Count == 0, "undocumented: " + string.Join(", ", missing));
    }

    [Fact]
    public void a28_the_readme_webp_sample_equals_the_body_of_a_test()
    {
        string root = WpQa.RepoRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, l => l.Trim() == "## WebP");
        Assert.True(section >= 0, "no ## WebP section");
        int fence = Array.FindIndex(readme, section, l => l.StartsWith("```csharp", StringComparison.Ordinal));
        int fenceEnd = Array.FindIndex(readme, fence + 1, l => l.StartsWith("```", StringComparison.Ordinal));
        int next = Array.FindIndex(readme, section + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        Assert.True(fence > section && fence < next && fenceEnd > fence, "no sample in the WebP section");
        string[] sample = [.. readme[(fence + 1)..fenceEnd].Select(l => l.Trim()).Where(l => l.Length > 0)];
        Assert.Contains(sample, l => l.Contains("DecodeFrames", StringComparison.Ordinal));
        Assert.Contains(sample, l => l.Contains("Lossless = true", StringComparison.Ordinal));
        Assert.Contains(sample, l => l.Contains("WebPEncoderOptions", StringComparison.Ordinal));

        bool held = false;
        foreach (
            string path in Directory.EnumerateFiles(
                Path.Combine(root, "tests", "Darkraise.Tests"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            string[] lines = File.ReadAllLines(path);
            int start = Array.FindIndex(lines, l => l.Trim() == "// README:webp");
            if (start < 0)
                continue;
            int end = Array.FindIndex(lines, start + 1, l => l.Trim() == "// README:end");
            string[] body = [.. lines[(start + 1)..end].Select(l => l.Trim()).Where(l => l.Length > 0)];
            if (body.SequenceEqual(sample))
                held = true;
        }
        Assert.True(held, "no test holds the README's WebP sample between // README:webp and // README:end");
    }

    // ===== A29: the editor opens frame 0 ================================================================================

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<(
        EngineRuntime Engine,
        DocumentRevision Revision,
        ImmutableArray<ImportWarning> Warnings
    )> OpenWebPAsync(byte[] bytes)
    {
        EngineRuntime engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-webpqa-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(path, bytes, WpQa.Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: WpQa.Ct);
            return (engine, result.Document.CurrentRevision, result.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] FirstTilePixels(DocumentRevision revision)
    {
        var surface = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children)).Surface;
        int bpp = surface.Format.BytesPerPixel;
        int width = surface.Size.Width,
            height = surface.Size.Height;
        var pixels = new byte[width * height * bpp];
        using var lease = surface.ReadTile(new TileIndex(0, 0));
        for (int y = 0; y < height; y++)
            lease.Pixels.Slice(y * TileFormat.TileSize * bpp, width * bpp).CopyTo(pixels.AsSpan(y * width * bpp));
        return pixels;
    }

    // The engine's surfaces hold B, G, R, A; the expectations here are R, G, B, A.
    private static byte[] Bgra(byte[] pixels)
    {
        byte[] swapped = [.. pixels];
        for (int i = 0; i + 3 < swapped.Length; i += 4)
            (swapped[i], swapped[i + 2]) = (swapped[i + 2], swapped[i]);
        return swapped;
    }

    [Fact]
    public async Task a29_the_editor_opens_a_three_frame_webp_as_its_composited_frame_0_with_one_first_frame_only_warning()
    {
        // Frame 0 is a red 4x4 square at (2,2) on an 8x8 canvas: the composited frame 0 is transparent elsewhere.
        Fr red = WpQa.Filled(4, 4, new Col(255, 0, 0));
        Fr green = WpQa.Filled(8, 8, new Col(0, 255, 0));
        Fr blue = WpQa.Filled(8, 8, new Col(0, 0, 255));
        byte[] file = WpQa.Animation(
            8,
            8,
            [
                new WpFrame(2, 2, 4, 4, 10, true, false, [WpQa.Vp8L(red)]),
                new WpFrame(0, 0, 8, 8, 10, true, false, [WpQa.Vp8L(green)]),
                new WpFrame(0, 0, 8, 8, 10, true, false, [WpQa.Vp8L(blue)]),
            ]
        );
        var (engine, revision, warnings) = await OpenWebPAsync(file);
        await using EngineRuntime engineToDispose = engine;
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.FirstFrameOnly, warning.Kind);
        Assert.Equal(new SizeI(8, 8), revision.CanvasSize);
        byte[] pixels = Bgra(FirstTilePixels(revision));
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            ReadOnlySpan<byte> px = pixels.AsSpan(((y * 8) + x) * 4, 4);
            if (x is >= 2 and < 6 && y is >= 2 and < 6)
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, px.ToArray());
            else
                Assert.Equal(0, px[3]);
        }
    }

    [Fact]
    public async Task a29_a_truncated_lossy_still_opens_as_its_decoded_rows_with_a_recovered_corrupt_data_warning_naming_webp_truncated()
    {
        byte[] whole = WpQa.CaseBytes("lossy-q50-m4");
        byte[] file = whole[..(whole.Length * 3 / 4)];
        Decoded expected = WpQa.DecodeAll(file);
        Assert.Equal(["webp.truncated"], WpQa.Codes(expected.Info));
        var (engine, revision, warnings) = await OpenWebPAsync(file);
        await using EngineRuntime engineToDispose = engine;
        // The metadata module's read of the same chunk sequence stops at the truncated chunk too (spec §7).
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith(
            "Container at ",
            Assert.Single(warnings, w => w.Kind == ImportWarningKind.MetadataUnreadable).Message,
            StringComparison.Ordinal
        );
        ImportWarning warning = Assert.Single(warnings, w => w.Kind == ImportWarningKind.RecoveredCorruptData);
        Assert.Contains("webp.truncated", warning.Message, StringComparison.Ordinal);
        Assert.Equal(new SizeI(expected.Info.Width, expected.Info.Height), revision.CanvasSize);
        byte[] pixels = Bgra(FirstTilePixels(revision));
        Assert.True(expected.Frames[0].Data.AsSpan().SequenceEqual(pixels), "the opened pixels are not the decoded rows");
        Assert.Contains(pixels, b => b != 0);
    }

    // ===== A30: the registry and the export ===========================================================================

    [Fact]
    public void a30_the_default_registry_decodes_and_encodes_webp_with_no_host_codec_and_host_codecs_route_by_priority()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        Assert.IsType<WebPCodec>(registry.Find("webp", CodecCapabilities.Decode | CodecCapabilities.Encode));
        Fr source = Noise(20, 12, 4);
        foreach (bool lossless in new[] { false, true })
        {
            using var output = new MemoryStream();
            using PixelBuffer buffer = GifQa.Buffer(source, PixelFormat.Rgba8);
            registry.Encode("webp", [new EncodeFrame(buffer)], output, new WebPEncoderOptions { Lossless = lossless });
            using IByteSource bytes = ByteSource.FromMemory(output.ToArray());
            Assert.Equal("webp", registry.Detect(bytes)?.Id);
            using PixelBuffer decoded = registry.DecodeToBuffer(bytes, target: PixelFormat.Rgba8, cancellationToken: WpQa.Ct);
            Assert.Equal((20, 12), (decoded.Width, decoded.Height));
        }

        Assert.DoesNotContain(
            "webp",
            Darkraise.Imaging.Tests.Codecs.CodecRegistryOperationTests.KnownButUnclaimed().Select(row => row.Data.Item1)
        );

        var above = new FixtureWebPCodec();
        CodecRegistry hosted = CodecRegistry.CreateDefault().ToBuilder().Add(above, CodecPriority.Default + 1).Build();
        Assert.Same(above, hosted.Find("webp", CodecCapabilities.Decode));
        Assert.Same(above, hosted.Find("webp", CodecCapabilities.Encode));

        CodecRegistry trailing = CodecRegistry.CreateDefault().ToBuilder().Add(new FixtureWebPCodec()).Build();
        Assert.IsType<WebPCodec>(trailing.Find("webp", CodecCapabilities.Decode));
        Assert.IsType<WebPCodec>(trailing.Find("webp", CodecCapabilities.Encode));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a30_an_editor_free_export_service_exports_a_document_to_webp_lossy_and_lossless(bool lossless)
    {
        var (file, result) = await ExportWebPAsync(
            new DocumentMetadata(),
            MetadataPolicy.StripAll,
            new WebPOptions(Lossless: lossless, Quality: 80)
        );
        ImageInfo info = WpQa.Identify(file);
        Assert.Equal((8, 8, 1), (info.Width, info.Height, info.FrameCount));
        Assert.Equal(lossless, WpQa.TopChunks(file).Any(c => c.FourCc == "VP8L"));
        Assert.Equal(!lossless, WpQa.TopChunks(file).Any(c => c.FourCc == "VP8 "));
        Assert.DoesNotContain(result.Warnings, w => w.Code == "export.encoder-unavailable");
    }

    // ===== A32: origin headers ========================================================================================

    private static readonly string[] WrittenHere =
    [
        "WebPCodec.cs",
        "WebPEncoderOptions.cs",
        "WebPChunkWalker.cs",
        "WebPFile.cs",
        "WebPCheckpoints.cs",
        "WebPPushSession.cs",
    ];

    [Fact]
    public void a32_every_ported_webp_file_opens_with_its_origin_header_and_is_in_the_ported_table_and_the_notices_list_both_sources()
    {
        string root = WpQa.RepoRoot();
        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        HashSet<string> rows =
        [
            .. Darkraise.Imaging.Tests.Architecture.PortedFileHeaderTests.Ported.Select(row => "src/Darkraise/" + row.Path),
        ];
        string tag = "";
        using (
            JsonDocument source = JsonDocument.Parse(
                File.ReadAllText(
                    Path.Combine(root, "tests", "assets", "verification", "conformance", "webp-encode", "source.json")
                )
            )
        )
        {
            string url = source
                .RootElement.GetProperty("sources")
                .EnumerateArray()
                .Single(s => s.GetProperty("name").GetString() == "optimized-routines")
                .GetProperty("url")
                .GetString()!;
            const string marker = "/refs/tags/";
            tag = url[(url.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
            tag = tag[..tag.IndexOf(".tar.gz", StringComparison.Ordinal)];
        }

        var faults = new List<string>();
        int ported = 0;
        foreach (string path in WebPSources())
        {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            string[] lines = [.. File.ReadLines(path).Take(5)];
            if (WrittenHere.Contains(Path.GetFileName(path)) && relative.Contains("/Codecs/WebP/", StringComparison.Ordinal))
                continue;
            ported++;
            if (lines.Length < 5)
            {
                faults.Add($"{relative}: {lines.Length} header lines");
                continue;
            }
            bool libwebp = lines[0]
                .StartsWith("// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/", StringComparison.Ordinal);
            bool routines = lines[0]
                .StartsWith(
                    $"// Origin: https://github.com/ARM-software/optimized-routines/blob/{tag}/math/",
                    StringComparison.Ordinal
                );
            if (!libwebp && !routines)
                faults.Add($"{relative}: line 1 is '{lines[0]}'");
            if (
                !lines[1].StartsWith("// Version: ", StringComparison.Ordinal)
                || !lines[1].Contains(libwebp ? "libwebp 1.6.0" : tag.TrimStart('v'), StringComparison.Ordinal)
            )
                faults.Add($"{relative}: line 2 is '{lines[1]}'");
            if (!lines[2].StartsWith("// Licence: ", StringComparison.Ordinal))
                faults.Add($"{relative}: line 3 is '{lines[2]}'");
            if (
                lines[3]
                    != "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use"
                || lines[4] != "// and public NuGet distribution."
            )
                faults.Add($"{relative}: lines 4 and 5 are not the owner's attestation");
            if (!rows.Contains(relative))
                faults.Add($"{relative}: no row in Darkraise.Imaging.Tests.Architecture.PortedFileHeaderTests.Ported");
        }
        Assert.True(ported >= 25, $"{ported} ported files");
        Assert.True(faults.Count == 0, string.Join("\n", faults));

        foreach (string name in WrittenHere)
            Assert.DoesNotContain(
                File.ReadLines(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "WebP", name)).Take(5),
                l => l.StartsWith("// Origin:", StringComparison.Ordinal)
            );

        string[] sections = notices.Split("\n## ", StringSplitOptions.None);
        string libwebpNotice = Assert.Single(sections, s => s.StartsWith("libwebp", StringComparison.Ordinal));
        Assert.Contains("additional IP rights grant", libwebpNotice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://github.com/webmproject/libwebp", libwebpNotice, StringComparison.Ordinal);
        string routinesNotice = Assert.Single(sections, s => s.StartsWith("Arm optimized-routines", StringComparison.Ordinal));
        Assert.Contains("https://github.com/ARM-software/optimized-routines", routinesNotice, StringComparison.Ordinal);
    }

    // ===== A33: Rgba8 and Bgra8 encode to the same bytes ==============================================================

    [Fact]
    public void a33_an_rgba8_frame_encodes_to_the_same_bytes_as_its_bgra8_twin()
    {
        Fr photo = ReadSource("sources/photo.pam"),
            alpha = ReadSource("sources/alpha.pam");
        Fr[] sprite = [.. Enumerable.Range(0, 4).Select(i => ReadSource($"sources/anim-sprite-{i}.pam"))];
        foreach (bool lossless in new[] { false, true })
        {
            var options = new WebPEncoderOptions { Lossless = lossless };
            foreach (
                (string what, Fr[] frames) in new[]
                {
                    ("photo", new[] { photo }),
                    ("alpha", new[] { alpha }),
                    ("animation", sprite),
                }
            )
            {
                byte[] rgba = WpQa.Enc(frames, options, PixelFormat.Rgba8);
                byte[] bgra = WpQa.Enc(frames, options, PixelFormat.Bgra8);
                Assert.True(
                    rgba.AsSpan().SequenceEqual(bgra),
                    $"{what}, lossless {lossless}: {rgba.Length} bytes from Rgba8, {bgra.Length} from Bgra8"
                );
            }
        }
        Assert.Contains(PixelFormat.Rgba8, WpQa.Codec.EncodeFormats);
        Assert.Contains(PixelFormat.Bgra8, WpQa.Codec.EncodeFormats);
    }

    // ===== A34: the old public types are gone ===========================================================================

    [Fact]
    public void a34_the_four_old_types_are_not_public_and_the_public_webp_types_are_exactly_the_codec_and_its_options()
    {
        System.Reflection.Assembly assembly = typeof(WebPCodec).Assembly;
        foreach (string name in new[] { "WebPContainer", "WebPContainerInfo", "WebPFrame", "WebPAnimationWriter" })
        {
            Assert.DoesNotContain(assembly.GetExportedTypes(), t => t.Name == name);
            foreach (
                string ns in new[]
                {
                    "Darkraise.Imaging.Formats.WebP",
                    "Darkraise.Imaging.Codecs.WebP",
                    "Darkraise.Imaging.Formats",
                    "Darkraise.Imaging",
                }
            )
            {
                Type? type = assembly.GetType($"{ns}.{name}");
                Assert.True(type is null || !type.IsPublic, $"{ns}.{name} is public");
            }
        }
        string[] publicTypes =
        [
            .. assembly
                .GetExportedTypes()
                .Where(t => t.Namespace is "Darkraise.Imaging.Codecs.WebP" or "Darkraise.Imaging.Formats.WebP")
                .Select(t => t.FullName!)
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(
            ["Darkraise.Imaging.Codecs.WebP.WebPCodec", "Darkraise.Imaging.Codecs.WebP.WebPEncoderOptions"],
            publicTypes
        );
    }

    [Fact]
    public void a34_the_changelog_has_a_removed_line_naming_webpcodec_encode()
    {
        string[] lines = File.ReadAllLines(Path.Combine(WpQa.RepoRoot(), "CHANGELOG.md"));
        int first = Array.FindIndex(lines, l => l.StartsWith("## ", StringComparison.Ordinal));
        int next = Array.FindIndex(lines, first + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        string[] section = lines[first..(next < 0 ? lines.Length : next)];
        int removed = Array.FindIndex(section, l => l.StartsWith("### Removed", StringComparison.Ordinal));
        Assert.True(removed >= 0, "the first version section has no Removed heading");
        int end = Array.FindIndex(section, removed + 1, l => l.StartsWith("### ", StringComparison.Ordinal));
        string text = string.Join("\n", section[(removed + 1)..(end < 0 ? section.Length : end)]);
        Assert.Contains("`WebPCodec.Encode`", text, StringComparison.Ordinal);
        foreach (string name in new[] { "WebPContainer", "WebPContainerInfo", "WebPFrame", "WebPAnimationWriter" })
            Assert.Contains($"`{name}`", text, StringComparison.Ordinal);
    }
}

public sealed partial class WebPCodecQaAcceptanceTests
{
    // ===== A35: where the input can end ===============================================================================

    public static IEnumerable<TheoryDataRow<string>> CutRows() =>
        WpQa
            .Manifest.Cases.Where(c => c.Id.StartsWith("r17-l-", StringComparison.Ordinal))
            .Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(CutRows))]
    public void a35_every_still_cut_point_of_the_corpus_gives_libwebps_rows_with_one_truncated_warning_or_a_refusal(string id)
    {
        ConformanceCase row = WpQa.Manifest.Cases.Single(c => c.Id == id);
        byte[] file = File.ReadAllBytes(Path.Combine(WpQa.CorpusDir, row.Input));
        if (row.Outcome != "decode")
        {
            Assert.Throws<MalformedFileException>(() => WpQa.Identify(file));
            Assert.Throws<MalformedFileException>(() => WpQa.DecodeAll(file));
            Assert.Throws<MalformedFileException>(() => WpQa.DecodeOne(file, 0));
            return;
        }
        WpPam reference = WpPam.Read(Path.Combine(WpQa.CorpusDir, row.Reference!));
        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(1, identified.FrameCount);
        Assert.Null(identified.Animation);
        Assert.Equal(["webp.truncated"], WpQa.Codes(identified));
        Decoded all = WpQa.DecodeAll(file);
        Assert.Equal(["webp.truncated"], WpQa.Codes(all.Info));
        Assert.Equal(1, all.Info.FrameCount);
        WpQa.AssertFrame(reference.ToFr(), all.Frames.Single(), id);
        (ImageInfo one, Got frame) = WpQa.DecodeOneFull(file, 0);
        Assert.Equal(["webp.truncated"], WpQa.Codes(one));
        WpQa.AssertFrame(reference.ToFr(), frame, id);
    }

    private sealed record CutPoint(string Name, int Length, int Frames);

    // A 4-frame animation of an alpha donor (ALPH then VP8 in each frame) with ICCP before the frames and EXIF and XMP
    // after them.
    private static (byte[] File, WpDonor Donor, List<CutPoint> Cuts) CutAnimation()
    {
        WpDonor donor = WpQa.Donor("alpha-c0-fnone");
        byte[] icc = IccBytes(40);
        byte[] exif = Tiff(1);
        byte[] file = WpQa.Animation(
            donor.Width,
            donor.Height,
            Enumerable.Range(0, 4).Select(i => WpFrame.Of(donor, ms: 100 * (i + 1))),
            loop: 3,
            before: [WpQa.Chunk("ICCP", icc)],
            after: [WpQa.Chunk("EXIF", exif), WpQa.Chunk("XMP ", XmpPacket)],
            flags: WpQa.FlagAnim | WpQa.FlagAlpha | WpQa.FlagIcc | WpQa.FlagExif | WpQa.FlagXmp
        );
        List<WpChunk> top = WpQa.TopChunks(file);
        WpChunk[] anmf = [.. top.Where(c => c.FourCc == "ANMF")];
        Assert.Equal(4, anmf.Length);
        WpChunk Alph(int frame) => WpQa.SubChunks(file, anmf[frame]).Single(c => c.FourCc == "ALPH");
        WpChunk Vp8(int frame) => WpQa.SubChunks(file, anmf[frame]).Single(c => c.FourCc == "VP8 ");
        WpChunk exifChunk = top.Single(c => c.FourCc == "EXIF"),
            xmpChunk = top.Single(c => c.FourCc == "XMP ");
        var cuts = new List<CutPoint>
        {
            new("inside VP8X", top[0].DataOffset + 4, -1),
            new("inside ICCP", top.Single(c => c.FourCc == "ICCP").DataOffset + 3, -1),
            new("inside ANIM", top.Single(c => c.FourCc == "ANIM").DataOffset + 2, -1),
            new("between ANIM and the first ANMF", anmf[0].Offset, -1),
            new("inside frame 0's ANMF header", anmf[0].DataOffset + 8, -1),
            new("inside frame 0's ALPH", Alph(0).DataOffset + (Alph(0).Size / 2), -1),
            new("inside frame 0's VP8 data", Vp8(0).DataOffset + (Vp8(0).Size / 2), 1),
            new("between frames 0 and 1", anmf[1].Offset, 1),
            new("inside frame 1's ANMF header", anmf[1].DataOffset + 5, 1),
            new("inside frame 1's ALPH", Alph(1).DataOffset + (Alph(1).Size / 2), 1),
            new("inside frame 2's VP8 data", Vp8(2).DataOffset + (Vp8(2).Size / 2), 2),
            new("between frames 2 and 3", anmf[3].Offset, 3),
            new("inside frame 3's ALPH", Alph(3).DataOffset + (Alph(3).Size / 2), 3),
            new("inside frame 3's VP8 data", Vp8(3).DataOffset + (Vp8(3).Size / 2), 3),
            new("between the last frame and EXIF", exifChunk.Offset, 4),
            new("inside EXIF", exifChunk.DataOffset + 6, 4),
            new("between EXIF and XMP", xmpChunk.Offset, 4),
            new("inside XMP", xmpChunk.DataOffset + 5, 4),
        };
        return (file, donor, cuts);
    }

    public static IEnumerable<TheoryDataRow<string>> CutPointNames()
    {
        // The theory data is built from the layout of the file, not from a table of offsets.
        (_, _, List<CutPoint> cuts) = CutAnimation();
        return cuts.Select(c => new TheoryDataRow<string>(c.Name));
    }

    [Theory]
    [MemberData(nameof(CutPointNames))]
    public void a35_an_animation_cut_at_each_point_keeps_its_complete_frames_with_one_truncated_warning_the_same_everywhere_and_no_partial_metadata(
        string name
    )
    {
        (byte[] whole, WpDonor donor, List<CutPoint> cuts) = CutAnimation();
        CutPoint cut = cuts.Single(c => c.Name == name);
        byte[] file = whole[..cut.Length];
        if (cut.Frames < 0)
        {
            Assert.Throws<MalformedFileException>(() => WpQa.Identify(file));
            Assert.Throws<MalformedFileException>(() => WpQa.DecodeAll(file));
            Assert.Throws<MalformedFileException>(() => WpQa.DecodeAllRegistry(file));
            Assert.Throws<MalformedFileException>(() => WpQa.DecodeOne(file, 0));
            return;
        }

        ImageInfo identified = WpQa.Identify(file);
        Assert.Equal(cut.Frames, identified.FrameCount);
        Assert.Equal(["webp.truncated"], WpQa.Codes(identified));
        Assert.NotNull(identified.Animation);
        Assert.Equal(3, identified.Animation!.LoopCount);
        Assert.Equal(
            Enumerable.Range(0, cut.Frames).Select(i => 100 * (i + 1)),
            identified.Animation.FrameDelays.Select(d => (int)d.TotalMilliseconds)
        );
        Assert.Equal(IccBytes(40), identified.IccProfile);
        bool exifComplete = name is "between EXIF and XMP" or "inside XMP";
        Assert.Equal(exifComplete ? Tiff(1) : null, identified.Exif);
        Assert.Null(identified.Xmp);

        foreach (Decoded decoded in new[] { WpQa.DecodeAll(file), WpQa.DecodeAllRegistry(file) })
        {
            AssertSameDescription(name, identified, decoded.Info);
            Assert.Equal(cut.Frames, decoded.Frames.Count);
            Assert.Equal(["webp.truncated"], WpQa.Codes(decoded.Info));
            Assert.NotNull(decoded.Info.Animation);
            if (!name.Contains("frame 0's VP8", StringComparison.Ordinal))
                for (int k = 0; k < cut.Frames; k++)
                    WpQa.AssertFrame(donor.Frame, decoded.Frames[k], $"{name}: frame {k}");
        }
        for (int k = 0; k < cut.Frames; k++)
        {
            (ImageInfo info, Got frame) = WpQa.DecodeOneFull(file, k);
            Assert.Equal(["webp.truncated"], WpQa.Codes(info));
            Assert.Equal(cut.Frames, info.FrameCount);
            Assert.NotNull(info.Animation);
            _ = frame;
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => WpQa.DecodeOne(file, cut.Frames));
    }

    [Fact]
    public void a35_a_still_cut_inside_a_trailing_metadata_chunk_keeps_its_pixels_and_no_partial_chunk()
    {
        byte[] exif = Tiff(1);
        byte[] whole = MetaFile(IccBytes(30), exif, XmpPacket);
        List<WpChunk> top = WpQa.TopChunks(whole);
        WpChunk exifChunk = top.Single(c => c.FourCc == "EXIF"),
            xmpChunk = top.Single(c => c.FourCc == "XMP ");
        Got intact = WpQa.DecodeOne(whole, 0);
        foreach (
            (string what, int length, bool hasExif) in new[]
            {
                ("inside EXIF", exifChunk.DataOffset + 5, false),
                ("inside XMP", xmpChunk.DataOffset + 4, true),
                ("between EXIF and XMP", xmpChunk.Offset, true),
            }
        )
        {
            byte[] file = whole[..length];
            ImageInfo identified = WpQa.Identify(file);
            Assert.Equal(["webp.truncated"], WpQa.Codes(identified));
            Assert.Equal(1, identified.FrameCount);
            Assert.Null(identified.Animation);
            Assert.Equal(IccBytes(30), identified.IccProfile);
            Assert.Equal(hasExif ? exif : null, identified.Exif);
            Assert.Null(identified.Xmp);
            Decoded decoded = WpQa.DecodeAll(file);
            AssertSameDescription(what, identified, decoded.Info);
            Assert.True(
                decoded.Frames.Single().Data.AsSpan().SequenceEqual(intact.Data),
                $"{what}: the pixels differ from the intact file's"
            );
        }
    }

    // ===== A36: every effort, against libwebp's own decoder where one is at hand =====================================

    private static string? NativeReference()
    {
        string? path = Environment.GetEnvironmentVariable("DARKRAISE_QA_WEBP_REFERENCE");
        return path is not null && File.Exists(path) ? path : null;
    }

    public static IEnumerable<TheoryDataRow<int, bool>> EffortsAndModes() =>
        from effort in Enumerable.Range(0, 7)
        from lossless in new[] { false, true }
        select new TheoryDataRow<int, bool>(effort, lossless);

    [Theory]
    [MemberData(nameof(EffortsAndModes))]
    public void a36_each_effort_encodes_the_photograph_crop_to_a_file_the_managed_decoder_reads_to_libwebps_pixels(
        int effort,
        bool lossless
    )
    {
        Fr photo = ReadSource("sources/photo.pam");
        var options = new WebPEncoderOptions
        {
            Lossless = lossless,
            Effort = effort,
            Quality = 75,
        };
        byte[] file = WpQa.Enc([photo], options);
        EncodeCase row = Assert.Single(
            EncodeCases(),
            c =>
                c.Sources is ["sources/photo.pam"]
                && c.MetadataFiles.Length == 0
                && c.Orientation == 1
                && c.Options.Lossless == lossless
                && c.Options.Effort == effort
                && c.Options.Quality == 75
                && !c.Options.Exact
                && c.Format == "Rgba8"
                && c.Id.StartsWith("photo-", StringComparison.Ordinal)
        );
        Assert.Equal(row.Sha256, WpQa.Sha256(file));

        Got managed = WpQa.DecodeOne(file, 0);
        Assert.Equal((photo.W, photo.H), (managed.Width, managed.Height));
        if (lossless)
            WpQa.AssertFrame(photo, managed, $"lossless effort {effort}");

        string? native = NativeReference();
        if (native is null)
            return;
        string directory = Path.Combine(Path.GetTempPath(), $"darkraise-webpqa-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string input = Path.Combine(directory, "in.webp");
            File.WriteAllBytes(input, file);
            var start = new ProcessStartInfo(native) { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(input);
            start.ArgumentList.Add(Path.Combine(directory, "out"));
            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            Assert.True(process.WaitForExit(120_000), "webp_reference did not finish");
            Assert.True(process.ExitCode == 0, $"libwebp refused the managed encode: {error}");
            WpPam libwebp = WpPam.Read(Path.Combine(directory, "out-0.pam"));
            Assert.Equal((photo.W, photo.H), (libwebp.Width, libwebp.Height));
            WpQa.AssertFrame(
                libwebp.ToFr(),
                managed,
                $"effort {effort}, lossless {lossless}: the managed decode against libwebp's"
            );
            Assert.Contains("\"frames\": 1", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
