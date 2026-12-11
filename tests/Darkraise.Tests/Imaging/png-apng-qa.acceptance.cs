using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.AotTests;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Export;
using Darkraise.Games.DontStarve.Anim.Scml;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Darkraise.Tests.Games.DontStarve.Anim;
using Darkraise.Tests.Games.DontStarve.Anim.Scml;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;
using TileFormat = Darkraise.Imaging.Primitives.TileFormat;
using TileIndex = Darkraise.Imaging.Primitives.TileIndex;

namespace Darkraise.Imaging.Tests;

// Acceptance QA tests for the PNG and APNG spec (docs/dforge/specs/2026-12-02-png-apng-design.md), written from its
// Acceptance statements alone (A<n> -> a<n>_...). Chunk streams are built here, byte by byte, with their own CRC and
// zlib code, so no test shares a writer with the codec under test. The only internal seam used is AllocationHook,
// which A8, A31 and the metadata limits name.
internal static class PngQa
{
    public static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    public static readonly PngCodec Codec = new();
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // ---- chunk building -------------------------------------------------------------------------------------------

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    public static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in type)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    public static byte[] Be32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        return bytes;
    }

    public static byte[] Be16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        return bytes;
    }

    public static byte[] Cat(params byte[][] parts)
    {
        long total = 0;
        foreach (byte[] p in parts)
            total += p.Length;
        var result = new byte[total];
        int at = 0;
        foreach (byte[] p in parts)
        {
            Buffer.BlockCopy(p, 0, result, at, p.Length);
            at += p.Length;
        }
        return result;
    }

    public static byte[] Chunk(string type, byte[] data, bool badCrc = false) => ChunkDeclaring(type, data, data.Length, badCrc);

    public static byte[] ChunkDeclaring(string type, byte[] data, long declaredLength, bool badCrc = false)
    {
        byte[] t = Encoding.ASCII.GetBytes(type);
        uint crc = Crc(t, data);
        if (badCrc)
            crc ^= 0x5A5A5A5Au;
        var crcBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        return Cat(Be32(declaredLength), t, data, crcBytes);
    }

    public static byte[] Ihdr(int width, int height, int depth, int colorType, bool interlaced = false) =>
        Chunk("IHDR", Cat(Be32(width), Be32(height), [(byte)depth, (byte)colorType, 0, 0, (byte)(interlaced ? 1 : 0)]));

    public static byte[] Actl(long frames, long plays) => Chunk("acTL", Cat(Be32(frames), Be32(plays)));

    public static byte[] FctlData(
        long seq,
        int width,
        int height,
        int x,
        int y,
        int delayNum,
        int delayDen,
        int dispose,
        int blend
    ) =>
        Cat(Be32(seq), Be32(width), Be32(height), Be32(x), Be32(y), Be16(delayNum), Be16(delayDen), [(byte)dispose, (byte)blend]);

    public static byte[] Fctl(long seq, Frm f, bool badCrc = false) =>
        Chunk("fcTL", FctlData(seq, f.Width, f.Height, f.X, f.Y, f.DelayNum, f.DelayDen, f.Dispose, f.Blend), badCrc);

    public static byte[] Zlib(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);
        return ms.ToArray();
    }

    public static byte[] Iend() => Chunk("IEND", []);

    public static byte[] Idat(byte[] raw) => Chunk("IDAT", Zlib(raw));

    public static byte[] Fdat(long seq, byte[] raw, bool badCrc = false) => Chunk("fdAT", Cat(Be32(seq), Zlib(raw)), badCrc);

    // Filtered image data with filter type 0 on every row; `pixel` gives the bytes of one pixel.
    public static byte[] Raw(int width, int height, int bytesPerPixel, Func<int, int, byte[]> pixel)
    {
        int stride = (width * bytesPerPixel) + 1;
        var raw = new byte[height * stride];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            pixel(x, y).CopyTo(raw, (y * stride) + 1 + (x * bytesPerPixel));
        return raw;
    }

    public static byte[] Solid(int width, int height, params byte[] px) => Raw(width, height, px.Length, (_, _) => px);

    // One RGBA pixel at 8 or 16 bits per sample (16-bit samples are stored big-endian).
    public static byte[] RgbaPx(int depth, int r, int g, int b, int a) =>
        depth == 8 ? [(byte)r, (byte)g, (byte)b, (byte)a] : Cat(Be16(r), Be16(g), Be16(b), Be16(a));

    public static byte[] GrayAlphaPx(int depth, int g, int a) => depth == 8 ? [(byte)g, (byte)a] : Cat(Be16(g), Be16(a));

    public sealed record Frm(
        int Width,
        int Height,
        int X,
        int Y,
        int Dispose,
        int Blend,
        byte[] Raw,
        int DelayNum = 1,
        int DelayDen = 10
    );

    public static Frm Full(int w, int h, int dispose, int blend, byte[] raw, int num = 1, int den = 10) =>
        new(w, h, 0, 0, dispose, blend, raw, num, den);

    // IDAT is frame 0 (an fcTL before it) unless idatIsFrame is false, when `defaultRaw` is the default image.
    public static byte[] Apng(
        int width,
        int height,
        int depth,
        int colorType,
        IReadOnlyList<Frm> frames,
        int plays = 0,
        bool idatIsFrame = true,
        byte[]? defaultRaw = null,
        bool interlaced = false,
        byte[][]? beforeActl = null,
        byte[][]? beforeFrames = null
    )
    {
        var parts = new List<byte[]> { Signature, Ihdr(width, height, depth, colorType, interlaced) };
        if (beforeActl is not null)
            parts.AddRange(beforeActl);
        parts.Add(Actl(frames.Count, plays));
        if (beforeFrames is not null)
            parts.AddRange(beforeFrames);
        long seq = 0;
        int next = 0;
        if (idatIsFrame)
        {
            parts.Add(Fctl(seq++, frames[0]));
            parts.Add(Idat(frames[0].Raw));
            next = 1;
        }
        else
        {
            parts.Add(Idat(defaultRaw ?? throw new ArgumentNullException(nameof(defaultRaw))));
        }
        for (int i = next; i < frames.Count; i++)
        {
            parts.Add(Fctl(seq++, frames[i]));
            parts.Add(Fdat(seq++, frames[i].Raw));
        }
        parts.Add(Iend());
        return Cat([.. parts]);
    }

    public static byte[] Still(int width, int height, int depth, int colorType, byte[] raw, params byte[][] before) =>
        Cat(Signature, Ihdr(width, height, depth, colorType), Cat(before), Idat(raw), Iend());

    // A tiny TIFF block (little-endian) whose IFD0 holds an orientation entry (tag 0x0112), padded to `total` bytes.
    public static byte[] ExifWithOrientation(int orientation, int total = 26)
    {
        var exif = new byte[total];
        exif[0] = (byte)'I';
        exif[1] = (byte)'I';
        exif[2] = 42;
        exif[4] = 8;
        exif[8] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(18), (ushort)orientation);
        return exif;
    }

    // ---- chunk reading --------------------------------------------------------------------------------------------

    public readonly record struct Ck(string Type, int Offset, int Length)
    {
        public int DataStart => Offset + 8;
        public int End => Offset + 12 + Length;
    }

    public static List<Ck> Walk(byte[] file)
    {
        var list = new List<Ck>();
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(pos));
            list.Add(new Ck(Encoding.ASCII.GetString(file, pos + 4, 4), pos, length));
            pos += 12 + length;
        }
        return list;
    }

    public static Ck First(byte[] file, string type) => Walk(file).First(c => c.Type == type);

    public static string[] Types(byte[] file) => [.. Walk(file).Select(c => c.Type)];

    public static (int Width, int Height, int Depth, int ColorType, int Interlace) ReadIhdr(byte[] file)
    {
        Ck c = First(file, "IHDR");
        ReadOnlySpan<byte> d = file.AsSpan(c.DataStart, 13);
        return (
            (int)BinaryPrimitives.ReadUInt32BigEndian(d),
            (int)BinaryPrimitives.ReadUInt32BigEndian(d[4..]),
            d[8],
            d[9],
            d[12]
        );
    }

    public static (long Seq, int W, int H, int X, int Y, int Num, int Den, int Dispose, int Blend) ReadFctl(byte[] file, Ck c)
    {
        ReadOnlySpan<byte> d = file.AsSpan(c.DataStart, 26);
        return (
            BinaryPrimitives.ReadUInt32BigEndian(d),
            (int)BinaryPrimitives.ReadUInt32BigEndian(d[4..]),
            (int)BinaryPrimitives.ReadUInt32BigEndian(d[8..]),
            (int)BinaryPrimitives.ReadUInt32BigEndian(d[12..]),
            (int)BinaryPrimitives.ReadUInt32BigEndian(d[16..]),
            BinaryPrimitives.ReadUInt16BigEndian(d[20..]),
            BinaryPrimitives.ReadUInt16BigEndian(d[22..]),
            d[24],
            d[25]
        );
    }

    // ---- capturing sinks ------------------------------------------------------------------------------------------

    public sealed class Cap
    {
        public int Index { get; set; }
        public TimeSpan Delay { get; set; }
        public ImageHeader? Header { get; set; }
        public byte[] Pixels { get; set; } = [];
        public int Rows { get; set; }
        public int Width => Header!.Extent.Width;
        public int Height => Header!.Extent.Height;
        public int Stride => Header!.Format.MinStride(0, Header.Extent.Width);
    }

    public sealed class CapSink(Cap cap, FrameCollector? owner = null) : IPixelSink
    {
        public void Begin(ImageHeader header)
        {
            cap.Header = header;
            cap.Pixels = new byte[(long)header.Format.MinStride(0, header.Extent.Width) * header.Extent.Height];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            if (plane != 0)
                return;
            int rowBytes = cap.Stride;
            if (y != cap.Rows)
                throw new InvalidOperationException($"frame {cap.Index}: expected row {cap.Rows}, got {y}");
            for (int r = 0; r < rowCount; r++)
                rows.Slice(r * stride, rowBytes).CopyTo(cap.Pixels.AsSpan((y + r) * rowBytes, rowBytes));
            cap.Rows += rowCount;
            owner?.RowsWritten(cap, y, rowCount);
        }
    }

    public sealed class FrameCollector : IFrameSink
    {
        public List<Cap> Frames { get; } = [];
        public List<string> Log { get; } = [];
        public int? StopAt { get; set; }
        public Action<Cap, int, int>? OnRows { get; set; }
        public Action<int>? OnBegin { get; set; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Log.Add($"begin {index}");
            if (Frames.Count > 0)
            {
                Cap last = Frames[^1];
                Assert.True(
                    last.Rows == last.Height,
                    $"BeginFrame({index}) came with frame {last.Index} at {last.Rows}/{last.Height} rows"
                );
            }
            OnBegin?.Invoke(index);
            if (StopAt == index)
                return null;
            var cap = new Cap { Index = index, Delay = delay };
            Frames.Add(cap);
            return new CapSink(cap, this);
        }

        public void RowsWritten(Cap cap, int y, int count)
        {
            Log.Add($"rows {cap.Index} {y}+{count}");
            OnRows?.Invoke(cap, y, count);
        }
    }

    public sealed class NullSink : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    public sealed class NullFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new NullSink();
    }

    // ---- decoding helpers -----------------------------------------------------------------------------------------

    public static (ImageInfo Info, List<Cap> Frames) DecodeAll(IImageCodec codec, byte[] file, DecodeRequest? request = null)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var collector = new FrameCollector();
        ImageInfo info = codec.DecodeFrames(source, request ?? new DecodeRequest(), collector, Ct);
        return (info, collector.Frames);
    }

    public static (ImageInfo Info, Cap Frame) DecodeOne(
        IImageCodec codec,
        byte[] file,
        int frame = 0,
        DecodeLimits? limits = null
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var cap = new Cap { Index = frame };
        ImageInfo info = codec.Decode(
            source,
            new DecodeRequest { Frame = frame, Limits = limits ?? DecodeLimits.Default },
            new CapSink(cap),
            Ct
        );
        return (info, cap);
    }

    // The captured frame as canonical RGBA16, read from the delivered format by hand: 8-bit samples widen by x257.
    public static ushort[] Rgba16(Cap cap) => Rgba16(cap.Header!.Format, cap.Pixels, cap.Width, cap.Height, cap.Stride);

    public static ushort[] Rgba16(PixelFormat f, byte[] pixels, int width, int height, int stride)
    {
        bool wide = f.SampleType == SampleType.UInt16;
        if (!wide && f.SampleType != SampleType.UInt8)
            throw new InvalidOperationException($"unsupported sample type {f.SampleType}");
        bool gray = f.ColorModel == ColorModel.Gray;
        bool bgr = f.ChannelOrder == ChannelOrder.Bgr;
        bool alpha = f.AlphaMode != AlphaMode.None;
        int channels = f.ChannelCount;
        int sb = wide ? 2 : 1;
        var result = new ushort[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = (y * stride) + (x * channels * sb);
            int Sample(int c)
            {
                int v = wide ? BinaryPrimitives.ReadUInt16LittleEndian(pixels.AsSpan(at + (c * 2))) : pixels[at + c] * 257;
                return v;
            }
            int o = ((y * width) + x) * 4;
            if (gray)
            {
                int g = Sample(0);
                result[o] = result[o + 1] = result[o + 2] = (ushort)g;
                result[o + 3] = (ushort)(alpha ? Sample(1) : 65535);
            }
            else
            {
                int c0 = Sample(0),
                    c1 = Sample(1),
                    c2 = Sample(2);
                result[o] = (ushort)(bgr ? c2 : c0);
                result[o + 1] = (ushort)c1;
                result[o + 2] = (ushort)(bgr ? c0 : c2);
                result[o + 3] = (ushort)(alpha ? Sample(3) : 65535);
            }
        }
        return result;
    }

    // Expected canvas pixels given as 8- or 16-bit sample tuples, widened to RGBA16 the same way.
    public static ushort[] Expect(int depth, params int[][] pixels)
    {
        var result = new ushort[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        for (int c = 0; c < 4; c++)
            result[(i * 4) + c] = (ushort)(depth == 8 ? pixels[i][c] * 257 : pixels[i][c]);
        return result;
    }

    // ---- corpora --------------------------------------------------------------------------------------------------

    public sealed record Row(
        string Dir,
        string Id,
        string Input,
        string Outcome,
        string? Reference,
        string[]? Frames,
        int? LoopCount,
        long[]? DelayTicks,
        string[]? Warnings,
        bool Pending
    );

    public static string Dir(string name) => VerificationAssets.Path(Path.Combine("conformance", name));

    public static IReadOnlyList<Row> Rows(string name)
    {
        string dir = Dir(name);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
        var rows = new List<Row>();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string[]? Strings(string key) =>
                c.TryGetProperty(key, out JsonElement e) && e.ValueKind == JsonValueKind.Array
                    ? [.. e.EnumerateArray().Select(x => x.GetString()!)]
                    : null;
            rows.Add(
                new Row(
                    name,
                    c.GetProperty("id").GetString()!,
                    c.GetProperty("input").GetString()!,
                    c.GetProperty("outcome").GetString()!,
                    c.TryGetProperty("reference", out JsonElement r) ? r.GetString() : null,
                    Strings("frames"),
                    c.TryGetProperty("loopCount", out JsonElement lc) ? lc.GetInt32() : null,
                    c.TryGetProperty("delayTicks", out JsonElement dt)
                        ? [.. dt.EnumerateArray().Select(x => x.GetInt64())]
                        : null,
                    Strings("warnings"),
                    c.TryGetProperty("pending", out JsonElement p) && p.ValueKind != JsonValueKind.Null
                )
            );
        }
        return rows;
    }

    public static Row RowOf(string dir, string id) => Rows(dir).Single(r => r.Id == id);

    public static byte[] InputOf(Row row) => File.ReadAllBytes(Path.Combine(Dir(row.Dir), row.Input));

    public static IEnumerable<TheoryDataRow<string>> Ids(string dir, Func<Row, bool> filter) =>
        Rows(dir).Where(filter).Select(r => new TheoryDataRow<string>(r.Id) { TestDisplayName = $"{dir}/{r.Id}" });

    public static (int Width, int Height, ushort[] Rgba) ReadPam(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        int pos = 0;
        int width = 0,
            height = 0,
            depth = 0,
            maxVal = 0;
        while (true)
        {
            int end = Array.IndexOf(b, (byte)'\n', pos);
            string line = Encoding.ASCII.GetString(b, pos, end - pos);
            pos = end + 1;
            if (line == "ENDHDR")
                break;
            string[] parts = line.Split(' ', 2);
            switch (parts[0])
            {
                case "WIDTH":
                    width = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "HEIGHT":
                    height = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "DEPTH":
                    depth = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "MAXVAL":
                    maxVal = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
            }
        }
        Assert.Equal((4, 65535), (depth, maxVal));
        Assert.Equal(width * height * 8, b.Length - pos);
        var samples = new ushort[width * height * 4];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(pos + (i * 2)));
        return (width, height, samples);
    }

    public static string FirstDifference(ushort[] actual, ushort[] expected, int width)
    {
        if (actual.Length != expected.Length)
            return $"{actual.Length / 4} pixels where {expected.Length / 4} were expected";
        for (int i = 0; i < actual.Length; i++)
            if (actual[i] != expected[i])
            {
                int px = i / 4;
                return $"pixel ({px % width}, {px / width}) channel {i % 4}: {actual[i]} where {expected[i]} was expected";
            }
        return "";
    }

    public static void AssertSamePixels(ushort[] actual, ushort[] expected, int width, string what)
    {
        string diff = FirstDifference(actual, expected, width);
        Assert.True(diff.Length == 0, $"{what}: {diff}");
    }

    public static string PathOf(Row row, string relative) => Path.Combine(Dir(row.Dir), relative);

    // ---- hooks ----------------------------------------------------------------------------------------------------

    // The largest buffer request AllocationHook saw on this thread while `action` ran, and what it threw.
    public static long LargestRequest(Action action, out Exception? thrown)
    {
        long largest = 0;
        Darkraise.IO.AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            thrown = Record.Exception(action);
        }
        finally
        {
            Darkraise.IO.AllocationHook.Requested = null;
        }
        return largest;
    }

    public static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    public static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}

[Collection("VerificationHooks")]
public sealed partial class PngApngQaAcceptanceTests
{
    private static CodecRegistry Registry => PngQa.Registry;
    private static PngCodec Codec => PngQa.Codec;
    private static CancellationToken Ct => PngQa.Ct;

    // ===== A1 =====================================================================================================

    public static IEnumerable<TheoryDataRow<string>> PngDecodeRows() => PngQa.Ids("png", r => r.Outcome == "decode");

    [Theory]
    [MemberData(nameof(PngDecodeRows))]
    public void a1_every_png_decode_row_equals_the_reference_at_zero_tolerance(string id)
    {
        PngQa.Row row = PngQa.RowOf("png", id);
        using IByteSource source = ByteSource.FromFile(Path.Combine(PngQa.Dir("png"), row.Input));
        var cap = new PngQa.Cap();
        Registry.Decode(source, new DecodeRequest(), new PngQa.CapSink(cap), null, Ct);

        var (width, height, expected) = PngQa.ReadPam(PngQa.PathOf(row, row.Reference!));
        Assert.Equal((width, height), (cap.Width, cap.Height));
        PngQa.AssertSamePixels(PngQa.Rgba16(cap), expected, width, id);
    }

    [Fact]
    public void a1_the_png_manifest_has_no_pending_mark()
    {
        string text = File.ReadAllText(Path.Combine(PngQa.Dir("png"), "manifest.json"));
        Assert.DoesNotContain("pending", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PngQa.Rows("png"), r => r.Pending);
        Assert.Contains(PngQa.Rows("png"), r => r.Outcome == "decode");
    }

    // ===== A2 =====================================================================================================

    public static IEnumerable<TheoryDataRow<string>> AnimatedRows() => PngQa.Ids("png-apng", r => r.Frames is not null);

