using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;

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
