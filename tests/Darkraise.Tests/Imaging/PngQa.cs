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

// Shared PNG and APNG test helpers: chunk streams built byte by byte, with their own CRC and zlib code, so no test
// shares a writer with the codec under test.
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