    [Theory]
    [MemberData(nameof(AnimatedRows))]
    public void a2_every_animated_case_decodes_to_the_reference_frames_loop_count_and_delays(string id)
    {
        PngQa.Row row = PngQa.RowOf("png-apng", id);
        using IByteSource source = ByteSource.FromFile(Path.Combine(PngQa.Dir("png-apng"), row.Input));
        var collector = new PngQa.FrameCollector();
        ImageInfo info = Registry.DecodeFrames(source, new DecodeRequest(), collector, null, Ct);

        Assert.Equal(row.Frames!.Length, collector.Frames.Count);
        Assert.Equal(row.Frames.Length, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(row.LoopCount, info.Animation!.LoopCount);
        Assert.Equal(row.DelayTicks, info.Animation.FrameDelays.Select(d => d.Ticks).ToArray());
        for (int i = 0; i < row.Frames.Length; i++)
        {
            var (w, h, expected) = PngQa.ReadPam(PngQa.PathOf(row, row.Frames[i]));
            Assert.Equal((w, h), (collector.Frames[i].Width, collector.Frames[i].Height));
            PngQa.AssertSamePixels(PngQa.Rgba16(collector.Frames[i]), expected, w, $"{id} frame {i}");
            Assert.Equal(row.DelayTicks![i], collector.Frames[i].Delay.Ticks);
        }

        for (int n = 0; n < row.Frames.Length; n++)
        {
            var single = new PngQa.Cap { Index = n };
            Registry.Decode(source, new DecodeRequest { Frame = n }, new PngQa.CapSink(single), null, Ct);
            PngQa.AssertSamePixels(
                PngQa.Rgba16(single),
                PngQa.Rgba16(collector.Frames[n]),
                single.Width,
                $"{id} Decode(Frame = {n})"
            );
        }
    }

    // The matrix of section 6, derived from the corpus files themselves rather than from case names.
    [Fact]
    public void a2_the_manifest_holds_the_section_6_matrix()
    {
        var animated = PngQa.Rows("png-apng").Where(r => r.Frames is not null).ToList();
        var pairs = new HashSet<(int Type, int Depth, bool Adam7)>();
        var ops = new HashSet<(int Dispose, int Blend, int Bits)>();
        bool idatInside = false,
            idatOutside = false,
            oneFrame = false;
        foreach (PngQa.Row row in animated)
        {
            byte[] file = PngQa.InputOf(row);
            var (_, _, depth, type, interlace) = PngQa.ReadIhdr(file);
            pairs.Add((type, depth, interlace == 1));
            var chunks = PngQa.Walk(file);
            int firstIdat = chunks.FindIndex(c => c.Type == "IDAT");
            int firstFctl = chunks.FindIndex(c => c.Type == "fcTL");
            if (firstFctl >= 0 && firstFctl < firstIdat)
                idatInside = true;
            else
                idatOutside = true;
            foreach (var fctl in chunks.Where(c => c.Type == "fcTL"))
            {
                var f = PngQa.ReadFctl(file, fctl);
                ops.Add((f.Dispose, f.Blend, depth == 16 ? 16 : 8));
            }
            if (row.Frames!.Length == 1)
                oneFrame = true;
        }

        (int Type, int Depth)[] legal =
        [
            (0, 1),
            (0, 2),
            (0, 4),
            (0, 8),
            (0, 16),
            (2, 8),
            (2, 16),
            (3, 1),
            (3, 2),
            (3, 4),
            (3, 8),
            (4, 8),
            (4, 16),
            (6, 8),
            (6, 16),
        ];
        Assert.Equal(15, legal.Length);
        string[] missingPairs =
        [
            .. legal
                .SelectMany(p => new[] { (p.Type, p.Depth, false), (p.Type, p.Depth, true) })
                .Where(p => !pairs.Contains(p))
                .Select(p => $"type {p.Type} depth {p.Depth} adam7 {p.Item3}"),
        ];
        Assert.True(missingPairs.Length == 0, "missing (colour type, depth, interlace): " + string.Join("; ", missingPairs));

        string[] missingOps =
        [
            .. (
                from d in new[] { 0, 1, 2 }
                from b in new[] { 0, 1 }
                from bits in new[] { 8, 16 }
                where !ops.Contains((d, b, bits))
                select $"dispose {d} blend {b} at {bits} bits"
            ),
        ];
        Assert.True(missingOps.Length == 0, "missing: " + string.Join("; ", missingOps));
        Assert.True(idatInside, "no case with IDAT inside the animation");
        Assert.True(idatOutside, "no case with IDAT outside the animation");
        Assert.True(oneFrame, "no one-frame animation");

        string[] fallbackIds = [.. PngQa.Rows("png-apng").Where(r => r.Warnings is { Length: > 0 }).Select(r => r.Id)];
        string[] defects = ["position", "length", "crc", "range", "sequence", "count", "data"];
        string[] missingDefects =
        [
            .. defects.Where(d => !fallbackIds.Any(id => id.Contains(d, StringComparison.OrdinalIgnoreCase))),
        ];
        Assert.True(missingDefects.Length == 0, "no fallback case for: " + string.Join(", ", missingDefects));
    }

    // ===== A3 =====================================================================================================

    public static IEnumerable<TheoryDataRow<string>> FallbackRows() => PngQa.Ids("png-apng", r => r.Warnings is { Length: > 0 });

    [Theory]
    [MemberData(nameof(FallbackRows))]
    public void a3_every_fallback_case_decodes_to_the_still_with_one_warning(string id)
    {
        PngQa.Row row = PngQa.RowOf("png-apng", id);
        byte[] file = PngQa.InputOf(row);
        var (info, frame) = PngQa.DecodeOne(Registry.Codecs.OfType<PngCodec>().Single(), file);

        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("png.animation-ignored", warning.Code);
        Assert.Matches(@"\d", warning.Message);
        Assert.True(warning.Message.Length > "png.animation-ignored".Length, warning.Message);

        var (w, h, expected) = PngQa.ReadPam(PngQa.PathOf(row, row.Reference!));
        Assert.Equal((w, h), (frame.Width, frame.Height));
        PngQa.AssertSamePixels(PngQa.Rgba16(frame), expected, w, id);

        var (info2, frames) = PngQa.DecodeAll(Codec, file);
        Assert.Single(frames);
        Assert.Equal(1, info2.FrameCount);
        Assert.Equal(warning.Code, Assert.Single(info2.Warnings).Code);
    }

    private static byte[] FiveFrameApng(int corruptFrame, bool badCrc, bool badZlib)
    {
        PngQa.Frm[] frames =
        [
            .. Enumerable
                .Range(0, 5)
                .Select(i => PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, (byte)(40 * (i + 1)), (byte)i, 7, 255))),
        ];
        var parts = new List<byte[]> { PngQa.Signature, PngQa.Ihdr(3, 2, 8, 6), PngQa.Actl(5, 0) };
        long seq = 0;
        parts.Add(PngQa.Fctl(seq++, frames[0]));
        parts.Add(PngQa.Idat(frames[0].Raw));
        for (int i = 1; i < 5; i++)
        {
            parts.Add(PngQa.Fctl(seq++, frames[i]));
            byte[] data =
                i == corruptFrame && badZlib
                    ? PngQa.Cat(PngQa.Be32(seq), [0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF])
                    : PngQa.Cat(PngQa.Be32(seq), PngQa.Zlib(frames[i].Raw));
            seq++;
            parts.Add(PngQa.Chunk("fdAT", data, i == corruptFrame && badCrc));
        }
        parts.Add(PngQa.Iend());
        return PngQa.Cat([.. parts]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void a3_a_failing_fdat_fails_only_the_frames_that_inflate_it(bool badCrc, bool badZlib)
    {
        byte[] file = FiveFrameApng(3, badCrc, badZlib);

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        Assert.Equal(5, identified.FrameCount);
        Assert.NotNull(identified.Animation);
        Assert.Empty(identified.Warnings);

        foreach (CodecRegistry _ in new[] { Registry })
        {
            for (int n = 0; n <= 2; n++)
            {
                var (info, frame) = PngQa.DecodeOne(Codec, file, n);
                Assert.Equal(5, info.FrameCount);
                Assert.Equal(PixelFormat.Rgba8, frame.Header!.Format);
                Assert.Equal(new[] { (ushort)((40 * (n + 1)) * 257) }, new[] { PngQa.Rgba16(frame)[0] });
            }
        }

        foreach (int n in new[] { 3, 4 })
        {
            Assert.Throws<MalformedFileException>(() => PngQa.DecodeOne(Codec, file, n));
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Throws<MalformedFileException>(() =>
                Registry.Decode(source, new DecodeRequest { Frame = n }, new PngQa.NullSink(), null, Ct)
            );
        }
        Assert.Throws<MalformedFileException>(() => PngQa.DecodeAll(Codec, file));
        using IByteSource all = ByteSource.FromMemory(file);
        Assert.Throws<MalformedFileException>(() =>
            Registry.DecodeFrames(all, new DecodeRequest(), new PngQa.NullFrames(), null, Ct)
        );
    }

    // A fcTL with a failing CRC, a bad sequence number and a region outside the canvas: the warning names the defect
    // and the offset of the chunk or the sequence number.
    [Fact]
    public void a3_the_warning_names_the_defect_and_the_chunk_offset_or_sequence_number()
    {
        PngQa.Frm f0 = PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, 1, 2, 3, 255));
        PngQa.Frm f1 = PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, 9, 8, 7, 255));

        byte[] crc = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(3, 2, 8, 6),
            PngQa.Actl(2, 0),
            PngQa.Fctl(0, f0),
            PngQa.Idat(f0.Raw),
            PngQa.Fctl(1, f1, badCrc: true),
            PngQa.Fdat(2, f1.Raw),
            PngQa.Iend()
        );
        int crcOffset = PngQa.Walk(crc).Last(c => c.Type == "fcTL").Offset;

        byte[] sequence = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(3, 2, 8, 6),
            PngQa.Actl(2, 0),
            PngQa.Fctl(0, f0),
            PngQa.Idat(f0.Raw),
            PngQa.Fctl(7, f1),
            PngQa.Fdat(8, f1.Raw),
            PngQa.Iend()
        );

        foreach (
            (byte[] file, string[] needles, string what) in new[]
            {
                (
                    crc,
                    new[]
                    {
                        crcOffset.ToString(CultureInfo.InvariantCulture),
                        "0x" + crcOffset.ToString("X", CultureInfo.InvariantCulture),
                        "0x" + crcOffset.ToString("x", CultureInfo.InvariantCulture),
                    },
                    "offset of the fcTL"
                ),
                (sequence, new[] { "7" }, "sequence number 7"),
            }
        )
        {
            var (info, frame) = PngQa.DecodeOne(Codec, file);
            DecodeWarning warning = Assert.Single(info.Warnings);
            Assert.Equal("png.animation-ignored", warning.Code);
            Assert.True(
                needles.Any(n => warning.Message.Contains(n, StringComparison.Ordinal)),
                $"the message does not name the {what}: {warning.Message}"
            );
            Assert.Equal(1, info.FrameCount);
            Assert.Null(info.Animation);
            Assert.Equal(PixelFormat.Rgba8, frame.Header!.Format);
            Assert.Equal(new ushort[] { 257, 514, 771, 65535 }, PngQa.Rgba16(frame)[..4]);
        }
    }
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A4 =====================================================================================================

    private sealed class CountingSource(IByteSource inner) : IByteSource
    {
        public List<(long Offset, int Length)> Reads { get; } = [];

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads.Add((offset, destination.Length));
            return inner.ReadAt(offset, destination);
        }

        public void Dispose() => inner.Dispose();
    }

    // Reads touching [start, end) of the file.
    private static bool Touches(CountingSource source, long start, long end) =>
        source.Reads.Any(r => r.Length > 0 && r.Offset < end && r.Offset + r.Length > start);

    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        new Random(12345).NextBytes(bytes);
        return bytes;
    }

    [Fact]
    public void a4_identify_returns_count_delays_and_canvas_format_without_reading_any_frame_data()
    {
        (int Num, int Den, long Ticks)[] delays = [(7, 0, 700_000), (1, 3, 3_333_333), (255, 1000, 2_550_000), (1, 256, 39_063)];
        var parts = new List<byte[]> { PngQa.Signature, PngQa.Ihdr(3, 2, 8, 6), PngQa.Actl(4, 5) };
        long seq = 0;
        for (int i = 0; i < 4; i++)
        {
            var frame = PngQa.Full(3, 2, 0, 0, [], delays[i].Num, delays[i].Den);
            parts.Add(PngQa.Fctl(seq++, frame));
            parts.Add(
                i == 0 ? PngQa.Chunk("IDAT", Noise(40_000)) : PngQa.Chunk("fdAT", PngQa.Cat(PngQa.Be32(seq++), Noise(40_000)))
            );
        }
        parts.Add(PngQa.Iend());
        byte[] file = PngQa.Cat([.. parts]);

        using var source = new CountingSource(ByteSource.FromMemory(file));
        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, Ct);

        Assert.Equal(4, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(5, info.Animation!.LoopCount);
        Assert.Equal(delays.Select(d => d.Ticks), info.Animation.FrameDelays.Select(d => d.Ticks));
        Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
        Assert.Equal((3, 2), (info.Width, info.Height));

        foreach (PngQa.Ck chunk in PngQa.Walk(file).Where(c => c.Type is "IDAT" or "fdAT"))
        {
            long payload = chunk.DataStart + (chunk.Type == "fdAT" ? 4 : 0);
            Assert.False(
                Touches(source, payload, chunk.DataStart + chunk.Length),
                $"{chunk.Type} at {chunk.Offset}: payload bytes were read"
            );
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 4)]
    [InlineData(0, 8)]
    [InlineData(0, 16)]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(3, 1)]
    [InlineData(3, 2)]
    [InlineData(3, 4)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(4, 16)]
    [InlineData(6, 8)]
    [InlineData(6, 16)]
    public void a4_identify_reports_the_canvas_format_of_each_colour_type_and_depth(int colorType, int depth)
    {
        PixelFormat expected = (colorType, depth) switch
        {
            (0 or 4, 16) => PixelFormat.GrayAlpha16,
            (0 or 4, _) => PixelFormat.GrayAlpha8,
            (2 or 6, 16) => PixelFormat.Rgba16,
            _ => PixelFormat.Rgba8,
        };
        var frame = PngQa.Full(2, 2, 0, 0, [], 1, 10);
        var parts = new List<byte[]> { PngQa.Signature, PngQa.Ihdr(2, 2, depth, colorType), PngQa.Actl(2, 0) };
        if (colorType == 3)
            parts.Add(PngQa.Chunk("PLTE", new byte[3 * (1 << Math.Min(depth, 2))]));
        parts.Add(PngQa.Fctl(0, frame));
        parts.Add(PngQa.Chunk("IDAT", Noise(64)));
        parts.Add(PngQa.Fctl(1, frame));
        parts.Add(PngQa.Chunk("fdAT", PngQa.Cat(PngQa.Be32(2), Noise(64))));
        parts.Add(PngQa.Iend());

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(PngQa.Cat([.. parts])), DecodeLimits.Default, Ct);

        Assert.Equal(expected, info.PixelFormat);
        Assert.Equal(2, info.FrameCount);
        Assert.NotNull(info.Animation);
    }

    // ===== A5 =====================================================================================================

    [Fact]
    public void a5_an_idat_outside_the_animation_is_never_a_frame()
    {
        byte[] red = PngQa.Solid(4, 4, 255, 0, 0, 255);
        PngQa.Frm[] frames =
        [
            new(2, 2, 1, 1, 0, 0, PngQa.Solid(2, 2, 0, 0, 255, 255)),
            new(4, 4, 0, 0, 0, 0, PngQa.Solid(4, 4, 0, 255, 0, 255)),
        ];
        byte[] file = PngQa.Apng(4, 4, 8, 6, frames, idatIsFrame: false, defaultRaw: red);

        Assert.True(PngQa.Types(file).ToList().IndexOf("IDAT") < PngQa.Types(file).ToList().IndexOf("fcTL"));
        var (info, delivered) = PngQa.DecodeAll(Codec, file);

        Assert.Equal(2, info.FrameCount);
        Assert.Equal(2, delivered.Count);
        ushort[] first = PngQa.Rgba16(delivered[0]);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            ushort[] px = first[(((y * 4) + x) * 4)..(((y * 4) + x) * 4 + 4)];
            ushort[] want = x is 1 or 2 && y is 1 or 2 ? [0, 0, 65535, 65535] : [0, 0, 0, 0];
            Assert.Equal(want, px);
        }
        Assert.Equal(new ushort[] { 0, 65535, 0, 65535 }, PngQa.Rgba16(delivered[1])[..4]);

        var (_, frame0) = PngQa.DecodeOne(Codec, file, 0);
        Assert.Equal(first, PngQa.Rgba16(frame0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PngQa.DecodeOne(Codec, file, 2));
    }

    [Fact]
    public void a5_a_one_frame_animation_is_an_animation_in_the_canvas_format()
    {
        byte[] file = PngQa.Apng(3, 2, 8, 2, [PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, 9, 8, 7), 3, 10)], plays: 2);

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);

        Assert.Equal(1, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(2, info.Animation!.LoopCount);
        Assert.Equal(new[] { 3_000_000L }, info.Animation.FrameDelays.Select(d => d.Ticks));
        Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
        Assert.Empty(info.Warnings);
        var (decoded, frames) = PngQa.DecodeAll(Codec, file);
        Assert.Equal(info.Animation, decoded.Animation);
        Assert.Equal(PixelFormat.Rgba8, frames.Single().Header!.Format);
        Assert.Equal(new ushort[] { 9 * 257, 8 * 257, 7 * 257, 65535 }, PngQa.Rgba16(frames[0])[..4]);
    }

    [Fact]
    public void a5_a_png_without_actl_is_a_still_with_one_frame()
    {
        byte[] file = PngQa.Still(3, 2, 8, 2, PngQa.Solid(3, 2, 9, 8, 7));
        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Equal(PixelFormat.Rgb8, info.PixelFormat);
    }

    // ===== A6 =====================================================================================================

    // Canvas of five pixels. Frame 0 fills it; frame 1 covers x 0..3 with the dispose and blend under test; frame 2
    // covers x 4 only, so its delivered canvas shows what frame 1's dispose left behind at x 0..3.
    private static readonly int[][] P8 =
    [
        [100, 50, 25, 128],
        [200, 100, 50, 255],
        [10, 20, 30, 0],
        [90, 80, 70, 128],
        [1, 2, 3, 255],
    ];
    private static readonly int[][] Q8 =
    [
        [40, 200, 80, 64],
        [0, 0, 0, 0],
        [60, 70, 80, 100],
        [255, 255, 255, 255],
    ];
    private static readonly int[] R8 = [5, 6, 7, 255];
    private static readonly int[] Over8 = [75, 110, 47, 159];

    private static readonly int[][] P16 =
    [
        [25600, 12850, 6425, 32768],
        [51400, 25700, 12850, 65535],
        [2570, 5140, 7710, 0],
        [23130, 20560, 17990, 32768],
        [257, 514, 771, 65535],
    ];
    private static readonly int[][] Q16 =
    [
        [10280, 51400, 20560, 16384],
        [0, 0, 0, 0],
        [15420, 17990, 20560, 25700],
        [65535, 65535, 65535, 65535],
    ];
    private static readonly int[] R16 = [1285, 1542, 1799, 65535];
    private static readonly int[] Over16 = [19471, 28270, 12079, 40959];

    [Theory]
    [InlineData(8, 0, 0)]
    [InlineData(8, 0, 1)]
    [InlineData(8, 1, 0)]
    [InlineData(8, 1, 1)]
    [InlineData(8, 2, 0)]
    [InlineData(8, 2, 1)]
    [InlineData(16, 0, 0)]
    [InlineData(16, 0, 1)]
    [InlineData(16, 1, 0)]
    [InlineData(16, 1, 1)]
    [InlineData(16, 2, 0)]
    [InlineData(16, 2, 1)]
    public void a6_each_dispose_and_blend_op_gives_the_hand_computed_pixels(int depth, int dispose, int blend)
    {
        int[][] p = depth == 8 ? P8 : P16;
        int[][] q = depth == 8 ? Q8 : Q16;
        int[] r = depth == 8 ? R8 : R16;
        int[] over = depth == 8 ? Over8 : Over16;
        int bpp = depth == 8 ? 4 : 8;

        byte[] Row(int[][] px) => PngQa.Cat([.. px.Select(c => PngQa.RgbaPx(depth, c[0], c[1], c[2], c[3]))]);
        byte[] RawOf(int[][] px) => PngQa.Cat([0], Row(px));
        var frames = new PngQa.Frm[]
        {
            new(5, 1, 0, 0, 0, 0, RawOf(p)),
            new(4, 1, 0, 0, dispose, blend, RawOf(q)),
            new(1, 1, 4, 0, 0, 0, RawOf([r])),
        };
        byte[] file = PngQa.Apng(5, 1, depth, 6, frames);
        _ = bpp;

        var (info, got) = PngQa.DecodeAll(Codec, file);

        Assert.Equal(3, got.Count);
        Assert.Equal(depth == 8 ? PixelFormat.Rgba8 : PixelFormat.Rgba16, info.PixelFormat);
        PngQa.AssertSamePixels(PngQa.Rgba16(got[0]), PngQa.Expect(depth, p), 5, "frame 0");

        int[][] afterOne = blend == 0 ? [q[0], q[1], q[2], q[3], p[4]] : [over, p[1], q[2], q[3], p[4]];
        PngQa.AssertSamePixels(PngQa.Rgba16(got[1]), PngQa.Expect(depth, afterOne), 5, "frame 1");

        int[] clear = [0, 0, 0, 0];
        int[][] left = dispose switch
        {
            0 => [afterOne[0], afterOne[1], afterOne[2], afterOne[3]],
            1 => [clear, clear, clear, clear],
            _ => [p[0], p[1], p[2], p[3]],
        };
        PngQa.AssertSamePixels(PngQa.Rgba16(got[2]), PngQa.Expect(depth, [.. left, r]), 5, "frame 2");

        for (int n = 0; n < 3; n++)
        {
            var (_, single) = PngQa.DecodeOne(Codec, file, n);
            PngQa.AssertSamePixels(PngQa.Rgba16(single), PngQa.Rgba16(got[n]), 5, $"Decode(Frame = {n})");
        }
    }

    [Fact]
    public void a6_gray_alpha_blends_the_gray_sample_as_a_colour_sample()
    {
        foreach (
            (int depth, int[] p0, int[] q0, int[] over) in new[]
            {
                (8, new[] { 100, 128 }, new[] { 40, 64 }, new[] { 75, 159 }),
                (16, new[] { 25600, 32768 }, new[] { 10280, 16384 }, new[] { 19471, 40959 }),
            }
        )
        {
            byte[] Raw(params int[][] px) => PngQa.Cat([0], PngQa.Cat([.. px.Select(c => PngQa.GrayAlphaPx(depth, c[0], c[1]))]));
            int[] opaque = [200, depth == 8 ? 255 : 65535];
            byte[] file = PngQa.Apng(
                2,
                1,
                depth,
                4,
                [new(2, 1, 0, 0, 0, 0, Raw(p0, opaque)), new(2, 1, 0, 0, 0, 1, Raw(q0, [0, 0]))]
            );
            var (info, got) = PngQa.DecodeAll(Codec, file);
            Assert.Equal(depth == 8 ? PixelFormat.GrayAlpha8 : PixelFormat.GrayAlpha16, info.PixelFormat);
            PngQa.AssertSamePixels(
                PngQa.Rgba16(got[1]),
                PngQa.Expect(depth, [over[0], over[0], over[0], over[1]], [200, 200, 200, opaque[1]]),
                2,
                $"gray-alpha {depth}"
            );
        }
    }

    [Fact]
    public void a6_the_first_frame_blends_as_source_and_its_previous_dispose_clears_like_background()
    {
        foreach (int dispose in new[] { 0, 1, 2 })
        {
            byte[] raw0 = PngQa.Cat([0], PngQa.Cat(PngQa.RgbaPx(8, 100, 50, 25, 128), PngQa.RgbaPx(8, 7, 8, 9, 255)));
            byte[] raw1 = PngQa.Cat([0], PngQa.RgbaPx(8, 1, 2, 3, 255));
            byte[] file = PngQa.Apng(2, 1, 8, 6, [new(2, 1, 0, 0, dispose, 1, raw0), new(1, 1, 1, 0, 0, 0, raw1)]);
            var (_, got) = PngQa.DecodeAll(Codec, file);

            PngQa.AssertSamePixels(
                PngQa.Rgba16(got[0]),
                PngQa.Expect(8, [100, 50, 25, 128], [7, 8, 9, 255]),
                2,
                $"frame 0, dispose {dispose}"
            );
            int[] left = dispose == 0 ? [100, 50, 25, 128] : [0, 0, 0, 0];
            PngQa.AssertSamePixels(
                PngQa.Rgba16(got[1]),
                PngQa.Expect(8, left, [1, 2, 3, 255]),
                2,
                $"frame 1 after dispose {dispose}"
            );
        }
    }

    // ===== A7 =====================================================================================================

    private static byte[] FiveFrames6x4()
    {
        (int X, int Y)[] at = [(0, 0), (0, 0), (2, 2), (4, 0), (0, 2)];
        var frames = new List<PngQa.Frm>
        {
            PngQa.Full(6, 4, 0, 0, PngQa.Raw(6, 4, 4, (x, y) => [10, (byte)x, (byte)y, 255]), 1, 10),
        };
        for (int i = 1; i < 5; i++)
            frames.Add(new(2, 2, at[i].X, at[i].Y, 0, 0, PngQa.Solid(2, 2, (byte)(20 * i), 0, 0, 255), 10 * (i + 1), 1000));
        return PngQa.Apng(6, 4, 8, 6, frames);
    }

    // The canvas after frame k, as [x, y] -> RGBA, from the patches above.
    private static int[] Canvas6x4(int k, int x, int y)
    {
        (int X, int Y)[] at = [(0, 0), (0, 0), (2, 2), (4, 0), (0, 2)];
        int[] px = [10, x, y, 255];
        for (int i = 1; i <= k; i++)
            if (x >= at[i].X && x < at[i].X + 2 && y >= at[i].Y && y < at[i].Y + 2)
                px = [20 * i, 0, 0, 255];
        return px;
    }

    [Fact]
    public void a7_decode_frames_from_frame_2_delivers_only_frames_2_onwards_composited()
    {
        byte[] file = FiveFrames6x4();
        var (info, got) = PngQa.DecodeAll(Codec, file, new DecodeRequest { Frame = 2 });

        Assert.Equal(5, info.FrameCount);
        Assert.Equal(new[] { 2, 3, 4 }, got.Select(f => f.Index));
        Assert.Equal(new[] { 30L, 40, 50 }.Select(ms => ms * 10_000), got.Select(f => f.Delay.Ticks));
        foreach (PngQa.Cap frame in got)
        {
            int[][] expected = [.. Enumerable.Range(0, 24).Select(i => Canvas6x4(frame.Index, i % 6, i / 6))];
            PngQa.AssertSamePixels(PngQa.Rgba16(frame), PngQa.Expect(8, expected), 6, $"frame {frame.Index}");
            Assert.Equal(4, frame.Rows);
        }
    }

    [Fact]
    public void a7_a_sink_returning_null_ends_the_decode_with_both_begin_calls_made()
    {
        byte[] file = FiveFrames6x4();
        using IByteSource source = ByteSource.FromMemory(file);
        var collector = new PngQa.FrameCollector { StopAt = 3 };

        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, collector, Ct);

        Assert.NotNull(info);
        Assert.Equal(
            ["begin 2", .. collector.Log.Where(l => l.StartsWith("rows 2", StringComparison.Ordinal)), "begin 3"],
            collector.Log
        );
        Assert.Single(collector.Frames);
        Assert.Equal(2, collector.Frames[0].Index);
        Assert.Equal(4, collector.Frames[0].Rows);
    }

    [Fact]
    public void a7_region_crops_every_delivered_frame_and_every_row_precedes_the_next_begin()
    {
        byte[] file = FiveFrames6x4();
        var region = new RectI(1, 1, 3, 2);
        var (_, got) = PngQa.DecodeAll(Codec, file, new DecodeRequest { Region = region });

        Assert.Equal(5, got.Count);
        foreach (PngQa.Cap frame in got)
        {
            Assert.Equal(region, frame.Header!.Extent);
            Assert.Equal(2, frame.Rows);
            int[][] expected = [.. Enumerable.Range(0, 6).Select(i => Canvas6x4(frame.Index, 1 + (i % 3), 1 + (i / 3)))];
            PngQa.AssertSamePixels(PngQa.Rgba16(frame), PngQa.Expect(8, expected), 3, $"cropped frame {frame.Index}");
        }
    }
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A8 =====================================================================================================

    private const int MiB = 1024 * 1024;

    private static readonly byte[] IccName = [.. "ICC Profile"u8, 0, 0];

    private static byte[] IccChunk(byte[] profile) => PngQa.Chunk("iCCP", PngQa.Cat(IccName, PngQa.Zlib(profile)));

    private static byte[] XmpChunk(byte[] xmp) => PngQa.Chunk("iTXt", PngQa.Cat([.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0], xmp));

    private static byte[] ExifChunk(int total, int orientation = 1) =>
        PngQa.Chunk("eXIf", PngQa.ExifWithOrientation(orientation, total));

    private static byte[] GrayStill(params byte[][] before) => PngQa.Still(1, 1, 8, 0, PngQa.Solid(1, 1, 128), before);

    private static byte[] Adam7Raw(int w, int h, int bpp, Func<int, int, byte[]> pixel)
    {
        (int X0, int Y0, int Dx, int Dy)[] passes =
        [
            (0, 0, 8, 8),
            (4, 0, 8, 8),
            (0, 4, 4, 8),
            (2, 0, 4, 4),
            (0, 2, 2, 4),
            (1, 0, 2, 2),
            (0, 1, 1, 2),
        ];
        using var ms = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in passes)
        {
            int pw = (w - x0 + dx - 1) / dx,
                ph = (h - y0 + dy - 1) / dy;
            if (pw <= 0 || ph <= 0)
                continue;
            for (int r = 0; r < ph; r++)
            {
                ms.WriteByte(0);
                for (int c = 0; c < pw; c++)
                    ms.Write(pixel(x0 + (c * dx), y0 + (r * dy)));
            }
        }
        _ = bpp;
        return ms.ToArray();
    }

    // Runs Identify, Decode and DecodeFrames over `file` and returns what each threw with the largest buffer request.
    private static void AssertEveryCallRefuses(byte[] file, DecodeLimits limits, long mustStayUnder, string what)
    {
        Action[] calls =
        [
            () => Codec.Identify(ByteSource.FromMemory(file), limits, Ct),
            () => PngQa.DecodeOne(Codec, file, 0, limits),
            () => PngQa.DecodeAll(Codec, file, new DecodeRequest { Limits = limits }),
        ];
        string[] names = ["Identify", "Decode", "DecodeFrames"];
        for (int i = 0; i < calls.Length; i++)
        {
            long largest = PngQa.LargestRequest(calls[i], out Exception? thrown);
            Assert.True(
                thrown is ImageLimitExceededException,
                $"{what}/{names[i]}: threw {thrown?.GetType().Name ?? "nothing"} {thrown?.Message}"
            );
            Assert.True(
                largest < mustStayUnder,
                $"{what}/{names[i]}: a buffer of {largest} bytes was requested before the refusal"
            );
        }
    }

    [Fact]
    public void a8_a_frame_count_over_max_frames_is_refused_not_ignored()
    {
        byte[] huge = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            PngQa.Actl(2_000_000_000, 0),
            PngQa.Idat(PngQa.Solid(1, 1, 128)),
            PngQa.Iend()
        );
        AssertEveryCallRefuses(huge, DecodeLimits.Default, MiB, "2e9 frames, default limits");

        byte[] over = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            PngQa.Actl(65, 0),
            PngQa.Idat(PngQa.Solid(1, 1, 128)),
            PngQa.Iend()
        );
        AssertEveryCallRefuses(over, new DecodeLimits { MaxFrames = 64 }, MiB, "65 frames, MaxFrames 64");

        byte[] at = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            PngQa.Actl(64, 0),
            PngQa.Idat(PngQa.Solid(1, 1, 128)),
            PngQa.Iend()
        );
        ImageInfo info = Codec.Identify(ByteSource.FromMemory(at), new DecodeLimits { MaxFrames = 64 }, Ct);
        Assert.Equal("png.animation-ignored", Assert.Single(info.Warnings).Code);
    }

    [Fact]
    public void a8_the_raw_bytes_of_the_frames_one_call_inflates_are_capped()
    {
        PngQa.Frm[] frames =
        [
            .. Enumerable.Range(0, 4).Select(i => PngQa.Full(20, 20, 0, 0, PngQa.Solid(20, 20, (byte)i, 0, 0, 255))),
        ];
        byte[] file = PngQa.Apng(20, 20, 8, 6, frames);
        var limits = new DecodeLimits { MaxDecompressedBytes = 4000 };

        Assert.Equal(4, Codec.Identify(ByteSource.FromMemory(file), limits, Ct).FrameCount);
        PngQa.DecodeOne(Codec, file, 0, limits);
        PngQa.DecodeOne(Codec, file, 1, limits);
        foreach (int frame in new[] { 2, 3 })
        {
            Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeOne(Codec, file, frame, limits));
        }
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeAll(Codec, file, new DecodeRequest { Limits = limits }));
    }

    [Fact]
    public void a8_the_canvas_doubled_for_previous_and_the_adam7_buffer_are_capped()
    {
        byte[] Px(int x, int y) => [(byte)x, (byte)y, 3, 255];
        byte[] Make(int dispose) =>
            PngQa.Apng(
                20,
                20,
                8,
                6,
                [PngQa.Full(20, 20, 0, 0, PngQa.Raw(20, 20, 4, Px)), new(2, 2, 3, 3, dispose, 0, PngQa.Solid(2, 2, 1, 2, 3, 255))]
            );
        var limits = new DecodeLimits { MaxDecompressedBytes = 2500 };

        PngQa.DecodeAll(Codec, Make(0), new DecodeRequest { Limits = limits });
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeAll(Codec, Make(2), new DecodeRequest { Limits = limits }));
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeOne(Codec, Make(2), 1, limits));

        byte[] adam7 = PngQa.Apng(20, 20, 8, 6, [PngQa.Full(20, 20, 0, 0, Adam7Raw(20, 20, 4, Px))], interlaced: true);
        PngQa.DecodeAll(Codec, adam7, new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 3500 } });
        // The same canvas without Adam7 fits 1700 bytes, so it is the interlace buffer that tips it over.
        PngQa.DecodeAll(
            Codec,
            PngQa.Apng(20, 20, 8, 6, [PngQa.Full(20, 20, 0, 0, PngQa.Raw(20, 20, 4, Px))]),
            new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 1700 } }
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            PngQa.DecodeAll(Codec, adam7, new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 1700 } })
        );
    }

    [Fact]
    public void a8_metadata_over_the_cap_is_refused_before_the_buffers_it_sizes()
    {
        var limits = new DecodeLimits { MaxMetadataBytes = 1000 };

        AssertEveryCallRefuses(GrayStill(ExifChunk(1001)), limits, 1001, "eXIf 1001");
        AssertEveryCallRefuses(GrayStill(XmpChunk(new byte[1001])), limits, 1001, "XMP 1001");
        AssertEveryCallRefuses(GrayStill(ExifChunk(600), XmpChunk(new byte[600])), limits, 1200, "eXIf 600 + XMP 600");
        AssertEveryCallRefuses(
            GrayStill(IccChunk(new byte[MiB])),
            new DecodeLimits { MaxMetadataBytes = 10_000 },
            MiB,
            "iCCP inflating to 1 MiB"
        );
        AssertEveryCallRefuses(GrayStill(IccChunk(new byte[700]), ExifChunk(400)), limits, 1100, "iCCP 700 inflated + eXIf 400");

        foreach (
            byte[] fits in new[]
            {
                GrayStill(ExifChunk(1000)),
                GrayStill(ExifChunk(400), XmpChunk(new byte[400]), IccChunk(new byte[150])),
                GrayStill(IccChunk(new byte[700]), ExifChunk(250)),
            }
        )
        {
            Codec.Identify(ByteSource.FromMemory(fits), limits, Ct);
            PngQa.DecodeOne(Codec, fits, 0, limits);
        }
    }

    [Fact]
    public void a8_a_64_mib_fctl_length_falls_back_without_allocating_its_body()
    {
        byte[] file = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            PngQa.Actl(2, 0),
            PngQa.Idat(PngQa.Solid(1, 1, 128)),
            PngQa.Chunk("fcTL", new byte[64 * MiB]),
            PngQa.Iend()
        );
        ImageInfo identified = default!;
        long largest = PngQa.LargestRequest(
            () =>
            {
                identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
                PngQa.DecodeOne(Codec, file);
                PngQa.DecodeAll(Codec, file);
            },
            out Exception? thrown
        );

        Assert.Null(thrown);
        Assert.Equal("png.animation-ignored", Assert.Single(identified.Warnings).Code);
        Assert.Equal(1, identified.FrameCount);
        Assert.True(largest < MiB, $"a buffer of {largest} bytes was requested");
    }

    [Fact]
    public void a8_a_kept_iccp_of_64_mib_stored_length_is_refused_under_a_16_mib_cap()
    {
        byte[] file = GrayStill(PngQa.Chunk("iCCP", PngQa.Cat(IccName, new byte[64 * MiB])));
        AssertEveryCallRefuses(file, new DecodeLimits { MaxMetadataBytes = 16 * MiB }, MiB, "64 MiB iCCP");
    }

    [Fact]
    public void a8_a_64_mib_non_xmp_itxt_is_skipped_with_no_allocation_over_1_kib()
    {
        byte[] file = GrayStill(PngQa.Chunk("iTXt", PngQa.Cat([.. "Comment"u8, 0, 0, 0, 0, 0], new byte[64 * MiB])));
        long largest = PngQa.LargestRequest(
            () =>
            {
                Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
                PngQa.DecodeOne(Codec, file);
            },
            out Exception? thrown
        );
        Assert.Null(thrown);
        Assert.True(largest <= 1024, $"a buffer of {largest} bytes was requested");
    }

    [Fact]
    public void a8_identify_and_frame_0_of_a_500_frame_apng_succeed_where_the_sum_is_over_the_cap()
    {
        PngQa.Frm frame = PngQa.Full(16, 16, 0, 0, PngQa.Solid(16, 16, 9, 9, 9, 255));
        byte[] file = PngQa.Apng(16, 16, 8, 6, [.. Enumerable.Repeat(frame, 500)]);
        var limits = new DecodeLimits { MaxDecompressedBytes = 100_000 };

        Assert.Equal(500, Codec.Identify(ByteSource.FromMemory(file), limits, Ct).FrameCount);
        PngQa.DecodeOne(Codec, file, 0, limits);
        PngQa.DecodeOne(Codec, file, 95, limits);
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeOne(Codec, file, 96, limits));
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeOne(Codec, file, 499, limits));
        Assert.Throws<ImageLimitExceededException>(() => PngQa.DecodeAll(Codec, file, new DecodeRequest { Limits = limits }));
    }

    // ===== A9 =====================================================================================================

    // Cancels `cts` on the first read `trigger` accepts and keeps the reads that follow.
    private sealed class ProbeSource(IByteSource inner, CancellationTokenSource cts, Func<long, int, bool> trigger) : IByteSource
    {
        public bool Cancelled { get; private set; }
        public long CancelledAt { get; private set; }
        public List<(long Offset, int Length)> After { get; } = [];

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (!Cancelled && trigger(offset, destination.Length))
            {
                Cancelled = true;
                CancelledAt = offset;
                cts.Cancel();
            }
            else if (Cancelled)
            {
                After.Add((offset, destination.Length));
            }
            return inner.ReadAt(offset, destination);
        }

        public void Dispose() => inner.Dispose();
    }

    [Fact]
    public void a9_a_token_cancelled_in_the_chunk_walk_stops_it_within_4096_chunks()
    {
        const int chunks = 40_000;
        byte[] noise = new byte[16];
        var parts = new List<byte[]> { PngQa.Signature, PngQa.Ihdr(1, 1, 8, 0) };
        for (int i = 0; i < chunks; i++)
            parts.Add(PngQa.Chunk("prVt", noise));
        parts.Add(PngQa.Idat(PngQa.Solid(1, 1, 1)));
        parts.Add(PngQa.Iend());
        byte[] file = PngQa.Cat([.. parts]);
        long start = 8 + 25 + (28L * 100);

        foreach (bool identifyOnly in new[] { true, false })
        {
            using var cts = new CancellationTokenSource();
            using var source = new ProbeSource(ByteSource.FromMemory(file), cts, (offset, _) => offset >= start);
            Action call = identifyOnly
                ? () => Codec.Identify(source, DecodeLimits.Default, cts.Token)
                : () => Codec.Decode(source, new DecodeRequest(), new PngQa.NullSink(), cts.Token);

            Assert.ThrowsAny<OperationCanceledException>(call);

            Assert.True(source.Cancelled);
            long reached = source.After.Count == 0 ? source.CancelledAt : source.After.Max(r => r.Offset + r.Length);
            long chunksAfter = (reached - source.CancelledAt) / 28;
            Assert.True(
                chunksAfter <= 4096 + 2400,
                $"{(identifyOnly ? "Identify" : "Decode")} read {chunksAfter} more chunks after the cancel"
            );
            Assert.True(reached < 8 + 25 + (28L * chunks) / 2, $"read up to {reached} of {file.Length}");
        }
    }

    [Fact]
    public void a9_a_token_cancelled_after_a_megabyte_of_kept_chunk_reads_stops_the_walk()
    {
        byte[] exif = ExifChunk(3 * MiB);
        byte[] file = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            exif,
            PngQa.Chunk("prVt", new byte[16]),
            PngQa.Chunk("prVt", new byte[16]),
            PngQa.Idat(PngQa.Solid(1, 1, 1)),
            PngQa.Iend()
        );
        PngQa.Ck kept = PngQa.First(file, "eXIf");
        using var cts = new CancellationTokenSource();
        using var source = new ProbeSource(
            ByteSource.FromMemory(file),
            cts,
            (offset, length) => offset >= kept.DataStart && offset < kept.End && length > 1000
        );

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Identify(source, DecodeLimits.Default, cts.Token));

        Assert.True(source.Cancelled);
        Assert.DoesNotContain(source.After, r => r.Offset >= kept.End);
    }

    [Fact]
    public void a9_the_crc_check_of_an_unknown_critical_chunk_checks_the_token_every_64_kib()
    {
        byte[] file = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(1, 1, 8, 0),
            PngQa.Chunk("ABCD", new byte[4 * MiB]),
            PngQa.Idat(PngQa.Solid(1, 1, 1)),
            PngQa.Iend()
        );
        PngQa.Ck body = PngQa.First(file, "ABCD");
        using var cts = new CancellationTokenSource();
        using var source = new ProbeSource(
            ByteSource.FromMemory(file),
            cts,
            (offset, _) => offset >= body.DataStart + 128 * 1024
        );

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Identify(source, DecodeLimits.Default, cts.Token));

        Assert.True(source.Cancelled);
        long after = source.After.Sum(r => (long)r.Length);
        Assert.True(after <= 64 * 1024, $"{after} bytes were read after the cancel");
    }

    [Fact]
    public void a9_a_token_cancelled_during_an_iccp_inflate_stops_the_inflate()
    {
        byte[] file = GrayStill(IccChunk(new byte[8 * MiB]));
        ImageInfo control = default!;
        long full = PngQa.LargestRequest(
            () => control = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct),
            out Exception? none
        );
        Assert.Null(none);
        Assert.Equal(8 * MiB, control.IccProfile!.Length);
        Assert.True(full >= 8 * MiB, $"the control inflate requested only {full} bytes");

        PngQa.Ck body = PngQa.First(file, "iCCP");
        using var cts = new CancellationTokenSource();
        using var source = new ProbeSource(ByteSource.FromMemory(file), cts, (offset, _) => offset >= body.DataStart);
        long largest = PngQa.LargestRequest(() => Codec.Identify(source, DecodeLimits.Default, cts.Token), out Exception? thrown);

        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
        Assert.True(largest < MiB, $"the inflate grew a buffer to {largest} bytes after the cancel");
    }

    private static byte[] TallFrames(int count, int blend)
    {
        PngQa.Frm[] frames =
        [
            .. Enumerable
                .Range(0, count)
                .Select(i =>
                    PngQa.Full(
                        4,
                        1000,
                        0,
                        i == 0 ? 0 : blend,
                        PngQa.Raw(4, 1000, 4, (x, y) => [(byte)(i * 30), (byte)x, (byte)(y & 255), 200])
                    )
                ),
        ];
        return PngQa.Apng(4, 1000, 8, 6, frames);
    }

    [Fact]
    public void a9_a_token_cancelled_inside_frame_2s_rows_ends_the_decode_within_a_band()
    {
        byte[] file = TallFrames(4, 0);
        using var cts = new CancellationTokenSource();
        using IByteSource source = ByteSource.FromMemory(file);
        var collector = new PngQa.FrameCollector
        {
            OnRows = (cap, _, _) =>
            {
                if (cap.Index == 2)
                    cts.Cancel();
            },
        };

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.DecodeFrames(source, new DecodeRequest(), collector, cts.Token));

        Assert.Equal(3, collector.Frames.Count);
        Assert.True(collector.Frames[2].Rows <= 256, $"{collector.Frames[2].Rows} rows of frame 2 were written");
        Assert.DoesNotContain("begin 3", collector.Log);
    }

    [Fact]
    public void a9_a_token_cancelled_while_an_undelivered_frame_is_composited_reads_no_later_frame()
    {
        byte[] file = TallFrames(4, 1);
        var fdats = PngQa.Walk(file).Where(c => c.Type == "fdAT").ToList();
        using var cts = new CancellationTokenSource();
        using var source = new ProbeSource(
            ByteSource.FromMemory(file),
            cts,
            (offset, _) => offset >= fdats[0].DataStart + 4 && offset < fdats[0].End - 4
        );

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.Decode(source, new DecodeRequest { Frame = 3 }, new PngQa.NullSink(), cts.Token)
        );

        Assert.True(source.Cancelled);
        Assert.DoesNotContain(source.After, r => r.Offset >= fdats[1].DataStart + 4);
    }
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A10 ====================================================================================================

    private static readonly DecodeLimits TightLimits = new()
    {
        MaxWidth = 16_384,
        MaxHeight = 16_384,
        MaxPixels = 4_194_304,
        MaxFrames = 64,
        MaxDecompressedBytes = 67_108_864,
    };

    private static bool IsTyped(Exception ex) =>
        ex is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException;

    private static void AssertOnlyTypedFailures(byte[] file, DecodeLimits limits, string name)
    {
        ImageInfo? info = null;
        void Run(string op, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (IsTyped(ex)) { }
            catch (Exception ex)
            {
                Assert.Fail($"{name} {op}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Run("Codec.Identify", () => info = Codec.Identify(ByteSource.FromMemory(file), limits, Ct));
        Run(
            "Codec.Decode",
            () => Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, new PngQa.NullSink(), Ct)
        );
        Run(
            "Codec.DecodeFrames",
            () =>
                Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, new PngQa.NullFrames(), Ct)
        );
        int count = info?.FrameCount ?? 1;
        foreach (int n in new[] { 1, count - 1 }.Distinct().Where(n => n > 0 && n < count))
            Run(
                $"Codec.Decode(Frame = {n})",
                () =>
                    Codec.Decode(
                        ByteSource.FromMemory(file),
                        new DecodeRequest { Frame = n, Limits = limits },
                        new PngQa.NullSink(),
                        Ct
                    )
            );
        Run("Registry.Identify", () => Registry.Identify(ByteSource.FromMemory(file), limits, null, Ct));
        Run(
            "Registry.Decode",
            () =>
                Registry.Decode(
                    ByteSource.FromMemory(file),
                    new DecodeRequest { Limits = limits },
                    new PngQa.NullSink(),
                    null,
                    Ct
                )
        );
        Run(
            "Registry.DecodeFrames",
            () =>
                Registry.DecodeFrames(
                    ByteSource.FromMemory(file),
                    new DecodeRequest { Limits = limits },
                    new PngQa.NullFrames(),
                    null,
                    Ct
                )
        );
    }

    public static IEnumerable<TheoryDataRow<string>> RefuseRows() => PngQa.Ids("png", r => r.Outcome == "refuse");

    [Theory]
    [MemberData(nameof(RefuseRows))]
    public void a10_every_refuse_row_fails_only_with_a_typed_exception(string id)
    {
        byte[] file = PngQa.InputOf(PngQa.RowOf("png", id));
        AssertOnlyTypedFailures(file, DecodeLimits.Default, id);
        AssertOnlyTypedFailures(file, TightLimits, id);
        Assert.ThrowsAny<FileFormatException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new PngQa.NullSink(), Ct)
        );
    }

    private static IEnumerable<string> FuzzFiles(string folder) =>
        Directory
            .EnumerateFiles(VerificationAssets.Path(Path.Combine("fuzz", "png-decode", folder)))
            .Where(f => Path.GetFileName(f) != ".gitkeep")
            .Order(StringComparer.Ordinal);

    public static IEnumerable<TheoryDataRow<string>> SeedFiles() =>
        FuzzFiles("seeds").Select(f => new TheoryDataRow<string>(Path.GetFileName(f)));

    [Theory]
    [MemberData(nameof(SeedFiles))]
    public void a10_every_fuzz_seed_fails_only_with_a_typed_exception(string name)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fuzz/png-decode/seeds"), name));
        AssertOnlyTypedFailures(file, DecodeLimits.Default, name);
        AssertOnlyTypedFailures(file, TightLimits, name);
    }

    [Fact]
    public void a10_the_stored_corpus_and_repros_fail_only_with_a_typed_exception()
    {
        int checkedFiles = 0;
        foreach (string path in FuzzFiles("corpus").Concat(FuzzFiles("repros")))
        {
            byte[] input = File.ReadAllBytes(path);
            AssertOnlyTypedFailures(input, TightLimits, Path.GetFileName(path));
            if (input.Length > 1)
                AssertOnlyTypedFailures(input[1..], TightLimits, Path.GetFileName(path) + " without its selector byte");
            checkedFiles++;
        }
        Assert.True(checkedFiles > 0);
    }

    // ===== encode helpers =========================================================================================

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, PngEncoderOptions? options = null)
    {
        using var stream = new MemoryStream();
        Codec.Encode(frames, stream, options ?? new PngEncoderOptions(), Ct);
        return stream.ToArray();
    }

    private static PixelBuffer Img(int w, int h, PixelFormat format, Func<int, int, byte[]> pixel)
    {
        var buffer = PixelBuffer.Allocate(w, h, format);
        int bpp = format.BytesPerPixel(0);
        for (int y = 0; y < h; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < w; x++)
                pixel(x, y).CopyTo(row[(x * bpp)..]);
        }
        return buffer;
    }

    private static ushort[] Canonical(PixelBuffer buffer) =>
        PngQa.Rgba16(buffer.Format, buffer.GetPlane(0).ToArray(), buffer.Width, buffer.Height, buffer.GetStride(0));

    private static byte[] Rgba8Px(int r, int g, int b, int a) => [(byte)r, (byte)g, (byte)b, (byte)a];

    private static (int ColorType, int Depth, int Interlace, byte[]? Trns, bool Plte) Form(byte[] png)
    {
        var (_, _, depth, type, interlace) = PngQa.ReadIhdr(png);
        var chunks = PngQa.Walk(png);
        PngQa.Ck? trns = chunks.Any(c => c.Type == "tRNS") ? chunks.First(c => c.Type == "tRNS") : null;
        return (
            type,
            depth,
            interlace,
            trns is { } t ? png.AsSpan(t.DataStart, t.Length).ToArray() : null,
            chunks.Any(c => c.Type == "PLTE")
        );
    }

    private static void AssertRoundTrip(PixelBuffer input, byte[] png, string what)
    {
        var (_, frame) = PngQa.DecodeOne(Codec, png);
        PngQa.AssertSamePixels(PngQa.Rgba16(frame), Canonical(input), input.Width, what);
    }

    // ===== A11 ====================================================================================================

    [Fact]
    public void a11_default_options_pick_the_form_section_5_defines()
    {
        // an opaque Rgba8 image of 3 colours: palette depth 2, no tRNS
        (int, int, int, int)[] three = [(255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255)];
        using (
            PixelBuffer image = Img(
                6,
                3,
                PixelFormat.Rgba8,
                (x, y) => Rgba8Px(three[(x + y) % 3].Item1, three[(x + y) % 3].Item2, three[(x + y) % 3].Item3, 255)
            )
        )
        {
            byte[] png = Encode([new EncodeFrame(image)]);
            var form = Form(png);
            Assert.Equal((3, 2), (form.ColorType, form.Depth));
            Assert.Null(form.Trns);
            Assert.DoesNotContain("tRNS", PngQa.Types(png));
            AssertRoundTrip(image, png, "3 colours");
        }

        // a Gray16 image of 20 levels that are multiples of 257: gray 8
        using (
            PixelBuffer image = Img(20, 2, PixelFormat.Gray16, (x, y) => BitConverter.GetBytes((ushort)(((x * 12) + y) * 257)))
        )
        {
            byte[] png = Encode([new EncodeFrame(image)]);
            var form = Form(png);
            Assert.Equal((0, 8), (form.ColorType, form.Depth));
            Assert.Null(form.Trns);
            AssertRoundTrip(image, png, "gray 16 on the 8-bit grid");
        }

        // a gray image of 0 and 255: gray 1
        using (PixelBuffer image = Img(8, 2, PixelFormat.Gray8, (x, y) => [(byte)((x + y) % 2 == 0 ? 0 : 255)]))
        {
            byte[] png = Encode([new EncodeFrame(image)]);
            Assert.Equal((0, 1), (Form(png).ColorType, Form(png).Depth));
            AssertRoundTrip(image, png, "gray 0/255");
        }

        // more than 256 colours with one fully transparent key colour: RGB with a tRNS key
        using (
            PixelBuffer image = Img(
                20,
                20,
                PixelFormat.Rgba8,
                (x, y) =>
                {
                    int i = (y * 20) + x;
                    return i == 0 ? Rgba8Px(1, 2, 3, 0) : Rgba8Px(i & 255, (i >> 8) + 10, 77, 255);
                }
            )
        )
        {
            byte[] png = Encode([new EncodeFrame(image)]);
            var form = Form(png);
            Assert.Equal((2, 8), (form.ColorType, form.Depth));
            Assert.Equal(new byte[] { 0, 1, 0, 2, 0, 3 }, form.Trns);
            AssertRoundTrip(image, png, "key colour");
        }

        // 300 opaque colours: RGB 8
        using (
            PixelBuffer image = Img(
                20,
                15,
                PixelFormat.Rgba8,
                (x, y) => Rgba8Px(((y * 20) + x) & 255, ((y * 20) + x) >> 8, 5, 255)
            )
        )
        {
            byte[] png = Encode([new EncodeFrame(image)]);
            var form = Form(png);
            Assert.Equal((2, 8), (form.ColorType, form.Depth));
            Assert.Null(form.Trns);
            AssertRoundTrip(image, png, "300 colours");
        }
    }

    // ===== A13 ====================================================================================================

    private static readonly PixelFormat[] AllEncodeFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    private static readonly (PngColorType Type, int Depth)[] LegalForms =
    [
        (PngColorType.Gray, 1),
        (PngColorType.Gray, 2),
        (PngColorType.Gray, 4),
        (PngColorType.Gray, 8),
        (PngColorType.Gray, 16),
        (PngColorType.Rgb, 8),
        (PngColorType.Rgb, 16),
        (PngColorType.Palette, 1),
        (PngColorType.Palette, 2),
        (PngColorType.Palette, 4),
        (PngColorType.Palette, 8),
        (PngColorType.GrayAlpha, 8),
        (PngColorType.GrayAlpha, 16),
        (PngColorType.Rgba, 8),
        (PngColorType.Rgba, 16),
    ];

    // Logical 16-bit RGBA of the variant at (x, y); 8-bit formats take the 8-bit value it is built from.
    private static int[] Logical(int variant, int x, int y)
    {
        int v(int n) => n * 257;
        switch (variant)
        {
            case 0:
            {
                int r = ((x * 37) + (y * 11)) & 255,
                    g = ((x * 5) + (y * 53)) & 255,
                    b = ((x * 91) + (y * 7)) & 255;
                return [v(r), v(g), v(b), v(255 - ((x * y * 3) & 127))];
            }
            case 1:
                return (x + y) % 2 == 0 ? [v(10), v(20), v(30), 65535] : [v(200), v(100), v(50), 65535];
            case 2:
            {
                if ((x + y) % 5 == 0)
                    return [v(1), v(2), v(3), 0];
                int[][] colours =
                [
                    [v(255), 0, 0],
                    [0, v(255), 0],
                    [0, 0, v(255)],
                ];
                int[] c = colours[(x + y) % 3];
                return [c[0], c[1], c[2], 65535];
            }
            case 3:
            {
                int g = v((((x + (2 * y)) % 4) * 85) & 255);
                return [g, g, g, 65535];
            }
            default:
            {
                int r = ((x * 37) + (y * 11)) & 255,
                    g = ((x * 5) + (y * 53)) & 255;
                return [v(Math.Min(r, 254)) + 1, v(Math.Min(g, 254)) + 2, v(Math.Min(r ^ g, 254)) + 3, v(200) + 5];
            }
        }
    }

    private static PixelBuffer Variant(PixelFormat format, int variant)
    {
        bool wide = format.SampleType == SampleType.UInt16;
        bool gray = format.ColorModel == ColorModel.Gray;
        bool alpha = format.AlphaMode != AlphaMode.None;
        bool bgr = format.ChannelOrder == ChannelOrder.Bgr;
        return Img(
            8,
            8,
            format,
            (x, y) =>
            {
                int[] l = Logical(variant, x, y);
                int[] samples =
                    gray ? (alpha ? [l[0], l[3]] : [l[0]])
                    : bgr ? [l[2], l[1], l[0], l[3]]
                    : alpha ? [l[0], l[1], l[2], l[3]]
                    : [l[0], l[1], l[2]];
                var bytes = new List<byte>();
                foreach (int s in samples)
                {
                    if (wide)
                        bytes.AddRange(BitConverter.GetBytes((ushort)s));
                    else
                        bytes.Add((byte)(s / 257));
                }
                return [.. bytes];
            }
        );
    }

    private static int Replicate(int value, int bits, int to)
    {
        int result = 0;
        for (int shift = to - bits; ; shift -= bits)
        {
            if (shift >= 0)
                result |= value << shift;
            else
            {
                result |= value >> -shift;
                break;
            }
            if (shift == 0)
                break;
        }
        return result;
    }

    // Section 5's candidate rule, written out from the spec for the pixels of one image.
    private static bool Holds(ushort[] px, int sampleDepth, PngColorType type, int depth)
    {
        if (depth > sampleDepth)
            return false;
        int max = 65535;
        int n = px.Length / 4;
        bool Exact8(int v) => v % 257 == 0;
        bool allOpaque = true;
        bool binaryAlpha = true;
        (int, int, int)? key = null;
        bool keyShared = true;
        for (int i = 0; i < n; i++)
        {
            int a = px[(i * 4) + 3];
            if (a != max)
                allOpaque = false;
            if (a != 0 && a != max)
                binaryAlpha = false;
            if (a == 0)
            {
                var c = (px[i * 4] + 0, px[(i * 4) + 1] + 0, px[(i * 4) + 2] + 0);
                key ??= c;
                if (key != c)
                    keyShared = false;
            }
        }
        bool keyConflict = false;
        if (key is { } k && binaryAlpha && keyShared)
            for (int i = 0; i < n; i++)
                if (px[(i * 4) + 3] == max && (px[i * 4], px[(i * 4) + 1], px[(i * 4) + 2]) == k)
                    keyConflict = true;
        bool alphaFine = allOpaque || (binaryAlpha && keyShared && !keyConflict);
        bool gray = Enumerable.Range(0, n).All(i => px[i * 4] == px[(i * 4) + 1] && px[i * 4] == px[(i * 4) + 2]);

        switch (type)
        {
            case PngColorType.Gray:
                if (!gray || !alphaFine)
                    return false;
                for (int i = 0; i < n; i++)
                {
                    int v = sampleDepth == 8 ? px[i * 4] / 257 : px[i * 4];
                    int top = v >> (sampleDepth - depth);
                    if (Replicate(top, depth, sampleDepth) != v)
                        return false;
                }
                return true;
            case PngColorType.GrayAlpha:
                return gray && Enumerable.Range(0, n * 4).All(i => depth == 16 || Exact8(px[i]));
            case PngColorType.Rgb:
                return alphaFine && Enumerable.Range(0, n * 4).Where(i => i % 4 != 3).All(i => depth == 16 || Exact8(px[i]));
            case PngColorType.Rgba:
                return Enumerable.Range(0, n * 4).All(i => depth == 16 || Exact8(px[i]));
            default:
            {
                if (!Enumerable.Range(0, n * 4).All(i => Exact8(px[i])))
                    return false;
                var distinct = new HashSet<(ushort, ushort, ushort, ushort)>();
                for (int i = 0; i < n; i++)
                    distinct.Add((px[i * 4], px[(i * 4) + 1], px[(i * 4) + 2], px[(i * 4) + 3]));
                return distinct.Count <= (1 << depth);
            }
        }
    }

    [Fact]
    public void a13_every_format_round_trips_automatically_in_every_holding_form_and_interlaced()
    {
        int encodes = 0,
            refused = 0;
        foreach (PixelFormat format in AllEncodeFormats)
        {
            int sampleDepth = format.SampleType == SampleType.UInt16 ? 16 : 8;
            for (int variant = 0; variant < 5; variant++)
            {
                if (variant == 4 && sampleDepth == 8)
                    continue;
                using PixelBuffer image = Variant(format, variant);
                ushort[] px = Canonical(image);
                foreach (bool interlace in new[] { false, true })
                {
                    byte[] auto = Encode([new EncodeFrame(image)], new PngEncoderOptions { Interlace = interlace });
                    Assert.Equal(interlace ? 1 : 0, Form(auto).Interlace);
                    AssertRoundTrip(image, auto, $"{format} variant {variant} automatic interlace {interlace}");
                    encodes++;

                    foreach (var (type, depth) in LegalForms)
                    {
                        string what = $"{format} variant {variant} {type}/{depth} interlace {interlace}";
                        bool holds = Holds(px, sampleDepth, type, depth);
                        byte[]? png = null;
                        Exception? thrown = Record.Exception(() =>
                            png = Encode(
                                [new EncodeFrame(image)],
                                new PngEncoderOptions
                                {
                                    ColorType = type,
                                    BitDepth = depth,
                                    Interlace = interlace,
                                }
                            )
                        );
                        if (thrown is not null)
                        {
                            Assert.True(thrown is ArgumentException, $"{what}: threw {thrown.GetType().Name}: {thrown.Message}");
                            Assert.False(
                                holds,
                                $"{what}: the form holds the pixels (section 5) but the encoder refused: {thrown.Message}"
                            );
                            refused++;
                            continue;
                        }
                        var form = Form(png!);
                        Assert.Equal(((int)type, depth, interlace ? 1 : 0), (form.ColorType, form.Depth, form.Interlace));
                        AssertRoundTrip(image, png!, what);
                        encodes++;
                    }
                }
            }
        }
        Assert.True(encodes > 500 && refused > 100, $"{encodes} encodes, {refused} refusals");
    }
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A14 ====================================================================================================

    private static IEnumerable<EncodeFrame> Iterate(IEnumerable<EncodeFrame> frames)
    {
        foreach (EncodeFrame f in frames)
            yield return f;
    }

    private static PixelBuffer Gray4(PixelFormat? format = null, int width = 4, int levels = 2) =>
        Img(
            width,
            4,
            format ?? PixelFormat.Rgba8,
            (x, y) =>
                format == PixelFormat.Rgb8
                    ? [(byte)(x % levels * 40), 0, 0]
                    : Rgba8Px((x % levels) * 40, (x % levels) * 40, (x % levels) * 40, 255)
        );

    private static PixelBuffer Colour4() => Img(4, 4, PixelFormat.Rgba8, (x, y) => Rgba8Px(x * 40, y * 40, 9, 255));

    // Runs the encode over a counted list and over an uncounted iterator of the same frames.
    private static void AssertRefusedBothShapes(
        Func<List<PixelBuffer>> make,
        PngEncoderOptions options,
        string what,
        TimeSpan[]? delays = null
    )
    {
        foreach (bool counted in new[] { true, false })
        {
            List<PixelBuffer> buffers = make();
            try
            {
                var frames = buffers.Select((b, i) => new EncodeFrame(b, delays?[i] ?? default)).ToList();
                IEnumerable<EncodeFrame> sequence = counted ? frames : Iterate(frames);
                using var stream = new MemoryStream();
                Exception? thrown = Record.Exception(() => Codec.Encode(sequence, stream, options, Ct));
                Assert.True(
                    thrown is ArgumentException,
                    $"{what} ({(counted ? "counted" : "uncounted")}): threw {thrown?.GetType().Name ?? "nothing"}"
                );
                Assert.True(
                    stream.Length == 0,
                    $"{what} ({(counted ? "counted" : "uncounted")}): {stream.Length} bytes were written"
                );
            }
            finally
            {
                buffers.ForEach(b => b.Dispose());
            }
        }
    }

    [Fact]
    public void a14_a_forced_form_that_cannot_hold_a_frame_is_refused_before_any_byte_is_written()
    {
        var gray = new PngEncoderOptions { ColorType = PngColorType.Gray };
        AssertRefusedBothShapes(() => [Colour4()], gray, "one colour frame forced to gray");
        AssertRefusedBothShapes(() => [Gray4(), Gray4(), Colour4()], gray, "frame 2 of 3 forced to gray");

        var oneBit = new PngEncoderOptions { ColorType = PngColorType.Gray, BitDepth = 1 };
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4(), Gray4(levels: 3)],
            oneBit,
            "frame 2 of 3 forced to gray 1 with 3 levels"
        );
        AssertRefusedBothShapes(() => [Gray4(levels: 3)], oneBit, "one frame forced to gray 1 with 3 levels");

        var palette = new PngEncoderOptions { ColorType = PngColorType.Palette };
        PixelBuffer Many() =>
            Img(20, 15, PixelFormat.Rgba8, (x, y) => Rgba8Px(((y * 20) + x) & 255, ((y * 20) + x) >> 8, 5, 255));
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4(), Many().Also(b => Assert.NotNull(b))],
            palette,
            "frame 2 of 3 forced to a palette"
        );
    }

    [Fact]
    public void a14_a_depth_illegal_for_the_colour_type_is_refused()
    {
        (PngColorType? Type, int Depth)[] illegal =
        [
            (PngColorType.Palette, 16),
            (PngColorType.Gray, 3),
            (PngColorType.Rgb, 4),
            (PngColorType.Rgb, 1),
            (PngColorType.GrayAlpha, 4),
            (PngColorType.Rgba, 1),
            (PngColorType.Rgba, 2),
            (null, 5),
            (null, 0),
            (null, 32),
        ];
        foreach (var (type, depth) in illegal)
            AssertRefusedBothShapes(
                () => [Gray4()],
                new PngEncoderOptions { ColorType = type, BitDepth = depth },
                $"{type}/{depth}"
            );
    }

    [Fact]
    public void a14_frames_that_differ_in_size_or_format_are_refused()
    {
        AssertRefusedBothShapes(() => [Gray4(), Gray4(width: 5)], new PngEncoderOptions(), "different sizes");
        AssertRefusedBothShapes(() => [Gray4(), Gray4(PixelFormat.Rgb8)], new PngEncoderOptions(), "different formats");
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4(), Gray4(width: 3)],
            new PngEncoderOptions(),
            "frame 2 of a different size"
        );
    }

    [Fact]
    public void a14_a_forced_depth_above_the_input_sample_depth_is_refused()
    {
        AssertRefusedBothShapes(
            () => [Gray4()],
            new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 16 },
            "Rgba8 as 16 bits"
        );
        AssertRefusedBothShapes(() => [Gray4()], new PngEncoderOptions { BitDepth = 16 }, "Rgba8, depth 16 alone");
        AssertRefusedBothShapes(
            () => [Gray4(PixelFormat.Rgb8)],
            new PngEncoderOptions { ColorType = PngColorType.Rgb, BitDepth = 16 },
            "Rgb8 as 16 bits"
        );
    }

    [Fact]
    public void a14_a_negative_or_over_65535_second_delay_is_refused()
    {
        var options = new PngEncoderOptions();
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4()],
            options,
            "negative delay on frame 0",
            [TimeSpan.FromMilliseconds(-1), default]
        );
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4()],
            options,
            "negative delay on frame 1",
            [default, TimeSpan.FromMilliseconds(-1)]
        );
        AssertRefusedBothShapes(() => [Gray4(), Gray4()], options, "65536 s", [default, TimeSpan.FromSeconds(65_536)]);
        AssertRefusedBothShapes(
            () => [Gray4(), Gray4(), Gray4()],
            options,
            "65536 s on frame 2",
            [default, default, TimeSpan.FromSeconds(100_000)]
        );

        using PixelBuffer a = Gray4();
        using PixelBuffer b = Gray4();
        byte[] png = Encode([new EncodeFrame(a, default), new EncodeFrame(b, TimeSpan.FromSeconds(65_535))]);
        Assert.Equal(
            TimeSpan.FromSeconds(65_535),
            Codec.Identify(ByteSource.FromMemory(png), DecodeLimits.Default, Ct).Animation!.FrameDelays[1]
        );
    }

    [Fact]
    public void a14_a_frame_outside_the_encode_formats_is_refused()
    {
        foreach (PixelFormat format in new[] { PixelFormat.Cmyk8, PixelFormat.RgbaHalf, PixelFormat.RgbaFloat })
        {
            Assert.DoesNotContain(format, Codec.EncodeFormats);
            AssertRefusedBothShapes(() => [PixelBuffer.Allocate(4, 4, format)], new PngEncoderOptions(), $"{format}");
            AssertRefusedBothShapes(
                () => [Gray4(), PixelBuffer.Allocate(4, 4, format)],
                new PngEncoderOptions(),
                $"{format} as frame 1"
            );
        }
    }

    [Fact]
    public void a14_an_empty_sequence_is_refused()
    {
        foreach (
            IEnumerable<EncodeFrame> empty in new IEnumerable<EncodeFrame>[]
            {
                new List<EncodeFrame>(),
                Iterate([]),
                Array.Empty<EncodeFrame>(),
            }
        )
        {
            using var stream = new MemoryStream();
            Assert.ThrowsAny<ArgumentException>(() => Codec.Encode(empty, stream, new PngEncoderOptions(), Ct));
            Assert.Equal(0, stream.Length);
        }
    }

    private sealed class ReportsOneYieldsTwo(EncodeFrame first, EncodeFrame second) : IReadOnlyCollection<EncodeFrame>
    {
        public int Count => 1;

        public IEnumerator<EncodeFrame> GetEnumerator()
        {
            yield return first;
            yield return second;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void a14_a_sequence_reporting_one_frame_and_yielding_two_throws_after_a_complete_still_was_written()
    {
        using PixelBuffer first = Colour4();
        using PixelBuffer second = Gray4();
        using var stream = new MemoryStream();

        Assert.ThrowsAny<ArgumentException>(() =>
            Codec.Encode(
                new ReportsOneYieldsTwo(new EncodeFrame(first), new EncodeFrame(second)),
                stream,
                new PngEncoderOptions(),
                Ct
            )
        );

        byte[] written = stream.ToArray();
        Assert.Equal("IEND", PngQa.Types(written)[^1]);
        Assert.DoesNotContain("acTL", PngQa.Types(written));
        AssertRoundTrip(first, written, "the still written before the throw");
    }

    // ===== A15 ====================================================================================================

    private static PixelBuffer Anim0() => Img(10, 8, PixelFormat.Rgba8, (x, y) => Rgba8Px(x * 20, y * 25, 100, 255));

    private static PixelBuffer WithPixels(PixelBuffer source, params (int X, int Y, int R, int G, int B)[] changes)
    {
        PixelBuffer copy = Img(
            source.Width,
            source.Height,
            source.Format,
            (x, y) => source.GetRow(0, y).Slice(x * 4, 4).ToArray()
        );
        foreach (var (x, y, r, g, b) in changes)
            Rgba8Px(r, g, b, 255).CopyTo(copy.GetRow(0, y)[(x * 4)..]);
        return copy;
    }

    [Fact]
    public void a15_three_frames_write_an_apng_with_delays_regions_and_the_input_frames_back()
    {
        using PixelBuffer f0 = Anim0();
        using PixelBuffer f1 = WithPixels(f0, (4, 3, 255, 0, 0), (6, 4, 0, 255, 0));
        using PixelBuffer f2 = WithPixels(f1, (0, 0, 1, 1, 1), (9, 7, 2, 2, 2));
        byte[] png = Encode(
            [
                new EncodeFrame(f0, PngQa.Ms(40)),
                new EncodeFrame(f1, PngQa.Ms(1500)),
                new EncodeFrame(f2, TimeSpan.FromSeconds(70)),
            ],
            new PngEncoderOptions { LoopCount = 3 }
        );

        var chunks = PngQa.Walk(png);
        PngQa.Ck actl = chunks.Single(c => c.Type == "acTL");
        Assert.Equal(
            (3u, 3u),
            (
                BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(actl.DataStart)),
                BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(actl.DataStart + 4))
            )
        );

        var fctl = chunks.Where(c => c.Type == "fcTL").Select(c => PngQa.ReadFctl(png, c)).ToArray();
        Assert.Equal(3, fctl.Length);
        Assert.Equal((10, 8, 0, 0), (fctl[0].W, fctl[0].H, fctl[0].X, fctl[0].Y));
        Assert.Equal((3, 2, 4, 3), (fctl[1].W, fctl[1].H, fctl[1].X, fctl[1].Y));
        Assert.Equal((10, 8, 0, 0), (fctl[2].W, fctl[2].H, fctl[2].X, fctl[2].Y));
        Assert.All(fctl, f => Assert.Equal((0, 0), (f.Dispose, f.Blend)));
        Assert.Equal([(40, 1000), (1500, 1000), (70, 1)], fctl.Select(f => (f.Num, f.Den)));

        long[] sequence =
        [
            .. chunks
                .Where(c => c.Type is "fcTL" or "fdAT")
                .Select(c => (long)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(c.DataStart))),
        ];
        Assert.Equal(Enumerable.Range(0, sequence.Length).Select(i => (long)i), sequence);

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(png), DecodeLimits.Default, Ct);
        Assert.Equal(3, info.FrameCount);
        Assert.Equal(3, info.Animation!.LoopCount);
        Assert.Equal([PngQa.Ms(40), PngQa.Ms(1500), TimeSpan.FromSeconds(70)], info.Animation.FrameDelays);

        var (_, decoded) = PngQa.DecodeAll(Codec, png);
        PixelBuffer[] inputs = [f0, f1, f2];
        for (int i = 0; i < 3; i++)
            PngQa.AssertSamePixels(PngQa.Rgba16(decoded[i]), Canonical(inputs[i]), 10, $"frame {i}");
    }

    [Fact]
    public void a15_a_frame_equal_to_the_previous_one_is_a_1x1_region_at_the_origin()
    {
        using PixelBuffer f0 = Anim0();
        using PixelBuffer f1 = WithPixels(f0);
        byte[] png = Encode([new EncodeFrame(f0, PngQa.Ms(10)), new EncodeFrame(f1, PngQa.Ms(10))]);

        var second = PngQa.ReadFctl(png, PngQa.Walk(png).Where(c => c.Type == "fcTL").ElementAt(1));

        Assert.Equal((1, 1, 0, 0), (second.W, second.H, second.X, second.Y));
        var (_, decoded) = PngQa.DecodeAll(Codec, png);
        PngQa.AssertSamePixels(PngQa.Rgba16(decoded[1]), Canonical(f1), 10, "frame 1");
    }

    // ===== A16 ====================================================================================================

    private static byte[] Stamp(byte[] exif, int orientation, bool bigEndian)
    {
        byte[] copy = [.. exif];
        if (bigEndian)
            BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(18), (ushort)orientation);
        else
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(18), (ushort)orientation);
        return copy;
    }

    private static readonly byte[] BigEndianExif =
    [
        .. "MM"u8,
        0,
        42,
        0,
        0,
        0,
        8,
        0,
        1,
        0x01,
        0x12,
        0,
        3,
        0,
        0,
        0,
        1,
        0,
        1,
        0,
        0,
        0,
        0,
        0,
        0,
    ];

    private static readonly byte[] NoOrientationExif = [.. "II"u8, 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 8)]
    [InlineData(2, 6)]
    [InlineData(2, 1)]
    public void a16_icc_exif_and_xmp_are_written_before_plte_and_idat_and_read_back(int exifKind, int orientation)
    {
        byte[] icc = File.ReadAllBytes(VerificationAssets.Path("icc/srgb.icc"));
        byte[] exif = exifKind switch
        {
            0 => PngQa.ExifWithOrientation(1, 30),
            1 => BigEndianExif,
            _ => NoOrientationExif,
        };
        byte[] expectedExif = exifKind switch
        {
            0 => Stamp(exif, orientation, false),
            1 => Stamp(exif, orientation, true),
            _ => exif,
        };
        byte[] xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><note>a &amp; b</note></x:xmpmeta>"u8.ToArray();
        using PixelBuffer image = Img(5, 4, PixelFormat.Rgba8, (x, y) => Rgba8Px(x * 50, y * 60, (x * y) & 255, 255 - (x * 10)));
        image.Orientation = orientation;

        byte[] png = Encode(
            [new EncodeFrame(image)],
            new PngEncoderOptions { Metadata = new ImageMetadata(icc, exif, xmp, null) }
        );

        string[] types = PngQa.Types(png);
        foreach (string meta in new[] { "iCCP", "eXIf", "iTXt" })
        {
            Assert.Contains(meta, types);
            Assert.True(Array.IndexOf(types, meta) < Array.IndexOf(types, "IDAT"), $"{meta} is after IDAT");
            if (types.Contains("PLTE"))
                Assert.True(Array.IndexOf(types, meta) < Array.IndexOf(types, "PLTE"), $"{meta} is after PLTE");
        }
        PngQa.Ck exifChunk = PngQa.First(png, "eXIf");
        byte[] written = png.AsSpan(exifChunk.DataStart, exifChunk.Length).ToArray();
        // Decision 11: a block with no orientation entry gets one appended (as the JPEG encoder does) unless the orientation is 1.
        bool entryAdded = exifKind == 2 && orientation != 1;
        if (entryAdded)
            Assert.True(
                written.Length > exif.Length && written.AsSpan(8, exif.Length - 8).SequenceEqual(exif.AsSpan(8)),
                "the original block is not kept"
            );
        else
            Assert.Equal(expectedExif, written);
        PngQa.Ck xmpChunk = PngQa.First(png, "iTXt");
        byte[] keyword = [.. "XML:com.adobe.xmp"u8, 0, 0];
        Assert.True(
            png.AsSpan(xmpChunk.DataStart, keyword.Length).SequenceEqual(keyword),
            "the iTXt does not hold the XMP keyword with the uncompressed flag"
        );

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(png), DecodeLimits.Default, Ct);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal(written, info.Exif);
        Assert.Equal(orientation, info.Orientation);
    }

    [Fact]
    public void a16_an_apng_carries_frame_0s_orientation()
    {
        byte[] exif = PngQa.ExifWithOrientation(1, 30);
        using PixelBuffer f0 = Img(4, 4, PixelFormat.Rgba8, (x, y) => Rgba8Px(x * 50, 0, 0, 255));
        using PixelBuffer f1 = Img(4, 4, PixelFormat.Rgba8, (x, y) => Rgba8Px(0, y * 50, 0, 255));
        f0.Orientation = 3;
        f1.Orientation = 8;

        byte[] png = Encode(
            [new EncodeFrame(f0, PngQa.Ms(10)), new EncodeFrame(f1, PngQa.Ms(10))],
            new PngEncoderOptions { Metadata = new ImageMetadata(null, exif, null, null) }
        );

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(png), DecodeLimits.Default, Ct);
        Assert.Equal(3, info.Orientation);
        Assert.Equal(Stamp(exif, 3, false), info.Exif);
        Assert.Contains("acTL", PngQa.Types(png));
    }

    // ===== A17 ====================================================================================================

    private sealed class CountingFrames(IReadOnlyList<EncodeFrame> frames) : IEnumerable<EncodeFrame>
    {
        public int Enumerations { get; private set; }
        public int Yielded { get; private set; }

        public IEnumerator<EncodeFrame> GetEnumerator()
        {
            Enumerations++;
            foreach (EncodeFrame f in frames)
            {
                Yielded++;
                yield return f;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void a17_a_one_frame_encode_writes_no_animation_chunks()
    {
        using PixelBuffer image = Colour4();
        foreach (
            PngEncoderOptions options in new[]
            {
                new PngEncoderOptions(),
                new PngEncoderOptions { LoopCount = 4 },
                new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 8 },
            }
        )
        {
            var counted = new List<EncodeFrame> { new(image, PngQa.Ms(50)) };
            foreach (
                IEnumerable<EncodeFrame> sequence in new IEnumerable<EncodeFrame>[]
                {
                    counted,
                    Iterate(counted),
                    new[] { new EncodeFrame(image) },
                }
            )
            {
                string[] types = PngQa.Types(Encode(sequence, options));
                Assert.DoesNotContain("acTL", types);
                Assert.DoesNotContain("fcTL", types);
                Assert.DoesNotContain("fdAT", types);
            }
            string[] viaRegistry;
            using (var stream = new MemoryStream())
            {
                Registry.Encode("png", Iterate(counted), stream, options, Ct);
                viaRegistry = PngQa.Types(stream.ToArray());
            }
            Assert.DoesNotContain("acTL", viaRegistry);
            Assert.DoesNotContain("fdAT", viaRegistry);
        }
    }

    [Fact]
    public void a17_a_three_frame_iterator_through_the_registry_is_enumerated_exactly_once()
    {
        using PixelBuffer f0 = Anim0();
        using PixelBuffer f1 = WithPixels(f0, (1, 1, 9, 9, 9));
        using PixelBuffer f2 = WithPixels(f1, (2, 2, 7, 7, 7));
        var frames = new CountingFrames([
            new EncodeFrame(f0, PngQa.Ms(10)),
            new EncodeFrame(f1, PngQa.Ms(10)),
            new EncodeFrame(f2, PngQa.Ms(10)),
        ]);

        using var stream = new MemoryStream();
        Registry.Encode("png", frames, stream, new PngEncoderOptions(), Ct);

        Assert.Equal(1, frames.Enumerations);
        Assert.Equal(3, frames.Yielded);
        Assert.Contains("acTL", PngQa.Types(stream.ToArray()));
        Assert.Equal(3, Codec.Identify(ByteSource.FromMemory(stream.ToArray()), DecodeLimits.Default, Ct).FrameCount);

        var direct = new CountingFrames([
            new EncodeFrame(f0, PngQa.Ms(10)),
            new EncodeFrame(f1, PngQa.Ms(10)),
            new EncodeFrame(f2, PngQa.Ms(10)),
        ]);
        Encode(direct);
        Assert.Equal(1, direct.Enumerations);
    }

    // ===== A18 ====================================================================================================

    [Fact]
    public async Task a18_one_codec_decodes_eight_corpus_files_on_parallel_threads_like_serial_decodes()
    {
        string[] stills =
        [
            .. PngQa
                .Rows("png")
                .Where(r => r.Outcome == "decode")
                .Where((_, i) => i % 40 == 0)
                .Take(4)
                .Select(r => $"png/{r.Id}"),
        ];
        string[] animated =
        [
            .. PngQa
                .Rows("png-apng")
                .Where(r => r.Frames is { Length: > 1 })
                .Where((_, i) => i % 13 == 0)
                .Take(4)
                .Select(r => $"png-apng/{r.Id}"),
        ];
        Assert.Equal(8, stills.Length + animated.Length);
        byte[][] files = [.. stills.Concat(animated).Select(s => PngQa.InputOf(PngQa.RowOf(s.Split('/')[0], s.Split('/')[1])))];

        string Digest(byte[] file)
        {
            var (info, frames) = PngQa.DecodeAll(Codec, file);
            var text = new StringBuilder($"{info.FrameCount}|{info.PixelFormat}|{info.Animation?.LoopCount}");
            foreach (PngQa.Cap frame in frames)
                text.Append('|').Append(frame.Delay.Ticks).Append(':').Append(PngQa.Sha(frame.Pixels));
            return text.ToString();
        }

        string[] serial = [.. files.Select(Digest)];
        using var barrier = new Barrier(8);
        var tasks = Enumerable
            .Range(0, 8)
            .Select(i =>
                Task.Run(
                    () =>
                    {
                        barrier.SignalAndWait();
                        var results = new List<string>();
                        for (int round = 0; round < 6; round++)
                            results.Add(Digest(files[(i + round) % 8]));
                        return results;
                    },
                    Ct
                )
            )
            .ToArray();
        List<string>[] results = await Task.WhenAll(tasks);

        for (int i = 0; i < 8; i++)
        for (int round = 0; round < 6; round++)
            Assert.Equal(serial[(i + round) % 8], results[i][round]);
    }

    // ===== A19 ====================================================================================================

    private sealed class FakeCodec(CodecCapabilities capabilities) : IImageCodec
    {
        public int DecodeCalls { get; private set; }

        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/fake"], [".fake"]);
        public CodecCapabilities Capabilities => capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 1;

        public bool Sniff(ReadOnlySpan<byte> header) => true;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            new()
            {
                FormatId = "identified",
                Width = 1,
                Height = 1,
                PixelFormat = PixelFormat.Gray8,
                BitsPerSample = 8,
                FrameCount = 5,
            };

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            DecodeCalls++;
            sink.Begin(new ImageHeader(new(1, 1), PixelFormat.Gray8, 1, null, new RectI(0, 0, 1, 1)));
            sink.WriteRows(0, 0, 1, [7], 1);
            return Identify(source, request.Limits, cancellationToken) with { FormatId = "decoded" };
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    [Fact]
    public void a19_the_default_decode_frames_delivers_frame_0_only_for_a_single_frame_codec()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode);
        using IByteSource source = ByteSource.FromMemory(new byte[] { 1 });
        var collector = new PngQa.FrameCollector();

        ImageInfo info = ((IImageCodec)codec).DecodeFrames(source, new DecodeRequest(), collector, Ct);

        Assert.Equal("decoded", info.FormatId);
        Assert.Equal(5, info.FrameCount);
        PngQa.Cap frame = Assert.Single(collector.Frames);
        Assert.Equal((0, TimeSpan.Zero), (frame.Index, frame.Delay));
        Assert.Equal(new byte[] { 7 }, frame.Pixels);
        Assert.Equal(1, codec.DecodeCalls);
        Assert.Equal("begin 0", collector.Log[0]);
        Assert.DoesNotContain("begin 1", collector.Log);
    }

    [Fact]
    public void a19_a_sink_declining_frame_0_gets_identify_without_a_decode()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode);
        using IByteSource source = ByteSource.FromMemory(new byte[] { 1 });
        var collector = new PngQa.FrameCollector { StopAt = 0 };

        ImageInfo info = ((IImageCodec)codec).DecodeFrames(source, new DecodeRequest(), collector, Ct);

        Assert.Equal("identified", info.FormatId);
        Assert.Equal(0, codec.DecodeCalls);
        Assert.Empty(collector.Frames);
    }

    [Fact]
    public void a19_a_multi_frame_codec_that_does_not_override_it_throws_not_supported()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode);
        using IByteSource source = ByteSource.FromMemory(new byte[] { 1 });

        Assert.Throws<NotSupportedException>(() =>
            ((IImageCodec)codec).DecodeFrames(source, new DecodeRequest(), new PngQa.NullFrames(), Ct)
        );
        Assert.Equal(0, codec.DecodeCalls);
    }

    // ===== A29 ====================================================================================================

    public static IEnumerable<TheoryDataRow<string, string>> IdentifyRows() =>
        new[] { "png", "png-apng" }.SelectMany(dir =>
            PngQa
                .Rows(dir)
                .Where(r => r.Outcome == "decode")
                .Select(r => new TheoryDataRow<string, string>(dir, r.Id) { TestDisplayName = $"{dir}/{r.Id}" })
        );

    [Theory]
    [MemberData(nameof(IdentifyRows))]
    public void a29_identify_agrees_with_decode_and_decode_frames(string dir, string id)
    {
        byte[] file = PngQa.InputOf(PngQa.RowOf(dir, id));
        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        var (viaDecode, _) = PngQa.DecodeOne(Codec, file);
        var (viaFrames, _) = PngQa.DecodeAll(Codec, file);

        foreach ((string call, ImageInfo other) in new[] { ("Decode", viaDecode), ("DecodeFrames", viaFrames) })
        {
            Assert.True(
                identified.FrameCount == other.FrameCount,
                $"{call}: FrameCount {other.FrameCount} vs Identify {identified.FrameCount}"
            );
            Assert.True(Equals(identified.Animation, other.Animation), $"{call}: Animation differs from Identify's");
            Assert.True(
                identified.PixelFormat == other.PixelFormat,
                $"{call}: PixelFormat {other.PixelFormat} vs Identify {identified.PixelFormat}"
            );
        }
    }

    // ===== A30 ====================================================================================================

    [Fact]
    public void a30_a_frame_at_or_past_the_frame_count_throws_argument_out_of_range()
    {
        byte[] apng = FiveFrameApng(-1, false, false);
        byte[] still = PngQa.Still(3, 2, 8, 2, PngQa.Solid(3, 2, 9, 8, 7));
        foreach ((byte[] file, int count) in new[] { (apng, 5), (still, 1) })
        foreach (int frame in new[] { count, count + 1, 1000 })
        {
            string what = $"{count} frames, Frame = {frame}";
            IByteSource Source() => ByteSource.FromMemory(file);
            var request = new DecodeRequest { Frame = frame };
            Assert.Throws<ArgumentOutOfRangeException>(() => Codec.Decode(Source(), request, new PngQa.NullSink(), Ct));
            Assert.Throws<ArgumentOutOfRangeException>(() => Registry.Decode(Source(), request, new PngQa.NullSink(), null, Ct));
            Assert.Throws<ArgumentOutOfRangeException>(() => Registry.DecodeToBuffer(Source(), frame, null, null, null, Ct));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Registry.DecodeRegion(Source(), frame, new RectI(0, 0, 1, 1), null, null, Ct)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Registry.DecodeFrames(Source(), request, new PngQa.NullFrames(), null, Ct)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() => Codec.DecodeFrames(Source(), request, new PngQa.NullFrames(), Ct));
            _ = what;
        }
    }

    // ===== A32 ====================================================================================================

    [Fact]
    public void a32_animation_info_and_image_info_compare_by_value()
    {
        TimeSpan[] delays = [PngQa.Ms(40), PngQa.Ms(1500)];
        var a = new AnimationInfo { LoopCount = 3, FrameDelays = new List<TimeSpan>(delays) };
        var b = new AnimationInfo { LoopCount = 3, FrameDelays = delays.ToArray() };
        var otherLoop = new AnimationInfo { LoopCount = 4, FrameDelays = delays };
        var otherDelay = new AnimationInfo { LoopCount = 3, FrameDelays = new[] { PngQa.Ms(40), PngQa.Ms(1501) } };
        var shorter = new AnimationInfo { LoopCount = 3, FrameDelays = new[] { PngQa.Ms(40) } };

        Assert.False(ReferenceEquals(a.FrameDelays, b.FrameDelays));
        Assert.Equal(a, b);
        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, otherLoop);
        Assert.NotEqual(a, otherDelay);
        Assert.NotEqual(a, shorter);

        IReadOnlyList<DecodeWarning> warnings = [];
        ImageInfo Make(AnimationInfo animation) =>
            new()
            {
                FormatId = "png",
                Width = 4,
                Height = 3,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
                FrameCount = 2,
                Animation = animation,
                Warnings = warnings,
            };
        Assert.Equal(Make(a), Make(b));
        Assert.Equal(Make(a).GetHashCode(), Make(b).GetHashCode());
        Assert.NotEqual(Make(a), Make(otherDelay));
        Assert.NotEqual(Make(a), Make(otherLoop));
    }
}

