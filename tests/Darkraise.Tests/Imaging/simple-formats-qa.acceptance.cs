using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.AotTests;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests;

// Acceptance QA tests for docs/dforge/specs/2026-12-07-simple-formats-design.md, written from its Acceptance statements
// (A<n> -> a<n>_...). Files are built here byte by byte and expected pixels are literals computed by hand; nothing
// shares a reader or writer with the codecs under test. Internal seams used: AllocationHook (A13), the fuzz targets'
// RunHook (A25).

internal sealed class SqBw
{
    private readonly List<byte> _b = [];

    public SqBw U8(int v)
    {
        _b.Add((byte)v);
        return this;
    }

    public SqBw U16(int v) => U8(v).U8(v >> 8);

    public SqBw U32(long v) => U16((int)(v & 0xFFFF)).U16((int)((v >> 16) & 0xFFFF));

    public SqBw B32(long v) => U8((int)(v >> 24)).U8((int)(v >> 16)).U8((int)(v >> 8)).U8((int)v);

    public SqBw Bytes(params byte[] v)
    {
        _b.AddRange(v);
        return this;
    }

    public SqBw Raw(params int[] v)
    {
        foreach (int x in v)
            _b.Add((byte)x);
        return this;
    }

    public SqBw Ascii(string s) => Bytes(Encoding.Latin1.GetBytes(s));

    public SqBw Zeros(int n) => Bytes(new byte[n]);

    public int Length => _b.Count;

    public byte[] ToArray() => [.. _b];
}

internal sealed class SqSink : IPixelSink
{
    public ImageHeader? Header { get; private set; }
    public byte[] Data { get; private set; } = [];
    public int WriteCalls { get; private set; }
    public Action<int>? OnWrite { get; init; }
    public Action? OnBegin { get; init; }
    public int Width => Header!.Extent.Width;
    public int Height => Header!.Extent.Height;

    public void Begin(ImageHeader header)
    {
        Header = header;
        Data = new byte[Width * Height * header.Format.BytesPerPixel(0)];
        OnBegin?.Invoke();
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        int row = Width * Header!.Format.BytesPerPixel(0);
        for (int r = 0; r < rowCount; r++)
            rows.Slice(r * stride, row).CopyTo(Data.AsSpan((y + r) * row, row));
        WriteCalls++;
        OnWrite?.Invoke(WriteCalls);
    }

    // 0xAARRGGBB per pixel for the formats the simple codecs deliver with 8-bit samples.
    public uint[] Argb()
    {
        var f = Header!.Format;
        int n = Width * Height;
        var o = new uint[n];
        for (int i = 0; i < n; i++)
        {
            if (f == PixelFormat.Bgra8)
                o[i] = Pack(Data[(i * 4) + 3], Data[(i * 4) + 2], Data[(i * 4) + 1], Data[i * 4]);
            else if (f == PixelFormat.Rgba8)
                o[i] = Pack(Data[(i * 4) + 3], Data[i * 4], Data[(i * 4) + 1], Data[(i * 4) + 2]);
            else if (f == PixelFormat.Rgb8)
                o[i] = Pack(255, Data[i * 3], Data[(i * 3) + 1], Data[(i * 3) + 2]);
            else if (f == PixelFormat.Gray8)
                o[i] = Pack(255, Data[i], Data[i], Data[i]);
            else if (f == PixelFormat.GrayAlpha8)
                o[i] = Pack(Data[(i * 2) + 1], Data[i * 2], Data[i * 2], Data[i * 2]);
            else
                throw new InvalidOperationException($"No ARGB reading for {f}.");
        }
        return o;
    }

    public ushort[] U16s() => [.. MemoryMarshal.Cast<byte, ushort>(Data)];

    public float[] Floats() => [.. MemoryMarshal.Cast<byte, float>(Data)];

    public static uint Pack(int a, int r, int g, int b) => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
}

internal sealed class SqFrames : IFrameSink
{
    public List<SqSink> Sinks { get; } = [];
    public List<TimeSpan> Delays { get; } = [];
    public Action<int>? OnBegin { get; init; }

    public IPixelSink? BeginFrame(int index, TimeSpan delay)
    {
        OnBegin?.Invoke(index);
        var sink = new SqSink();
        Sinks.Add(sink);
        Delays.Add(delay);
        return sink;
    }
}

internal sealed class SqDecoded(ImageInfo info, SqSink sink)
{
    public ImageInfo Info { get; } = info;
    public SqSink Sink { get; } = sink;
    public string[] Codes => [.. Info.Warnings.Select(w => w.Code)];
}

internal sealed class SqSpy(byte[] data, Action<long>? onRead = null) : IByteSource
{
    public List<(long Offset, int Count)> Reads { get; } = [];
    public long Length => data.Length;

    public int ReadAt(long offset, Span<byte> destination)
    {
        int n = (int)Math.Max(0, Math.Min(destination.Length, data.Length - offset));
        if (n > 0)
            data.AsSpan((int)offset, n).CopyTo(destination);
        Reads.Add((offset, n));
        onRead?.Invoke(offset);
        return n;
    }

    public void Dispose() { }
}

internal sealed class SqFails
{
    private readonly List<string> _f = [];

    public void Add(string what, string why) => _f.Add($"{what}: {why}");

    public void Eq<T>(string what, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            _f.Add($"{what}: expected {expected}, got {actual}");
    }

    public void Px(string what, uint[] expected, uint[] actual)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
            _f.Add(
                $"{what}: expected [{string.Join(",", expected.Select(v => v.ToString("X8", CultureInfo.InvariantCulture)))}] got [{string.Join(",", actual.Select(v => v.ToString("X8", CultureInfo.InvariantCulture)))}]"
            );
    }

    public void Try(string what, Action a)
    {
        try
        {
            a();
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            _f.Add($"{what}: threw {e.GetType().Name}: {e.Message}");
        }
    }

    public void Done() => Assert.True(_f.Count == 0, string.Join("\n", _f));
}