internal static class PngQaExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A12 (the local half: the recorded hashes and the guard; the libpng dispatch is CI) ======================

    private static string EncodeDir => PngQa.Dir("png-encode");

    public static IEnumerable<TheoryDataRow<string>> EncodeCaseIds() =>
        PngEncodeCorpus.Load(EncodeDir).Cases.Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(EncodeCaseIds))]
    public void a12_every_png_encode_case_encodes_to_its_recorded_hash(string id)
    {
        PngEncodeCase row = PngEncodeCorpus.Load(EncodeDir).Cases.Single(c => c.Id == id);
        byte[] png = PngEncodeCorpus.Encode(EncodeDir, row, Registry);

        Assert.NotNull(row.Sha256);
        Assert.Equal(row.Sha256, PngEncodeCorpus.Hash(png, row.HashMode!));
    }

    [Fact]
    public void a12_the_png_encode_manifest_holds_every_form_and_automatic_choice()
    {
        PngEncodeCorpus corpus = PngEncodeCorpus.Load(EncodeDir);
        Assert.True(corpus.Cases.Count <= 600, $"{corpus.Cases.Count} cases");
        long bytes = Directory.EnumerateFiles(EncodeDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.True(bytes <= 4 * 1024 * 1024, $"{bytes} bytes");

        var pairs = new HashSet<(int Type, int Depth, bool Adam7)>();
        var automatic = new HashSet<(int Type, int Depth)>();
        bool paletteTrns = false,
            key8 = false,
            key16 = false;
        foreach (PngEncodeCase row in corpus.Cases)
        {
            byte[] png = PngEncodeCorpus.Encode(EncodeDir, row, Registry);
            var form = Form(png);
            pairs.Add((form.ColorType, form.Depth, form.Interlace == 1));
            if (row.ColorType is null && row.BitDepth is null)
                automatic.Add((form.ColorType, form.Depth));
            if (form is { ColorType: 3, Trns: not null })
                paletteTrns = true;
            if (form is { ColorType: 0 or 2, Trns: not null })
            {
                if (form.Depth == 8)
                    key8 = true;
                if (form.Depth == 16)
                    key16 = true;
            }
        }

        (int Type, int Depth)[] legal =
        [
            (0, 1),
            (0, 2),
            (0, 4),
            (0, 8),
            (0, 16),
            (2, 8),
            (2, 16),
            (3, 1),
            (3, 2),
            (3, 4),
            (3, 8),
            (4, 8),
            (4, 16),
            (6, 8),
            (6, 16),
        ];
        string[] missing =
        [
            .. legal
                .SelectMany(p => new[] { (p.Type, p.Depth, false), (p.Type, p.Depth, true) })
                .Where(p => !pairs.Contains(p))
                .Select(p => $"type {p.Type} depth {p.Depth} adam7 {p.Item3}"),
        ];
        Assert.True(missing.Length == 0, "no case writes: " + string.Join("; ", missing));
        Assert.True(paletteTrns, "no palette with tRNS");
        Assert.True(key8, "no 8-bit tRNS key");
        Assert.True(key16, "no 16-bit tRNS key");
        string[] missingAuto = [.. legal.Where(p => !automatic.Contains(p)).Select(p => $"type {p.Type} depth {p.Depth}")];
        Assert.True(missingAuto.Length == 0, "no automatic choice writes: " + string.Join("; ", missingAuto));
    }

    // ===== engine, export and clipboard seams ======================================================================

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<(DocumentRevision Revision, ImmutableArray<ImportWarning> Warnings)> OpenAsync(
        EngineRuntime engine,
        byte[] bytes
    )
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            return (result.Document.CurrentRevision, result.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The background raster of a one-tile document, as packed rows.
    private static byte[] ReadPixels(DocumentRevision revision)
    {
        var surface = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children)).Surface;
        int bpp = surface.Format.BytesPerPixel;
        int width = surface.Size.Width,
            height = surface.Size.Height;
        Assert.True(width <= TileFormat.TileSize && height <= TileFormat.TileSize);
        var pixels = new byte[width * height * bpp];
        using var lease = surface.ReadTile(new TileIndex(0, 0));
        for (int y = 0; y < height; y++)
            lease.Pixels.Slice(y * TileFormat.TileSize * bpp, width * bpp).CopyTo(pixels.AsSpan(y * width * bpp));
        return pixels;
    }

    // ===== A21 ====================================================================================================

    [Fact]
    public async Task a21_an_exif_orientation_of_6_is_reported_everywhere_and_the_document_opens_upright()
    {
        byte[] raw = PngQa.Raw(4, 2, 3, (x, y) => [(byte)(x * 50), (byte)(y * 100), 7]);
        byte[] still = PngQa.Still(4, 2, 8, 2, raw, ExifChunk(26, 6));

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(still), DecodeLimits.Default, Ct);
        Assert.Equal(6, identified.Orientation);
        var (decoded, frame) = PngQa.DecodeOne(Codec, still);
        Assert.Equal(6, decoded.Orientation);
        Assert.Equal(6, frame.Header!.Orientation);

        byte[] apng = PngQa.Apng(
            4,
            2,
            8,
            2,
            [PngQa.Full(4, 2, 0, 0, raw), PngQa.Full(4, 2, 0, 0, raw)],
            beforeFrames: [ExifChunk(26, 6)]
        );
        var (info, frames) = PngQa.DecodeAll(Codec, apng);
        Assert.Equal(6, info.Orientation);
        Assert.All(frames, f => Assert.Equal(6, f.Header!.Orientation));
        Assert.Equal(6, Codec.Identify(ByteSource.FromMemory(apng), DecodeLimits.Default, Ct).Orientation);

        await using EngineRuntime engine = NewEngine();
        var (revision, _) = await OpenAsync(engine, still);
        Assert.Equal(new SizeI(2, 4), revision.CanvasSize);
        byte[] pixels = ReadPixels(revision);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++)
        {
            int ux = 1 - y,
                uy = x;
            Assert.Equal(new byte[] { 7, (byte)(y * 100), (byte)(x * 50), 255 }, pixels.AsSpan(((uy * 2) + ux) * 4, 4).ToArray());
        }
    }

    // ===== A22 (Linux half) =======================================================================================

    [Fact]
    public async Task a22_an_alpha_off_png_export_writes_colour_type_2_without_trns_and_opaque_pixels()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), text: null);
            foreach (PixelDepthOption depth in new[] { PixelDepthOption.Bpc8, PixelDepthOption.Bpc16 })
            {
                int bits = depth == PixelDepthOption.Bpc16 ? 16 : 8;
                foreach (bool alpha in new[] { false, true })
                {
                    string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.png");
                    try
                    {
                        var settings = new ExportSettings(
                            "png",
                            new PngOptions(depth, Alpha: alpha),
                            Resize: null,
                            MetadataPolicy.StripAll,
                            ExportColorMode.KeepWorkingProfile
                        );
                        await service.ExportAsync(revision, path, settings, null, Ct);

                        byte[] png = await File.ReadAllBytesAsync(path, Ct);
                        var form = Form(png);
                        var (_, frame) = PngQa.DecodeOne(Codec, png);
                        ushort[] px = PngQa.Rgba16(frame);
                        Assert.Equal(alpha ? (6, bits) : (2, bits), (form.ColorType, form.Depth));
                        Assert.DoesNotContain("tRNS", PngQa.Types(png));
                        if (alpha)
                            Assert.Contains(Enumerable.Range(0, px.Length / 4), i => px[(i * 4) + 3] != 65535);
                        else
                            Assert.All(Enumerable.Range(0, px.Length / 4), i => Assert.Equal(65535, px[(i * 4) + 3]));
                    }
                    finally
                    {
                        File.Delete(path);
                    }
                }
            }
        }
        finally
        {
            revision.Release();
        }
    }

    // ===== A23 ====================================================================================================

    [Fact]
    public async Task a23_a_broken_animation_opens_as_its_still_with_one_recovered_corrupt_data_warning()
    {
        PngQa.Frm f0 = PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, 1, 2, 3, 255));
        PngQa.Frm f1 = PngQa.Full(3, 2, 0, 0, PngQa.Solid(3, 2, 9, 8, 7, 255));
        byte[] file = PngQa.Cat(
            PngQa.Signature,
            PngQa.Ihdr(3, 2, 8, 6),
            PngQa.Actl(2, 0),
            PngQa.Fctl(0, f0),
            PngQa.Idat(f0.Raw),
            PngQa.Fctl(1, f1, badCrc: true),
            PngQa.Fdat(2, f1.Raw),
            PngQa.Iend()
        );

        await using EngineRuntime engine = NewEngine();
        var (revision, warnings) = await OpenAsync(engine, file);

        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.RecoveredCorruptData, warning.Kind);
        Assert.Contains("png.animation-ignored", warning.Message, StringComparison.Ordinal);
        Assert.Equal(new SizeI(3, 2), revision.CanvasSize);
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, ReadPixels(revision).AsSpan(0, 4).ToArray());
    }

    // ===== A33 ====================================================================================================

    [Fact]
    public async Task a33_a_preserve_export_to_png_carries_exif_upright_and_xmp_with_no_warning()
    {
        byte[] exif = PngQa.ExifWithOrientation(6, 30);
        byte[] xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><a>b</a></x:xmpmeta>"u8.ToArray();
        var size = new SizeI(8, 8);
        DocumentRevision Make(DocumentMetadata metadata) =>
            DocumentRevision.CreateInitial(
                new RevisionId(0),
                size,
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                GroupLayer.NewRoot(size),
                metadata
            );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), text: null);
        var settings = new ExportSettings(
            "png",
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            Resize: null,
            MetadataPolicy.Preserve,
            ExportColorMode.KeepWorkingProfile
        );

        foreach (bool withIptc in new[] { false, true })
        {
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.png");
            try
            {
                var metadata = new DocumentMetadata
                {
                    ExifBlock = exif,
                    XmpBlock = xmp,
                    IptcBlock = withIptc ? new byte[] { 1, 2, 3, 4 } : ReadOnlyMemory<byte>.Empty,
                };
                var result = await service.ExportAsync(Make(metadata), path, settings, null, Ct);

                byte[] png = await File.ReadAllBytesAsync(path, Ct);
                PngQa.Ck exifChunk = PngQa.First(png, "eXIf");
                Assert.Equal(Stamp(exif, 1, false), png.AsSpan(exifChunk.DataStart, exifChunk.Length).ToArray());
                ImageInfo info = Codec.Identify(ByteSource.FromMemory(png), DecodeLimits.Default, Ct);
                Assert.Equal(xmp, info.Xmp);
                Assert.Equal(1, info.Orientation);
                Assert.Contains("iTXt", PngQa.Types(png));

                var notCarried = result.Warnings.Where(w => w.Code == "export.metadata-not-carried").ToArray();
                if (withIptc)
                {
                    OperationWarning warning = Assert.Single(notCarried);
                    Assert.Contains("IPTC", warning.Message, StringComparison.Ordinal);
                    Assert.DoesNotContain("EXIF", warning.Message, StringComparison.Ordinal);
                    Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
                }
                else
                {
                    Assert.Empty(notCarried);
                }
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}

internal static class QaRepo
{
    public const string Base = "c1c739a8154aae2327f72518cb7e3238689e9ccd";

    // The epic's end: the feat/png-apng tip, fb6c367da's second parent (Merge branch 'feat/png-apng'). The later
    // "docs(plans): complete png-apng" sits on master's line after that merge, so a first-parent walk from it never
    // reaches the epic's commits.
    public const string End = "fff16c64a19379c743dad27b18dd5a14c8e3e1cd";

    public static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    public static string Git(params string[] arguments)
    {
        var (exitCode, output, error) = Run(arguments);
        Assert.True(exitCode == 0, $"git {string.Join(' ', arguments)}: {error}");
        return output;
    }

    // A file's content at a commit, or null when the commit has no such file.
    public static string? Show(string commit, string path)
    {
        var (exitCode, output, _) = Run(["show", $"{commit}:{path}"]);
        return exitCode == 0 ? output : null;
    }

    // The files under roots that the range's own commits touched: the epic branch's merges of master, and what they
    // carried, are left out, so later epics that reached the branch through a merge are not judged as this one's.
    public static string[] OwnPaths(string start, string end, params string[] roots) =>
        [
            .. Git("log", "--first-parent", "--no-merges", "--name-only", "--format=", $"{start}..{end}")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal)
                .Where(p => roots.Any(r => p == r || p.StartsWith(r + "/", StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];

    private static (int ExitCode, string Output, string Error) Run(string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = Root(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("git did not finish");
        }
        return (process.ExitCode, output, error);
    }

    public static T Done<T>(Task<T> task) => task.GetAwaiter().GetResult();
}

public sealed partial class PngApngQaAcceptanceTests
{
    // ===== A20 (the C# half: the target, its selector and its oracle) ==============================================

    private static FuzzVerdict Judge(FuzzTarget target, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, FuzzOracle.TheoryDeadline);
    }

    private static byte[] FourFrames() => FiveFrameApng(-1, false, false);

    [Fact]
    public void a20_the_target_decodes_frames_with_max_frames_16_lowered_from_64_by_the_spec_timing_rule()
    {
        // Spec §4 lowers MaxFrames when the worst seed's instrumented run passes 2 s; at 64 frames it took 3,777-4,251 ms (amendment A19).
        Assert.Equal(16, PngDecodeTarget.Limits().MaxFrames);
    }

    [Fact]
    public void a20_the_selector_byte_chooses_every_frame_or_one_frame_and_keeps_its_old_meaning()
    {
        byte[] file = FourFrames();
        int count = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).FrameCount ?? 1;
        Assert.True(count > 1);
        for (int selector = 0; selector < 256; selector++)
        {
            PngFrameChoice? seen = null;
            PngDecodeTarget.Run(
                new byte[] { (byte)selector }
                    .Concat(file)
                    .ToArray(),
                new FuzzContext(CancellationToken.None),
                () => new PngCodec(),
                choice => seen = choice
            );
            Assert.NotNull(seen);
            Assert.Equal(selector % 3, seen.Value.Mode);
            Assert.Equal((selector / 3) % 2 == 1, seen.Value.Repair);
            Assert.Equal(selector / 6 % 2 == 0 ? null : (selector / 12) % count, seen.Value.Frame);
        }
    }

    [Fact]
    public void a20_every_png_apng_conformance_input_is_a_clean_seed_for_every_selector_kind()
    {
        string seeds = VerificationAssets.Path(Path.Combine("fuzz", "png-decode", "seeds"));
        string[] stems = [.. Directory.EnumerateFiles(seeds).Select(Path.GetFileName)!];
        string[] apng = [.. PngQa.Rows("png-apng").Select(r => r.Id)];
        // §4: the seeds gain the png-apng cases.
        string[] missing =
        [
            .. apng.Where(id =>
                !stems.Any(s =>
                    s.StartsWith(id, StringComparison.Ordinal)
                    || id.StartsWith(Path.GetFileNameWithoutExtension(s), StringComparison.Ordinal)
                )
            ),
        ];
        Assert.True(stems.Length >= 40, $"{stems.Length} seeds");
        Assert.True(missing.Length < apng.Length, "no png-apng case is a seed");
        foreach (string name in stems)
        {
            byte[] file = File.ReadAllBytes(Path.Combine(seeds, name));
            foreach (byte selector in new byte[] { 0, 6, 12, 18, 7, 13, 30 })
            {
                FuzzVerdict verdict = Judge(PngDecodeTarget.Target, [selector, .. file]);
                Assert.True(verdict.Kind == FuzzKind.Pass, $"{name} selector {selector}: {verdict.Kind} {verdict.Message}");
            }
        }
    }

    [Fact]
    public void a20_the_worst_case_seed_holds_a_2048_canvas_of_16_bit_rgba_and_decodes_every_frame_under_2_seconds()
    {
        string path = VerificationAssets.Path(Path.Combine("fuzz", "png-decode", "seeds", "fuzz-worst.png"));
        byte[] file = File.ReadAllBytes(path);
        Assert.True(file.Length <= 1_048_576);
        var (width, height, depth, type, _) = PngQa.ReadIhdr(file);
        Assert.Equal((2048, 2048, 16, 6), (width, height, depth, type));
        int frames = PngQa.Walk(file).Count(c => c.Type == "fcTL");
        Assert.Equal(Codec.Identify(ByteSource.FromMemory(file), PngDecodeTarget.Limits(), Ct).FrameCount, frames);
        Assert.Equal(PngDecodeTarget.Limits().MaxFrames, frames);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        FuzzVerdict verdict = Judge(PngDecodeTarget.Target, [0, .. file]);
        sw.Stop();

        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.SkipWhen(
            typeof(PngCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The two-second bound holds for a Release build; this is a Debug build."
        );
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"{sw.Elapsed.TotalSeconds:F2} s");
    }

    private sealed class LyingCodec(Func<ImageInfo, ImageInfo> lie) : IImageCodec
    {
        private readonly PngCodec _inner = new();

        public ImageFormatInfo Format => _inner.Format;
        public CodecCapabilities Capabilities => _inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;
        public MetadataSupport MetadataSupport => _inner.MetadataSupport;
        public int SniffLength => _inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => lie(_inner.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => lie(((IImageCodec)_inner).DecodeFrames(source, request, sink, cancellationToken));

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => _inner.Encode(frames, output, options, cancellationToken);
    }

    [Fact]
    public void a20_the_oracle_fails_a_decode_that_disagrees_with_identify()
    {
        byte[] file = FourFrames();
        Func<ImageInfo, ImageInfo>[] lies =
        [
            info => info with { FrameCount = (info.FrameCount ?? 1) + 1 },
            info =>
                info with
                {
                    Animation = new AnimationInfo
                    {
                        LoopCount = (info.Animation?.LoopCount ?? 0) + 1,
                        FrameDelays = info.Animation?.FrameDelays ?? [],
                    },
                },
            info => info with { Animation = null },
            info => info with { PixelFormat = info.PixelFormat == PixelFormat.Rgba16 ? PixelFormat.Rgba8 : PixelFormat.Rgba16 },
        ];
        Assert.Equal(FuzzKind.Pass, Judge(PngDecodeTarget.TargetFor(() => new LyingCodec(info => info)), [0, .. file]).Kind);
        foreach (byte selector in new byte[] { 0, 6 })
        foreach (var lie in lies)
        {
            FuzzVerdict verdict = Judge(PngDecodeTarget.TargetFor(() => new LyingCodec(lie)), [selector, .. file]);
            Assert.True(verdict.Kind != FuzzKind.Pass, $"selector {selector}: a disagreeing decode passed");
        }
    }

    // ===== A25 (the JIT half of the NativeAOT checks) =============================================================

    [Fact]
    public void a25_the_png_checks_exist_and_pass_under_the_jit_at_the_widths_this_host_has()
    {
        string[] names =
        [
            "Gray8 round-trips",
            "Gray16 round-trips",
            "GrayAlpha8 round-trips",
            "GrayAlpha16 round-trips",
            "Rgb8 round-trips",
            "Rgb16 round-trips",
            "APNG frames decode composited",
            "automatic encode writes a palette",
        ];
        foreach (string name in names)
            Assert.True(CheckRegistry.All.Any(c => c.Module == "Imaging/Codecs/Png" && c.Name == name), $"no check '{name}'");

        Platform platform = Platform.Current();
        string[] arguments = ["--module", "Imaging/Codecs/Png", "--expect", platform.Vector256 ? "v128,v256" : "v128"];
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exit = CheckHost.Run(arguments, [.. CheckRegistry.All], platform, output, error, () => DateTimeOffset.UtcNow);

        Assert.True(exit == 0, output + error.ToString());
        foreach (string name in names)
            Assert.Contains($"Imaging/Codecs/Png {name}", output.ToString(), StringComparison.Ordinal);
    }

    // ===== A26 ====================================================================================================

    [Fact]
    public void a26_the_change_adds_no_project()
    {
        string root = QaRepo.Root();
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
        Assert.Equal(recorded, onDisk);
    }

    [Fact]
    public void a26_the_core_assembly_has_no_native_import()
    {
        var found = new List<string>();
        foreach (Type type in typeof(ImagingException).Assembly.GetTypes())
        foreach (
            var method in type.GetMethods(
                System.Reflection.BindingFlags.DeclaredOnly
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Static
                    | System.Reflection.BindingFlags.Instance
            )
        )
        {
            if ((method.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) != 0)
                found.Add($"{type.FullName}.{method.Name}");
        }
        Assert.True(found.Count == 0, "native imports: " + string.Join(", ", found));
    }

    [Fact]
    public void a26_the_core_keeps_its_strict_analysis_and_adds_no_suppression()
    {
        string root = QaRepo.Root();
        string project = File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj"));
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", project, StringComparison.Ordinal);
        Assert.Contains("<AnalysisLevel>latest-recommended</AnalysisLevel>", project, StringComparison.Ordinal);
        Assert.DoesNotContain("<NoWarn>", project, StringComparison.Ordinal);
        Assert.DoesNotContain("WarningsNotAsErrors", project, StringComparison.Ordinal);

        // Only the files this epic's own commits changed in these folders (its range, QaRepo.Base..QaRepo.End): a later
        // epic's justified suppression is its own review's.
        string[] own = QaRepo.OwnPaths(QaRepo.Base, QaRepo.End, "src/Darkraise/Imaging", "src/Darkraise/Games/DontStarve");
        Assert.True(own.Length > 0, $"the range {QaRepo.Base}..{QaRepo.End} changed no file under the scanned folders");
        string[] added =
        [
            .. (own.Length == 0 ? "" : QaRepo.Git(["diff", "-U0", QaRepo.Base, QaRepo.End, "--", .. own]))
                .Split('\n')
                .Where(l => l.StartsWith('+') && !l.StartsWith("+++", StringComparison.Ordinal)),
        ];
        string[] suppressions =
        [
            .. added.Where(l =>
                l.Contains("#pragma warning disable", StringComparison.Ordinal)
                || l.Contains("SuppressMessage", StringComparison.Ordinal)
                || l.Contains("NoWarn", StringComparison.Ordinal)
                || (
                    l.Contains("dotnet_diagnostic", StringComparison.Ordinal)
                    // Raising a diagnostic to an error (a27's per-folder CS1591 rule) is the opposite of a suppression.
                    && !l.TrimEnd().EndsWith("= error", StringComparison.Ordinal)
                )
            ),
        ];
        Assert.True(suppressions.Length == 0, "suppressions added: " + string.Join(" | ", suppressions));
    }

    // ===== A27 ====================================================================================================

    // Public declarations (types, and members of public top-level types) on the lines a range's own commits added, per
    // file, read at the range's end. The epic's range is QaRepo.Base..QaRepo.End: diffing the base against the current
    // tree would judge every later epic's declarations as this one's.
    private static IEnumerable<(string File, int Line, string Text, string[] Lines)> AddedPublicDeclarations(
        string start,
        string end,
        params string[] roots
    )
    {
        string[] own = QaRepo.OwnPaths(start, end, roots);
        if (own.Length == 0)
            yield break;
        string[] files =
        [
            .. QaRepo
                .Git(["diff", "--name-only", "--diff-filter=AM", start, end, "--", .. own])
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.EndsWith(".cs", StringComparison.Ordinal)),
        ];
        foreach (string file in files)
        {
            string[] lines = QaRepo.Git("show", $"{end}:{file}").Split('\n');
            string? topLevel = lines.FirstOrDefault(l =>
                l.Length > 0
                && !char.IsWhiteSpace(l[0])
                && System.Text.RegularExpressions.Regex.IsMatch(l, @"\b(class|struct|interface|enum|record|delegate)\b")
            );
            if (topLevel is null || !topLevel.StartsWith("public ", StringComparison.Ordinal))
                continue;
            var added = new HashSet<int>();
            foreach (
                string hunk in QaRepo
                    .Git("diff", "-U0", start, end, "--", file)
                    .Split('\n')
                    .Where(l => l.StartsWith("@@", StringComparison.Ordinal))
            )
            {
                var m = System.Text.RegularExpressions.Regex.Match(hunk, @"\+(\d+)(?:,(\d+))?");
                int first = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int count = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
                for (int n = first; n < first + count; n++)
                    added.Add(n);
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimStart();
                int indent = lines[i].Length - line.Length;
                if (
                    added.Contains(i + 1)
                    && indent <= 4
                    && line.StartsWith("public ", StringComparison.Ordinal)
                    && !line.Contains(" override ", StringComparison.Ordinal)
                )
                    yield return (file, i + 1, line, lines);
            }
        }
    }

    // The files no .editorconfig at the commit, from the file's folder up to src/, raises CS1591 to an error for.
    private static List<string> FilesWithoutCs1591Error(string commit, IEnumerable<string> files)
    {
        var open = new List<string>();
        foreach (string file in files.Distinct(StringComparer.Ordinal))
        {
            bool error = false;
            for (string dir = file[..file.LastIndexOf('/')]; ; dir = dir[..dir.LastIndexOf('/')])
            {
                string? config = QaRepo.Show(commit, dir + "/.editorconfig");
                if (
                    config is not null
                    && config.Split('\n').Any(l => l.Replace(" ", "").Trim() == "dotnet_diagnostic.CS1591.severity=error")
                )
                {
                    error = true;
                    break;
                }
                if (dir == "src" || !dir.Contains('/'))
                    break;
            }
            if (!error)
                open.Add(file);
        }
        return open;
    }

    [Fact]
    public void a27_every_folder_with_an_added_public_declaration_makes_cs1591_an_error()
    {
        var declarations = AddedPublicDeclarations(QaRepo.Base, QaRepo.End, "src/Darkraise").ToList();
        Assert.NotEmpty(declarations);
        var open = FilesWithoutCs1591Error(QaRepo.End, declarations.Select(d => d.File));
        Assert.True(open.Count == 0, "no CS1591 error covers: " + string.Join(", ", open));
    }

    // A range that adds an undocumented public declaration in a folder with no CS1591 rule: 2969d87e9 "feat(git): report
    // scheduler waits and flow holds" added GitSchedulerSnapshot.cs (git log --diff-filter=A -- <that file>).
    private const string UndocumentedStart = "d4ea2901f80c9037bd23e6ce590502b3617f78a2";
    private const string UndocumentedEnd = "2969d87e967240776420f97dafc8ecb4755f43c7";

    [Fact]
    public void a27_the_range_check_names_an_undocumented_declaration_of_its_range()
    {
        const string Snapshot = "src/Darkraise/Git/Execution/GitSchedulerSnapshot.cs";
        var declarations = AddedPublicDeclarations(UndocumentedStart, UndocumentedEnd, "src/Darkraise").ToList();
        Assert.Contains(declarations, d => d.File == Snapshot);
        Assert.Contains(Snapshot, FilesWithoutCs1591Error(UndocumentedEnd, declarations.Select(d => d.File)));
    }

    [Fact]
    public void a27_every_added_public_declaration_has_a_doc_comment()
    {
        var declarations = AddedPublicDeclarations(QaRepo.Base, QaRepo.End, "src/Darkraise").ToList();
        Assert.NotEmpty(declarations);
        var missing = new List<string>();
        foreach (var (file, number, text, lines) in declarations)
        {
            int at = number - 2;
            while (at >= 0 && lines[at].TrimStart().StartsWith('['))
                at--;
            if (at < 0 || !lines[at].TrimStart().StartsWith("///", StringComparison.Ordinal))
                missing.Add($"{file}:{number}: {text}");
        }
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Fact]
    public void a27_the_png_readme_sample_equals_a_test_body()
    {
        string root = QaRepo.Root();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, l => l.Trim() == "## PNG");
        Assert.True(section >= 0);
        int next = Array.FindIndex(readme, section + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        string[] block = [.. readme[section..(next < 0 ? readme.Length : next)]];
        int open = Array.FindIndex(block, l => l.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        Assert.True(open >= 0, "the ## PNG section has no csharp sample");
        int close = Array.FindIndex(block, open + 1, l => l.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. block[(open + 1)..close].Select(l => l.Trim())];
        Assert.True(sample.Length >= 5);

        bool found = false;
        foreach (
            string file in Directory.EnumerateFiles(
                Path.Combine(root, "tests", "Darkraise.Tests"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            string[] source = File.ReadAllLines(file);
            for (int start = 0; start < source.Length && !found; start++)
            {
                if (
                    !source[start].Trim().StartsWith("// README:", StringComparison.Ordinal)
                    || source[start].Trim() == "// README:end"
                )
                    continue;
                int end = Array.FindIndex(source, start + 1, l => l.Trim() == "// README:end");
                if (end > 0 && source[(start + 1)..end].Select(l => l.Trim()).SequenceEqual(sample))
                    found = true;
            }
            if (found)
                break;
        }
        Assert.True(found, "no test body between // README: and // README:end equals the ## PNG sample");
    }

    // ===== A28 ====================================================================================================

    [Fact]
    public void a28_the_blend_file_names_apngdis_2_9_and_the_owner_attestation_and_the_notices_list_it()
    {
        string root = QaRepo.Root();
        string[] head =
        [
            .. File.ReadLines(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "Png", "ApngCompositor.cs")).Take(5),
        ];
        Assert.Contains("apngdis", head[0], StringComparison.Ordinal);
        Assert.Contains("2.9", head[0], StringComparison.Ordinal);
        Assert.Contains("2.9", head[1], StringComparison.Ordinal);
        Assert.Contains("zlib", head[2], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Owner attestation", head[3], StringComparison.Ordinal);
        Assert.Contains("NuGet distribution", head[4], StringComparison.Ordinal);

        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("apngdis", notices, StringComparison.Ordinal);
        Assert.Contains("ApngCompositor.cs", notices, StringComparison.Ordinal);
        Assert.Contains("apngdis-2.9-src.zip", notices, StringComparison.Ordinal);
    }

    // ===== A31 ====================================================================================================

    private static void AssertNoFrameSizedRequest(string what, int bytesPerPixel, Func<IEnumerable<byte[]>> call)
    {
        List<byte[]> pngs = [];
        long largest = PngQa.LargestRequest(() => pngs = [.. call()], out Exception? thrown);
        Assert.True(thrown is null, $"{what}: {thrown}");
        Assert.NotEmpty(pngs);
        foreach (byte[] png in pngs)
        {
            var (width, height, _, _, _) = PngQa.ReadIhdr(png);
            Assert.True(height > 1, $"{what}: a one-row image");
            long frameBytes = (long)width * height * bytesPerPixel;
            Assert.True(largest < frameBytes, $"{what}: a buffer of {largest} bytes was requested for a {frameBytes}-byte frame");
        }
    }

    [Fact(Skip = "Deferred: docs/dforge/registers/2026-12-02-png-apng.md row 5 (A31, the fixed 1 MiB IDAT staging buffer)")]
    public void a31_the_png_writers_request_no_frame_sized_buffer_on_the_encoding_thread()
    {
        AssertNoFrameSizedRequest(
            "TestPng.Encode Bgra8",
            4,
            () => [TestPng.Encode(QaOutputs.Bgra8(13, 7), new SizeI(13, 7), TileFormat.Bgra8)]
        );
        AssertNoFrameSizedRequest(
            "TestPng.Encode Bgra16",
            8,
            () => [TestPng.Encode(QaOutputs.Bgra16(9, 5), new SizeI(9, 5), TileFormat.Bgra16)]
        );

        var (store, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            AssertNoFrameSizedRequest(
                "ClipboardCodec",
                4,
                () =>
                    [
                        QaRepo
                            .Done(
                                new ClipboardCodec(store, TestEngines.Text).EncodeAsync(
                                    revision,
                                    ClipboardScope.MergedInSelection,
                                    null,
                                    Ct
                                )
                            )
                            .Png.ToArray(),
                    ]
            );
            AssertNoFrameSizedRequest(
                "DfpPreview",
                4,
                () =>
                {
                    using var compositor = new Compositor(new LayerTreeCompositeProvider(TestEngines.Text), store);
                    return [DfpPreview.RenderPng(revision, 256, new CompositeSampler(compositor, TestEngines.Text), Ct)];
                }
            );
        }
        finally
        {
            revision.Release();
        }

        var kit = new ScmlExportKit();
        Animation variant = ScmlExportKit.Variant(
            "idle",
            AnimFacing.Down,
            30,
            ScmlExportKit.Frame(
                ScmlExportKit.El("arm", "front", 0),
                ScmlExportKit.El("slab", "mid", 5),
                ScmlExportKit.El("wing", "mid", 0)
            )
        );
        AssertNoFrameSizedRequest(
            "ScmlExport",
            4,
            () =>
            {
                var sink = new MemoryExportSink();
                ScmlExport.Write(kit.Plan([variant]), sink, Ct);
                return sink
                    .Files.Where(f => f.Key.EndsWith(".png", StringComparison.Ordinal) && PngQa.ReadIhdr(f.Value).Height > 1)
                    .Select(f => f.Value);
            }
        );
        AssertNoFrameSizedRequest(
            "SpineExport",
            4,
            () =>
            {
                var sink = new MemoryExportSink();
                SpineExport.Write(kit.Scene(), [variant], "out.json", sink, Ct);
                return sink
                    .Files.Where(f => f.Key.EndsWith(".png", StringComparison.Ordinal) && PngQa.ReadIhdr(f.Value).Height > 1)
                    .Select(f => f.Value);
            }
        );
    }

    [Fact]
    public void a31_test_png_encode_of_a_frame_over_the_idat_chunk_size_requests_no_frame_sized_buffer()
    {
        AssertNoFrameSizedRequest(
            "TestPng.Encode Bgra8 1024x1024",
            4,
            () => [TestPng.Encode(QaOutputs.Bgra8(1024, 1024), new SizeI(1024, 1024), TileFormat.Bgra8)]
        );
        AssertNoFrameSizedRequest(
            "TestPng.Encode Bgra16 800x800",
            8,
            () => [TestPng.Encode(QaOutputs.Bgra16(800, 800), new SizeI(800, 800), TileFormat.Bgra16)]
        );
    }

    [Theory]
    [InlineData(
        13,
        7,
        Skip = "Deferred: docs/dforge/registers/2026-12-02-png-apng.md row 5 (A31, the fixed 1 MiB IDAT staging buffer)"
    )]
    [InlineData(
        64,
        64,
        Skip = "Deferred: docs/dforge/registers/2026-12-02-png-apng.md row 5 (A31, the fixed 1 MiB IDAT staging buffer)"
    )]
    [InlineData(
        300,
        200,
        Skip = "Deferred: docs/dforge/registers/2026-12-02-png-apng.md row 5 (A31, the fixed 1 MiB IDAT staging buffer)"
    )]
    [InlineData(1500, 1000)]
    public void a31_a_one_frame_registry_encode_requests_no_frame_sized_buffer(int width, int height)
    {
        foreach (
            PixelFormat format in new[]
            {
                PixelFormat.Rgba8,
                PixelFormat.Rgba16,
                PixelFormat.Bgra8,
                PixelFormat.Gray8,
                PixelFormat.Rgb16,
            }
        )
        {
            using PixelBuffer image = PixelBuffer.Allocate(width, height, format);
            var random = new Random(width * height);
            for (int y = 0; y < height; y++)
                random.NextBytes(image.GetRow(0, y));
            long frameBytes = (long)width * height * format.BytesPerPixel(0);
            foreach (bool list in new[] { true, false })
            {
                using var stream = new MemoryStream();
                long largest = PngQa.LargestRequest(
                    () =>
                    {
                        EncodeFrame[] one = [new EncodeFrame(image)];
                        Registry.Encode("png", list ? one : Iterate(one), stream, new PngEncoderOptions(), Ct);
                    },
                    out Exception? thrown
                );
                Assert.Null(thrown);
                if (list)
                    Assert.True(
                        largest < frameBytes,
                        $"{format} {width}x{height}: a buffer of {largest} bytes for a {frameBytes}-byte frame"
                    );
            }
        }
    }

    private sealed class CountOneCodec(PngCodec inner) : IImageCodec
    {
        public long Largest { get; private set; }
        public int EncodeCalls { get; private set; }
        public bool CountWasOne { get; private set; }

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

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => ((IImageCodec)inner).DecodeFrames(source, request, sink, cancellationToken);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            EncodeCalls++;
            CountWasOne = frames is IReadOnlyCollection<EncodeFrame> { Count: 1 };
            Largest = PngQa.LargestRequest(() => inner.Encode(frames, output, options, cancellationToken), out Exception? thrown);
            if (thrown is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
        }
    }

    [Theory]
    [InlineData(
        64,
        Skip = "Deferred: docs/dforge/registers/2026-12-02-png-apng.md row 5 (A31, the fixed 1 MiB IDAT staging buffer)"
    )]
    [InlineData(700)]
    public async Task a31_export_service_hands_a_counted_single_frame_and_requests_no_frame_sized_buffer(int px)
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: px);
        try
        {
            foreach (PixelDepthOption depth in new[] { PixelDepthOption.Bpc8, PixelDepthOption.Bpc16 })
            {
                var wrapper = new CountOneCodec(new PngCodec());
                CodecRegistry registry = new CodecRegistryBuilder().Add(wrapper).Build();
                var service = new ExportService(registry, new ColorEngine(), text: null);
                string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-{Guid.NewGuid():N}.png");
                try
                {
                    var settings = new ExportSettings(
                        "png",
                        new PngOptions(depth, Alpha: true),
                        null,
                        MetadataPolicy.StripAll,
                        ExportColorMode.KeepWorkingProfile
                    );
                    await service.ExportAsync(revision, path, settings, null, Ct);
                    var (width, height, _, _, _) = PngQa.ReadIhdr(await File.ReadAllBytesAsync(path, Ct));
                    int bytesPerPixel = depth == PixelDepthOption.Bpc16 ? 8 : 4;

                    Assert.Equal(1, wrapper.EncodeCalls);
                    Assert.True(wrapper.CountWasOne, "the sequence the codec received did not report a count of 1");
                    Assert.True(
                        wrapper.Largest < (long)width * height * bytesPerPixel,
                        $"{depth}: a buffer of {wrapper.Largest} bytes was requested for a {(long)width * height * bytesPerPixel}-byte frame"
                    );
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }
        finally
        {
            revision.Release();
        }
    }

    private static readonly (string Name, string File, string Normalised)[] RecordedFromBase =
    [
        (
            "clipboard",
            "347a95dd5b1acc0c693bde0092783fb435e4a48e14f9fe944c2d752bd85a67ad",
            "1650e7ef9d778d3ff2f3871b810bb8da393a5e436bf220aa7ab2d7b88a5052fa"
        ),
        (
            "dfp-preview",
            "347a95dd5b1acc0c693bde0092783fb435e4a48e14f9fe944c2d752bd85a67ad",
            "1650e7ef9d778d3ff2f3871b810bb8da393a5e436bf220aa7ab2d7b88a5052fa"
        ),
        (
            "export.Bpc16",
            "6c0f282f36bcf7634b38f59147dfd2ece231618a41019fdacfdc371fbb29680d",
            "edcef10ad0e96745d154e24211d0b23ac3716a8a9e6f4127d0774c23f9ef51d0"
        ),
        (
            "export.Bpc8",
            "347a95dd5b1acc0c693bde0092783fb435e4a48e14f9fe944c2d752bd85a67ad",
            "1650e7ef9d778d3ff2f3871b810bb8da393a5e436bf220aa7ab2d7b88a5052fa"
        ),
        (
            "scml/arm/arm-0.png",
            "f922f4713a33f53261dc610231d2cd7b2e28e9297d10866447e188d029c293f3",
            "94cbad56ffc3c0275af5450f8669aa17bf4c354ef656fb335016e4d18fd5f238"
        ),
        (
            "scml/arm/arm-1.png",
            "13c8a006e327e55c29c565aaed5db4d1fab44d09c0dea363d119cb6b89ff7a71",
            "2d0fc761cab249aa70d9da38db15f88aab673c4a87a548b1d75f58f66fa4ad7c"
        ),
        (
            "scml/flat/flat-0.png",
            "c2153f77e11087fcb078ae38527fa83bef29791e3700e30cc87fec4405a66d0f",
            "01f26e08172b0065d19aec0ea7d1c7661ecee081b92e11473a0291548b6a2f02"
        ),
        (
            "scml/ghost/ghost-0.png",
            "20a2301ad366131f6cb9ef8860d9578643282640123234a6eefd08a7dbb13c54",
            "9bca8e8bf97c6c1930e39a7c73a4c02b6b0b4bbd8731fd68f9bc946882ac61d9"
        ),
        (
            "scml/head/head-0.png",
            "9f43c93090956eb20e52279bb927f5512e7edf5e5439e71f5308d3e39507ff95",
            "ea4f3cac703b2b414da66a68dd5bb2004f8dd5f89bd579a9dfb622f4d684b432"
        ),
        (
            "scml/slab/slab-0.png",
            "4afa23a5ab0521e80d85030c8e790e0ebc5d819a342efe70fc1bdb0a1ee4c311",
            "c55a4bbb6d829748d23cad95e4d3f08fa29ddf85fb7835c91f48ad7cdb4e1b86"
        ),
        (
            "scml/slab/slab-1.png",
            "4afa23a5ab0521e80d85030c8e790e0ebc5d819a342efe70fc1bdb0a1ee4c311",
            "c55a4bbb6d829748d23cad95e4d3f08fa29ddf85fb7835c91f48ad7cdb4e1b86"
        ),
        (
            "scml/slab/slab-2.png",
            "4afa23a5ab0521e80d85030c8e790e0ebc5d819a342efe70fc1bdb0a1ee4c311",
            "c55a4bbb6d829748d23cad95e4d3f08fa29ddf85fb7835c91f48ad7cdb4e1b86"
        ),
        (
            "scml/slab/slab-3.png",
            "c2153f77e11087fcb078ae38527fa83bef29791e3700e30cc87fec4405a66d0f",
            "01f26e08172b0065d19aec0ea7d1c7661ecee081b92e11473a0291548b6a2f02"
        ),
        (
            "scml/slab/slab-4.png",
            "c2153f77e11087fcb078ae38527fa83bef29791e3700e30cc87fec4405a66d0f",
            "01f26e08172b0065d19aec0ea7d1c7661ecee081b92e11473a0291548b6a2f02"
        ),
        (
            "scml/slab/slab-5.png",
            "65b77ce268c06adb58e9c3d0256306ee3c4c12666b8c8f26bd3a034fdaec4c12",
            "5b510c090fe308b3558762e136a28f28f184fc844be5726a11fd4967366f2d12"
        ),
        (
            "scml/wing/wing-0.png",
            "1fca376374dc2ed6809da881f6ad52345533c446d27f85c0d835368b524ffac3",
            "73ea2ff452f7b103e2e461260dc60ce4b9df4cfe0c9242df7a5e425a34766ed7"
        ),
        (
            "spine/images/arm/arm-0.png",
            "f922f4713a33f53261dc610231d2cd7b2e28e9297d10866447e188d029c293f3",
            "94cbad56ffc3c0275af5450f8669aa17bf4c354ef656fb335016e4d18fd5f238"
        ),
        (
            "spine/images/ghost/ghost-0.png",
            "20a2301ad366131f6cb9ef8860d9578643282640123234a6eefd08a7dbb13c54",
            "9bca8e8bf97c6c1930e39a7c73a4c02b6b0b4bbd8731fd68f9bc946882ac61d9"
        ),
        (
            "spine/images/slab/slab-5.png",
            "65b77ce268c06adb58e9c3d0256306ee3c4c12666b8c8f26bd3a034fdaec4c12",
            "5b510c090fe308b3558762e136a28f28f184fc844be5726a11fd4967366f2d12"
        ),
        (
            "spine/images/wing/wing-0.png",
            "1fca376374dc2ed6809da881f6ad52345533c446d27f85c0d835368b524ffac3",
            "73ea2ff452f7b103e2e461260dc60ce4b9df4cfe0c9242df7a5e425a34766ed7"
        ),
        (
            "testpng.bgra16",
            "f123d5f2a412c72190ea302c63fc576e8b20d4d88c9532c8368b43654001615b",
            "6a8efe128f2d5a641981abb8a93f6d94d50d29b45ca53e97b2b146ef344151b1"
        ),
        (
            "testpng.bgra8",
            "e96026cee3e858aeb577a578bcab63cf7df7fbfa52d0c92b5314c8b4cbf52e55",
            "839005661e1c509bcc6cde194decac0e30ae7c7bc2a399f4bd3348df4da8104f"
        ),
    ];

    [Fact]
    public async Task a31_the_writers_produce_the_bytes_master_produced()
    {
        var outputs = await QaOutputs.ProduceAsync(Ct);

        Assert.Equal(RecordedFromBase.Select(r => r.Name), outputs.Keys);
        foreach (var (name, file, normalised) in RecordedFromBase)
        {
            byte[] png = outputs[name];
            bool same = QaOutputs.FileHash(png) == file || QaOutputs.Normalised(png) == normalised;
            Assert.True(same, $"{name} differs from the bytes recorded from master");
        }
    }
}

internal static class QaOutputs
{
    public static byte[] Bgra8(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int o = ((y * w) + x) * 4;
            px[o] = (byte)(x * 19);
            px[o + 1] = (byte)(y * 31);
            px[o + 2] = (byte)((x * y) & 255);
            px[o + 3] = (byte)(255 - ((x + y) * 7 % 200));
        }
        return px;
    }

    public static byte[] Bgra16(int w, int h)
    {
        var px = new byte[w * h * 8];
        for (int i = 0; i < w * h; i++)
        {
            int x = i % w,
                y = i / w;
            BinaryPrimitives.WriteUInt16LittleEndian(px.AsSpan(i * 8), (ushort)((x * 4001) + 3));
            BinaryPrimitives.WriteUInt16LittleEndian(px.AsSpan((i * 8) + 2), (ushort)((y * 6007) + 5));
            BinaryPrimitives.WriteUInt16LittleEndian(px.AsSpan((i * 8) + 4), (ushort)((x * y * 977) + 11));
            BinaryPrimitives.WriteUInt16LittleEndian(px.AsSpan((i * 8) + 6), (ushort)(65535 - (((x + y) * 1013) % 40000)));
        }
        return px;
    }

    public static async Task<SortedDictionary<string, byte[]>> ProduceAsync(CancellationToken ct)
    {
        var outputs = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["testpng.bgra8"] = TestPng.Encode(Bgra8(13, 7), new SizeI(13, 7), TileFormat.Bgra8),
            ["testpng.bgra16"] = TestPng.Encode(Bgra16(9, 5), new SizeI(9, 5), TileFormat.Bgra16),
        };

        var (store, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), text: null);
        foreach (PixelDepthOption depth in new[] { PixelDepthOption.Bpc8, PixelDepthOption.Bpc16 })
        {
            string path = Path.Combine(Path.GetTempPath(), $"qa-out-{Guid.NewGuid():N}.png");
            var settings = new ExportSettings(
                "png",
                new PngOptions(depth, Alpha: true),
                null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await service.ExportAsync(revision, path, settings, null, ct);
            outputs[$"export.{depth}"] = await File.ReadAllBytesAsync(path, ct);
            File.Delete(path);
        }

        var payload = await new ClipboardCodec(store, TestEngines.Text).EncodeAsync(
            revision,
            ClipboardScope.MergedInSelection,
            null,
            ct
        );
        outputs["clipboard"] = payload.Png.ToArray();

        using (var compositor = new Compositor(new LayerTreeCompositeProvider(TestEngines.Text), store))
        {
            var sampler = new CompositeSampler(compositor, TestEngines.Text);
            outputs["dfp-preview"] = DfpPreview.RenderPng(revision, 256, sampler, ct);
        }
        revision.Release();

        var kit = new ScmlExportKit();
        Animation variant = ScmlExportKit.Variant(
            "idle",
            AnimFacing.Down,
            30,
            ScmlExportKit.Frame(
                ScmlExportKit.El("arm", "front", 0, 2.5f, -1.5f, 0.9f, 0.2f, -0.35f, 1.1f),
                ScmlExportKit.El("ghost", "back", 0),
                ScmlExportKit.El("wing", "mid", 0),
                ScmlExportKit.El("slab", "mid", 5)
            )
        );
        var scml = new MemoryExportSink();
        ScmlExport.Write(kit.Plan([variant]), scml, ct);
        foreach (var file in scml.Files.Where(f => f.Key.EndsWith(".png", StringComparison.Ordinal)))
            outputs["scml/" + file.Key] = file.Value;

        var spine = new MemoryExportSink();
        SpineExport.Write(kit.Scene(), [variant], "out.json", spine, ct);
        foreach (var file in spine.Files.Where(f => f.Key.EndsWith(".png", StringComparison.Ordinal)))
            outputs["spine/" + file.Key] = file.Value;
        return outputs;
    }

    public static string Normalised(byte[] png)
    {
        using var canonical = new MemoryStream();
        canonical.Write(png, 0, 8);
        int pos = 8;
        using var run = new MemoryStream();
        void Flush()
        {
            if (run.Length == 0)
                return;
            canonical.Write("IDAT"u8);
            using var inflated = new MemoryStream();
            run.Position = 0;
            using (var z = new ZLibStream(run, CompressionMode.Decompress, leaveOpen: true))
                z.CopyTo(inflated);
            canonical.Write(inflated.ToArray());
            run.SetLength(0);
        }
        while (pos + 12 <= png.Length)
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            string type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IDAT")
                run.Write(png, pos + 8, length);
            else
            {
                Flush();
                canonical.Write(png, pos, 12 + length);
            }
            pos += 12 + length;
        }
        Flush();
        return Convert.ToHexStringLower(SHA256.HashData(canonical.ToArray()));
    }

    public static string FileHash(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png));
}