internal static class Sq
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;
    public static readonly CodecRegistry Reg = CodecRegistry.CreateDefault();
    public static readonly BmpCodec Bmp = new();
    public static readonly IcoCodec Ico = new();
    public static readonly CurCodec Cur = new();
    public static readonly TgaCodec Tga = new();
    public static readonly PnmCodec Pnm = new();
    public static readonly QoiCodec Qoi = new();

    public static IByteSource Src(byte[] b) => ByteSource.FromMemory(b);

    public static uint Pack(int gray) => 0xFF000000u | ((uint)gray << 16) | ((uint)gray << 8) | (uint)gray;

    public static SqDecoded Dec(IImageCodec c, byte[] file, DecodeRequest? r = null, SqSink? sink = null)
    {
        using var s = Src(file);
        sink ??= new SqSink();
        var info = c.Decode(s, r ?? new DecodeRequest(), sink, Ct);
        return new SqDecoded(info, sink);
    }

    public static (ImageInfo Info, SqFrames Frames) DecFrames(
        IImageCodec c,
        byte[] file,
        DecodeRequest? r = null,
        SqFrames? frames = null
    )
    {
        using var s = Src(file);
        frames ??= new SqFrames();
        var info = c.DecodeFrames(s, r ?? new DecodeRequest(), frames, Ct);
        return (info, frames);
    }

    public static ImageInfo Ident(IImageCodec c, byte[] file, DecodeLimits? l = null)
    {
        using var s = Src(file);
        return c.Identify(s, l ?? DecodeLimits.Default, Ct);
    }

    public static byte[] Enc(IImageCodec c, EncoderOptions o, params PixelBuffer[] frames)
    {
        using var ms = new MemoryStream();
        c.Encode([.. frames.Select(f => new EncodeFrame(f))], ms, o, Ct);
        return ms.ToArray();
    }

    public static PixelBuffer Buf(int w, int h, uint[] argb, PixelFormat? requested = null)
    {
        PixelFormat format = requested ?? PixelFormat.Bgra8;
        var b = PixelBuffer.Allocate(w, h, format);
        for (int y = 0; y < h; y++)
        {
            var row = b.GetRow(0, y);
            for (int x = 0; x < w; x++)
            {
                uint v = argb[(y * w) + x];
                byte a = (byte)(v >> 24),
                    r = (byte)(v >> 16),
                    g = (byte)(v >> 8),
                    bl = (byte)v;
                if (format == PixelFormat.Bgra8)
                    (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = (bl, g, r, a);
                else if (format == PixelFormat.Rgba8)
                    (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = (r, g, bl, a);
                else if (format == PixelFormat.Rgb8)
                    (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]) = (r, g, bl);
                else if (format == PixelFormat.Gray8)
                    row[x] = r;
                else if (format == PixelFormat.GrayAlpha8)
                    (row[x * 2], row[(x * 2) + 1]) = (r, a);
                else
                    throw new InvalidOperationException(format.ToString());
            }
        }
        return b;
    }

    public static uint[] ArgbOf(PixelBuffer b)
    {
        var sink = new SqSink();
        var f = b.Format;
        var o = new uint[b.Width * b.Height];
        for (int y = 0; y < b.Height; y++)
        {
            var row = b.GetRow(0, y);
            for (int x = 0; x < b.Width; x++)
            {
                int i = (y * b.Width) + x;
                if (f == PixelFormat.Bgra8)
                    o[i] = SqSink.Pack(row[(x * 4) + 3], row[(x * 4) + 2], row[(x * 4) + 1], row[x * 4]);
                else if (f == PixelFormat.Rgba8)
                    o[i] = SqSink.Pack(row[(x * 4) + 3], row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2]);
                else if (f == PixelFormat.Rgb8)
                    o[i] = SqSink.Pack(255, row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]);
                else if (f == PixelFormat.Gray8)
                    o[i] = SqSink.Pack(255, row[x], row[x], row[x]);
                else if (f == PixelFormat.GrayAlpha8)
                    o[i] = SqSink.Pack(row[(x * 2) + 1], row[x * 2], row[x * 2], row[x * 2]);
                else
                    throw new InvalidOperationException(f.ToString());
            }
        }
        _ = sink;
        return o;
    }

    // ---- shared colours (0xAARRGGBB) ----
    public const uint Red = 0xFFFF0000,
        Green = 0xFF00FF00,
        Blue = 0xFF0000FF,
        White = 0xFFFFFFFF,
        Black = 0xFF000000,
        Clear = 0x00000000;

    public static byte[] Bgr(uint c) => [(byte)c, (byte)(c >> 8), (byte)(c >> 16)];

    public static byte[] Bgrx(uint c, int x = 0) => [(byte)c, (byte)(c >> 8), (byte)(c >> 16), (byte)x];

    public static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    // ---- BMP ----
    public static byte[] BmpFile(
        int headerSize,
        int w,
        int h,
        int bits,
        int comp,
        byte[] pixels,
        byte[]? palette = null,
        int colorsUsed = 0,
        uint[]? masks = null,
        byte[]? profile = null,
        int imageSize = 0,
        bool extraMasks = false
    )
    {
        palette ??= [];
        byte[] hdr;
        if (headerSize == 12)
        {
            hdr = new SqBw().U32(12).U16(w).U16(h).U16(1).U16(bits).ToArray();
        }
        else
        {
            var f = new SqBw()
                .U32(headerSize)
                .U32(w)
                .U32(h)
                .U16(1)
                .U16(bits)
                .U32(comp)
                .U32(imageSize)
                .U32(2835)
                .U32(2835)
                .U32(colorsUsed)
                .U32(0)
                .ToArray();
            hdr = new byte[headerSize];
            Array.Copy(f, hdr, Math.Min(headerSize, f.Length));
            if (headerSize >= 52 && masks is not null)
                for (int i = 0; i < Math.Min(masks.Length, headerSize >= 56 ? 4 : 3); i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(40 + (i * 4)), masks[i]);
            if (headerSize >= 108)
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(56), profile is null ? 0x73524742u : 0x4D424544u);
        }
        byte[] extra = [];
        if (headerSize == 40 && masks is not null && (comp == 3 || comp == 6))
            extra = [.. masks.Take(comp == 6 ? 4 : 3).SelectMany(m => BitConverter.GetBytes(m))];
        int pixelOffset = 14 + headerSize + extra.Length + palette.Length;
        int beforeProfile = pixelOffset + pixels.Length;
        if (profile is not null)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(112), (uint)(beforeProfile - 14));
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(116), (uint)profile.Length);
        }
        return new SqBw()
            .Ascii("BM")
            .U32(beforeProfile + (profile?.Length ?? 0))
            .U32(0)
            .U32(pixelOffset)
            .Bytes(hdr)
            .Bytes(extra)
            .Bytes(palette)
            .Bytes(pixels)
            .Bytes(profile ?? [])
            .ToArray();
    }

    // A 24-bit bottom-up 2x2 file: top row blue, white; bottom row red, green.
    public static byte[] Bmp24x2(int headerSize, bool topDown = false)
    {
        byte[] bottom = Cat(Bgr(Red), Bgr(Green), [0, 0]);
        byte[] top = Cat(Bgr(Blue), Bgr(White), [0, 0]);
        return BmpFile(headerSize, 2, topDown ? -2 : 2, 24, 0, topDown ? Cat(top, bottom) : Cat(bottom, top));
    }

    public static byte[] Pal(params uint[] colors) => Cat([.. colors.Select(c => Bgrx(c))]);

    // ---- PNG / JPEG payloads ----
    public static byte[] PngOf(int w, int h, uint color)
    {
        using var b = Buf(w, h, [.. Enumerable.Repeat(color, w * h)]);
        using var ms = new MemoryStream();
        Reg.Encode("png", [new EncodeFrame(b)], ms, new Darkraise.Imaging.Codecs.Png.PngEncoderOptions(), Ct);
        return ms.ToArray();
    }

    public static byte[] JpegOf(int w, int h)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            px[(y * w) + x] = SqSink.Pack(255, (x * 15) & 255, (y * 15) & 255, 128);
        using var b = Buf(w, h, px, PixelFormat.Rgb8);
        using var ms = new MemoryStream();
        Reg.Encode("jpeg", [new EncodeFrame(b)], ms, new Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions(), Ct);
        return ms.ToArray();
    }

    public static uint[] DecodeBgra(byte[] file, string? hint = null)
    {
        using var s = Src(file);
        using var buf = Reg.DecodeToBuffer(s, 0, null, PixelFormat.Bgra8, hint, Ct);
        return ArgbOf(buf);
    }

    // ---- ICO ----
    public sealed record IEntry(int W, int H, int Bits, byte[] Payload, int Hx = 0, int Hy = 0);

    public static byte[] IcoFile(int type, params IEntry[] entries)
    {
        var bw = new SqBw().U16(0).U16(type).U16(entries.Length);
        int offset = 6 + (16 * entries.Length);
        foreach (var e in entries)
        {
            bw.U8(e.W == 256 ? 0 : e.W).U8(e.H == 256 ? 0 : e.H).U8(0).U8(0);
            if (type == 2)
                bw.U16(e.Hx).U16(e.Hy);
            else
                bw.U16(1).U16(e.Bits);
            bw.U32(e.Payload.Length).U32(offset);
            offset += e.Payload.Length;
        }
        foreach (var e in entries)
            bw.Bytes(e.Payload);
        return bw.ToArray();
    }

    // An icon BMP entry: pal = palette colours (below 32 bits), xor and and-mask rows given bottom-up and padded by the caller.
    public static byte[] IcoBmp(int w, int h, int bits, byte[] xor, byte[] and, uint[]? pal = null)
    {
        var bw = new SqBw().U32(40).U32(w).U32(h * 2).U16(1).U16(bits).U32(0).U32(0).U32(0).U32(0).U32(pal?.Length ?? 0).U32(0);
        if (pal is not null)
            bw.Bytes(Pal(pal));
        return bw.Bytes(xor).Bytes(and).ToArray();
    }

    // A w x h entry of one colour at the given depth (1 index = the colour), all AND bits zero (opaque) unless maskBit.
    public static byte[] SolidIcoBmp(int w, int h, int bits, uint color, bool maskBit = false, int alpha = 255)
    {
        int rowBytes = bits switch
        {
            32 => w * 4,
            24 => ((w * 3) + 3) & ~3,
            8 => (w + 3) & ~3,
            4 => (((w + 1) / 2) + 3) & ~3,
            _ => (((w + 7) / 8) + 3) & ~3,
        };
        var xor = new byte[rowBytes * h];
        if (bits == 32)
            for (int i = 0; i < w * h; i++)
            {
                xor[i * 4] = (byte)color;
                xor[(i * 4) + 1] = (byte)(color >> 8);
                xor[(i * 4) + 2] = (byte)(color >> 16);
                xor[(i * 4) + 3] = (byte)alpha;
            }
        else if (bits == 24)
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Bgr(color).CopyTo(xor, (y * rowBytes) + (x * 3));
        else if (bits == 8)
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                xor[(y * rowBytes) + x] = 1;
        else if (bits == 4)
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                xor[(y * rowBytes) + (x / 2)] |= (byte)(x % 2 == 0 ? 0x10 : 0x01);
        else
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                xor[(y * rowBytes) + (x / 8)] |= (byte)(0x80 >> (x % 8));
        int maskRow = (((w + 7) / 8) + 3) & ~3;
        var and = new byte[maskRow * h];
        if (maskBit)
            Array.Fill(and, (byte)0xFF);
        return IcoBmp(w, h, bits, xor, and, bits <= 8 ? [Black, color] : null);
    }

    // ---- TGA ----
    public static byte[] TgaFile(
        int type,
        int w,
        int h,
        int bits,
        int desc,
        byte[] data,
        byte[]? cmap = null,
        int cmapFirst = 0,
        int cmapLen = 0,
        int cmapBits = 0,
        byte[]? tail = null
    ) =>
        new SqBw()
            .U8(0)
            .U8(cmap is null ? 0 : 1)
            .U8(type)
            .U16(cmapFirst)
            .U16(cmapLen)
            .U8(cmapBits)
            .U16(0)
            .U16(0)
            .U16(w)
            .U16(h)
            .U8(bits)
            .U8(desc)
            .Bytes(cmap ?? [])
            .Bytes(data)
            .Bytes(tail ?? [])
            .ToArray();

    // ---- PNM / QOI ----
    public static byte[] Ascii(string text, params byte[] data) => Cat(Encoding.Latin1.GetBytes(text), data);

    public static byte[] QoiFile(int w, int h, int channels, byte[] chunks, bool marker = true, int colorspace = 0) =>
        new SqBw()
            .Ascii("qoif")
            .B32(w)
            .B32(h)
            .U8(channels)
            .U8(colorspace)
            .Bytes(chunks)
            .Bytes(marker ? [0, 0, 0, 0, 0, 0, 0, 1] : [])
            .ToArray();

    // ---- fixtures of the corpora ----
    public static string Corpus(string name) => VerificationAssets.Path(Path.Combine("conformance", name));

    public static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "CLAUDE.md")))
            dir = Path.GetDirectoryName(dir)!;
        return dir!;
    }

    public static string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepoRoot(),
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd();
        string e = p.StandardError.ReadToEnd();
        p.WaitForExit(60_000);
        // A failed git (a commit missing from the clone) must not read as an empty, passing answer.
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {e}");
        return o;
    }

    public const string Base = "0c4fdfe34e2162260c28e160de98b5b044ecbf64";

    // The epic's end: "docs(plans): complete simple-formats" (git log --grep "complete simple-formats" master).
    public const string End = "d4a6e7dbf9085c45b8c134a93fa97eb1b9dc6c97";

    // The files under roots that the range's own commits touched: the epic branch's merges of master, and what they
    // carried, are left out, so later epics that reached the branch through a merge are not judged as this one's.
    public static string[] OwnPaths(string start, string end, params string[] roots) =>
        [
            .. Git("log", "--first-parent", "--no-merges", "--name-only", "--format=", $"{start}..{end}")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal)
                .Where(p => roots.Length == 0 || roots.Any(r => p == r || p.StartsWith(r + "/", StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];

    // Decode manifest rows: (corpus, id, file path, extension, outcome, warnings).
    public static IEnumerable<(string Corpus, string Id, string Path, string Outcome, string[] Warnings, JsonElement Row)> Rows(
        params string[] corpora
    )
    {
        foreach (string corpus in corpora)
        {
            string dir = Corpus(corpus);
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
            foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                string[] w = c.TryGetProperty("warnings", out var ws) ? [.. ws.EnumerateArray().Select(x => x.GetString()!)] : [];
                yield return (
                    corpus,
                    c.GetProperty("id").GetString()!,
                    Path.Combine(dir, c.GetProperty("input").GetString()!),
                    c.GetProperty("outcome").GetString()!,
                    w,
                    c.Clone()
                );
            }
        }
    }

    public static string Hint(string path) => Path.GetExtension(path);

    public static (Exception? Ex, long Largest) Probe(Action a)
    {
        long largest = 0;
        AllocationHook.Requested = b => largest = Math.Max(largest, b);
        try
        {
            a();
            return (null, largest);
        }
        catch (Exception e)
        {
            return (e, largest);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    public static bool Typed(Exception e) =>
        e is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException;
}

public sealed class SimpleFormatsQaAcceptanceTests
{
    private static CancellationToken Ct => Sq.Ct;

    private static readonly string[] DecodeCorpora = ["bmp", "ico", "tga", "pnm", "qoi"];

    // ===== A1 ================================================================================================================

    [Fact]
    public void a1_every_decode_case_of_the_five_corpora_equals_its_reference_at_zero_tolerance()
    {
        var assets = VerificationAssets.Locate();
        var gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        var f = new SqFails();
        int cases = 0;
        foreach (string corpus in DecodeCorpora)
        {
            string dir = Sq.Corpus(corpus);
            string text = File.ReadAllText(Path.Combine(dir, "manifest.json"));
            if (text.Contains("\"pending\"", StringComparison.Ordinal))
                f.Add(corpus, "the manifest has a pending mark");
            var manifest = ConformanceManifest.Load(Path.Combine(dir, "manifest.json"));
            var gate = assets.Register.ById($"conformance.{corpus}").Gate;
            foreach (var row in manifest.Cases)
            {
                cases++;
                var verdict = ConformanceRunner.Evaluate(Sq.Reg, row, dir, assets.Tolerances, gate, gates);
                if (verdict is not ConformanceVerdict.Pass)
                    f.Add($"{corpus}/{row.Id}", verdict.ToString()!);
                if (row.Pending is not null)
                    f.Add($"{corpus}/{row.Id}", "pending " + row.Pending);
            }
        }
        string tol = File.ReadAllText(Path.Combine(assets.Root, "tolerances.json"));
        foreach (string c in DecodeCorpora)
            Assert.Matches($"\"conformance/{c}\"[^}}]*\"maxPerChannelDelta\": 0, \"meanDelta\": 0", tol);
        Assert.True(cases > 200, $"only {cases} cases");
        Assert.Empty(ConformanceManifestCheck.Check(assets.Root, Path.GetFullPath(Path.Combine(assets.Root, "..", "..", ".."))));
        f.Done();
    }

    // ===== A2 ================================================================================================================

    [Fact]
    public void a2_the_public_suites_give_the_outcome_their_manifest_records()
    {
        var assets = VerificationAssets.Locate();
        var gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        var f = new SqFails();
        int skipped = 0;
        string? firstSkip = null;
        foreach (string corpus in new[] { "bmp-suite", "qoi-suite" })
        {
            string dir = Sq.Corpus(corpus);
            var manifest = ConformanceManifest.Load(Path.Combine(dir, "manifest.json"));
            var gate = assets.Register.ById($"conformance.{corpus}").Gate;
            foreach (var row in manifest.Cases)
            {
                var verdict = ConformanceRunner.Evaluate(Sq.Reg, row, dir, assets.Tolerances, gate, gates);
                if (verdict is ConformanceVerdict.Skip skip)
                {
                    skipped++;
                    firstSkip ??= $"{corpus}/{row.Id}: {skip.Reason}";
                }
                else if (verdict is not ConformanceVerdict.Pass)
                    f.Add($"{corpus}/{row.Id}", verdict.ToString()!);
            }
        }
        f.Done();
        // The suites are generated, never committed: the runner skips a row whose files are absent and fails it
        // where DARKRAISE_CONFORMANCE_GATES selects its gate, as the corpus=true dispatch does.
        if (skipped > 0)
            Assert.Skip($"{skipped} suite rows skipped, the first: {firstSkip}");
    }

    // ===== A3 ================================================================================================================

    [Fact]
    public void a3_identify_agrees_with_decode_on_every_decode_case()
    {
        var f = new SqFails();
        foreach (var r in Sq.Rows(DecodeCorpora).Where(r => r.Outcome == "decode"))
        {
            string what = $"{r.Corpus}/{r.Id}";
            byte[] file = File.ReadAllBytes(r.Path);
            try
            {
                using var s1 = Sq.Src(file);
                var id = Sq.Reg.Identify(s1, null, Sq.Hint(r.Path), Ct);
                using var s2 = Sq.Src(file);
                var frames = new SqFrames();
                var info = Sq.Reg.DecodeFrames(s2, new DecodeRequest(), frames, Sq.Hint(r.Path), Ct);
                f.Eq(what + " format", info.FormatId, id.FormatId);
                f.Eq(what + " width", info.Width, id.Width);
                f.Eq(what + " height", info.Height, id.Height);
                f.Eq(what + " pixelFormat", info.PixelFormat, id.PixelFormat);
                f.Eq(what + " frameCount", info.FrameCount, id.FrameCount);
                f.Eq(what + " frameCount set", true, id.FrameCount is not null);
                foreach (var w in id.Warnings)
                    if (!info.Warnings.Any(x => x.Code == w.Code))
                        f.Add(what, $"Identify reports {w.Code}, Decode does not");
            }
            catch (Exception e)
            {
                f.Add(what, e.GetType().Name + ": " + e.Message);
            }
        }
        f.Done();
    }

    [Fact]
    public void a3_the_structural_warnings_of_uncompressed_files_are_reported_by_identify_too()
    {
        var f = new SqFails();
        // BMP 24-bit 2x2 cut after the bottom row, TGA 24-bit cut after one row, raw PNM cut by one byte, QOI cut.
        byte[] bmp = Sq.Bmp24x2(40)[..(54 + 8)];
        byte[] tga = Sq.TgaFile(2, 2, 2, 24, 0x20, [.. new byte[6]]);
        byte[] pnm = Sq.Ascii("P5\n2 2\n255\n", 1, 2, 3);
        foreach (
            var (name, c, file, code) in new (string, IImageCodec, byte[], string)[]
            {
                ("bmp", Sq.Bmp, bmp, "bmp.truncated"),
                ("tga", Sq.Tga, tga, "tga.truncated"),
                ("pnm", Sq.Pnm, pnm, "pnm.truncated"),
            }
        )
        {
            var id = Sq.Ident(c, file);
            var dec = Sq.Dec(c, file);
            f.Eq(name + " identify codes", code, id.Warnings.Select(w => w.Code).SingleOrDefault());
            f.Eq(name + " decode codes", code, dec.Codes.SingleOrDefault());
        }
        f.Done();
    }

    [Fact]
    public void a3_identify_reads_only_the_ranges_the_spec_lists()
    {
        var f = new SqFails();

        // BMP: the first 2,048 bytes, plus an ICC profile at its offset.
        byte[] bmp = Sq.BmpFile(40, 200, 200, 24, 0, new byte[200 * 600 * 1]);
        var spy = new SqSpy(bmp);
        Sq.Bmp.Identify(spy, DecodeLimits.Default, Ct);
        f.Eq("bmp reads past 2048", 0, spy.Reads.Count(r => r.Offset + r.Count > 2048));

        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] bmp124 = Sq.BmpFile(124, 100, 100, 24, 0, new byte[100 * 300], profile: profile);
        spy = new SqSpy(bmp124);
        Sq.Bmp.Identify(spy, DecodeLimits.Default, Ct);
        long profileOffset = 14 + BinaryPrimitives.ReadUInt32LittleEndian(bmp124.AsSpan(14 + 112));
        f.Eq(
            "bmp124 reads outside head and profile",
            0,
            spy.Reads.Count(r =>
                r.Count > 0
                && r.Offset + r.Count > 2048
                && !(r.Offset >= profileOffset && r.Offset + r.Count <= profileOffset + profile.Length)
            )
        );

        // QOI: 14 bytes.
        byte[] qoi = Sq.QoiFile(300, 300, 4, new byte[1000]);
        spy = new SqSpy(qoi);
        Sq.Qoi.Identify(spy, DecodeLimits.Default, Ct);
        f.Eq("qoi reads past 14", 0, spy.Reads.Count(r => r.Offset + r.Count > 14));

        // PNM: the header only.
        byte[] pnm = Sq.Ascii("P5\n# c\n300 300\n255\n", new byte[300 * 300]);
        spy = new SqSpy(pnm);
        Sq.Pnm.Identify(spy, DecodeLimits.Default, Ct);
        f.Eq("pnm reads past 65536", 0, spy.Reads.Count(r => r.Offset + r.Count > 65_536));
        f.Eq("pnm reads most of the file", true, spy.Reads.Sum(r => (long)r.Count) < 20_000);

        // TGA: header, id, colour map and footer.
        byte[] tga = Sq.TgaFile(
            2,
            300,
            300,
            24,
            0x20,
            new byte[300 * 300 * 3],
            tail: Sq.Cat(new SqBw().U32(0).U32(0).ToArray(), Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0"))
        );
        spy = new SqSpy(tga);
        Sq.Tga.Identify(spy, DecodeLimits.Default, Ct);
        f.Eq(
            "tga reads in the middle",
            0,
            spy.Reads.Count(r => r.Count > 0 && r.Offset >= 18 && r.Offset + r.Count <= tga.Length - 26)
        );

        // ICO: the directory and each entry's first 40 bytes.
        byte[] ico = Sq.IcoFile(
            1,
            new Sq.IEntry(64, 64, 32, Sq.SolidIcoBmp(64, 64, 32, Sq.Red)),
            new Sq.IEntry(32, 32, 32, Sq.SolidIcoBmp(32, 32, 32, Sq.Blue))
        );
        spy = new SqSpy(ico);
        Sq.Ico.Identify(spy, DecodeLimits.Default, Ct);
        long e0 = 6 + 32,
            e1 = e0 + Sq.SolidIcoBmp(64, 64, 32, Sq.Red).Length;
        f.Eq(
            "ico reads outside the directory and entry heads",
            0,
            spy.Reads.Count(r =>
                r.Count > 0
                && !(r.Offset + r.Count <= e0)
                && !(r.Offset >= e0 && r.Offset + r.Count <= e0 + 40)
                && !(r.Offset >= e1 && r.Offset + r.Count <= e1 + 40)
            )
        );
        f.Done();
    }

    // ===== A4 ================================================================================================================

    [Fact]
    public void a4_bmp_headers_depths_and_compressions_decode_to_hand_computed_pixels()
    {
        var f = new SqFails();
        uint[] four = [Sq.Blue, Sq.White, Sq.Red, Sq.Green];
        foreach (int hs in new[] { 12, 16, 40, 52, 56, 64, 108, 124 })
        {
            f.Try(
                $"24-bit header {hs} bottom-up",
                () => f.Px($"24-bit header {hs} bottom-up", four, Sq.Dec(Sq.Bmp, Sq.Bmp24x2(hs)).Sink.Argb())
            );
            if (hs != 12)
                f.Try(
                    $"24-bit header {hs} top-down",
                    () => f.Px($"24-bit header {hs} top-down", four, Sq.Dec(Sq.Bmp, Sq.Bmp24x2(hs, true)).Sink.Argb())
                );
        }

        uint[] p4 = [Sq.Red, Sq.Green, Sq.Blue, Sq.White];
        // 1 bit, 9 wide: bits 101010101.
        f.Try(
            "1-bit",
            () =>
                f.Px(
                    "1-bit",
                    [Sq.White, Sq.Black, Sq.White, Sq.Black, Sq.White, Sq.Black, Sq.White, Sq.Black, Sq.White],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 9, 1, 1, 0, [0xAA, 0x80, 0, 0], Sq.Pal(Sq.Black, Sq.White), 2)).Sink.Argb()
                )
        );
        f.Try(
            "2-bit",
            () => f.Px("2-bit", p4, Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 4, 1, 2, 0, [0x1B, 0, 0, 0], Sq.Pal(p4), 4)).Sink.Argb())
        );
        f.Try(
            "4-bit",
            () =>
                f.Px(
                    "4-bit",
                    [Sq.Green, Sq.Blue, Sq.White],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 3, 1, 4, 0, [0x12, 0x30, 0, 0], Sq.Pal(p4), 4)).Sink.Argb()
                )
        );
        f.Try(
            "8-bit",
            () =>
                f.Px(
                    "8-bit",
                    [Sq.Blue, Sq.Red, Sq.White],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 3, 1, 8, 0, [2, 0, 3, 0], Sq.Pal(p4), 4)).Sink.Argb()
                )
        );
        byte[] pal3 = Sq.Cat(Sq.Bgr(Sq.Red), Sq.Bgr(Sq.Green), Sq.Bgr(Sq.Blue), Sq.Bgr(Sq.White));
        f.Try(
            "8-bit OS/2 12-byte header",
            () =>
                f.Px(
                    "8-bit os2",
                    [Sq.Blue, Sq.Red, Sq.White],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(12, 3, 1, 8, 0, [2, 0, 3, 0], pal3)).Sink.Argb()
                )
        );
        // 16 bit
        f.Try(
            "16-bit 555",
            () =>
                f.Px(
                    "16-bit 555",
                    [Sq.Red, Sq.Green, Sq.Blue],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 3, 1, 16, 0, [0x00, 0x7C, 0xE0, 0x03, 0x1F, 0x00, 0, 0])).Sink.Argb()
                )
        );
        f.Try(
            "16-bit 565",
            () =>
                f.Px(
                    "16-bit 565",
                    [Sq.Red, Sq.Green, Sq.Blue, 0xFF848284],
                    Sq.Dec(
                            Sq.Bmp,
                            Sq.BmpFile(
                                40,
                                4,
                                1,
                                16,
                                3,
                                [0x00, 0xF8, 0xE0, 0x07, 0x1F, 0x00, 0x10, 0x84],
                                masks: [0xF800, 0x07E0, 0x001F]
                            )
                        )
                        .Sink.Argb()
                )
        );
        // 32 bit
        f.Try(
            "32-bit BI_RGB",
            () => f.Px("32-bit rgb", [0xFF1E140A], Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 1, 1, 32, 0, [10, 20, 30, 0])).Sink.Argb())
        );
        f.Try(
            "32-bit BITFIELDS 40",
            () =>
                f.Px(
                    "32-bit bitfields 40",
                    [Sq.Red],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 1, 1, 32, 3, [0, 0, 0xFF, 0x80], masks: [0x00FF0000, 0x0000FF00, 0x000000FF]))
                        .Sink.Argb()
                )
        );
        foreach (int hs in new[] { 56, 108, 124 })
            f.Try(
                $"32-bit BITFIELDS alpha {hs}",
                () =>
                    f.Px(
                        $"alpha {hs}",
                        [0x80FF0000],
                        Sq.Dec(
                                Sq.Bmp,
                                Sq.BmpFile(
                                    hs,
                                    1,
                                    1,
                                    32,
                                    3,
                                    [0, 0, 0xFF, 0x80],
                                    masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000]
                                )
                            )
                            .Sink.Argb()
                    )
            );
        f.Try(
            "32-bit ALPHABITFIELDS",
            () =>
                f.Px(
                    "alphabitfields",
                    [0x80FF0000],
                    Sq.Dec(
                            Sq.Bmp,
                            Sq.BmpFile(
                                40,
                                1,
                                1,
                                32,
                                6,
                                [0, 0, 0xFF, 0x80],
                                masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000]
                            )
                        )
                        .Sink.Argb()
                )
        );
        // RLE8: bottom row red x4; top row green green blue blue.
        byte[] pal4 = Sq.Pal(Sq.Black, Sq.Red, Sq.Green, Sq.Blue);
        f.Try(
            "RLE8",
            () =>
                f.Px(
                    "rle8",
                    [Sq.Green, Sq.Green, Sq.Blue, Sq.Blue, Sq.Red, Sq.Red, Sq.Red, Sq.Red],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 4, 2, 8, 1, [4, 1, 0, 0, 2, 2, 2, 3, 0, 1], pal4, 4)).Sink.Argb()
                )
        );
        f.Try(
            "RLE8 absolute",
            () =>
                f.Px(
                    "rle8 absolute",
                    [Sq.Red, Sq.Green, Sq.Blue],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 3, 1, 8, 1, [0, 3, 1, 2, 3, 0, 0, 1], pal4, 4)).Sink.Argb()
                )
        );
        f.Try(
            "RLE8 unpainted pixel is transparent",
            () =>
                f.Px(
                    "rle8 unpainted",
                    [Sq.Red, Sq.Clear, Sq.Green],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 3, 1, 8, 1, [1, 1, 0, 2, 1, 0, 1, 2, 0, 1], pal4, 4)).Sink.Argb()
                )
        );
        f.Try(
            "RLE4",
            () =>
                f.Px(
                    "rle4",
                    [Sq.Red, Sq.Green, Sq.Red, Sq.Green],
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 4, 1, 4, 2, [4, 0x12, 0, 1], pal4, 4)).Sink.Argb()
                )
        );
        f.Try(
            "RLE24",
            () => f.Px("rle24", [Sq.Red, Sq.Red], Sq.Dec(Sq.Bmp, Sq.BmpFile(64, 2, 1, 24, 4, [2, 0, 0, 0xFF, 0, 1])).Sink.Argb())
        );
        f.Done();
    }

    [Fact]
    public void a4_embedded_png_and_jpeg_payloads_decode_to_what_the_payload_codec_gives()
    {
        var f = new SqFails();
        byte[] png = Sq.PngOf(5, 3, 0xFF336699);
        byte[] bmpPng = Sq.BmpFile(40, 5, 3, 0, 5, png, imageSize: png.Length);
        f.Try("png", () => f.Px("BI_PNG", Sq.DecodeBgra(png), Sq.Dec(Sq.Bmp, bmpPng).Sink.Argb()));
        byte[] jpeg = Sq.JpegOf(16, 16);
        byte[] bmpJpeg = Sq.BmpFile(40, 16, 16, 0, 4, jpeg, imageSize: jpeg.Length);
        f.Try("jpeg", () => f.Px("BI_JPEG", Sq.DecodeBgra(jpeg), Sq.Dec(Sq.Bmp, bmpJpeg).Sink.Argb()));
        f.Done();
    }

    // ===== A5 ================================================================================================================

    [Fact]
    public void a5_bmp_icc_profile_is_reported_written_and_limited()
    {
        byte[] profile = [.. Enumerable.Range(0, 200).Select(i => (byte)(i * 7))];
        byte[] file = Sq.BmpFile(124, 2, 2, 24, 0, Sq.Bmp24x2(40)[54..], profile: profile);
        Assert.Equal(profile, Sq.Dec(Sq.Bmp, file).Info.IccProfile);
        Assert.Equal(profile, Sq.Ident(Sq.Bmp, file).IccProfile);

        using var src = Sq.Buf(2, 2, [Sq.Red, Sq.Green, Sq.Blue, Sq.White]);
        byte[] enc = Sq.Enc(Sq.Bmp, new BmpEncoderOptions { Metadata = new ImageMetadata(IccProfile: profile) }, src);
        Assert.Equal(124u, BinaryPrimitives.ReadUInt32LittleEndian(enc.AsSpan(14)));
        Assert.Equal(profile, Sq.Dec(Sq.Bmp, enc).Info.IccProfile);

        var tight = new DecodeLimits { MaxMetadataBytes = 100 };
        Assert.Throws<ImageLimitExceededException>(() => Sq.Dec(Sq.Bmp, file, new DecodeRequest { Limits = tight }));
        using var s = Sq.Src(file);
        Assert.Throws<ImageLimitExceededException>(() => Sq.Bmp.Identify(s, tight, Ct));
    }

    // ===== A6, A14, A37 ====================================================================================================

    private static byte[] FourSizeIco(int type = 1, int[]? hx = null)
    {
        int[] sizes = [16, 32, 48, 256];
        uint[] colors = [Sq.Red, Sq.Green, Sq.Blue, 0xFFFFFF00];
        var entries = new Sq.IEntry[4];
        for (int i = 0; i < 4; i++)
            entries[i] = new Sq.IEntry(
                sizes[i],
                sizes[i],
                32,
                i == 3 ? Sq.PngOf(256, 256, colors[i]) : Sq.SolidIcoBmp(sizes[i], sizes[i], 32, colors[i]),
                hx?[i] ?? 0,
                hx?[i] ?? 0
            );
        return Sq.IcoFile(type, entries);
    }

    [Fact]
    public void a6_a_four_size_icon_decodes_as_four_frames_largest_first()
    {
        byte[] file = FourSizeIco();
        var (info, frames) = Sq.DecFrames(Sq.Ico, file);
        Assert.Equal(4, info.FrameCount);
        Assert.Equal(256, info.Width);
        Assert.Equal(256, info.Height);
        Assert.Null(info.Animation);
        Assert.Equal([256, 48, 32, 16], frames.Sinks.Select(s => s.Width).ToArray());
        Assert.Equal([256, 48, 32, 16], frames.Sinks.Select(s => s.Height).ToArray());
        Assert.All(frames.Delays, d => Assert.Equal(TimeSpan.Zero, d));
        Assert.Equal([0xFFFFFF00u, Sq.Blue, Sq.Green, Sq.Red], frames.Sinks.Select(s => s.Argb()[0]).ToArray());
        Assert.Equal(4, Sq.Ident(Sq.Ico, file).FrameCount);

        using var s = Sq.Src(file);
        var dir = IconDirectory.Read(s, DecodeLimits.Default, Ct);
        Assert.False(dir.IsCursor);
        Assert.Equal([16, 32, 48, 256], dir.Entries.Select(e => e.Width).ToArray());
        Assert.Equal([3, 2, 1, 0], dir.Entries.Select(e => e.Frame).ToArray());
        Assert.Equal([false, false, false, true], dir.Entries.Select(e => e.IsPng).ToArray());

        byte[] cur = FourSizeIco(2, [1, 2, 3, 4]);
        using var cs = Sq.Src(cur);
        var cdir = IconDirectory.Read(cs, DecodeLimits.Default, Ct);
        Assert.True(cdir.IsCursor);
        Assert.Equal(
            [new PointI(1, 1), new PointI(2, 2), new PointI(3, 3), new PointI(4, 4)],
            cdir.Entries.Select(e => e.Hotspot).ToArray()
        );
        Assert.Equal(4, Sq.DecFrames(Sq.Cur, cur).Info.FrameCount);
    }

    [Fact]
    public void a14_frames_are_ordered_most_pixels_then_higher_depth_then_directory_order()
    {
        byte[] file = Sq.IcoFile(
            1,
            new Sq.IEntry(16, 16, 32, Sq.SolidIcoBmp(16, 16, 32, Sq.Red)),
            new Sq.IEntry(16, 16, 8, Sq.SolidIcoBmp(16, 16, 8, Sq.Green)),
            new Sq.IEntry(32, 32, 4, Sq.SolidIcoBmp(32, 32, 4, Sq.Blue)),
            new Sq.IEntry(32, 32, 8, Sq.SolidIcoBmp(32, 32, 8, 0xFFFFFF00)),
            new Sq.IEntry(32, 32, 8, Sq.SolidIcoBmp(32, 32, 8, Sq.White))
        );
        using var s = Sq.Src(file);
        var dir = IconDirectory.Read(s, DecodeLimits.Default, Ct);
        Assert.Equal([3, 4, 2, 0, 1], dir.Entries.Select(e => e.Frame).ToArray());
        var (_, frames) = Sq.DecFrames(Sq.Ico, file);
        Assert.Equal([0xFFFFFF00u, Sq.White, Sq.Blue, Sq.Red, Sq.Green], frames.Sinks.Select(x => x.Argb()[0]).ToArray());
        Assert.Equal(32, Sq.Dec(Sq.Ico, file).Sink.Width);
    }

    [Fact]
    public void a37_directory_sizes_are_the_decoded_sizes_and_regions_are_per_frame()
    {
        // Directory says 16x16 for an 8x8 bitmap and 0 (=256) for a 10x10 PNG.
        byte[] bmp8 = Sq.SolidIcoBmp(8, 8, 32, Sq.Red);
        byte[] png10 = Sq.PngOf(10, 10, Sq.Blue);
        byte[] file = Sq.IcoFile(1, new Sq.IEntry(16, 16, 32, bmp8), new Sq.IEntry(256, 256, 32, png10));
        using (var s = Sq.Src(file))
        {
            var dir = IconDirectory.Read(s, DecodeLimits.Default, Ct);
            Assert.Equal([8, 10], dir.Entries.Select(e => e.Width).ToArray());
            Assert.Equal([8, 10], dir.Entries.Select(e => e.Height).ToArray());
        }

        // A 32x32 frame 0 and a 16x16 frame 1.
        byte[] two = Sq.IcoFile(
            1,
            new Sq.IEntry(16, 16, 32, Sq.SolidIcoBmp(16, 16, 32, Sq.Green)),
            new Sq.IEntry(32, 32, 32, Sq.SolidIcoBmp(32, 32, 32, Sq.Red))
        );
        using var src = Sq.Src(two);
        using var region = ((IImageCodec)Sq.Ico).DecodeRegion(src, 1, new RectI(2, 2, 4, 4), DecodeLimits.Default, Ct);
        Assert.Equal((4, 4), (region.Width, region.Height));
        Assert.All(Sq.ArgbOf(region), p => Assert.Equal(Sq.Green, p));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sq.Dec(Sq.Ico, two, new DecodeRequest { Frame = 1, Region = new RectI(20, 20, 4, 4) })
        );
        var frames = new SqFrames();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sq.DecFrames(Sq.Ico, two, new DecodeRequest { Region = new RectI(20, 20, 8, 8) }, frames)
        );
        Assert.Single(frames.Sinks, k => k.Header is not null && k.WriteCalls > 0);
    }

    // ===== A7 ================================================================================================================

    [Fact]
    public void a7_icon_bmp_entries_take_alpha_from_the_and_mask()
    {
        var f = new SqFails();
        foreach (int bits in new[] { 1, 4, 8, 24 })
        {
            f.Try(
                $"{bits}-bit",
                () =>
                {
                    // 2x1 entry... use 2x2: left column opaque (mask 0), right column masked (mask 1).
                    int w = 2,
                        h = 2;
                    byte[] solid = Sq.SolidIcoBmp(w, h, bits, 0xFF3366CC);
                    // rebuild the mask: each mask row byte 0b01000000 -> pixel x=1 masked.
                    byte[] maskRows = [0x40, 0, 0, 0, 0x40, 0, 0, 0];
                    byte[] entry = [.. solid[..^8], .. maskRows];
                    var d = Sq.Dec(Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(w, h, bits, entry))).Sink.Argb();
                    f.Eq($"{bits} alpha x0", 255u, d[0] >> 24);
                    f.Eq($"{bits} alpha x1", 0u, d[1] >> 24);
                    f.Eq($"{bits} alpha x0 row1", 255u, d[2] >> 24);
                    f.Eq($"{bits} alpha x1 row1", 0u, d[3] >> 24);
                    if (bits is 8 or 24)
                        f.Eq($"{bits} colour x0", 0xFF3366CCu, d[0]);
                }
            );
        }
        // 32 bit: stored alpha used; all-zero alpha falls back to the mask.
        byte[] a32 = Sq.SolidIcoBmp(2, 2, 32, 0xFF3366CC, maskBit: true, alpha: 0x80);
        f.Try(
            "32 stored",
            () =>
                f.Px(
                    "32 stored alpha",
                    [0x803366CC, 0x803366CC, 0x803366CC, 0x803366CC],
                    Sq.Dec(Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, a32))).Sink.Argb()
                )
        );
        byte[] z = Sq.SolidIcoBmp(2, 2, 32, 0xFF3366CC, alpha: 0);
        // mask: x=1 masked in both rows
        byte[] zmask = [.. z[..^8], 0x40, 0, 0, 0, 0x40, 0, 0, 0];
        f.Try(
            "32 zero alpha uses the mask",
            () =>
            {
                var d = Sq.Dec(Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, zmask))).Sink.Argb();
                f.Eq("x0 alpha", 255u, d[0] >> 24);
                f.Eq("x1 alpha", 0u, d[1] >> 24);
            }
        );
        f.Done();
    }

    // ===== A8 ================================================================================================================

    [Fact]
    public void a8_tga_types_depths_origins_and_rle_decode_to_hand_computed_pixels()
    {
        var f = new SqFails();
        byte[] two24 = Sq.Cat(Sq.Bgr(Sq.Red), Sq.Bgr(Sq.Green), Sq.Bgr(Sq.Blue), Sq.Bgr(Sq.White));
        f.Try(
            "origin 0x20",
            () =>
                f.Px(
                    "0x20",
                    [Sq.Red, Sq.Green, Sq.Blue, Sq.White],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 2, 2, 24, 0x20, two24)).Sink.Argb()
                )
        );
        f.Try(
            "origin 0x00",
            () =>
                f.Px(
                    "0x00",
                    [Sq.Blue, Sq.White, Sq.Red, Sq.Green],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 2, 2, 24, 0x00, two24)).Sink.Argb()
                )
        );
        f.Try(
            "origin 0x30",
            () =>
                f.Px(
                    "0x30",
                    [Sq.Green, Sq.Red, Sq.White, Sq.Blue],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 2, 2, 24, 0x30, two24)).Sink.Argb()
                )
        );
        f.Try(
            "origin 0x10",
            () =>
                f.Px(
                    "0x10",
                    [Sq.White, Sq.Blue, Sq.Green, Sq.Red],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 2, 2, 24, 0x10, two24)).Sink.Argb()
                )
        );
        f.Try(
            "16-bit",
            () =>
            {
                var d = Sq.Dec(Sq.Tga, Sq.TgaFile(2, 3, 1, 16, 0x20, [0x00, 0xFC, 0xE0, 0x03, 0x10, 0x42]));
                f.Px("16-bit", [Sq.Red, Sq.Green, SqSink.Pack(255, 131, 131, 131)], d.Sink.Argb());
            }
        );
        f.Try(
            "32-bit alpha kept",
            () =>
                f.Px(
                    "32-bit",
                    [0x80030201, 0xFF030201],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 1, 2, 32, 0x28, [1, 2, 3, 0x80, 1, 2, 3, 0xFF])).Sink.Argb()
                )
        );
        f.Try(
            "gray8",
            () =>
            {
                var d = Sq.Dec(Sq.Tga, Sq.TgaFile(3, 3, 1, 8, 0x20, [0, 128, 255]));
                f.Eq("gray8 format", PixelFormat.Gray8, d.Sink.Header!.Format);
                f.Eq("gray8 bytes", "0,128,255", string.Join(",", d.Sink.Data));
            }
        );
        f.Try(
            "gray16",
            () =>
            {
                var d = Sq.Dec(Sq.Tga, Sq.TgaFile(3, 2, 1, 16, 0x28, [10, 200, 20, 255]));
                f.Eq("gray16 format", PixelFormat.GrayAlpha8, d.Sink.Header!.Format);
                f.Eq("gray16 bytes", "10,200,20,255", string.Join(",", d.Sink.Data));
            }
        );
        byte[] cmap = Sq.Cat(Sq.Bgr(Sq.Red), Sq.Bgr(Sq.Green), Sq.Bgr(Sq.Blue));
        f.Try(
            "type 1",
            () =>
                f.Px(
                    "type 1",
                    [Sq.Red, Sq.Green, Sq.Blue, Sq.Red],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(1, 2, 2, 8, 0x20, [0, 1, 2, 0], cmap, 0, 3, 24)).Sink.Argb()
                )
        );
        f.Try(
            "type 1 first index 2",
            () =>
                f.Px(
                    "cmap first 2",
                    [Sq.Red, Sq.Green, Sq.Blue, Sq.Black],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(1, 2, 2, 8, 0x20, [2, 3, 4, 0], cmap, 2, 3, 24)).Sink.Argb()
                )
        );
        f.Try(
            "type 1 32-bit entries",
            () =>
                f.Px(
                    "cmap 32",
                    [0x80FF0000],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(1, 1, 1, 8, 0x20, [0], [0, 0, 255, 128], 0, 1, 32)).Sink.Argb()
                )
        );
        f.Try(
            "type 9",
            () =>
                f.Px(
                    "type 9",
                    [Sq.Green, Sq.Red],
                    Sq.Dec(Sq.Tga, Sq.TgaFile(9, 2, 1, 8, 0x20, [0x01, 1, 0], Sq.Cat(Sq.Bgr(Sq.Red), Sq.Bgr(Sq.Green)), 0, 2, 24))
                        .Sink.Argb()
                )
        );
        f.Try(
            "type 11",
            () =>
                f.Eq(
                    "type 11",
                    "127,127,127",
                    string.Join(",", Sq.Dec(Sq.Tga, Sq.TgaFile(11, 3, 1, 8, 0x20, [0x82, 0x7F])).Sink.Data)
                )
        );
        f.Try(
            "type 10 crossing a row",
            () =>
                f.Px(
                    "type 10",
                    [Sq.Red, Sq.Red, Sq.Red, Sq.Red, Sq.Green, Sq.Blue],
                    Sq.Dec(
                            Sq.Tga,
                            Sq.TgaFile(
                                10,
                                3,
                                2,
                                24,
                                0x20,
                                Sq.Cat([0x83], Sq.Bgr(Sq.Red), [0x01], Sq.Bgr(Sq.Green), Sq.Bgr(Sq.Blue))
                            )
                        )
                        .Sink.Argb()
                )
        );
        // Attributes type of the extension area.
        foreach (int type in new[] { 0, 1, 2, 3, 4 })
        {
            byte[] ext = new byte[495];
            ext[0] = 0xEF;
            ext[1] = 0x01;
            ext[494] = (byte)type;
            byte[] footer = Sq.Cat(new SqBw().U32(18 + 4).U32(0).ToArray(), Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0"));
            byte[] file = Sq.TgaFile(2, 1, 1, 32, 0x28, [10, 20, 30, 0x40], tail: Sq.Cat(ext, footer));
            uint want = type <= 2 ? 0xFF1E140Au : 0x401E140Au;
            f.Try($"attributes type {type}", () => f.Px($"attributes {type}", [want], Sq.Dec(Sq.Tga, file).Sink.Argb()));
        }
        f.Done();
    }

    // ===== A9 ================================================================================================================

    [Fact]
    public void a9_pnm_pam_and_pfm_decode_to_hand_computed_samples()
    {
        var f = new SqFails();
        void Bytes(string what, byte[] file, PixelFormat fmt, params int[] expected) =>
            f.Try(
                what,
                () =>
                {
                    var d = Sq.Dec(Sq.Pnm, file);
                    f.Eq(what + " format", fmt, d.Sink.Header!.Format);
                    f.Eq(what + " samples", string.Join(",", expected), string.Join(",", d.Sink.Data));
                }
            );
        void Words(string what, byte[] file, PixelFormat fmt, params int[] expected) =>
            f.Try(
                what,
                () =>
                {
                    var d = Sq.Dec(Sq.Pnm, file);
                    f.Eq(what + " format", fmt, d.Sink.Header!.Format);
                    f.Eq(what + " samples", string.Join(",", expected), string.Join(",", d.Sink.U16s()));
                }
            );
        Bytes("P1", Sq.Ascii("P1\n3 2\n1 0 1\n0 1 0\n"), PixelFormat.Gray8, 0, 255, 0, 255, 0, 255);
        Bytes("P1 packed", Sq.Ascii("P1\n3 2\n101\n010\n"), PixelFormat.Gray8, 0, 255, 0, 255, 0, 255);
        Bytes("P2", Sq.Ascii("P2\n3 1\n255\n0 100 255\n"), PixelFormat.Gray8, 0, 100, 255);
        Bytes("P3", Sq.Ascii("P3\n1 2\n255\n1 2 3\n4 5 6\n"), PixelFormat.Rgb8, 1, 2, 3, 4, 5, 6);
        Bytes("P4", Sq.Ascii("P4\n3 2\n", 0xA0, 0x40), PixelFormat.Gray8, 0, 255, 0, 255, 0, 255);
        Bytes("P5", Sq.Ascii("P5\n3 1\n255\n", 9, 8, 7), PixelFormat.Gray8, 9, 8, 7);
        Bytes("P6", Sq.Ascii("P6\n2 1\n255\n", 1, 2, 3, 4, 5, 6), PixelFormat.Rgb8, 1, 2, 3, 4, 5, 6);
        Bytes("maxval 1", Sq.Ascii("P2\n3 1\n1\n0 1 1\n"), PixelFormat.Gray8, 0, 255, 255);
        Bytes("maxval 15", Sq.Ascii("P2\n4 1\n15\n0 5 10 15\n"), PixelFormat.Gray8, 0, 85, 170, 255);
        Words("maxval 1023 plain", Sq.Ascii("P2\n3 1\n1023\n0 512 1023\n"), PixelFormat.Gray16, 0, 32800, 65535);
        Words("maxval 1023 raw", Sq.Ascii("P5\n2 1\n1023\n", 0x02, 0x00, 0x03, 0xFF), PixelFormat.Gray16, 32800, 65535);
        Words("maxval 65535", Sq.Ascii("P5\n2 1\n65535\n", 0x12, 0x34, 0xAB, 0xCD), PixelFormat.Gray16, 0x1234, 0xABCD);
        Words(
            "P6 16",
            Sq.Ascii("P6\n1 1\n65535\n", 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC),
            PixelFormat.Rgb16,
            0x1234,
            0x5678,
            0x9ABC
        );
        Bytes(
            "PAM 1",
            Sq.Ascii("P7\nWIDTH 2\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\nTUPLTYPE GRAYSCALE\nENDHDR\n", 5, 6),
            PixelFormat.Gray8,
            5,
            6
        );
        Bytes(
            "PAM bw",
            Sq.Ascii("P7\nWIDTH 2\nHEIGHT 1\nDEPTH 1\nMAXVAL 1\nTUPLTYPE BLACKANDWHITE\nENDHDR\n", 0, 1),
            PixelFormat.Gray8,
            0,
            255
        );
        Bytes(
            "PAM 2",
            Sq.Ascii("P7\nWIDTH 2\nHEIGHT 1\nDEPTH 2\nMAXVAL 255\nTUPLTYPE GRAYSCALE_ALPHA\nENDHDR\n", 10, 20, 30, 40),
            PixelFormat.GrayAlpha8,
            10,
            20,
            30,
            40
        );
        Bytes(
            "PAM 3",
            Sq.Ascii("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 3\nMAXVAL 255\nTUPLTYPE RGB\nENDHDR\n", 1, 2, 3),
            PixelFormat.Rgb8,
            1,
            2,
            3
        );
        Bytes(
            "PAM 4",
            Sq.Ascii("P7\nWIDTH 2\nHEIGHT 1\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n", 1, 2, 3, 4, 5, 6, 7, 8),
            PixelFormat.Rgba8,
            1,
            2,
            3,
            4,
            5,
            6,
            7,
            8
        );
        Words(
            "PAM 4 16-bit",
            Sq.Ascii("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", 0, 1, 0, 2, 0, 3, 0, 4),
            PixelFormat.Rgba16,
            1,
            2,
            3,
            4
        );

        byte[] LeFloats(params float[] v) => [.. v.SelectMany(BitConverter.GetBytes)];
        byte[] BeFloats(params float[] v) => [.. v.SelectMany(x => BitConverter.GetBytes(x).Reverse())];
        f.Try(
            "PF little-endian",
            () =>
            {
                // stored bottom row first: (0, .5, 1), (.25, .75, 2); then top row (3,4,5), (6,7,8)
                var d = Sq.Dec(Sq.Pnm, Sq.Ascii("PF\n2 2\n-1.0\n", LeFloats(0, .5f, 1, .25f, .75f, 2, 3, 4, 5, 6, 7, 8)));
                f.Eq("PF colour model", ColorModel.Rgb, d.Sink.Header!.Format.ColorModel);
                f.Eq("PF sample type", SampleType.Float32, d.Sink.Header!.Format.SampleType);
                f.Eq(
                    "PF samples",
                    "3,4,5,6,7,8,0,0.5,1,0.25,0.75,2",
                    string.Join(",", d.Sink.Floats().Select(x => x.ToString(CultureInfo.InvariantCulture)))
                );
            }
        );
        f.Try(
            "Pf big-endian",
            () =>
            {
                var d = Sq.Dec(Sq.Pnm, Sq.Ascii("Pf\n2 2\n1.0\n", BeFloats(1.5f, 2.5f, -3.25f, 4f)));
                f.Eq("Pf colour model", ColorModel.Gray, d.Sink.Header!.Format.ColorModel);
                f.Eq(
                    "Pf samples",
                    "-3.25,4,1.5,2.5",
                    string.Join(",", d.Sink.Floats().Select(x => x.ToString(CultureInfo.InvariantCulture)))
                );
            }
        );
        f.Try(
            "PFM scale magnitude is not applied",
            () =>
            {
                var d = Sq.Dec(Sq.Pnm, Sq.Ascii("Pf\n1 1\n-4.0\n", LeFloats(2f)));
                f.Eq("PFM scaled", "2", string.Join(",", d.Sink.Floats()));
            }
        );
        f.Done();
    }

    // ===== A10 ===============================================================================================================

    [Fact]
    public void a10_qoi_decodes_every_chunk_type_with_or_without_the_end_marker()
    {
        // pixels: RGBA (100,150,200,255); DIFF +1,-1,0; LUMA dg 10 dr 13 db 8; INDEX 7; RUN 2; RGB 1,2,3; RGBA 9,8,7,0
        byte[] chunks = [0xFF, 100, 150, 200, 255, 0x76, 0xAA, 0xB6, 0x07, 0xC1, 0xFE, 1, 2, 3, 0xFF, 9, 8, 7, 0];
        uint[] expected =
        [
            SqSink.Pack(255, 100, 150, 200),
            SqSink.Pack(255, 101, 149, 200),
            SqSink.Pack(255, 114, 159, 208),
            SqSink.Pack(255, 100, 150, 200),
            SqSink.Pack(255, 100, 150, 200),
            SqSink.Pack(255, 100, 150, 200),
            SqSink.Pack(255, 1, 2, 3),
            SqSink.Pack(0, 9, 8, 7),
        ];
        foreach (bool marker in new[] { true, false })
        {
            var d = Sq.Dec(Sq.Qoi, Sq.QoiFile(4, 2, 4, chunks, marker));
            Assert.Equal(PixelFormat.Rgba8, d.Sink.Header!.Format);
            Assert.Equal(expected, d.Sink.Argb());
            Assert.Empty(d.Info.Warnings);
        }
        var rgb = Sq.Dec(Sq.Qoi, Sq.QoiFile(4, 2, 3, chunks));
        Assert.Equal(PixelFormat.Rgb8, rgb.Sink.Header!.Format);
        Assert.Equal(expected.Select(p => p | 0xFF000000).ToArray(), rgb.Sink.Argb());
    }

    // ===== A11 ===============================================================================================================

    [Fact]
    public void a11_truncated_and_corrupt_pixel_data_is_recovered_with_one_warning()
    {
        var f = new SqFails();
        void Check(string what, SqDecoded d, string code, uint[] px)
        {
            f.Px(what + " pixels", px, d.Sink.Argb());
            f.Eq(what + " warning codes", code, string.Join(",", d.Codes));
            if (d.Info.Warnings.Count > 0 && !Regex.IsMatch(d.Info.Warnings[0].Message, @"\d"))
                f.Add(what, "the warning message names no offset: " + d.Info.Warnings[0].Message);
        }
        f.Try(
            "bmp truncated",
            () =>
                Check("bmp", Sq.Dec(Sq.Bmp, Sq.Bmp24x2(40)[..(54 + 8)]), "bmp.truncated", [Sq.Clear, Sq.Clear, Sq.Red, Sq.Green])
        );
        f.Try(
            "bmp corrupt rle",
            () =>
                Check(
                    "bmp rle",
                    Sq.Dec(Sq.Bmp, Sq.BmpFile(40, 1, 1, 8, 1, [0, 2, 0, 1, 1, 1, 0, 1], Sq.Pal(Sq.Black, Sq.Red), 2)),
                    "bmp.corrupt-rle",
                    [Sq.Clear]
                )
        );
        f.Try(
            "tga truncated",
            () =>
                Check(
                    "tga",
                    Sq.Dec(Sq.Tga, Sq.TgaFile(2, 2, 2, 24, 0x20, Sq.Cat(Sq.Bgr(Sq.Red), Sq.Bgr(Sq.Green)))),
                    "tga.truncated",
                    [Sq.Red, Sq.Green, Sq.Clear, Sq.Clear]
                )
        );
        f.Try(
            "tga corrupt rle",
            () =>
                Check(
                    "tga rle",
                    Sq.Dec(Sq.Tga, Sq.TgaFile(10, 2, 1, 24, 0x20, Sq.Cat([0x84], Sq.Bgr(Sq.Red)))),
                    "tga.corrupt-rle",
                    [Sq.Red, Sq.Red]
                )
        );
        f.Try(
            "pnm corrupt sample",
            () =>
                Check(
                    "pnm plain",
                    Sq.Dec(Sq.Pnm, Sq.Ascii("P2\n3 1\n255\n10 abc 30\n")),
                    "pnm.corrupt-sample",
                    [Sq.Pack(10), Sq.Pack(0), Sq.Pack(30)]
                )
        );
        f.Try(
            "pnm truncated",
            () =>
                Check(
                    "pnm raw",
                    Sq.Dec(Sq.Pnm, Sq.Ascii("P5\n2 2\n255\n", 1, 2, 3)),
                    "pnm.truncated",
                    [Sq.Pack(1), Sq.Pack(2), Sq.Pack(3), Sq.Pack(0)]
                )
        );
        f.Try(
            "qoi truncated",
            () =>
                Check(
                    "qoi",
                    Sq.Dec(Sq.Qoi, Sq.QoiFile(2, 2, 4, [0xFE, 10, 20, 30, 0xFE, 40, 50, 60], marker: false)),
                    "qoi.truncated",
                    [SqSink.Pack(255, 10, 20, 30), SqSink.Pack(255, 40, 50, 60), Sq.Clear, Sq.Clear]
                )
        );
        // Icons.
        f.Try(
            "ico truncated entry",
            () =>
            {
                byte[] entry = Sq.SolidIcoBmp(2, 2, 32, 0xFF3366CC);
                // rows: bottom row first; keep the 40-byte header and the first row (8 bytes) only.
                byte[] cut = entry[..(40 + 8)];
                var d = Sq.Dec(Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, cut)));
                f.Eq("ico truncated codes", "ico.truncated", string.Join(",", d.Codes));
                f.Px("ico truncated pixels", [Sq.Clear, Sq.Clear, 0xFF3366CC, 0xFF3366CC], d.Sink.Argb());
                f.Eq("ico message names entry 0", true, Regex.IsMatch(d.Info.Warnings[0].Message, @"\b0\b"));
            }
        );
        f.Try(
            "ico entry header outside the file",
            () =>
            {
                byte[] good = Sq.SolidIcoBmp(2, 2, 32, 0xFF3366CC);
                var bw = new SqBw().U16(0).U16(1).U16(2);
                bw.U8(2).U8(2).U8(0).U8(0).U16(1).U16(32).U32(good.Length).U32(6 + 32);
                bw.U8(2).U8(2).U8(0).U8(0).U16(1).U16(32).U32(40).U32(100_000);
                bw.Bytes(good);
                var d = Sq.Dec(Sq.Ico, bw.ToArray());
                f.Eq("ico drop codes", "ico.truncated", string.Join(",", d.Codes));
                f.Eq("ico drop message names entry 1", true, Regex.IsMatch(d.Info.Warnings[0].Message, @"\b1\b"));
                f.Px("ico drop pixels", [.. Enumerable.Repeat(0xFF3366CCu, 4)], d.Sink.Argb());
            }
        );
        f.Done();
    }

    // ===== A12 ===============================================================================================================

    private static void Refuses<T>(SqFails f, string what, IImageCodec c, byte[] file)
        where T : Exception
    {
        try
        {
            Sq.Dec(c, file);
            f.Add(what, $"decoded; expected {typeof(T).Name}");
        }
        catch (T) { }
        catch (Exception e)
        {
            f.Add(what, $"threw {e.GetType().Name} ({e.Message}); expected {typeof(T).Name}");
        }
    }

    [Fact]
    public void a12_a_cut_header_a_zero_size_or_a_bad_field_is_malformed_and_unsupported_inputs_are_refused_as_such()
    {
        var f = new SqFails();
        byte[] ok24 = Sq.Bmp24x2(40);
        // BMP
        Refuses<MalformedFileException>(f, "bmp cut header", Sq.Bmp, ok24[..30]);
        byte[] fullPalette = Sq.BmpFile(40, 2, 1, 8, 0, [0, 0, 0, 0], new byte[1024], 256);
        Refuses<MalformedFileException>(f, "bmp cut palette", Sq.Bmp, fullPalette[..(54 + 100)]);
        Refuses<MalformedFileException>(f, "bmp zero width", Sq.Bmp, Sq.BmpFile(40, 0, 2, 24, 0, new byte[8]));
        Refuses<MalformedFileException>(f, "bmp zero height", Sq.Bmp, Sq.BmpFile(40, 2, 0, 24, 0, new byte[8]));
        Refuses<MalformedFileException>(f, "bmp bits 3", Sq.Bmp, Sq.BmpFile(40, 2, 2, 3, 0, new byte[8]));
        foreach (int bad in new[] { 13, 14, 100, 125, 200 })
            Refuses<MalformedFileException>(f, $"bmp header size {bad}", Sq.Bmp, Sq.BmpFile(bad, 2, 2, 24, 0, new byte[16]));
        foreach (var (comp, bits) in new[] { (3, 8), (3, 24), (4, 8), (4, 1), (5, 8), (5, 24), (6, 8), (6, 24), (7, 24) })
            Refuses<MalformedFileException>(
                f,
                $"bmp(64) comp {comp} bits {bits}",
                Sq.Bmp,
                Sq.BmpFile(64, 2, 1, bits, comp, new byte[16])
            );
        Refuses<UnsupportedFormatException>(
            f,
            "bmp(64) huffman 1D",
            Sq.Bmp,
            Sq.BmpFile(64, 8, 1, 1, 3, new byte[16], Sq.Pal(Sq.Black, Sq.White), 2)
        );
        // ICO
        byte[] good = Sq.SolidIcoBmp(2, 2, 32, Sq.Red);
        Refuses<MalformedFileException>(f, "ico cut header", Sq.Ico, new byte[] { 0, 0, 1, 0, 1 });
        Refuses<MalformedFileException>(f, "ico cut directory", Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, good))[..12]);
        Refuses<MalformedFileException>(f, "ico no usable entry", Sq.Ico, Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, new byte[60])));
        byte[] png = Sq.PngOf(4, 4, Sq.Red);
        Refuses<MalformedFileException>(
            f,
            "ico truncated png only entry",
            Sq.Ico,
            Sq.IcoFile(1, new Sq.IEntry(4, 4, 32, png[..^20]))[..^0]
        );
        byte[] cutPng = Sq.IcoFile(1, new Sq.IEntry(4, 4, 32, png));
        Refuses<MalformedFileException>(f, "ico png cut by the file end", Sq.Ico, cutPng[..^20]);
        // TGA
        Refuses<MalformedFileException>(f, "tga cut header", Sq.Tga, new byte[10]);
        Refuses<MalformedFileException>(f, "tga zero width", Sq.Tga, Sq.TgaFile(2, 0, 2, 24, 0x20, new byte[12]));
        Refuses<MalformedFileException>(f, "tga zero height", Sq.Tga, Sq.TgaFile(2, 2, 0, 24, 0x20, new byte[12]));
        Refuses<MalformedFileException>(f, "tga depth 12", Sq.Tga, Sq.TgaFile(2, 1, 1, 12, 0x20, new byte[4]));
        Refuses<MalformedFileException>(
            f,
            "tga cut colour map",
            Sq.Tga,
            Sq.TgaFile(1, 1, 1, 8, 0x20, [0], new byte[3], 0, 5, 24)
        );
        Refuses<MalformedFileException>(f, "tga mapped without map", Sq.Tga, Sq.TgaFile(1, 1, 1, 8, 0x20, [0]));
        Refuses<MalformedFileException>(f, "tga type 5", Sq.Tga, Sq.TgaFile(5, 1, 1, 24, 0x20, new byte[3]));
        Refuses<UnsupportedFormatException>(f, "tga interleave", Sq.Tga, Sq.TgaFile(2, 1, 1, 24, 0x60, new byte[3]));
        // PNM
        Refuses<MalformedFileException>(f, "pnm cut header", Sq.Pnm, Sq.Ascii("P5\n3"));
        Refuses<MalformedFileException>(f, "pnm zero width", Sq.Pnm, Sq.Ascii("P5\n0 3\n255\n"));
        Refuses<MalformedFileException>(f, "pnm maxval 0", Sq.Pnm, Sq.Ascii("P5\n1 1\n0\n", 0));
        Refuses<MalformedFileException>(f, "pnm maxval 65536", Sq.Pnm, Sq.Ascii("P5\n1 1\n65536\n", 0, 0));
        Refuses<MalformedFileException>(f, "pnm negative", Sq.Pnm, Sq.Ascii("P5\n-1 1\n255\n", 0));
        Refuses<MalformedFileException>(f, "pfm scale zero", Sq.Pnm, Sq.Ascii("Pf\n1 1\n0\n", 0, 0, 0, 0));
        Refuses<MalformedFileException>(
            f,
            "pam missing endhdr",
            Sq.Pnm,
            Sq.Ascii("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 1\nMAXVAL 255\n")
        );
        Refuses<UnsupportedFormatException>(
            f,
            "pam depth 5",
            Sq.Pnm,
            Sq.Ascii("P7\nWIDTH 1\nHEIGHT 1\nDEPTH 5\nMAXVAL 255\nTUPLTYPE X\nENDHDR\n", 1, 2, 3, 4, 5)
        );
        // QOI
        Refuses<MalformedFileException>(f, "qoi cut header", Sq.Qoi, Sq.QoiFile(1, 1, 4, [])[..10]);
        Refuses<MalformedFileException>(f, "qoi zero width", Sq.Qoi, Sq.QoiFile(0, 1, 4, [0xC0]));
        Refuses<MalformedFileException>(f, "qoi channels 2", Sq.Qoi, Sq.QoiFile(1, 1, 2, [0xC0]));
        Refuses<MalformedFileException>(f, "qoi channels 5", Sq.Qoi, Sq.QoiFile(1, 1, 5, [0xC0]));
        Refuses<MalformedFileException>(f, "qoi colourspace 2", Sq.Qoi, Sq.QoiFile(1, 1, 4, [0xC0], colorspace: 2));
        f.Done();
    }

    // ===== A13 ===============================================================================================================

    private static byte[] FileOf(string codec, int w, int h) =>
        codec switch
        {
            "bmp" => Sq.BmpFile(40, w, h, 24, 0, []),
            "ico" => Sq.IcoFile(
                1,
                new Sq.IEntry(
                    Math.Min(w, 255),
                    Math.Min(h, 255),
                    32,
                    Sq.Cat(
                        new SqBw().U32(40).U32(w).U32(h * 2).U16(1).U16(32).U32(0).U32(0).U32(0).U32(0).U32(0).U32(0).ToArray()
                    )
                )
            ),
            "tga" => Sq.TgaFile(2, w, h, 24, 0x20, []),
            "pnm" => Sq.Ascii($"P5\n{w} {h}\n255\n"),
            _ => Sq.QoiFile(w, h, 4, [0xC0], marker: false),
        };

    private static IImageCodec CodecOf(string codec) =>
        codec switch
        {
            "bmp" => Sq.Bmp,
            "ico" => Sq.Ico,
            "tga" => Sq.Tga,
            "pnm" => Sq.Pnm,
            _ => Sq.Qoi,
        };

    [Fact]
    public void a13_limits_throw_before_any_allocation_sized_by_the_offending_value()
    {
        var f = new SqFails();
        foreach (string codec in new[] { "bmp", "ico", "tga", "pnm", "qoi" })
        {
            var c = CodecOf(codec);
            foreach (
                var (what, w, h, limits) in new (string, int, int, DecodeLimits)[]
                {
                    ("width", 20_000, 1, new DecodeLimits { MaxWidth = 64 }),
                    ("height", 1, 20_000, new DecodeLimits { MaxHeight = 64 }),
                    ("pixels", 30_000, 30_000, new DecodeLimits { MaxPixels = 1_000_000 }),
                    ("bytes", 16, 16, new DecodeLimits { MaxDecompressedBytes = 100 }),
                }
            )
            {
                byte[] file = FileOf(codec, w, h);
                var (ex, largest) = Sq.Probe(() => Sq.Dec(c, file, new DecodeRequest { Limits = limits }));
                if (ex is not ImageLimitExceededException)
                    f.Add($"{codec} {what}", ex is null ? "decoded" : $"threw {ex.GetType().Name}: {ex.Message}");
                if (largest > 1_000_000)
                    f.Add($"{codec} {what}", $"an allocation of {largest} bytes was requested first");
            }
        }
        // Icon entry count past MaxFrames, declared far past the file.
        byte[] huge = new SqBw().U16(0).U16(1).U16(60_000).Zeros(16).ToArray();
        var (e2, l2) = Sq.Probe(() => Sq.Dec(Sq.Ico, huge, new DecodeRequest { Limits = new DecodeLimits { MaxFrames = 100 } }));
        if (e2 is not ImageLimitExceededException)
            f.Add("ico frames", e2 is null ? "decoded" : $"threw {e2.GetType().Name}");
        if (l2 > 100_000)
            f.Add("ico frames", $"allocated {l2} before the check");
        f.Done();
    }

    [Fact]
    public void a13_a_thousand_entries_over_one_payload_keep_only_the_entries_the_file_can_hold()
    {
        byte[] png = Sq.PngOf(8, 8, Sq.Red);
        const int count = 1000;
        var bw = new SqBw().U16(0).U16(1).U16(count);
        int payloadOffset = 6 + (16 * count);
        for (int i = 0; i < count; i++)
            bw.U8(8).U8(8).U8(0).U8(0).U16(1).U16(32).U32(png.Length).U32(payloadOffset);
        bw.Bytes(png);
        byte[] file = bw.ToArray();
        int kept = file.Length / png.Length;
        Assert.True(kept < count && kept > 0);

        using (var s = Sq.Src(file))
        {
            var dir = IconDirectory.Read(s, DecodeLimits.Default, Ct);
            Assert.Equal(count, dir.Entries.Count);
            Assert.Equal(kept, dir.Entries.Count(e => e.Frame >= 0));
        }
        var d = Sq.Ident(Sq.Ico, file);
        Assert.Equal(kept, d.FrameCount);
        Assert.Equal(count - kept, d.Warnings.Count(w => w.Code == "ico.corrupt-entry"));

        var spy = new SqSpy(file);
        Sq.Ico.Identify(spy, DecodeLimits.Default, Ct);
        var inPayload = spy.Reads.Where(r => r.Offset >= payloadOffset).ToList();
        Assert.All(inPayload, r => Assert.True(r.Count <= 33, $"a read of {r.Count} bytes at {r.Offset}"));
        Assert.True(inPayload.Sum(r => (long)r.Count) <= 33L * count);
    }

    // ===== A15 ===============================================================================================================

    // Cancels the token at the atCall-th check of the named loop and requires the operation to end there: with an
    // OperationCanceledException, before any later check point is passed (the hook sees none).
    private static void CancelsAt(SqFails f, string what, string id, Action<CancellationToken> op, int atCall = 1)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int calls = 0,
            after = 0;
        bool cancelled = false;
        CodecCheckpoints.Hook = (name, position) =>
        {
            if (cancelled)
                after++;
            if (name == id && ++calls == atCall)
            {
                cancelled = true;
                cts.Cancel();
            }
        };
        try
        {
            op(cts.Token);
            f.Add(
                what,
                $"completed although the token was cancelled at check {atCall} of {id} (the loop was checked {calls} times)"
            );
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            f.Add(what, $"threw {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        if (calls < atCall)
            f.Add(what, $"the loop {id} was checked only {calls} times");
        if (after > 0)
            f.Add(what, $"{after} check points were passed after the cancel");
    }

    private static void DecodeWith(IImageCodec c, byte[] file, CancellationToken ct)
    {
        using var s = Sq.Src(file);
        c.DecodeFrames(s, new DecodeRequest(), new SqFrames(), ct);
    }

    private static void EncodeWith(IImageCodec c, EncoderOptions o, CancellationToken ct, params PixelBuffer[] frames)
    {
        using var ms = new MemoryStream();
        c.Encode([.. frames.Select(b => new EncodeFrame(b))], ms, o, ct);
    }

    [Fact]
    public void a15_a_cancelled_token_ends_every_decoder_loop_at_its_next_check_point()
    {
        var f = new SqFails();
        // BMP: bands; RLE first pass (4 MiB that paints no row); RLE per-band re-walk.
        CancelsAt(
            f,
            "bmp band",
            "bmp.band",
            ct => DecodeWith(Sq.Bmp, Sq.BmpFile(40, 16, 700, 24, 0, new byte[16 * 3 * 700]), ct)
        );
        int n = 4 * 1024 * 1024;
        var noOps = new byte[n + 2];
        for (int i = 0; i + 3 < n; i += 4)
            (noOps[i], noOps[i + 1], noOps[i + 2], noOps[i + 3]) = (0, 2, 0, 0);
        noOps[n + 1] = 1;
        byte[] rleScan = Sq.BmpFile(40, 16, 600, 8, 1, noOps, Sq.Pal(Sq.Black, Sq.Red), 2);
        CancelsAt(f, "bmp rle first pass", "bmp.rle-scan", ct => DecodeWith(Sq.Bmp, rleScan, ct));
        var rows = new List<byte>();
        for (int i = 0; i < 2_621_440; i += 4)
            rows.AddRange([0, 2, 0, 0]);
        for (int y = 0; y < 700; y++)
            rows.AddRange([16, 1, 0, 0]);
        rows.AddRange([0, 1]);
        byte[] rleBands = Sq.BmpFile(40, 16, 700, 8, 1, [.. rows], Sq.Pal(Sq.Black, Sq.Red), 2);
        CancelsAt(f, "bmp rle band", "bmp.rle-band", ct => DecodeWith(Sq.Bmp, rleBands, ct));
        // ICO: one check per directory entry.
        byte[] three = Sq.IcoFile(
            1,
            new Sq.IEntry(4, 4, 32, Sq.SolidIcoBmp(4, 4, 32, Sq.Red)),
            new Sq.IEntry(8, 8, 32, Sq.SolidIcoBmp(8, 8, 32, Sq.Green)),
            new Sq.IEntry(16, 16, 32, Sq.SolidIcoBmp(16, 16, 32, Sq.Blue))
        );
        CancelsAt(f, "ico entry", "ico.entry", ct => DecodeWith(Sq.Ico, three, ct));
        // TGA: bands; bottom-up RLE first pass over 3 MiB of run packets.
        CancelsAt(
            f,
            "tga band",
            "tga.band",
            ct => DecodeWith(Sq.Tga, Sq.TgaFile(2, 16, 700, 24, 0x20, new byte[16 * 3 * 700]), ct)
        );
        int packets = 3 * 1024 * 1024 / 4;
        var rle = new byte[packets * 4];
        for (int i = 0; i < packets; i++)
            (rle[i * 4], rle[(i * 4) + 1], rle[(i * 4) + 2], rle[(i * 4) + 3]) = (0xFF, 1, 2, 3);
        byte[] tgaScan = Sq.TgaFile(10, 8192, packets / 64, 24, 0x00, rle);
        CancelsAt(f, "tga rle first pass", "tga.rle-scan", ct => DecodeWith(Sq.Tga, tgaScan, ct));
        // PNM: header check, bands, plain tokens.
        CancelsAt(f, "pnm header", "pnm.header", ct => DecodeWith(Sq.Pnm, Sq.Ascii("P5\n16 700\n255\n", new byte[16 * 700]), ct));
        CancelsAt(f, "pnm band", "pnm.band", ct => DecodeWith(Sq.Pnm, Sq.Ascii("P5\n16 700\n255\n", new byte[16 * 700]), ct));
        byte[] plain = Sq.Ascii("P2\n1250 1000\n255\n" + string.Concat(Enumerable.Repeat("7 ", 1250 * 1000)));
        CancelsAt(f, "pnm plain tokens", "pnm.token", ct => DecodeWith(Sq.Pnm, plain, ct));
        // QOI: bands; chunk stream.
        CancelsAt(
            f,
            "qoi band",
            "qoi.band",
            ct => DecodeWith(Sq.Qoi, Sq.QoiFile(16, 700, 4, [.. Enumerable.Repeat((byte)0xFD, 200)], marker: false), ct)
        );
        var chunks = new byte[2_700_000];
        for (int i = 0; i < chunks.Length; i += 4)
            (chunks[i], chunks[i + 1], chunks[i + 2], chunks[i + 3]) = (0xFE, (byte)i, (byte)(i >> 8), (byte)(i >> 16));
        CancelsAt(f, "qoi chunks", "qoi.run", ct => DecodeWith(Sq.Qoi, Sq.QoiFile(1024, 660, 3, chunks, marker: false), ct));
        f.Done();
    }

    [Fact]
    public void a15_a_cancelled_token_ends_every_encoder_band_at_its_next_check_point()
    {
        var f = new SqFails();
        var px = new uint[16 * 700];
        for (int i = 0; i < px.Length; i++)
            px[i] = SqSink.Pack(255, i & 255, (i >> 3) & 255, 7);
        using var color = Sq.Buf(16, 700, px);
        using var gray = Sq.Buf(16, 700, px, PixelFormat.Gray8);
        using var small = Sq.Buf(64, 64, [.. Enumerable.Repeat(0xFF336699u, 64 * 64)]);
        CancelsAt(
            f,
            "bmp rgb24",
            "bmp.encode-band",
            ct => EncodeWith(Sq.Bmp, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }, ct, color)
        );
        CancelsAt(
            f,
            "bmp indexed4",
            "bmp.encode-band",
            ct => EncodeWith(Sq.Bmp, new BmpEncoderOptions { Depth = BmpDepth.Indexed4 }, ct, color)
        );
        CancelsAt(
            f,
            "bmp indexed8 rle",
            "bmp.encode-band",
            ct => EncodeWith(Sq.Bmp, new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Rle = true }, ct, color)
        );
        CancelsAt(
            f,
            "ico",
            "ico.encode-band",
            ct => EncodeWith(Sq.Ico, new IcoEncoderOptions { PngThreshold = null }, ct, small, small)
        );
        CancelsAt(f, "tga", "tga.encode-band", ct => EncodeWith(Sq.Tga, new TgaEncoderOptions(), ct, color));
        CancelsAt(f, "tga rle", "tga.encode-band", ct => EncodeWith(Sq.Tga, new TgaEncoderOptions { Rle = true }, ct, color));
        CancelsAt(f, "pnm raw", "pnm.encode-band", ct => EncodeWith(Sq.Pnm, new PnmEncoderOptions(), ct, gray));
        CancelsAt(
            f,
            "pnm plain",
            "pnm.encode-band",
            ct => EncodeWith(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pgm, Plain = true }, ct, gray)
        );
        CancelsAt(f, "qoi", "qoi.encode-band", ct => EncodeWith(Sq.Qoi, new QoiEncoderOptions(), ct, color));
        f.Done();
    }

    // ===== A16 ===============================================================================================================

    [Fact]
    public void a16_damaged_inputs_fail_only_with_the_three_typed_exceptions()
    {
        var f = new SqFails();
        var limits = new DecodeLimits
        {
            MaxPixels = 4_000_000,
            MaxDecompressedBytes = 64_000_000,
            MaxFrames = 64,
        };
        var rng = new Random(20261208);
        int runs = 0;
        foreach (var r in Sq.Rows(DecodeCorpora))
        {
            byte[] file = File.ReadAllBytes(r.Path);
            if (file.Length > 200_000 || file.Length < 16)
                continue;
            var codec = Sq.Reg.Codecs.FirstOrDefault(c => c.Format.Extensions.Contains(Sq.Hint(r.Path).ToLowerInvariant()));
            if (codec is null)
                continue;
            var variants = new List<byte[]> { file };
            foreach (int cut in new[] { 1, 5, 12, 17, 18, 26, 40, 54 })
                if (cut < file.Length)
                    variants.Add(file[..cut]);
            for (int i = 1; i <= 6 && file.Length > 8; i++)
                variants.Add(file[..(file.Length * i / 7)]);
            for (int i = 0; i < 12; i++)
            {
                byte[] m = (byte[])file.Clone();
                int flips = 1 + (i % 3);
                for (int k = 0; k < flips; k++)
                    m[rng.Next(Math.Min(m.Length, i < 8 ? 64 : m.Length))] ^= (byte)(1 << rng.Next(8));
                variants.Add(m);
            }
            foreach (byte[] v in variants)
            {
                runs++;
                try
                {
                    using var s1 = Sq.Src(v);
                    codec.Identify(s1, limits, Ct);
                }
                catch (Exception e) when (Sq.Typed(e)) { }
                catch (Exception e)
                {
                    f.Add($"{r.Corpus}/{r.Id} identify", $"{e.GetType().Name}: {e.Message}");
                }
                try
                {
                    using var s2 = Sq.Src(v);
                    codec.DecodeFrames(s2, new DecodeRequest { Limits = limits }, new SqFrames(), Ct);
                }
                catch (Exception e) when (Sq.Typed(e)) { }
                catch (Exception e)
                {
                    f.Add($"{r.Corpus}/{r.Id} decode", $"{e.GetType().Name}: {e.Message}");
                }
            }
        }
        Assert.True(runs > 3000, $"{runs} runs");
        f.Done();
    }

    // ===== A17, A35 ==========================================================================================================

    [Fact]
    public void a17_the_default_registry_detects_each_format_from_content()
    {
        var f = new SqFails();
        void Detect(string what, byte[] file, string? hint, string? expected) =>
            f.Try(
                what,
                () =>
                {
                    using var s = Sq.Src(file);
                    f.Eq(what, expected, Sq.Reg.Detect(s, hint)?.Id);
                }
            );
        Detect("bmp", Sq.Bmp24x2(40), null, "bmp");
        Detect("ico", Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, Sq.SolidIcoBmp(2, 2, 32, Sq.Red))), null, "ico");
        Detect("cur", Sq.IcoFile(2, new Sq.IEntry(2, 2, 32, Sq.SolidIcoBmp(2, 2, 32, Sq.Red))), null, "cur");
        Detect("qoi", Sq.QoiFile(1, 1, 4, [0xC0]), null, "qoi");
        foreach (string magic in new[] { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "PF", "Pf" })
            Detect(magic, Sq.Ascii(magic + "\n1 1\n255\n", 0, 0, 0), null, "pnm");
        byte[] tga = Sq.TgaFile(2, 2, 2, 24, 0x20, new byte[12]);
        Detect("tga with .tga", tga, ".tga", "tga");
        Detect("tga with .icb", tga, ".icb", "tga");
        Detect("tga with .vst", tga, ".vst", "tga");
        Detect("tga without a hint", tga, null, null);
        Detect("tga with a wrong hint", tga, ".bmp", null);
        f.Done();
    }

    [Fact]
    public void a35_each_codec_declares_its_format_and_is_found_by_id()
    {
        var f = new SqFails();
        (IImageCodec, string, string[], string[])[] table =
        [
            (Sq.Bmp, "bmp", [".bmp", ".dib"], ["image/bmp"]),
            (Sq.Ico, "ico", [".ico"], ["image/vnd.microsoft.icon", "image/x-icon"]),
            (Sq.Cur, "cur", [".cur"], ["image/x-win-bitmap"]),
            (Sq.Tga, "tga", [".tga", ".icb", ".vda", ".vst"], ["image/x-tga", "image/x-targa"]),
            (
                Sq.Pnm,
                "pnm",
                [".pnm", ".pbm", ".pgm", ".ppm", ".pam", ".pfm"],
                [
                    "image/x-portable-anymap",
                    "image/x-portable-bitmap",
                    "image/x-portable-graymap",
                    "image/x-portable-pixmap",
                    "image/x-portable-arbitrarymap",
                    "image/x-portable-floatmap",
                ]
            ),
            (Sq.Qoi, "qoi", [".qoi"], ["image/qoi"]),
        ];
        foreach (var (codec, id, ext, mime) in table)
        {
            f.Eq(id + " id", id, codec.Format.Id);
            f.Eq(id + " extensions", string.Join(",", ext.Order()), string.Join(",", codec.Format.Extensions.Order()));
            f.Eq(id + " mime", string.Join(",", mime.Order()), string.Join(",", codec.Format.MimeTypes.Order()));
            f.Eq(id + " found by id", id, Sq.Reg.Find(id, CodecCapabilities.Decode | CodecCapabilities.Encode)?.Format.Id);
            f.Eq(
                id + " capabilities",
                true,
                codec.Capabilities.HasFlag(CodecCapabilities.Decode) && codec.Capabilities.HasFlag(CodecCapabilities.Encode)
            );
            foreach (string e in ext)
                f.Eq(
                    $"{id} registry holds a codec for {e}",
                    true,
                    Sq.Reg.Codecs.Any(c => c.Format.Id == id && c.Format.Extensions.Contains(e))
                );
        }
        f.Eq(
            "ico multiframe",
            true,
            Sq.Ico.Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode | CodecCapabilities.MultiFrameEncode)
        );
        f.Eq(
            "cur multiframe",
            true,
            Sq.Cur.Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode | CodecCapabilities.MultiFrameEncode)
        );
        f.Done();
    }

    // ===== A18 ===============================================================================================================

    private static uint[] Pattern(int w, int h, int colors, bool alpha = false)
    {
        uint[] palette =
        [
            Sq.Red,
            Sq.Green,
            Sq.Blue,
            Sq.White,
            Sq.Black,
            0xFF808000,
            0xFF008080,
            0xFF800080,
            0xFFC0C0C0,
            0xFF123456,
            0xFF654321,
            0xFFABCDEF,
            0xFF0F0F0F,
            0xFFF0F0F0,
            0xFF111111,
            0xFF222222,
        ];
        var o = new uint[w * h];
        for (int i = 0; i < o.Length; i++)
        {
            uint c = palette[((i * 7) + (i / w)) % Math.Min(colors, palette.Length)];
            if (colors > 16)
                c = SqSink.Pack(255, i * 5 & 255, (i / w) * 11 & 255, (i * 3) & 255);
            if (alpha)
                c =
                    (c & 0x00FFFFFF)
                    | (uint)(
                        (
                            i % 3 == 0 ? 0x80
                            : i % 3 == 1 ? 0x00
                            : 0xFF
                        ) << 24
                    );
            o[i] = c;
        }
        return o;
    }

    [Fact]
    public void a18_bmp_encodes_decode_back_at_every_depth()
    {
        var f = new SqFails();
        uint[] opaque = Pattern(7, 5, 4);
        uint[] withAlpha = Pattern(7, 5, 4, alpha: true);
        uint[] two = Pattern(9, 3, 2),
            sixteen = Pattern(9, 5, 16);
        void RoundTrip(string what, BmpEncoderOptions o, uint[] input, int w, int h, uint[]? expected = null) =>
            f.Try(
                what,
                () =>
                {
                    using var buf = Sq.Buf(w, h, input);
                    byte[] file = Sq.Enc(Sq.Bmp, o, buf);
                    var d = Sq.Dec(Sq.Bmp, file);
                    f.Px(what, expected ?? input, d.Sink.Argb());
                    f.Eq(what + " warnings", 0, d.Info.Warnings.Count);
                }
            );
        RoundTrip("Rgb24", new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }, opaque, 7, 5);
        RoundTrip("Argb32", new BmpEncoderOptions { Depth = BmpDepth.Argb32 }, withAlpha, 7, 5);
        RoundTrip(
            "Argb32 fully transparent",
            new BmpEncoderOptions { Depth = BmpDepth.Argb32 },
            [.. Enumerable.Repeat(0x00123456u, 6)],
            3,
            2
        );
        RoundTrip("Indexed1", new BmpEncoderOptions { Depth = BmpDepth.Indexed1 }, two, 9, 3);
        RoundTrip("Indexed4", new BmpEncoderOptions { Depth = BmpDepth.Indexed4 }, sixteen, 9, 5);
        RoundTrip("Indexed8", new BmpEncoderOptions { Depth = BmpDepth.Indexed8 }, sixteen, 9, 5);
        RoundTrip("Indexed4 rle", new BmpEncoderOptions { Depth = BmpDepth.Indexed4, Rle = true }, sixteen, 9, 5);
        RoundTrip("Indexed8 rle", new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Rle = true }, sixteen, 9, 5);
        RoundTrip(
            "Indexed8 rle runs",
            new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Rle = true },
            [.. Enumerable.Repeat(Sq.Red, 40), .. Enumerable.Repeat(Sq.Blue, 40)],
            10,
            8
        );
        RoundTrip("Rgb555", new BmpEncoderOptions { Depth = BmpDepth.Rgb555 }, [Sq.Red, Sq.Green, Sq.Blue, 0xFF848484], 2, 2);
        RoundTrip("Rgb565", new BmpEncoderOptions { Depth = BmpDepth.Rgb565 }, [Sq.Red, Sq.Green, Sq.Blue, 0xFF848284], 2, 2);
        f.Try(
            "Indexed1 of 3 colours is reduced",
            () =>
            {
                uint[] three = [Sq.Red, Sq.Green, Sq.Blue, Sq.Red, Sq.Green, Sq.Blue];
                using var buf = Sq.Buf(3, 2, three);
                var d = Sq.Dec(
                    Sq.Bmp,
                    Sq.Enc(
                        Sq.Bmp,
                        new BmpEncoderOptions { Depth = BmpDepth.Indexed1, Dither = PaletteDither.FloydSteinberg },
                        buf
                    )
                );
                f.Eq("distinct colours", true, d.Sink.Argb().Distinct().Count() <= 2);
            }
        );
        f.Try(
            "Indexed8 of 257 colours is reduced to 256",
            () =>
            {
                var px = new uint[257];
                for (int i = 0; i < 257; i++)
                    px[i] = SqSink.Pack(255, i & 255, i >> 1, 3);
                using var buf = Sq.Buf(257, 1, px);
                var d = Sq.Dec(
                    Sq.Bmp,
                    Sq.Enc(Sq.Bmp, new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Quantizer = PaletteQuantizer.Wu }, buf)
                );
                f.Eq("distinct colours", true, d.Sink.Argb().Distinct().Count() <= 256);
            }
        );
        // Auto and the header sizes.
        void Header(string what, BmpEncoderOptions o, uint[] input, uint size, int bits, uint comp)
        {
            using var buf = Sq.Buf(7, 5, input);
            byte[] file = Sq.Enc(Sq.Bmp, o, buf);
            f.Eq(what + " header size", size, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(14)));
            f.Eq(what + " bits", bits, (int)BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(28)));
            f.Eq(what + " compression", comp, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(30)));
        }
        Header("Auto opaque", new BmpEncoderOptions(), opaque, 40, 24, 0);
        Header("Auto alpha", new BmpEncoderOptions(), withAlpha, 108, 32, 3);
        Header("Rgb555", new BmpEncoderOptions { Depth = BmpDepth.Rgb555 }, opaque, 40, 16, 0);
        Header("Rgb565", new BmpEncoderOptions { Depth = BmpDepth.Rgb565 }, opaque, 40, 16, 3);
        Header("Indexed8", new BmpEncoderOptions { Depth = BmpDepth.Indexed8 }, opaque, 40, 8, 0);
        Header("Indexed4 rle", new BmpEncoderOptions { Depth = BmpDepth.Indexed4, Rle = true }, opaque, 40, 4, 2);
        Header("Indexed8 rle", new BmpEncoderOptions { Depth = BmpDepth.Indexed8, Rle = true }, opaque, 40, 8, 1);
        Header("icc", new BmpEncoderOptions { Metadata = new ImageMetadata(IccProfile: [1, 2, 3, 4]) }, opaque, 124, 24, 0);
        // bottom-up rows
        f.Try(
            "bottom-up",
            () =>
            {
                using var buf = Sq.Buf(1, 2, [Sq.Red, Sq.Blue]);
                byte[] file = Sq.Enc(Sq.Bmp, new BmpEncoderOptions { Depth = BmpDepth.Rgb24 }, buf);
                f.Eq("height positive", 2, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(22)));
                f.Eq("first stored row is the bottom row", "255,0,0", string.Join(",", file[54..57]));
            }
        );
        f.Done();
    }

    // ===== A19 ===============================================================================================================

    [Fact]
    public void a19_ico_and_cur_encodes_write_entries_in_order_and_decode_back_exactly()
    {
        var f = new SqFails();
        int[] sizes = [16, 32, 48, 256];
        var bufs = sizes.Select(s => Sq.Buf(s, s, [.. Pattern(s, s, 4, alpha: true)])).ToArray();
        try
        {
            foreach (int? threshold in new int?[] { 256, 32, null })
            {
                byte[] file = Sq.Enc(Sq.Ico, new IcoEncoderOptions { PngThreshold = threshold }, bufs);
                f.Eq("type word", 1, (int)BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(2)));
                f.Eq("count", 4, (int)BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4)));
                for (int i = 0; i < 4; i++)
                {
                    int w = file[6 + (16 * i)] == 0 ? 256 : file[6 + (16 * i)];
                    f.Eq($"t{threshold} entry {i} width", sizes[i], w);
                    uint offset = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(6 + (16 * i) + 12));
                    bool png = file.AsSpan((int)offset, 4).SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47]);
                    f.Eq($"t{threshold} entry {i} is png", threshold is { } t && sizes[i] >= t, png);
                    if (!png)
                        f.Eq(
                            $"t{threshold} entry {i} bmp header",
                            40u,
                            BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)offset))
                        );
                }
                using var s = Sq.Src(file);
                var dir = IconDirectory.Read(s, DecodeLimits.Default, Ct);
                var (_, frames) = Sq.DecFrames(Sq.Ico, file);
                for (int i = 0; i < 4; i++)
                {
                    uint[] got = frames.Sinks[dir.Entries[i].Frame].Argb();
                    // alpha 0 pixels may lose their colour: compare alpha-aware.
                    uint[] want = Sq.ArgbOf(bufs[i]).Select(p => p >> 24 == 0 ? 0u : p).ToArray();
                    f.Px($"t{threshold} frame {i}", want, got.Select(p => p >> 24 == 0 ? 0u : p).ToArray());
                }
            }

            int[] hot = [1, 5, 10, 100];
            var spots = hot.Select(h => new PointI(h, h + 1)).ToArray();
            byte[] cur = Sq.Enc(Sq.Cur, new CurEncoderOptions { Hotspots = spots }, bufs);
            f.Eq("cur type word", 2, (int)BinaryPrimitives.ReadUInt16LittleEndian(cur.AsSpan(2)));
            for (int i = 0; i < 4; i++)
            {
                f.Eq($"hotspot x {i}", hot[i], (int)BinaryPrimitives.ReadUInt16LittleEndian(cur.AsSpan(6 + (16 * i) + 4)));
                f.Eq($"hotspot y {i}", hot[i] + 1, (int)BinaryPrimitives.ReadUInt16LittleEndian(cur.AsSpan(6 + (16 * i) + 6)));
            }
            using var cs = Sq.Src(cur);
            var cdir = IconDirectory.Read(cs, DecodeLimits.Default, Ct);
            f.Eq("cur hotspots", string.Join(",", spots), string.Join(",", cdir.Entries.Select(e => e.Hotspot)));
        }
        finally
        {
            foreach (var b in bufs)
                b.Dispose();
        }
        f.Done();
    }

    // ===== A20 ===============================================================================================================

    [Fact]
    public void a20_tga_and_pnm_encodes_decode_back_exactly_on_every_lossless_path()
    {
        var f = new SqFails();
        uint[] opaque = Pattern(9, 4, 4);
        uint[] alpha = Pattern(9, 4, 4, alpha: true);
        foreach (bool rle in new[] { false, true })
        foreach (bool bottomUp in new[] { false, true })
        {
            string tag = $"rle={rle} bottomUp={bottomUp}";
            void Tga(string what, TgaKind kind, uint[] input, PixelFormat fmt, uint[]? expected = null) =>
                f.Try(
                    $"{what} {tag}",
                    () =>
                    {
                        using var buf = Sq.Buf(9, 4, input, fmt);
                        byte[] file = Sq.Enc(
                            Sq.Tga,
                            new TgaEncoderOptions
                            {
                                Kind = kind,
                                Rle = rle,
                                BottomUp = bottomUp,
                            },
                            buf
                        );
                        var d = Sq.Dec(Sq.Tga, file);
                        f.Px($"{what} {tag}", expected ?? input, d.Sink.Argb());
                    }
                );
            Tga("TrueColor24", TgaKind.TrueColor24, opaque, PixelFormat.Bgra8);
            Tga("TrueColor24 rgba", TgaKind.TrueColor24, opaque, PixelFormat.Rgba8);
            Tga("TrueColor32", TgaKind.TrueColor32, alpha, PixelFormat.Bgra8);
            Tga("Auto alpha", TgaKind.Auto, alpha, PixelFormat.Rgba8);
            Tga("Auto opaque", TgaKind.Auto, opaque, PixelFormat.Bgra8);
            Tga("TrueColor16", TgaKind.TrueColor16, [.. Enumerable.Repeat(Sq.Red, 36)], PixelFormat.Bgra8);
            Tga(
                "Gray8",
                TgaKind.Gray8,
                [.. Enumerable.Range(0, 36).Select(i => SqSink.Pack(255, i * 7, i * 7, i * 7))],
                PixelFormat.Gray8
            );
            Tga(
                "GrayAlpha16",
                TgaKind.GrayAlpha16,
                [.. Enumerable.Range(0, 36).Select(i => SqSink.Pack(i * 5, i * 7, i * 7, i * 7))],
                PixelFormat.GrayAlpha8
            );
            Tga("ColorMapped8", TgaKind.ColorMapped8, Pattern(9, 4, 16), PixelFormat.Bgra8);
        }
        // ColorMapped8: > 256 colours with alpha writes 24-bit entries and decodes opaque; <= 256 RGBA colours write 32-bit entries.
        f.Try(
            "colour map over 256",
            () =>
            {
                var px = new uint[300];
                for (int i = 0; i < 300; i++)
                    px[i] = SqSink.Pack(0x40, i & 255, i >> 2, 9);
                using var buf = Sq.Buf(300, 1, px);
                byte[] file = Sq.Enc(Sq.Tga, new TgaEncoderOptions { Kind = TgaKind.ColorMapped8 }, buf);
                f.Eq("entry size", 24, (int)file[7]);
                f.Eq("opaque", true, Sq.Dec(Sq.Tga, file).Sink.Argb().All(p => p >> 24 == 255));
            }
        );
        f.Try(
            "colour map of RGBA colours",
            () =>
            {
                uint[] px = [0x40FF0000, 0x8000FF00, 0xFF0000FF, 0x00FFFFFF];
                using var buf = Sq.Buf(4, 1, px);
                byte[] file = Sq.Enc(Sq.Tga, new TgaEncoderOptions { Kind = TgaKind.ColorMapped8 }, buf);
                f.Eq("entry size", 32, (int)file[7]);
                f.Px("exact", px, Sq.Dec(Sq.Tga, file).Sink.Argb());
            }
        );

        // PNM
        uint[] gray = [.. Enumerable.Range(0, 20).Select(i => SqSink.Pack(255, i * 12, i * 12, i * 12))];
        foreach (bool plain in new[] { false, true })
        {
            f.Try(
                $"Pgm plain={plain}",
                () =>
                {
                    using var buf = Sq.Buf(5, 4, gray, PixelFormat.Gray8);
                    byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pgm, Plain = plain }, buf);
                    f.Eq("magic", plain ? "P2" : "P5", Encoding.ASCII.GetString(file[..2]));
                    f.Px("pgm", gray, Sq.Dec(Sq.Pnm, file).Sink.Argb());
                    if (plain)
                        f.Eq("line over 70", 0, Encoding.ASCII.GetString(file).Split('\n').Count(l => l.Length > 70));
                }
            );
            f.Try(
                $"Ppm plain={plain}",
                () =>
                {
                    uint[] rgb = Pattern(30, 3, 20);
                    using var buf = Sq.Buf(30, 3, rgb, PixelFormat.Rgb8);
                    byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Ppm, Plain = plain }, buf);
                    f.Eq("magic", plain ? "P3" : "P6", Encoding.ASCII.GetString(file[..2]));
                    f.Px("ppm", rgb, Sq.Dec(Sq.Pnm, file).Sink.Argb());
                    if (plain)
                        f.Eq("line over 70", 0, Encoding.ASCII.GetString(file).Split('\n').Count(l => l.Length > 70));
                }
            );
            f.Try(
                $"Pbm plain={plain}",
                () =>
                {
                    uint[] bw = [.. Enumerable.Range(0, 70).Select(i => i % 3 == 0 ? Sq.White : Sq.Black)];
                    using var buf = Sq.Buf(35, 2, bw, PixelFormat.Gray8);
                    byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pbm, Plain = plain }, buf);
                    f.Eq("magic", plain ? "P1" : "P4", Encoding.ASCII.GetString(file[..2]));
                    f.Px("pbm", bw, Sq.Dec(Sq.Pnm, file).Sink.Argb());
                    if (plain)
                        f.Eq("line over 70", 0, Encoding.ASCII.GetString(file).Split('\n').Count(l => l.Length > 70));
                }
            );
        }
        f.Try(
            "Pam rgba",
            () =>
            {
                using var buf = Sq.Buf(9, 4, alpha, PixelFormat.Rgba8);
                byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pam }, buf);
                f.Px("pam", alpha, Sq.Dec(Sq.Pnm, file).Sink.Argb());
            }
        );
        f.Try(
            "Auto alpha is PAM, Auto rgb is PPM",
            () =>
            {
                using var buf = Sq.Buf(9, 4, alpha, PixelFormat.Rgba8);
                f.Eq("P7", "P7", Encoding.ASCII.GetString(Sq.Enc(Sq.Pnm, new PnmEncoderOptions(), buf)[..2]));
                using var rgb = Sq.Buf(9, 4, opaque, PixelFormat.Rgb8);
                f.Eq("P6", "P6", Encoding.ASCII.GetString(Sq.Enc(Sq.Pnm, new PnmEncoderOptions(), rgb)[..2]));
            }
        );
        f.Try(
            "Gray16 and Rgb16 round trip",
            () =>
            {
                using var g16 = PixelBuffer.Allocate(3, 2, PixelFormat.Gray16);
                for (int y = 0; y < 2; y++)
                    MemoryMarshal.Cast<byte, ushort>(g16.GetRow(0, y))[..3].CopyTo(new ushort[3]);
                for (int y = 0; y < 2; y++)
                for (int x = 0; x < 3; x++)
                    MemoryMarshal.Cast<byte, ushort>(g16.GetRow(0, y))[x] = (ushort)((y * 3 + x) * 10_001);
                foreach (bool plain in new[] { false, true })
                {
                    byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pgm, Plain = plain }, g16);
                    f.Eq(
                        "gray16 samples plain=" + plain,
                        "0,10001,20002,30003,40004,50005",
                        string.Join(",", Sq.Dec(Sq.Pnm, file).Sink.U16s())
                    );
                }
            }
        );
        f.Try(
            "Pfm float round trip",
            () =>
            {
                var fmt = new PixelFormat(ColorModel.Gray, SampleType.Float32);
                using var buf = PixelBuffer.Allocate(2, 2, fmt);
                float[] vals = [0.5f, -1.25f, 3f, 1e-3f];
                for (int y = 0; y < 2; y++)
                for (int x = 0; x < 2; x++)
                    MemoryMarshal.Cast<byte, float>(buf.GetRow(0, y))[x] = vals[(y * 2) + x];
                byte[] file = Sq.Enc(Sq.Pnm, new PnmEncoderOptions(), buf);
                f.Eq("magic", "Pf", Encoding.ASCII.GetString(file[..2]));
                f.Eq("samples", string.Join(",", vals), string.Join(",", Sq.Dec(Sq.Pnm, file).Sink.Floats()));
            }
        );
        f.Done();
    }

    // ===== A21 ===============================================================================================================

    // An independent port of qoi_encode, written here from the format's specification.
    private static byte[] ReferenceQoi(PixelBuffer b, int channels, bool linear)
    {
        var o = new List<byte>();
        o.AddRange("qoif"u8.ToArray());
        o.AddRange(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(b.Width)));
        o.AddRange(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(b.Height)));
        o.Add((byte)channels);
        o.Add((byte)(linear ? 1 : 0));
        var index = new (int R, int G, int B, int A)[64];
        (int R, int G, int B, int A) prev = (0, 0, 0, 255);
        int run = 0;
        uint[] px = Sq.ArgbOf(b);
        for (int i = 0; i < px.Length; i++)
        {
            var p = (
                (int)(px[i] >> 16) & 255,
                (int)(px[i] >> 8) & 255,
                (int)px[i] & 255,
                channels == 4 ? (int)(px[i] >> 24) : 255
            );
            if (p == prev)
            {
                run++;
                if (run == 62 || i == px.Length - 1)
                {
                    o.Add((byte)(0xC0 | (run - 1)));
                    run = 0;
                }
            }
            else
            {
                if (run > 0)
                {
                    o.Add((byte)(0xC0 | (run - 1)));
                    run = 0;
                }
                int h = ((p.Item1 * 3) + (p.Item2 * 5) + (p.Item3 * 7) + (p.Item4 * 11)) % 64;
                if (index[h] == p)
                    o.Add((byte)h);
                else
                {
                    index[h] = p;
                    if (p.Item4 == prev.A)
                    {
                        sbyte vr = unchecked((sbyte)(p.Item1 - prev.R)),
                            vg = unchecked((sbyte)(p.Item2 - prev.G)),
                            vb = unchecked((sbyte)(p.Item3 - prev.B));
                        int vgr = vr - vg,
                            vgb = vb - vg;
                        if (vr > -3 && vr < 2 && vg > -3 && vg < 2 && vb > -3 && vb < 2)
                            o.Add((byte)(0x40 | ((vr + 2) << 4) | ((vg + 2) << 2) | (vb + 2)));
                        else if (vgr > -9 && vgr < 8 && vg > -33 && vg < 32 && vgb > -9 && vgb < 8)
                        {
                            o.Add((byte)(0x80 | (vg + 32)));
                            o.Add((byte)(((vgr + 8) << 4) | (vgb + 8)));
                        }
                        else
                            o.AddRange([0xFE, (byte)p.Item1, (byte)p.Item2, (byte)p.Item3]);
                    }
                    else
                        o.AddRange([0xFF, (byte)p.Item1, (byte)p.Item2, (byte)p.Item3, (byte)p.Item4]);
                }
            }
            prev = p;
        }
        o.AddRange([0, 0, 0, 0, 0, 0, 0, 1]);
        return [.. o];
    }

    [Fact]
    public void a21_qoi_encodes_equal_an_independent_qoi_encoder_and_decode_back()
    {
        string dir = Sq.Corpus("qoi-encode");
        var corpus = SimpleEncodeCorpus.Load(dir);
        var f = new SqFails();
        int n = 0;
        foreach (var row in corpus.Cases)
        {
            n++;
            f.Try(
                row.Id,
                () =>
                {
                    using var frame = SimpleEncodeCorpus.Frame(dir, corpus.SourceOf(row, 0), row.FrameFormat);
                    var options = (QoiEncoderOptions)SimpleEncodeCorpus.Options(row, null);
                    byte[] actual = Sq.Enc(Sq.Qoi, options, frame);
                    int channels = frame.Format == PixelFormat.Rgb8 ? 3 : 4;
                    byte[] expected = ReferenceQoi(frame, channels, options.LinearColorspace);
                    if (!expected.AsSpan().SequenceEqual(actual))
                        f.Add(
                            row.Id,
                            $"the encode ({actual.Length} bytes) differs from the reference encoder ({expected.Length}) at offset {expected.AsSpan().CommonPrefixLength(actual)}"
                        );
                    f.Px(row.Id + " round trip", Sq.ArgbOf(frame), Sq.Dec(Sq.Qoi, actual).Sink.Argb());
                }
            );
        }
        Assert.True(n >= 5, $"{n} cases");
        f.Done();
    }

    // ===== A22 ===============================================================================================================

    [Fact]
    public void a22_every_encode_case_of_the_five_corpora_encodes_to_its_recorded_hash()
    {
        var f = new SqFails();
        int n = 0;
        foreach (string name in new[] { "bmp-encode", "ico-encode", "tga-encode", "pnm-encode", "qoi-encode" })
        {
            string dir = Sq.Corpus(name);
            var corpus = SimpleEncodeCorpus.Load(dir);
            foreach (var row in corpus.Cases)
            {
                n++;
                if (row.Pending is not null)
                {
                    f.Add($"{name}/{row.Id}", "pending: " + row.Pending);
                    continue;
                }
                f.Try(
                    $"{name}/{row.Id}",
                    () =>
                    {
                        byte[] actual = corpus.Encode(dir, row, Sq.Reg);
                        f.Eq($"{name}/{row.Id} hash", row.Sha256, SimpleEncodeCorpus.Hash(actual));
                    }
                );
            }
        }
        Assert.True(n > 100, $"{n} cases");
        f.Done();
    }

    // ===== A23, A34 ==========================================================================================================

    [Fact]
    public void a23_options_refuse_undefined_enums_and_out_of_range_numbers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BmpEncoderOptions { Depth = (BmpDepth)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new BmpEncoderOptions { Depth = (BmpDepth)(-1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new BmpEncoderOptions { Quantizer = (PaletteQuantizer)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new BmpEncoderOptions { Dither = (PaletteDither)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { Depth = (IconDepth)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { PngThreshold = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { PngThreshold = 257 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { PngThreshold = -5 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { Quantizer = (PaletteQuantizer)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new IcoEncoderOptions { Dither = (PaletteDither)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CurEncoderOptions { Depth = (IconDepth)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new CurEncoderOptions { PngThreshold = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new TgaEncoderOptions { Kind = (TgaKind)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new TgaEncoderOptions { Quantizer = (PaletteQuantizer)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new TgaEncoderOptions { Dither = (PaletteDither)9 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PnmEncoderOptions { Format = (PnmFormat)99 });
        _ = new IcoEncoderOptions { PngThreshold = 1 };
        _ = new IcoEncoderOptions { PngThreshold = 256 };
        _ = new IcoEncoderOptions { PngThreshold = null };
    }

    private static IEnumerable<(string What, IImageCodec Codec, EncoderOptions Options, EncodeFrame[] Frames)> BadEncodes()
    {
        var rgba = Sq.Buf(4, 4, [.. Enumerable.Repeat(Sq.Red, 16)]);
        var rgbaRgb = Sq.Buf(4, 4, [.. Enumerable.Repeat(Sq.Red, 16)], PixelFormat.Rgba8);
        var gray8 = Sq.Buf(4, 4, [.. Enumerable.Repeat(Sq.Pack(128), 16)], PixelFormat.Gray8);
        var rgb8 = Sq.Buf(4, 4, [.. Enumerable.Repeat(Sq.Red, 16)], PixelFormat.Rgb8);
        var rgba16 = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba16);
        var floatGray = PixelBuffer.Allocate(4, 4, new PixelFormat(ColorModel.Gray, SampleType.Float32));
        var wide = Sq.Buf(257, 1, [.. Enumerable.Repeat(Sq.Red, 257)]);
        var tall = Sq.Buf(1, 257, [.. Enumerable.Repeat(Sq.Red, 257)]);
        var gray3 = Sq.Buf(4, 4, [.. Enumerable.Range(0, 16).Select(i => Sq.Pack(i % 2 == 0 ? 0 : 128))], PixelFormat.Gray8);
        EncodeFrame F(PixelBuffer b) => new(b);
        yield return ("bmp format", Sq.Bmp, new BmpEncoderOptions(), [F(rgba16)]);
        yield return ("bmp empty", Sq.Bmp, new BmpEncoderOptions(), []);
        yield return ("bmp rle rgb24", Sq.Bmp, new BmpEncoderOptions { Rle = true, Depth = BmpDepth.Rgb24 }, [F(rgba)]);
        yield return ("bmp rle indexed1", Sq.Bmp, new BmpEncoderOptions { Rle = true, Depth = BmpDepth.Indexed1 }, [F(rgba)]);
        yield return ("bmp two frames", Sq.Bmp, new BmpEncoderOptions(), [F(rgba), F(rgba)]);
        yield return ("ico format", Sq.Ico, new IcoEncoderOptions(), [F(gray8)]);
        yield return ("ico empty", Sq.Ico, new IcoEncoderOptions(), []);
        yield return ("ico wide", Sq.Ico, new IcoEncoderOptions(), [F(rgba), F(wide)]);
        yield return ("ico tall", Sq.Ico, new IcoEncoderOptions(), [F(tall)]);
        yield return ("cur hotspot outside", Sq.Cur, new CurEncoderOptions { Hotspots = [new PointI(4, 0)] }, [F(rgba)]);
        yield return ("cur hotspot negative", Sq.Cur, new CurEncoderOptions { Hotspots = [new PointI(-1, 0)] }, [F(rgba)]);
        yield return (
            "cur wrong length",
            Sq.Cur,
            new CurEncoderOptions { Hotspots = [new PointI(0, 0), new PointI(0, 0)] },
            [F(rgba)]
        );
        yield return ("cur empty", Sq.Cur, new CurEncoderOptions(), []);
        yield return ("tga format", Sq.Tga, new TgaEncoderOptions(), [F(rgba16)]);
        yield return ("tga empty", Sq.Tga, new TgaEncoderOptions(), []);
        yield return ("tga gray kind with colour", Sq.Tga, new TgaEncoderOptions { Kind = TgaKind.Gray8 }, [F(rgba)]);
        yield return (
            "tga grayalpha kind with colour",
            Sq.Tga,
            new TgaEncoderOptions { Kind = TgaKind.GrayAlpha16 },
            [F(rgbaRgb)]
        );
        yield return ("tga colour kind with gray", Sq.Tga, new TgaEncoderOptions { Kind = TgaKind.TrueColor24 }, [F(gray8)]);
        yield return ("tga mapped with gray", Sq.Tga, new TgaEncoderOptions { Kind = TgaKind.ColorMapped8 }, [F(gray8)]);
        yield return ("tga two frames", Sq.Tga, new TgaEncoderOptions(), [F(rgba), F(rgba)]);
        yield return ("pnm format", Sq.Pnm, new PnmEncoderOptions(), []);
        yield return ("pnm alpha to pgm", Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pgm }, [F(rgbaRgb)]);
        yield return ("pnm alpha to ppm", Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Ppm }, [F(rgbaRgb)]);
        yield return ("pnm non-float to pfm", Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pfm }, [F(gray8)]);
        yield return ("pnm float to pgm", Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pgm }, [F(floatGray)]);
        yield return ("pnm gray 128 to pbm", Sq.Pnm, new PnmEncoderOptions { Format = PnmFormat.Pbm }, [F(gray3)]);
        yield return ("pnm two frames", Sq.Pnm, new PnmEncoderOptions(), [F(gray8), F(gray8)]);
        yield return ("qoi format", Sq.Qoi, new QoiEncoderOptions(), [F(gray8)]);
        yield return ("qoi empty", Sq.Qoi, new QoiEncoderOptions(), []);
        yield return ("qoi two frames", Sq.Qoi, new QoiEncoderOptions(), [F(rgba), F(rgba)]);
    }

    [Fact]
    public void a23_a_refused_encode_throws_argument_exception_and_a34_writes_nothing()
    {
        var f = new SqFails();
        foreach (var (what, codec, options, frames) in BadEncodes())
        {
            using var output = new MemoryStream();
            try
            {
                codec.Encode(frames, output, options, Ct);
                f.Add(what, "encoded");
            }
            catch (ArgumentException) { }
            catch (Exception e)
            {
                f.Add(what, $"threw {e.GetType().Name}: {e.Message}");
            }
            if (output.Length != 0)
                f.Add(what, $"wrote {output.Length} bytes before refusing");
        }
        f.Done();
    }

    [Fact]
    public void a34_the_registry_leaves_the_stream_empty_for_a_refused_encode()
    {
        var f = new SqFails();
        foreach (var (what, codec, options, frames) in BadEncodes())
        {
            using var output = new MemoryStream();
            try
            {
                Sq.Reg.Encode(codec.Format.Id, frames, output, options, Ct);
                f.Add(what, "encoded");
            }
            catch (ArgumentException) { }
            catch (CodecFaultException e) when (e.InnerException is ArgumentException) { }
            catch (Exception e)
            {
                f.Add(what, $"threw {e.GetType().Name}: {e.Message}");
            }
            if (output.Length != 0)
                f.Add(what, $"wrote {output.Length} bytes");
        }
        f.Done();
    }

    // ===== A24 ===============================================================================================================

    [Fact]
    public void a24_one_codec_instance_decodes_eight_files_on_parallel_threads_like_one_by_one()
    {
        foreach (string corpus in DecodeCorpora)
        {
            var codec = CodecOfCorpus(corpus);
            var files = Sq.Rows(corpus)
                .Where(r => r.Outcome == "decode" && (corpus != "ico" || r.Path.EndsWith(".ico", StringComparison.Ordinal)))
                .Select(r => File.ReadAllBytes(r.Path))
                .Where(b => b.Length < 200_000)
                .Take(8)
                .ToArray();
            Assert.Equal(8, files.Length);
            string[] serial = [.. files.Select(b => Digest(codec, b))];
            var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.For(
                0,
                8 * 6,
                new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Ct },
                i =>
                {
                    string got = Digest(codec, files[i % 8]);
                    if (got != serial[i % 8])
                        failures.Add($"{corpus} file {i % 8}");
                }
            );
            Assert.Empty(failures);
        }
    }

    private static IImageCodec CodecOfCorpus(string corpus) =>
        corpus switch
        {
            "bmp" => Sq.Bmp,
            "ico" => Sq.Ico,
            "tga" => Sq.Tga,
            "pnm" => Sq.Pnm,
            _ => Sq.Qoi,
        };

    private static string Digest(IImageCodec codec, byte[] file)
    {
        var (info, frames) = Sq.DecFrames(codec, file);
        var sb = new StringBuilder($"{info.Width}x{info.Height}:{info.FrameCount}:");
        foreach (var s in frames.Sinks)
            sb.Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s.Data)))
                .Append(s.Header!.Format)
                .Append(';');
        return sb.ToString();
    }

    // ===== A25 ===============================================================================================================

    [Fact]
    public void a25_the_fuzz_targets_are_registered_and_every_undamaged_seed_reaches_a_decode()
    {
        var f = new SqFails();
        string seeds = VerificationAssets.Path("fuzz");
        var hooks = new (string Id, Action<Action<string, int>?> Set)[]
        {
            ("bmp-decode", h => BmpDecodeTarget.RunHook = h),
            ("ico-decode", h => IcoDecodeTarget.RunHook = h),
            ("tga-decode", h => TgaDecodeTarget.RunHook = h),
            ("pnm-decode", h => PnmDecodeTarget.RunHook = h),
            ("qoi-decode", h => QoiDecodeTarget.RunHook = h),
        };
        foreach (var (id, set) in hooks)
        {
            var target = FuzzTargets.Find(id);
            if (target is null)
            {
                f.Add(id, "not registered");
                continue;
            }
            f.Eq(id + " asset", true, Directory.Exists(Path.Combine(seeds, id, "corpus")));
            // corpus/ is no seed set: a campaign's merge replaces it with minimised units, most of them damaged. The
            // undamaged seeds are the conformance cases that decode without a warning and the store's seeds/.
            var files = Sq.Rows(id[..id.IndexOf('-')])
                .Where(r => r.Outcome == "decode" && r.Warnings.Length == 0 && new FileInfo(r.Path).Length <= 1_048_576)
                .Select(r => r.Path)
                .Concat(
                    Directory.EnumerateFiles(Path.Combine(seeds, id, "seeds")).Where(x => !Path.GetFileName(x).StartsWith('.'))
                )
                .Order(StringComparer.Ordinal)
                .ToArray();
            f.Eq(id + " has seeds", true, files.Length >= 10);
            // ico-decode reads a selector byte before the file; a campaign writes each of its seeds behind 3, 4 and 5.
            byte?[] selectors = id == "ico-decode" ? [3, 4, 5] : [null];
            foreach (string seed in files)
            {
                foreach (byte? selector in selectors)
                {
                    string name = $"{id}/{Path.GetFileName(seed)}{(selector is null ? "" : $" behind {selector}")}";
                    byte[] file = File.ReadAllBytes(seed);
                    bool reached = false;
                    set((_, _) => reached = true);
                    try
                    {
                        target.Run(selector is { } first ? [first, .. file] : file, new FuzzContext(Ct));
                    }
                    catch (Exception e)
                    {
                        f.Add(name, $"threw {e.GetType().Name}");
                    }
                    finally
                    {
                        set(null);
                    }
                    if (!reached)
                        f.Add(name, "did not reach a decode");
                }
            }
            // The worst-case seed: some seed of the corpus carries a "worst" name or the target has a recorded one.
            f.Eq(id + " names its sources", true, target.SourcePaths.Any(p => p.Contains("Codecs/", StringComparison.Ordinal)));
        }
        f.Done();
    }

    [Fact]
    public void a25_the_fuzz_floor_is_met_for_the_five_new_targets()
    {
        var psi = new ProcessStartInfo("python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Sq.RepoRoot(),
        };
        psi.ArgumentList.Add("tools/gates/fuzz_floor.py");
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(60_000);
        Assert.True(p.ExitCode == 0 && o.Contains("fuzz floor: met", StringComparison.Ordinal), o);
    }

    // ===== A26 ===============================================================================================================

    [Fact]
    public void a26_the_eight_bench_rows_exist_with_exact_comparison_and_the_old_rows_are_unchanged()
    {
        string root = Sq.RepoRoot();
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests/Darkraise.Benchmarks/rows.json")));
        var rows = doc.RootElement.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!);
        foreach (
            string id in new[]
            {
                "bmp.decode",
                "bmp.encode",
                "tga.decode",
                "tga.encode",
                "pnm.decode",
                "pnm.encode",
                "qoi.decode",
                "qoi.encode",
            }
        )
        {
            Assert.True(rows.ContainsKey(id), $"no row {id}");
            Assert.Equal("exact", rows[id].GetProperty("compare").GetString());
        }
        // The old rows are compared at the epic's end (Sq.End), not in the current tree: a later epic may change a row.
        string before = Sq.Git("show", $"{Sq.Base}:tests/Darkraise.Benchmarks/rows.json");
        using var old = JsonDocument.Parse(before);
        using var atEnd = JsonDocument.Parse(Sq.Git("show", $"{Sq.End}:tests/Darkraise.Benchmarks/rows.json"));
        var endRows = atEnd.RootElement.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!);
        foreach (var oldRow in old.RootElement.GetProperty("rows").EnumerateArray())
        {
            string id = oldRow.GetProperty("id").GetString()!;
            Assert.True(endRows.ContainsKey(id), $"row {id} disappeared");
            Assert.True(SameRowExceptPendingManaged(oldRow, endRows[id]), $"row {id} changed");
        }
    }

    // A row may drop "managed": "pending" once darkraise-bench runs its Darkraise side; nothing else may change.
    private static bool SameRowExceptPendingManaged(JsonElement old, JsonElement current) =>
        old.EnumerateObject()
            .All(p =>
                p.Name == "managed" && p.Value.ValueEquals("pending") && !current.TryGetProperty("managed", out _)
                || current.TryGetProperty(p.Name, out JsonElement value) && JsonElement.DeepEquals(p.Value, value)
            ) && current.EnumerateObject().All(p => old.TryGetProperty(p.Name, out _));

    // ===== A27 ===============================================================================================================

    [Fact]
    public void a27_the_palette_enums_are_shared_and_the_gif_encodes_keep_their_hashes()
    {
        var asm = typeof(CodecRegistry).Assembly;
        Assert.Null(asm.GetType("Darkraise.Imaging.Codecs.Gif.GifQuantizerKind"));
        Assert.Null(asm.GetType("Darkraise.Imaging.Codecs.Gif.GifDither"));
        Assert.NotNull(asm.GetType("Darkraise.Imaging.Codecs.PaletteQuantizer"));
        Assert.NotNull(asm.GetType("Darkraise.Imaging.Codecs.PaletteDither"));
        foreach (
            var t in new[]
            {
                typeof(GifEncoderOptions),
                typeof(BmpEncoderOptions),
                typeof(IcoEncoderOptions),
                typeof(CurEncoderOptions),
                typeof(TgaEncoderOptions),
            }
        )
        {
            Assert.Equal(typeof(PaletteQuantizer), t.GetProperty("Quantizer")!.PropertyType);
            Assert.Equal(typeof(PaletteDither), t.GetProperty("Dither")!.PropertyType);
        }
        // The epic left the gif-encode corpus unchanged over its own range; later epics may regenerate it.
        string[] gifCorpus = Sq.OwnPaths(Sq.Base, Sq.End, "tests/assets/verification/conformance/gif-encode");
        Assert.Equal(
            "",
            gifCorpus.Length == 0 ? "" : Sq.Git(["diff", "--name-only", Sq.Base, Sq.End, "--", .. gifCorpus]).Trim()
        );

        string dir = Sq.Corpus("gif-encode");
        var corpus = GifEncodeCorpus.Load(dir);
        var f = new SqFails();
        foreach (var row in corpus.Cases)
            f.Try(row.Id, () => f.Eq(row.Id, row.Sha256, GifEncodeCorpus.Hash(corpus.Encode(dir, row, Sq.Reg))));
        f.Done();
    }

    // ===== A28 ===============================================================================================================

    // 116 was the count when this epic ended; the workflows name the registry's count, which later epics raise.
    [Fact]
    public void a28_the_five_codec_checks_run_in_the_check_host_and_the_minimum_is_116()
    {
        var all = CheckRegistry.All;
        Assert.True(all.Count >= 116, $"{all.Count} checks");
        string[] modules =
        [
            "Imaging/Codecs/Bmp",
            "Imaging/Codecs/Ico",
            "Imaging/Codecs/Tga",
            "Imaging/Codecs/Pnm",
            "Imaging/Codecs/Qoi",
        ];
        foreach (string m in modules)
            Assert.Contains(all, c => c.Module == m);
        string root = Sq.RepoRoot();
        foreach (string wf in new[] { ".github/workflows/ci.yml", ".github/workflows/portable-tests.yml" })
            Assert.Contains($"--minimum-expected-checks {all.Count}", File.ReadAllText(Path.Combine(root, wf)));

        var platform = Platform.Current();
        foreach (string m in modules)
        {
            string[] args = platform.Vector256 ? ["--expect", "v128,v256", "--module", m] : ["--expect", "v128", "--module", m];
            using var output = new StringWriter();
            using var error = new StringWriter();
            int exit = CheckHost.Run(args, all, platform, output, error, () => DateTimeOffset.UtcNow);
            Assert.True(exit == 0, output.ToString() + error);
        }
    }

    // ===== A29 ===============================================================================================================

    // The projects a range's own commits added, and the lines they added to tools/gates/src-projects.txt. The epic's range
    // is Sq.Base..Sq.End: diffing the base against HEAD would judge every later epic's projects as this one's.
    private static string[] AddedProjects(string start, string end)
    {
        string[] own = Sq.OwnPaths(start, end);
        Assert.NotEmpty(own);
        string[] projects =
        [
            .. Sq.Git(["diff", "--name-status", "--diff-filter=A", start, end, "--", .. own])
                .Split('\n')
                .Where(l =>
                    l.EndsWith(".csproj", StringComparison.Ordinal)
                    || l.EndsWith(".slnx", StringComparison.Ordinal)
                    || l.EndsWith(".sln", StringComparison.Ordinal)
                ),
        ];
        if (!own.Contains("tools/gates/src-projects.txt", StringComparer.Ordinal))
            return projects;
        string[] atEnd = Sq.Git("show", $"{end}:tools/gates/src-projects.txt").Split('\n');
        string[] atStart = Sq.Git("show", $"{start}:tools/gates/src-projects.txt").Split('\n');
        return [.. projects, .. atEnd.Except(atStart, StringComparer.Ordinal).Where(l => l.Trim().Length > 0)];
    }

    [Fact]
    public void a29_no_project_and_no_native_import_are_added_and_the_core_is_strict()
    {
        string root = Sq.RepoRoot();
        Assert.Empty(AddedProjects(Sq.Base, Sq.End));
        // The strict analysis and the absence of native imports hold for the whole current core, so they read the tree.
        string proj = File.ReadAllText(Path.Combine(root, "src/Darkraise/Darkraise.csproj"));
        Assert.Matches("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", proj);
        Assert.Matches("<AnalysisLevel>latest-recommended</AnalysisLevel>", proj);
        foreach (string dir in new[] { "Bmp", "Ico", "Tga", "Pnm", "Qoi" })
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src/Darkraise/Imaging/Codecs", dir), "*.cs"))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("DllImport", text);
            Assert.DoesNotContain("LibraryImport", text);
        }
    }

    // A range that adds a project: f69e86d5e "test(scenes): add the fixed-scene runner project" added the Scenes .csproj
    // (git log --diff-filter=A -- tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj).
    [Fact]
    public void a29_the_range_check_names_a_project_its_range_adds()
    {
        string[] added = AddedProjects("f008ed1c8c1a6616e2f09ec393ac0d9b3139529a", "f69e86d5e25ee1d9e868da41f1420ec3588a260e");
        Assert.Contains(
            added,
            l => l.EndsWith("tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj", StringComparison.Ordinal)
        );
    }

    // ===== A30 ===============================================================================================================

    [Fact]
    public void a30_the_public_surface_is_documented_and_the_readme_has_the_five_sections_with_samples()
    {
        string root = Sq.RepoRoot();
        string xmlPath = Path.ChangeExtension(typeof(CodecRegistry).Assembly.Location, ".xml");
        string readme = File.ReadAllText(Path.Combine(root, "src/Darkraise/Imaging/README.md"));
        foreach (string heading in new[] { "## BMP", "## ICO and CUR", "## TGA", "## PNM", "## QOI" })
        {
            int at = readme.IndexOf("\n" + heading, StringComparison.Ordinal);
            Assert.True(at >= 0, heading);
            int next = readme.IndexOf("\n## ", at + 4, StringComparison.Ordinal);
            string section = readme[at..(next < 0 ? readme.Length : next)];
            Assert.Contains("```csharp", section);
        }
        var editorConfigs = Directory
            .EnumerateFiles(Path.Combine(root, "src/Darkraise"), ".editorconfig", SearchOption.AllDirectories)
            .Append(Path.Combine(root, ".editorconfig"))
            .Where(File.Exists);
        string config =
            string.Join("\n", editorConfigs.Select(File.ReadAllText))
            + File.ReadAllText(Path.Combine(root, "src/Darkraise/Darkraise.csproj"));
        Assert.Matches("CS1591", config);
        if (File.Exists(xmlPath))
        {
            string xml = File.ReadAllText(xmlPath);
            var missing = new List<string>();
            foreach (
                var type in typeof(CodecRegistry)
                    .Assembly.GetExportedTypes()
                    .Where(t =>
                        t.Namespace is { } ns
                        && (
                            ns.EndsWith(".Bmp", StringComparison.Ordinal)
                            || ns.EndsWith(".Ico", StringComparison.Ordinal)
                            || ns.EndsWith(".Tga", StringComparison.Ordinal)
                            || ns.EndsWith(".Pnm", StringComparison.Ordinal)
                            || ns.EndsWith(".Qoi", StringComparison.Ordinal)
                        )
                        && ns.StartsWith("Darkraise.Imaging.Codecs", StringComparison.Ordinal)
                    )
            )
            {
                if (!xml.Contains($"name=\"T:{type.FullName}\""))
                    missing.Add(type.FullName!);
                foreach (
                    var m in type.GetMembers(
                        System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                )
                {
                    if (
                        m is System.Reflection.MethodInfo { IsSpecialName: true }
                        || m is System.Reflection.FieldInfo { IsSpecialName: true }
                        || m is Type
                    )
                        continue;
                    if (
                        type.IsAssignableTo(typeof(Delegate))
                        || (
                            m is System.Reflection.MethodInfo mi
                            && mi.GetCustomAttributes(
                                typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute),
                                false
                            ).Length > 0
                        )
                    )
                        continue;
                    if (
                        m is System.Reflection.MethodInfo
                        {
                            Name: "Equals" or "GetHashCode" or "ToString" or "PrintMembers" or "Deconstruct" or "<Clone>$"
                        }
                    )
                        continue;
                    string prefix = m switch
                    {
                        System.Reflection.PropertyInfo => "P:",
                        System.Reflection.FieldInfo => "F:",
                        System.Reflection.ConstructorInfo => "M:",
                        System.Reflection.MethodInfo => "M:",
                        _ => "",
                    };
                    if (prefix == "")
                        continue;
                    string name = m is System.Reflection.ConstructorInfo ? $"{type.FullName}.#ctor" : $"{type.FullName}.{m.Name}";
                    if (!xml.Contains($"name=\"{prefix}{name}", StringComparison.Ordinal))
                        missing.Add($"{prefix}{name}");
                }
            }
            Assert.True(missing.Count == 0, "undocumented: " + string.Join(", ", missing.Take(20)));
        }
    }

    // ===== A31 ===============================================================================================================

    [Fact]
    public async Task a31_the_document_manager_opens_each_format_and_maps_the_warnings()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
        string dir = Directory.CreateTempSubdirectory("darkraise-qa-simple-").FullName;
        try
        {
            async Task<OpenResult> Open(string name, byte[] bytes)
            {
                string path = Path.Combine(dir, name);
                await File.WriteAllBytesAsync(path, bytes, Ct);
                return await engine.Documents.OpenAsync(path, ct: Ct);
            }
            Assert.Empty((await Open("a.bmp", Sq.Bmp24x2(40))).Warnings);
            Assert.Empty((await Open("a.tga", Sq.TgaFile(2, 2, 2, 24, 0x20, new byte[12]))).Warnings);
            Assert.Empty((await Open("a.pgm", Sq.Ascii("P5\n2 1\n255\n", 1, 2))).Warnings);
            Assert.Empty((await Open("a.qoi", Sq.QoiFile(1, 1, 4, [0xC0]))).Warnings);
            Assert.Empty(
                (await Open("a.ico", Sq.IcoFile(1, new Sq.IEntry(2, 2, 32, Sq.SolidIcoBmp(2, 2, 32, Sq.Red))))).Warnings
            );
            Assert.Empty(
                (await Open("a.cur", Sq.IcoFile(2, new Sq.IEntry(2, 2, 32, Sq.SolidIcoBmp(2, 2, 32, Sq.Red))))).Warnings
            );

            var four = await Open("four.ico", FourSizeIco());
            var w = Assert.Single(four.Warnings);
            Assert.Equal(ImportWarningKind.FirstFrameOnly, w.Kind);

            var truncated = await Open("cut.bmp", Sq.Bmp24x2(40)[..(54 + 8)]);
            var rw = Assert.Single(truncated.Warnings);
            Assert.Equal(ImportWarningKind.RecoveredCorruptData, rw.Kind);
            Assert.Contains("bmp.truncated", rw.Message);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ===== A33 ===============================================================================================================

    [Fact]
    public void a33_the_qoi_port_carries_its_origin_header_and_the_notices_list_it()
    {
        string root = Sq.RepoRoot();
        string[] files = [.. Directory.EnumerateFiles(Path.Combine(root, "src/Darkraise/Imaging/Codecs/Qoi"), "*.cs")];
        Assert.Contains(
            files,
            file =>
            {
                string head = string.Join("\n", File.ReadLines(file).Take(30));
                return head.Contains("qoi.h", StringComparison.Ordinal)
                    && Regex.IsMatch(head, "[0-9a-f]{40}")
                    && Regex.IsMatch(head, "(?i)attest");
            }
        );
        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("qoi", notices, StringComparison.OrdinalIgnoreCase);
    }

    // ===== A36 ===============================================================================================================

    [Fact]
    public void a36_encoded_bytes_hold_the_rle_and_footer_structure_the_spec_names()
    {
        var f = new SqFails();
        // BMP RLE
        foreach (var (depth, colors) in new[] { (BmpDepth.Indexed8, 16), (BmpDepth.Indexed4, 16), (BmpDepth.Indexed8, 3) })
        {
            f.Try(
                $"bmp rle {depth}/{colors}",
                () =>
                {
                    uint[] px = [.. Pattern(17, 6, colors), .. Enumerable.Repeat(Sq.Red, 17 * 3)];
                    using var buf = Sq.Buf(17, 9, px);
                    byte[] file = Sq.Enc(Sq.Bmp, new BmpEncoderOptions { Depth = depth, Rle = true }, buf);
                    int at = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(10));
                    int eol = 0;
                    bool ended = false;
                    while (at < file.Length && !ended)
                    {
                        byte n = file[at],
                            c = file[at + 1];
                        if (n > 0)
                            at += 2;
                        else if (c == 0)
                        {
                            eol++;
                            at += 2;
                        }
                        else if (c == 1)
                        {
                            ended = true;
                            at += 2;
                        }
                        else if (c == 2)
                        {
                            f.Add($"bmp rle {depth}", "holds a delta escape");
                            return;
                        }
                        else
                        {
                            int bytes = depth == BmpDepth.Indexed8 ? c : (c + 1) / 2;
                            at += 2 + bytes + (bytes & 1);
                        }
                    }
                    f.Eq($"bmp rle {depth} end-of-bitmap", true, ended);
                    f.Eq($"bmp rle {depth} end-of-line count", 9, eol);
                    f.Eq($"bmp rle {depth} nothing after", file.Length, at);
                }
            );
        }
        // TGA RLE and footer
        foreach (
            var (kind, fmt, bits) in new[]
            {
                (TgaKind.TrueColor24, PixelFormat.Bgra8, 24),
                (TgaKind.TrueColor32, PixelFormat.Bgra8, 32),
                (TgaKind.Gray8, PixelFormat.Gray8, 8),
                (TgaKind.GrayAlpha16, PixelFormat.GrayAlpha8, 16),
            }
        )
        {
            f.Try(
                $"tga {kind}",
                () =>
                {
                    int w = 150;
                    int h = 3;
                    var px = new uint[w * h];
                    for (int i = 0; i < px.Length; i++)
                        px[i] = (i / w) % 2 == 0 ? Sq.Red : SqSink.Pack(255, i & 255, (i * 3) & 255, 9);
                    if (fmt != PixelFormat.Bgra8)
                        for (int i = 0; i < px.Length; i++)
                        {
                            int v = (i / w) % 2 == 0 ? 100 : (i * 3) & 255;
                            px[i] = SqSink.Pack(fmt == PixelFormat.GrayAlpha8 ? 200 : 255, v, v, v);
                        }
                    using var buf = Sq.Buf(w, h, px, fmt);
                    byte[] file = Sq.Enc(Sq.Tga, new TgaEncoderOptions { Kind = kind, Rle = true }, buf);
                    f.Eq($"tga {kind} footer", "TRUEVISION-XFILE.\0", Encoding.ASCII.GetString(file[^18..]));
                    uint ext = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(file.Length - 26));
                    bool wantsExt = kind is TgaKind.TrueColor32 or TgaKind.GrayAlpha16;
                    f.Eq($"tga {kind} has extension area", wantsExt, ext != 0);
                    if (ext != 0)
                    {
                        f.Eq(
                            $"tga {kind} extension size",
                            495,
                            (int)BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan((int)ext))
                        );
                        f.Eq($"tga {kind} attributes type", 3, (int)file[(int)ext + 494]);
                    }
                    int bpp = bits / 8,
                        at = 18 + file[0],
                        end = ext != 0 ? (int)ext : file.Length - 26;
                    for (int y = 0; y < h; y++)
                    {
                        int x = 0;
                        while (x < w)
                        {
                            int header = file[at++];
                            int count = (header & 0x7F) + 1;
                            if (x + count > w)
                            {
                                f.Add($"tga {kind}", $"a packet of {count} pixels crosses the end of row {y}");
                                return;
                            }
                            at += (header & 0x80) != 0 ? bpp : count * bpp;
                            x += count;
                        }
                    }
                    f.Eq($"tga {kind} pixel data ends at the extension area or footer", end, at);
                }
            );
        }
        f.Done();
    }

    // ===== A38 ===============================================================================================================

    [Fact]
    public void a38_nested_bmp_payloads_are_checked_against_their_header_and_decoded_alone()
    {
        var f = new SqFails();
        byte[] png2 = Sq.PngOf(2, 2, Sq.Red);
        byte[] mismatchPng = Sq.BmpFile(40, 4, 4, 0, 5, png2, imageSize: png2.Length);
        byte[] jpeg = Sq.JpegOf(16, 16);
        byte[] mismatchJpeg = Sq.BmpFile(40, 8, 8, 0, 4, jpeg, imageSize: jpeg.Length);
        foreach (var (what, file) in new[] { ("png", mismatchPng), ("jpeg", mismatchJpeg) })
        {
            Refuses<MalformedFileException>(f, $"{what} decode", Sq.Bmp, file);
            try
            {
                Sq.Ident(Sq.Bmp, file);
                f.Add($"{what} identify", "identified");
            }
            catch (MalformedFileException) { }
            catch (Exception e)
            {
                f.Add($"{what} identify", e.GetType().Name);
            }
        }
        // TargetSize does not reach the JPEG payload.
        f.Try(
            "target size",
            () =>
            {
                byte[] file = Sq.BmpFile(40, 16, 16, 0, 4, jpeg, imageSize: jpeg.Length);
                var d = Sq.Dec(Sq.Bmp, file, new DecodeRequest { TargetSize = new SizeI(4, 4) });
                f.Eq("width", 16, d.Sink.Width);
                f.Eq("height", 16, d.Sink.Height);
            }
        );
        // A truncated JPEG payload decodes with jpeg.truncated; Identify does not report it.
        f.Try(
            "truncated jpeg",
            () =>
            {
                byte[] big = Sq.JpegOf(64, 64);
                byte[] file = Sq.BmpFile(40, 64, 64, 0, 4, big[..(big.Length * 2 / 3)], imageSize: big.Length);
                var d = Sq.Dec(Sq.Bmp, file);
                f.Eq("decode codes", true, d.Codes.Contains("jpeg.truncated"));
                f.Eq("identify codes", false, Sq.Ident(Sq.Bmp, file).Warnings.Any(w => w.Code == "jpeg.truncated"));
            }
        );
        // An icon PNG entry whose IHDR reads but whose data is corrupt.
        f.Try(
            "corrupt png entry",
            () =>
            {
                byte[] png = Sq.PngOf(8, 8, 0xFF3366CC);
                byte[] corrupt = (byte[])png.Clone();
                int idat = Encoding.ASCII.GetString(corrupt).IndexOf("IDAT", StringComparison.Ordinal);
                for (int i = idat + 6; i < idat + 14 && i < corrupt.Length - 12; i++)
                    corrupt[i] ^= 0xFF;
                Exception? expected = null;
                try
                {
                    Sq.Dec(new Darkraise.Imaging.Codecs.Png.PngCodec(), corrupt);
                }
                catch (Exception e)
                {
                    expected = e;
                }
                f.Eq("the corrupt payload fails alone", true, expected is not null);
                byte[] file = Sq.IcoFile(
                    1,
                    new Sq.IEntry(16, 16, 32, Sq.SolidIcoBmp(16, 16, 32, Sq.Green)),
                    new Sq.IEntry(8, 8, 32, corrupt)
                );
                var frames = new SqFrames();
                Exception? actual = null;
                try
                {
                    Sq.DecFrames(Sq.Ico, file, frames: frames);
                }
                catch (Exception e)
                {
                    actual = e;
                }
                f.Eq("the icon fails with the payload's exception type", expected?.GetType(), actual?.GetType());
                f.Eq(
                    "the first frame was delivered",
                    true,
                    frames.Sinks.Count >= 1 && frames.Sinks[0].WriteCalls > 0 && frames.Sinks[0].Argb()[0] == Sq.Green
                );
            }
        );
        f.Done();
    }
}
