using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.AotTests;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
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

// Acceptance QA tests for the GIF codec spec (docs/dforge/specs/2026-12-03-gif-codec-design.md), written from its
// Acceptance statements alone (A<n> -> a<n>_...). GIF files are built here byte by byte, with their own LZW coder, and
// the files the encoder writes are read back by a block parser and LZW decoder of this file, so no test shares a
// reader or writer with the codec under test. The only internal seams used are the ones the statements name:
// AllocationHook (A8) and the LZW decoder construction counter (A2).
internal readonly record struct Col(int R, int G, int B, int A = 255)
{
    public static readonly Col Clear = new(0, 0, 0, 0);
    public static readonly Col Red = new(255, 0, 0);
    public static readonly Col Green = new(0, 255, 0);
    public static readonly Col Blue = new(0, 0, 255);
    public static readonly Col Yellow = new(255, 255, 0);
    public static readonly Col Black = new(0, 0, 0);
    public static readonly Col White = new(255, 255, 255);
}

// An expected canvas, built by hand.
internal sealed class Cv
{
    public int W { get; }
    public int H { get; }
    public Col[] P { get; }

    public Cv(int w, int h)
    {
        W = w;
        H = h;
        P = new Col[w * h];
        Array.Fill(P, Col.Clear);
    }

    public Cv Fill(int x, int y, int w, int h, Col c)
    {
        for (int j = y; j < y + h; j++)
        for (int i = x; i < x + w; i++)
            P[(j * W) + i] = c;
        return this;
    }

    public Cv Set(int x, int y, Col c)
    {
        P[(y * W) + x] = c;
        return this;
    }

    public Col At(int x, int y) => P[(y * W) + x];

    public Cv Clone()
    {
        var copy = new Cv(W, H);
        Array.Copy(P, copy.P, P.Length);
        return copy;
    }
}

// Frames of a sequence to encode: straight, non-premultiplied colours.
internal sealed record Fr(int W, int H, Col[] Px)
{
    public static Fr Make(int w, int h, Func<int, int, Col> at)
    {
        var px = new Col[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            px[(y * w) + x] = at(x, y);
        return new Fr(w, h, px);
    }

    public Col At(int x, int y) => Px[(y * W) + x];

    public static Fr Of(Cv c) => new(c.W, c.H, [.. c.P]);

    // Alpha below 128 is transparent (0, 0, 0, 0); any other pixel is its opaque colour (spec §5).
    public Fr Thresholded() => new(W, H, [.. Px.Select(c => c.A < 128 ? Col.Clear : c with { A = 255 })]);
}

// One frame delivered to a sink.
internal sealed class Got
{
    public int Index { get; init; }
    public TimeSpan Delay { get; init; }
    public Darkraise.Imaging.Codecs.ImageHeader? Header { get; set; }
    public byte[] Data { get; set; } = [];
    public int RowsWritten { get; set; }

    public int Width => Header!.Extent.Width;
    public int Height => Header!.Extent.Height;

    public Col At(int x, int y)
    {
        int at = ((y * Width) + x) * 4;
        return Header!.Format == PixelFormat.Bgra8
            ? new Col(Data[at + 2], Data[at + 1], Data[at], Data[at + 3])
            : new Col(Data[at], Data[at + 1], Data[at + 2], Data[at + 3]);
    }

    public Fr ToFr() => Fr.Make(Width, Height, At);
}

internal sealed class Collector : IFrameSink
{
    public List<Got> Frames { get; } = [];
    public List<string> Events { get; } = [];
    public bool ChooseBgra { get; init; }
    public int StopAt { get; init; } = -1;
    public Action<int>? OnBegin { get; init; }
    public Action<int, int, int>? AfterRows { get; init; }

    public IPixelSink? BeginFrame(int index, TimeSpan delay)
    {
        Events.Add($"begin {index}");
        OnBegin?.Invoke(index);
        if (index == StopAt)
            return null;
        var got = new Got { Index = index, Delay = delay };
        Frames.Add(got);
        return new Pix(got, Events, ChooseBgra, AfterRows);
    }

    private sealed class Pix(Got got, List<string> events, bool bgra, Action<int, int, int>? afterRows) : IFormatChoosingSink
    {
        public void Begin(Darkraise.Imaging.Codecs.ImageHeader header)
        {
            got.Header = header;
            got.Data = new byte[header.Extent.Width * header.Extent.Height * 4];
            events.Add($"begin-pixels {got.Index}");
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            int rowBytes = got.Header!.Extent.Width * 4;
            for (int r = 0; r < rowCount; r++)
                rows.Slice(r * stride, rowBytes).CopyTo(got.Data.AsSpan((y + r) * rowBytes, rowBytes));
            got.RowsWritten += rowCount;
            events.Add($"rows {got.Index} {y} {rowCount}");
            afterRows?.Invoke(got.Index, y, rowCount);
        }

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            bgra && available.Contains(PixelFormat.Bgra8) ? PixelFormat.Bgra8 : native;
    }
}

internal sealed record Decoded(ImageInfo Info, IReadOnlyList<Got> Frames, IReadOnlyList<string> Events)
{
    public IReadOnlyList<string> WarningCodes => [.. Info.Warnings.Select(w => w.Code)];
}

// A source that records the furthest byte any read reached, and runs an action on the first read at or past a trigger.
internal sealed class SpySource(byte[] data, long triggerAt = long.MaxValue, Action? onTrigger = null) : IByteSource
{
    private bool _fired;
    public int Marker { get; private set; } = -1;

    public void Mark() => Marker = Reads.Count;

    private int _armed;
    private Action? _armedAction;

    // Runs the action on the Nth read from now.
    public void Arm(int reads, Action action)
    {
        Mark();
        _armed = reads;
        _armedAction = action;
    }

    public long BytesAfterMarker => Reads.Skip(Math.Max(Marker, 0)).Sum(r => (long)r.Length);
    public long Length => data.Length;
    public long Furthest { get; private set; }
    public long BytesRequested { get; private set; }
    public List<(long Offset, int Length)> Reads { get; } = [];

    public int ReadAt(long offset, Span<byte> destination)
    {
        Reads.Add((offset, destination.Length));
        if (_armed > 0 && --_armed == 0)
            _armedAction!();
        if (!_fired && offset + destination.Length > triggerAt)
        {
            _fired = true;
            Mark();
            onTrigger?.Invoke();
        }
        if (offset >= data.Length)
            return 0;
        int count = (int)Math.Min(destination.Length, data.Length - offset);
        data.AsSpan((int)offset, count).CopyTo(destination);
        Furthest = Math.Max(Furthest, offset + count);
        BytesRequested += count;
        return count;
    }

    public void Dispose() { }
}

internal static class GifQa
{
    public const string BaseSha = "714aa1992d9bb25f7bec2a8064edbb556b98bd4d";

    // The epic's end: "docs(registers): close the GIF and PNG epic rows", the auto/gif-codec tip, second parent of
    // a9f07b16d (Merge branch 'auto/gif-codec').
    public const string EndSha = "174ac82656e9ae14c20f895decfca8547e78f09f";

    public static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    public static readonly GifCodec Codec = new();
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- bytes ---------------------------------------------------------------------------------------------------

    public static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    public static byte[] B(params int[] values) => [.. values.Select(v => (byte)v)];

    public static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    public static byte[] Le16(int value) => [(byte)(value & 0xFF), (byte)((value >> 8) & 0xFF)];

    // ---- LZW (written here, independent of the codec) ----------------------------------------------------------------

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _acc;
        private int _bits;

        public void Write(int code, int width)
        {
            _acc |= code << _bits;
            _bits += width;
            while (_bits >= 8)
            {
                _bytes.Add((byte)(_acc & 0xFF));
                _acc >>= 8;
                _bits -= 8;
            }
        }

        public byte[] Finish()
        {
            if (_bits > 0)
                _bytes.Add((byte)(_acc & 0xFF));
            return [.. _bytes];
        }
    }

    // Packs arbitrary (code, width) pairs, for streams a real encoder would never write.
    public static byte[] PackCodes(params (int Code, int Width)[] codes)
    {
        var writer = new BitWriter();
        foreach (var (code, width) in codes)
            writer.Write(code, width);
        return writer.Finish();
    }

    public static byte[] Lzw(int minCode, ReadOnlySpan<byte> indices)
    {
        int clear = 1 << minCode;
        int end = clear + 1;
        var writer = new BitWriter();
        var dictionary = new Dictionary<int, int>();
        int width = minCode + 1;
        int next = end + 1;
        writer.Write(clear, width);
        int prefix = -1;

        void Emit(int code)
        {
            writer.Write(code, width);
            if (next == (1 << width) && width < 12)
                width++;
        }

        foreach (byte value in indices)
        {
            if (prefix < 0)
            {
                prefix = value;
                continue;
            }
            int key = (prefix << 8) | value;
            if (dictionary.TryGetValue(key, out int code))
            {
                prefix = code;
                continue;
            }
            Emit(prefix);
            if (next < 4096)
            {
                dictionary[key] = next++;
            }
            else
            {
                writer.Write(clear, width);
                dictionary.Clear();
                width = minCode + 1;
                next = end + 1;
            }
            prefix = value;
        }
        if (prefix >= 0)
            Emit(prefix);
        writer.Write(end, width);
        return writer.Finish();
    }

    public static byte[] SubBlocks(ReadOnlySpan<byte> data, int blockSize = 255)
    {
        var bytes = new List<byte>();
        for (int at = 0; at < data.Length; at += blockSize)
        {
            int count = Math.Min(blockSize, data.Length - at);
            bytes.Add((byte)count);
            bytes.AddRange(data.Slice(at, count).ToArray());
        }
        bytes.Add(0);
        return [.. bytes];
    }

    public static int BitsFor(int entries) => entries <= 2 ? 1 : (int)Math.Ceiling(Math.Log2(entries));

    // ---- blocks ----------------------------------------------------------------------------------------------------

    public static byte[] Header(string version = "89a") => Ascii("GIF" + version);

    public static byte[] Lsd(int width, int height, int tableEntries = 0, int background = 0) =>
        Cat(Le16(width), Le16(height), B(tableEntries > 0 ? 0x80 | 0x70 | (BitsFor(tableEntries) - 1) : 0x70, background, 0));

    // A colour table of exactly `entries` entries (a power of two from 2), from the given colours, padded with black.
    public static byte[] Table(int entries, params Col[] colours)
    {
        var bytes = new byte[entries * 3];
        for (int i = 0; i < colours.Length; i++)
        {
            bytes[(i * 3) + 0] = (byte)colours[i].R;
            bytes[(i * 3) + 1] = (byte)colours[i].G;
            bytes[(i * 3) + 2] = (byte)colours[i].B;
        }
        return bytes;
    }

    public static byte[] Gce(int disposal, int? transparent = null, int delayCs = 0) =>
        Cat(B(0x21, 0xF9, 4, (disposal << 2) | (transparent is null ? 0 : 1)), Le16(delayCs), B(transparent ?? 0, 0));

    public static byte[] Netscape(int count) => Cat(B(0x21, 0xFF, 0x0B), Ascii("NETSCAPE2.0"), B(3, 1), Le16(count), B(0));

    public static byte[] AppExtension(string identifier, byte[] subBlocksIncludingTerminator) =>
        Cat(B(0x21, 0xFF, 0x0B), Ascii(identifier), subBlocksIncludingTerminator);

    public static readonly byte[] Trailer = [0x3B];

    public static byte[] MagicTrailer()
    {
        var bytes = new byte[257];
        bytes[0] = 0x01;
        for (int i = 1; i < 257; i++)
            bytes[i] = (byte)(0x100 - i);
        return bytes;
    }

    // The order the rows of an interlaced image are stored in.
    public static int[] InterlaceOrder(int height)
    {
        var order = new List<int>();
        foreach (var (start, step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
            for (int y = start; y < height; y += step)
                order.Add(y);
        return [.. order];
    }

    // One image: the optional graphic control extension, the descriptor, the local table, the code size and the data.
    public sealed class Img
    {
        public int X { get; init; }
        public int Y { get; init; }
        public int W { get; init; }
        public int H { get; init; }
        public byte[] Indices { get; init; } = [];
        public byte[]? Local { get; init; }
        public bool Interlaced { get; init; }
        public int Disposal { get; init; }
        public int? Transparent { get; init; }
        public int Delay { get; init; }
        public bool WriteGce { get; init; } = true;
        public int? MinCodeOverride { get; init; }
        public byte[]? RawLzw { get; init; }
        public int SubBlockSize { get; init; } = 255;

        public byte[] Bytes(int globalEntries)
        {
            int entries = Local is null ? globalEntries : Local.Length / 3;
            int minCode = MinCodeOverride ?? Math.Max(2, BitsFor(Math.Max(entries, 2)));
            byte[] indices = Indices;
            if (Interlaced)
            {
                indices = new byte[Indices.Length];
                int at = 0;
                foreach (int row in InterlaceOrder(H))
                {
                    Array.Copy(Indices, row * W, indices, at, W);
                    at += W;
                }
            }
            byte[] data = RawLzw ?? Lzw(Math.Clamp(minCode, 1, 8), indices);
            int packed = (Local is null ? 0 : 0x80 | (BitsFor(entries) - 1)) | (Interlaced ? 0x40 : 0);
            return Cat(
                WriteGce ? Gce(Disposal, Transparent, Delay) : [],
                B(0x2C),
                Le16(X),
                Le16(Y),
                Le16(W),
                Le16(H),
                B(packed),
                Local ?? [],
                B(minCode),
                SubBlocks(data, SubBlockSize)
            );
        }
    }

    // A whole file: header, screen, optional global table, the parts, the trailer.
    public static byte[] File(
        int width,
        int height,
        byte[]? global,
        IEnumerable<byte[]> parts,
        int background = 0,
        bool trailer = true,
        string version = "89a"
    ) =>
        Cat(
            Header(version),
            Lsd(width, height, global is null ? 0 : global.Length / 3, background),
            global ?? [],
            Cat([.. parts]),
            trailer ? Trailer : []
        );

    public static byte[] Indices(int w, int h, Func<int, int, int> at)
    {
        var bytes = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            bytes[(y * w) + x] = (byte)at(x, y);
        return bytes;
    }

    public static byte[] Fill(int w, int h, int index) => Indices(w, h, (_, _) => index);

    // ---- decoding --------------------------------------------------------------------------------------------------

    public static Decoded DecodeAll(byte[] file, DecodeRequest? request = null, IImageCodec? codec = null, bool bgra = false)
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

    public static Got DecodeOne(byte[] file, int frame, IImageCodec? codec = null, DecodeLimits? limits = null)
    {
        var collector = new Collector();
        var sinks = new OneFrame(collector);
        using var source = ByteSource.FromMemory(file);
        (codec ?? Codec).Decode(
            source,
            new DecodeRequest { Frame = frame, Limits = limits ?? DecodeLimits.Default },
            sinks.Sink,
            Ct
        );
        return sinks.Result;
    }

    public static Got DecodeOneRegistry(byte[] file, int frame)
    {
        var collector = new Collector();
        var sinks = new OneFrame(collector);
        using var source = ByteSource.FromMemory(file);
        Registry.Decode(source, new DecodeRequest { Frame = frame }, sinks.Sink, null, Ct);
        return sinks.Result;
    }

    private sealed class OneFrame
    {
        private readonly Collector _collector;
        private readonly IPixelSink _sink;
        public IPixelSink Sink => _sink;
        public Got Result => _collector.Frames.Count == 1 ? _collector.Frames[0] : throw new InvalidOperationException();

        public OneFrame(Collector collector)
        {
            _collector = collector;
            _sink = collector.BeginFrame(0, TimeSpan.Zero)!;
        }
    }

    public static void AssertFrame(Fr expected, Got actual, string what = "")
    {
        Assert.Equal(expected.W, actual.Width);
        Assert.Equal(expected.H, actual.Height);
        for (int y = 0; y < expected.H; y++)
        for (int x = 0; x < expected.W; x++)
        {
            Col want = expected.At(x, y);
            Col got = actual.At(x, y);
            if (want != got)
                Assert.Fail($"{what} pixel ({x},{y}): expected {want}, got {got}");
        }
    }

    public static void AssertCanvas(Cv expected, Got actual, string what = "") => AssertFrame(Fr.Of(expected), actual, what);

    // ---- encoding --------------------------------------------------------------------------------------------------

    public static PixelBuffer Buffer(Fr frame, PixelFormat format)
    {
        var buffer = PixelBuffer.Allocate(frame.W, frame.H, format);
        Fill(buffer, frame, format);
        return buffer;
    }

    public static void Fill(PixelBuffer buffer, Fr frame, PixelFormat format)
    {
        for (int y = 0; y < frame.H; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < frame.W; x++)
            {
                Col c = frame.At(x, y);
                if (format == PixelFormat.Bgra8)
                {
                    row[x * 4] = (byte)c.B;
                    row[(x * 4) + 1] = (byte)c.G;
                    row[(x * 4) + 2] = (byte)c.R;
                }
                else
                {
                    row[x * 4] = (byte)c.R;
                    row[(x * 4) + 1] = (byte)c.G;
                    row[(x * 4) + 2] = (byte)c.B;
                }
                row[(x * 4) + 3] = (byte)c.A;
            }
        }
    }

    public static byte[] Enc(
        IReadOnlyList<Fr> frames,
        GifEncoderOptions? options = null,
        PixelFormat? format = null,
        int delayMs = 100
    )
    {
        var buffers = new List<PixelBuffer>();
        try
        {
            foreach (Fr frame in frames)
                buffers.Add(Buffer(frame, format ?? PixelFormat.Bgra8));
            using var output = new MemoryStream();
            Codec.Encode(
                buffers.Select(b => new EncodeFrame(b, TimeSpan.FromMilliseconds(delayMs))),
                output,
                options ?? new GifEncoderOptions(),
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

    // ---- an independent reader of the files the encoder writes -------------------------------------------------------

    public sealed record FrameStruct(
        int DescriptorOffset,
        int X,
        int Y,
        int W,
        int H,
        bool Interlaced,
        byte[]? LocalTable,
        int Disposal,
        bool HasTransparency,
        int TransparentIndex,
        int DelayCs,
        int MinCode,
        byte[] Indices
    )
    {
        public int LocalEntries => LocalTable is null ? 0 : LocalTable.Length / 3;
        public RectI Rect => new(X, Y, W, H);
    }

    public sealed record FileStruct(
        int Width,
        int Height,
        byte[]? GlobalTable,
        int Background,
        IReadOnlyList<int> NetscapeCounts,
        IReadOnlyList<FrameStruct> Frames,
        bool HasTrailer
    )
    {
        public int GlobalEntries => GlobalTable is null ? 0 : GlobalTable.Length / 3;
    }

    public static FileStruct Parse(byte[] file)
    {
        int at = 6;
        int width = file[at] | (file[at + 1] << 8);
        int height = file[at + 2] | (file[at + 3] << 8);
        int packed = file[at + 4];
        int background = file[at + 5];
        at += 7;
        byte[]? global = null;
        if ((packed & 0x80) != 0)
        {
            int size = 3 * (1 << ((packed & 7) + 1));
            global = file[at..(at + size)];
            at += size;
        }
        var netscape = new List<int>();
        var frames = new List<FrameStruct>();
        int disposal = 0,
            transparentIndex = 0,
            delay = 0;
        bool transparent = false,
            trailer = false;
        while (at < file.Length)
        {
            byte introducer = file[at++];
            if (introducer == 0x3B)
            {
                trailer = true;
                break;
            }
            if (introducer == 0x21)
            {
                byte label = file[at++];
                int start = at;
                if (label == 0xF9)
                {
                    int p = file[at + 1];
                    disposal = (p >> 2) & 7;
                    transparent = (p & 1) != 0;
                    delay = file[at + 2] | (file[at + 3] << 8);
                    transparentIndex = file[at + 4];
                }
                if (label == 0xFF && Encoding.ASCII.GetString(file, at + 1, 11) == "NETSCAPE2.0")
                    netscape.Add(file[at + 14] | (file[at + 15] << 8));
                at = SkipSubBlocks(file, start);
                continue;
            }
            if (introducer != 0x2C)
                throw new InvalidDataException($"unknown introducer {introducer:X2} at {at - 1}");
            int descriptor = at - 1;
            int x = file[at] | (file[at + 1] << 8);
            int y = file[at + 2] | (file[at + 3] << 8);
            int w = file[at + 4] | (file[at + 5] << 8);
            int h = file[at + 6] | (file[at + 7] << 8);
            int flags = file[at + 8];
            at += 9;
            byte[]? local = null;
            if ((flags & 0x80) != 0)
            {
                int size = 3 * (1 << ((flags & 7) + 1));
                local = file[at..(at + size)];
                at += size;
            }
            int minCode = file[at++];
            var data = new List<byte>();
            while (file[at] != 0)
            {
                int count = file[at++];
                data.AddRange(file[at..(at + count)]);
                at += count;
            }
            at++;
            byte[] indices = LzwDecode(minCode, [.. data], w * h);
            bool interlaced = (flags & 0x40) != 0;
            if (interlaced)
            {
                var plain = new byte[indices.Length];
                int source = 0;
                foreach (int row in InterlaceOrder(h))
                {
                    Array.Copy(indices, source * w, plain, row * w, w);
                    source++;
                }
                indices = plain;
            }
            frames.Add(
                new FrameStruct(
                    descriptor,
                    x,
                    y,
                    w,
                    h,
                    interlaced,
                    local,
                    disposal,
                    transparent,
                    transparentIndex,
                    delay,
                    minCode,
                    indices
                )
            );
            disposal = 0;
            transparentIndex = 0;
            delay = 0;
            transparent = false;
        }
        return new FileStruct(width, height, global, background, netscape, frames, trailer);
    }

    public static int SkipSubBlocks(byte[] file, int at)
    {
        while (at < file.Length && file[at] != 0)
            at += file[at] + 1;
        return at + 1;
    }

    public static byte[] LzwDecode(int minCode, byte[] data, int count) => LzwRun(minCode, data, count, out _);

    // The number of indices a data prefix yields, whatever the region size.
    public static int LzwProduced(int minCode, byte[] data)
    {
        LzwRun(minCode, data, 1_000_000, out int produced);
        return produced;
    }

    // Bits buffered but short of a code when the data ran out: zero when the data ended on a code boundary.
    public static int LeftoverBits { get; private set; }

    private static byte[] LzwRun(int minCode, byte[] data, int count, out int written)
    {
        LeftoverBits = 0;
        int clear = 1 << minCode;
        int end = clear + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var output = new byte[count];
        written = 0;
        int width = minCode + 1;
        int next = end + 1;
        int previous = -1;
        int acc = 0,
            bits = 0,
            position = 0;
        while (written < count)
        {
            while (bits < width)
            {
                if (position >= data.Length)
                {
                    LeftoverBits = bits;
                    return output;
                }
                acc |= data[position++] << bits;
                bits += 8;
            }
            int code = acc & ((1 << width) - 1);
            acc >>= width;
            bits -= width;
            if (code == clear)
            {
                width = minCode + 1;
                next = end + 1;
                previous = -1;
                continue;
            }
            if (code == end)
                break;
            int walk;
            if (code < next)
            {
                walk = code;
            }
            else if (previous >= 0)
            {
                walk = previous;
            }
            else
            {
                break;
            }
            int cursor = walk;
            var chain = new List<byte>();
            while (cursor >= clear + 2)
            {
                chain.Add(suffix[cursor]);
                cursor = prefix[cursor];
            }
            chain.Add((byte)cursor);
            chain.Reverse();
            byte first = chain[0];
            if (code >= next)
                chain.Add(first);
            foreach (byte value in chain)
                if (written < count)
                    output[written++] = value;
            if (previous >= 0 && next < 4096)
            {
                prefix[next] = previous;
                suffix[next] = first;
                next++;
                if (next == (1 << width) && width < 12)
                    width++;
            }
            previous = code;
        }
        return output;
    }

    // ---- misc ------------------------------------------------------------------------------------------------------

    public static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    public static string ConformanceDir(string name) => VerificationAssets.Path($"conformance/{name}");

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

public sealed partial class GifCodecQaAcceptanceTests
{
    private static CancellationToken Ct => GifQa.Ct;
    private static GifCodec Codec => GifQa.Codec;

    // ===== A1 / A2: the conformance/gif corpus ========================================================================

    private static string GifDir => GifQa.ConformanceDir("gif");

    private static ConformanceManifest GifManifest => ConformanceManifest.Load(Path.Combine(GifDir, "manifest.json"));

    public static IEnumerable<TheoryDataRow<string>> GifCases() => GifManifest.Cases.Select(c => new TheoryDataRow<string>(c.Id));

    private static ConformanceCase CaseOf(string id) => GifManifest.Cases.Single(c => c.Id == id);

    private static string[] StructuralCodes(IEnumerable<DecodeWarning> warnings) =>
        [.. warnings.Select(w => w.Code).Where(c => c is "gif.truncated" or "gif.unknown-block")];

    [Theory]
    [MemberData(nameof(GifCases))]
    public void a1_every_case_decodes_through_the_registry_to_the_reference_frames_at_zero_tolerance(string id)
    {
        ConformanceCase row = CaseOf(id);
        byte[] file = File.ReadAllBytes(Path.Combine(GifDir, row.Input));
        Assert.Null(row.Pending);

        if (row.Outcome == "refuse")
        {
            Assert.Throws<MalformedFileException>(() => GifQa.DecodeAllRegistry(file));
            return;
        }

        IReadOnlyList<string> references = row.Frames ?? [row.Reference!];
        Decoded decoded = GifQa.DecodeAllRegistry(file);
        Assert.Equal(references.Count, decoded.Frames.Count);
        Assert.Equal(references.Count, decoded.Info.FrameCount);

        for (int k = 0; k < references.Count; k++)
        {
            var pam = PamFile.Read(Path.Combine(GifDir, references[k]));
            Got frame = decoded.Frames[k];
            Assert.Equal((pam.Width, pam.Height), (frame.Width, frame.Height));
            for (int y = 0; y < pam.Height; y++)
            for (int x = 0; x < pam.Width; x++)
            {
                Col got = frame.At(x, y);
                int[] want = [pam.SampleAt(x, y, 0), pam.SampleAt(x, y, 1), pam.SampleAt(x, y, 2), pam.SampleAt(x, y, 3)];
                int[] have = [got.R * 257, got.G * 257, got.B * 257, got.A * 257];
                if (!want.SequenceEqual(have))
                    Assert.Fail(
                        $"{id} frame {k} pixel ({x},{y}): reference {string.Join(",", want)}, decoded {string.Join(",", have)}"
                    );
            }
        }

        if (references.Count > 1)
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
            Got single = GifQa.DecodeOneRegistry(file, n);
            Assert.Equal(decoded.Frames[n].Data, single.Data);
        }
    }

    [Fact]
    public void a1_the_manifest_guard_passes_and_no_case_is_pending()
    {
        Assert.Equal("gif", GifManifest.Format);
        Assert.NotEmpty(GifManifest.Cases);
        Assert.All(GifManifest.Cases, c => Assert.Null(c.Pending));
        string[] problems =
        [
            .. ConformanceManifestCheck
                .Check(VerificationAssets.LocateRoot(), GifQa.RepoRoot())
                .Where(p => p.StartsWith("conformance/gif/", StringComparison.Ordinal)),
        ];
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        Assert.DoesNotContain("pending", File.ReadAllText(Path.Combine(GifDir, "manifest.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void a1_the_corpus_has_a_case_for_every_group_of_section_6()
    {
        var versions = new HashSet<string>();
        var tableSizes = new HashSet<int>();
        var localSizes = new HashSet<int>();
        var interlacedHeights = new HashSet<int>();
        var disposals = new HashSet<int>();
        var delays = new HashSet<int>();
        var loops = new HashSet<int>();
        bool noLoop = false,
            transparentOn = false,
            transparentOff = false,
            xmpWithTrailer = false,
            xmpWithout = false,
            icc = false,
            outside = false,
            oneByOne = false,
            atEdge = false;
        foreach (ConformanceCase row in GifManifest.Cases.Where(c => c.Outcome == "decode"))
        {
            byte[] file = File.ReadAllBytes(Path.Combine(GifDir, row.Input));
            versions.Add(Encoding.ASCII.GetString(file, 3, 3));
            GifQa.FileStruct parsed;
            try
            {
                parsed = GifQa.Parse(file);
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or InvalidDataException or ArgumentException)
            {
                continue;
            }
            if (parsed.GlobalEntries > 0)
                tableSizes.Add(parsed.GlobalEntries);
            if (parsed.NetscapeCounts.Count == 0)
                noLoop = true;
            foreach (int c in parsed.NetscapeCounts)
                loops.Add(c);
            foreach (GifQa.FrameStruct f in parsed.Frames)
            {
                if (f.LocalEntries > 0)
                    localSizes.Add(f.LocalEntries);
                if (f.Interlaced)
                    interlacedHeights.Add(f.H);
                disposals.Add(f.Disposal);
                delays.Add(f.DelayCs);
                if (f.HasTransparency)
                    transparentOn = true;
                else
                    transparentOff = true;
                if (f.X + f.W > parsed.Width || f.Y + f.H > parsed.Height)
                    outside = true;
                if (f.W == 1 && f.H == 1)
                    oneByOne = true;
                if (f.X + f.W == parsed.Width || f.Y + f.H == parsed.Height)
                    atEdge = true;
            }
            string text = Encoding.Latin1.GetString(file);
            int xmpAt = text.IndexOf("XMP DataXMP", StringComparison.Ordinal);
            if (xmpAt >= 0)
            {
                byte[] magic = GifQa.MagicTrailer();
                if (file.AsSpan(xmpAt).IndexOf(magic) >= 0)
                    xmpWithTrailer = true;
                else
                    xmpWithout = true;
            }
            if (text.Contains("ICCRGBG1012", StringComparison.Ordinal))
                icc = true;
        }
        int[] powers = [.. Enumerable.Range(1, 8).Select(b => 1 << b)];
        Assert.Contains("87a", versions);
        Assert.Contains("89a", versions);
        Assert.Empty(powers.Except(tableSizes));
        Assert.Empty(powers.Except(localSizes));
        Assert.Empty(Enumerable.Range(1, 9).Except(interlacedHeights));
        Assert.Empty(Enumerable.Range(0, 8).Except(disposals));
        Assert.True(transparentOn && transparentOff, "transparency on and off");
        Assert.True(noLoop, "no loop extension");
        Assert.Contains(0, loops);
        Assert.Contains(delays, d => d == 0);
        Assert.Contains(delays, d => d == 1);
        Assert.Contains(delays, d => d == 65535);
        Assert.True(xmpWithTrailer && xmpWithout, "XMP with and without the magic trailer");
        Assert.True(icc, "ICC");
        Assert.True(outside, "a frame outside the screen");
        Assert.True(oneByOne, "a 1x1 frame");
        Assert.True(atEdge, "a frame at the screen's edge");
        Assert.Contains(3, loops);
        Assert.Contains(GifManifest.Cases, c => c.LoopCount == 4);
        Assert.Contains(GifManifest.Cases, c => c.Outcome == "refuse");
        Assert.Contains(GifManifest.Cases, c => c.Warnings?.Contains("gif.truncated") == true);
        Assert.Contains(GifManifest.Cases, c => c.Warnings?.Contains("gif.unknown-block") == true);
        Assert.Contains(GifManifest.Cases, c => c.Warnings?.Contains("gif.corrupt-frame-data") == true);
    }

    [Theory]
    [MemberData(nameof(GifCases))]
    public void a2_identify_equals_decode_and_decode_frames_and_decodes_no_lzw(string id)
    {
        ConformanceCase row = CaseOf(id);
        byte[] file = File.ReadAllBytes(Path.Combine(GifDir, row.Input));
        int before = GifFrameDecoder.LzwDecodersCreated;

        if (row.Outcome == "refuse")
        {
            Assert.Throws<MalformedFileException>(() => GifQa.Identify(file));
            Assert.Equal(before, GifFrameDecoder.LzwDecodersCreated);
            return;
        }

        ImageInfo identified = GifQa.Identify(file);
        Assert.Equal(before, GifFrameDecoder.LzwDecodersCreated);

        Decoded all = GifQa.DecodeAll(file);
        Got last = GifQa.DecodeOne(file, identified.FrameCount!.Value - 1);
        Assert.NotNull(last.Header);

        ImageInfo single;
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var collector = new Collector();
            single = Codec.Decode(
                source,
                new DecodeRequest { Frame = identified.FrameCount.Value - 1 },
                collector.BeginFrame(0, TimeSpan.Zero)!,
                Ct
            );
        }

        foreach (ImageInfo other in new[] { all.Info, single })
        {
            Assert.Equal(identified.FrameCount, other.FrameCount);
            Assert.Equal(identified.Animation, other.Animation);
            Assert.Equal(identified.PixelFormat, other.PixelFormat);
            Assert.Equal(identified.Xmp, other.Xmp);
            Assert.Equal(identified.IccProfile, other.IccProfile);
            Assert.Equal(StructuralCodes(identified.Warnings), StructuralCodes(other.Warnings));
        }
        Assert.DoesNotContain(identified.Warnings, w => w.Code == "gif.corrupt-frame-data");
        Assert.True(GifFrameDecoder.LzwDecodersCreated >= before);
    }

    [Fact]
    public void a2_the_lzw_counter_moves_when_frames_are_decoded_so_a_zero_for_identify_means_something()
    {
        byte[] file = GifQa.File(
            2,
            2,
            GifQa.Table(2, Col.Red, Col.Blue),
            [
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 1),
                }.Bytes(2),
            ]
        );
        int before = GifFrameDecoder.LzwDecodersCreated;
        _ = GifQa.Identify(file);
        Assert.Equal(before, GifFrameDecoder.LzwDecodersCreated);
        _ = GifQa.DecodeAll(file);
        Assert.True(GifFrameDecoder.LzwDecodersCreated > before);
    }

    // ===== A3: disposal 0-7, each after each other ===================================================================

    // An 8x1 screen. Palette: 0 red, 1 green, 2 blue, 3 yellow, 7 the transparent index.
    private static readonly byte[] Pal8 = GifQa.Table(8, Col.Red, Col.Green, Col.Blue, Col.Yellow);

    // F0 fills the screen; F1 covers x 2-4 with disposal d; F2 covers x 4-6 with disposal e; F3 is the pixel x 7.
    // With `transparent`, F1's and F2's middle pixels hold the transparent index.
    private static byte[] DisposalFile(int d, int e, bool transparent)
    {
        int? t = transparent ? 7 : null;
        return GifQa.File(
            8,
            1,
            Pal8,
            [
                new GifQa.Img
                {
                    W = 8,
                    H = 1,
                    Indices = GifQa.Fill(8, 1, 0),
                }.Bytes(8),
                new GifQa.Img
                {
                    X = 2,
                    W = 3,
                    H = 1,
                    Indices = transparent ? [1, 7, 1] : [1, 1, 1],
                    Disposal = d,
                    Transparent = t,
                }.Bytes(8),
                new GifQa.Img
                {
                    X = 4,
                    W = 3,
                    H = 1,
                    Indices = transparent ? [2, 7, 2] : [2, 2, 2],
                    Disposal = e,
                    Transparent = t,
                }.Bytes(8),
                new GifQa.Img
                {
                    X = 7,
                    W = 1,
                    H = 1,
                    Indices = [3],
                }.Bytes(8),
            ]
        );
    }

    // The four canvases worked out by hand from §3 and Decision 7 (a) and (b).
    private static Cv[] DisposalExpected(int d, int e, bool transparent)
    {
        Cv f0 = new Cv(8, 1).Fill(0, 0, 8, 1, Col.Red);
        Cv f1 = f0.Clone().Fill(2, 0, 3, 1, Col.Green);
        if (transparent)
            f1.Set(3, 0, Col.Red);

        // Before F2 is drawn, F1's disposal acts on x 2-4: 2 clears to transparent, 3 and 4 restore what F0 left.
        Cv before2 = f1.Clone();
        if (d == 2)
            before2.Fill(2, 0, 3, 1, Col.Clear);
        else if (d is 3 or 4)
            before2.Fill(2, 0, 3, 1, Col.Red);
        Cv f2 = before2.Clone().Fill(4, 0, 3, 1, Col.Blue);
        if (transparent)
            f2.Set(5, 0, before2.At(5, 0));

        // Before F3 is drawn, F2's disposal acts on x 4-6: 3 and 4 restore what stood there before F2 was drawn.
        Cv before3 = f2.Clone();
        if (e == 2)
            before3.Fill(4, 0, 3, 1, Col.Clear);
        else if (e is 3 or 4)
            for (int x = 4; x <= 6; x++)
                before3.Set(x, 0, before2.At(x, 0));
        Cv f3 = before3.Clone().Fill(7, 0, 1, 1, Col.Yellow);
        return [f0, f1, f2, f3];
    }

    public static IEnumerable<TheoryDataRow<int, int, bool>> DisposalPairs() =>
        from d in Enumerable.Range(0, 8)
        from e in Enumerable.Range(0, 8)
        from t in new[] { false, true }
        select new TheoryDataRow<int, int, bool>(d, e, t);

    [Theory]
    [MemberData(nameof(DisposalPairs))]
    public void a3_every_disposal_after_every_disposal_gives_the_hand_computed_pixels(int d, int e, bool transparent)
    {
        Decoded decoded = GifQa.DecodeAll(DisposalFile(d, e, transparent));
        Cv[] expected = DisposalExpected(d, e, transparent);
        Assert.Equal(4, decoded.Frames.Count);
        for (int k = 0; k < 4; k++)
            GifQa.AssertCanvas(expected[k], decoded.Frames[k], $"disposals {d},{e} transparent={transparent} frame {k}");
        Assert.Empty(decoded.Info.Warnings);
    }

    [Fact]
    public void a3_restore_to_previous_over_a_region_a_disposal_2_frame_cleared_restores_the_cleared_pixels()
    {
        // F1 (green, x 2-4) is disposed to background, so x 2-4 is transparent when F2 (blue, x 4-6, disposal 3) draws.
        // F2's restore puts back what stood on x 4-6 before it drew: transparent at x 4, red at x 5 and 6.
        Decoded decoded = GifQa.DecodeAll(DisposalFile(2, 3, transparent: false));
        Cv expected = new Cv(8, 1)
            .Fill(0, 0, 2, 1, Col.Red)
            .Fill(2, 0, 3, 1, Col.Clear)
            .Fill(5, 0, 2, 1, Col.Red)
            .Fill(7, 0, 1, 1, Col.Yellow);
        GifQa.AssertCanvas(expected, decoded.Frames[3]);
        GifQa.AssertCanvas(
            new Cv(8, 1)
                .Fill(0, 0, 2, 1, Col.Red)
                .Fill(2, 0, 2, 1, Col.Clear)
                .Fill(4, 0, 3, 1, Col.Blue)
                .Fill(7, 0, 1, 1, Col.Red),
            decoded.Frames[2]
        );
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void a3_restore_to_previous_on_the_first_frame_restores_the_starting_transparent_canvas(int disposal)
    {
        byte[] file = GifQa.File(
            4,
            4,
            Pal8,
            [
                new GifQa.Img
                {
                    X = 1,
                    Y = 1,
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 0),
                    Disposal = disposal,
                }.Bytes(8),
                new GifQa.Img
                {
                    W = 1,
                    H = 1,
                    Indices = [1],
                }.Bytes(8),
            ]
        );
        Decoded decoded = GifQa.DecodeAll(file);
        GifQa.AssertCanvas(new Cv(4, 4).Fill(1, 1, 2, 2, Col.Red), decoded.Frames[0]);
        GifQa.AssertCanvas(new Cv(4, 4).Set(0, 0, Col.Green), decoded.Frames[1]);
    }

    // ===== A4: interlace ===============================================================================================

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(33)]
    public void a4_an_interlaced_image_decodes_to_the_pixels_of_its_sequential_twin(int height)
    {
        Col[] colours = [Col.Red, Col.Green, Col.Blue, Col.Yellow, Col.White, Col.Black, new(10, 20, 30), new(200, 100, 50)];
        const int width = 5;
        byte[] indices = GifQa.Indices(width, height, (x, y) => ((y * 3) + x) % 8);
        byte[] Build(bool interlaced) =>
            GifQa.File(
                width,
                height,
                GifQa.Table(8, colours),
                [
                    new GifQa.Img
                    {
                        W = width,
                        H = height,
                        Indices = indices,
                        Interlaced = interlaced,
                    }.Bytes(8),
                ]
            );
        Decoded sequential = GifQa.DecodeAll(Build(false));
        Decoded interlaced = GifQa.DecodeAll(Build(true));
        Assert.Equal(sequential.Frames[0].Data, interlaced.Frames[0].Data);
        Assert.Empty(interlaced.Info.Warnings);
        var want = Fr.Make(width, height, (x, y) => colours[indices[(y * width) + x]]);
        GifQa.AssertFrame(want, interlaced.Frames[0]);
        Assert.True(GifQa.Parse(Build(true)).Frames[0].Interlaced);
    }

    // ===== A5: damaged files recover ====================================================================================

    private static Col[] Five => [Col.Red, Col.Green, Col.Blue, Col.Yellow, Col.White];

    private static GifQa.Img PatternFrame(int w, int h, int shift, int sub = 255) =>
        new()
        {
            W = w,
            H = h,
            Indices = GifQa.Indices(w, h, (x, y) => ((x + (y * 2) + shift) % 4) + 1),
            SubBlockSize = sub,
        };

    private static Col PatternColour(int w, int shift, int x, int y) => Five[(x + (y * 2) + shift) % 4];

    [Fact]
    public void a5_a_file_cut_off_inside_frame_3s_data_decodes_four_frames_keeping_the_rows_drawn_before_the_cut()
    {
        const int w = 4,
            h = 8;
        GifQa.Img[] frames = [PatternFrame(w, h, 0), PatternFrame(w, h, 1), PatternFrame(w, h, 2), PatternFrame(w, h, 3, sub: 4)];
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        byte[] full = GifQa.File(w, h, palette, [.. frames.Select(f => f.Bytes(8)), PatternFrame(w, h, 0).Bytes(8)]);
        GifQa.FileStruct parsed = GifQa.Parse(full);
        Assert.Equal(5, parsed.Frames.Count);

        // Frame 3's data starts after its 10-byte descriptor and its code size byte. Keep two whole 4-byte
        // sub-blocks and cut inside the third, after its length byte and one data byte.
        int dataStart = parsed.Frames[3].DescriptorOffset + 10 + 1;
        byte[] cut = full[..(dataStart + (2 * 5) + 2)];
        byte[] kept = [.. Enumerable.Range(0, 2).SelectMany(b => full[(dataStart + (b * 5) + 1)..(dataStart + (b * 5) + 5)])];
        int produced = GifQa.LzwProduced(parsed.Frames[3].MinCode, kept);
        Assert.InRange(produced, 1, (w * h) - 1);

        Decoded decoded = GifQa.DecodeAll(cut);
        Assert.Equal(4, decoded.Frames.Count);
        Assert.Equal(4, decoded.Info.FrameCount);
        Assert.Equal(4, GifQa.Identify(cut).FrameCount);
        Assert.Equal(["gif.truncated"], decoded.WarningCodes);

        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(Fr.Make(w, h, (x, y) => PatternColour(w, k, x, y)), decoded.Frames[k], $"frame {k}");
        GifQa.AssertFrame(
            Fr.Make(w, h, (x, y) => (y * w) + x < produced ? PatternColour(w, 3, x, y) : PatternColour(w, 2, x, y)),
            decoded.Frames[3],
            "frame 3"
        );
    }

    [Fact]
    public void a5_an_invalid_lzw_code_in_frame_2_leaves_the_rest_of_its_region_and_warns_once_naming_frame_and_offset()
    {
        const int w = 4,
            h = 4;
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        // Minimum code size 2: clear 4, end 5, codes 3 bits wide. After the clear and the literal 1, the next free
        // code is 6, so a code of 7 names no entry.
        byte[] bad = GifQa.PackCodes((4, 3), (1, 3), (7, 3), (5, 3));
        byte[] file = GifQa.File(
            w,
            h,
            palette,
            [
                PatternFrame(w, h, 0).Bytes(8),
                PatternFrame(w, h, 1).Bytes(8),
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = [],
                    RawLzw = bad,
                    MinCodeOverride = 2,
                }.Bytes(8),
                PatternFrame(w, h, 3).Bytes(8),
            ]
        );
        int offset = GifQa
            .Parse(
                GifQa.File(
                    w,
                    h,
                    palette,
                    [PatternFrame(w, h, 0).Bytes(8), PatternFrame(w, h, 1).Bytes(8), PatternFrame(w, h, 2).Bytes(8)]
                )
            )
            .Frames[2]
            .DescriptorOffset;

        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(4, decoded.Frames.Count);
        DecodeWarning warning = Assert.Single(decoded.Info.Warnings);
        Assert.Equal("gif.corrupt-frame-data", warning.Code);
        Assert.Matches(@"\bframe 2\b", warning.Message);
        Assert.True(
            warning.Message.Contains(offset.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                || warning.Message.Contains(
                    offset.ToString("X", CultureInfo.InvariantCulture),
                    StringComparison.OrdinalIgnoreCase
                ),
            $"the message names the offset {offset}: {warning.Message}"
        );

        GifQa.AssertFrame(Fr.Make(w, h, (x, y) => PatternColour(w, 1, x, y)), decoded.Frames[1]);
        // Frame 2: the literal 1 before the bad code is drawn at pixel 0 (palette entry 1: red); the rest is frame 1's.
        GifQa.AssertFrame(
            Fr.Make(w, h, (x, y) => x == 0 && y == 0 ? Col.Red : PatternColour(w, 1, x, y)),
            decoded.Frames[2],
            "frame 2"
        );
        GifQa.AssertFrame(Fr.Make(w, h, (x, y) => PatternColour(w, 3, x, y)), decoded.Frames[3], "frame 3");
        Assert.Equal(4, GifQa.Identify(file).FrameCount);
        Assert.Empty(GifQa.Identify(file).Warnings);
    }

    [Fact]
    public void a5_an_unknown_block_introducer_after_frame_1_decodes_two_frames_with_one_unknown_block_warning()
    {
        const int w = 4,
            h = 4;
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        byte[] file = GifQa.File(
            w,
            h,
            palette,
            [PatternFrame(w, h, 0).Bytes(8), PatternFrame(w, h, 1).Bytes(8), GifQa.B(0x99), PatternFrame(w, h, 2).Bytes(8)]
        );
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(2, decoded.Frames.Count);
        Assert.Equal(["gif.unknown-block"], decoded.WarningCodes);
        Assert.Equal(2, GifQa.Identify(file).FrameCount);
        Assert.Equal(["gif.unknown-block"], GifQa.Identify(file).Warnings.Select(x => x.Code));
        GifQa.AssertFrame(Fr.Make(w, h, (x, y) => PatternColour(w, 1, x, y)), decoded.Frames[1]);
    }

    [Fact]
    public void a5_a_file_with_no_trailer_after_a_complete_last_frame_decodes_with_no_warning()
    {
        const int w = 4,
            h = 4;
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        byte[] file = GifQa.File(w, h, palette, [PatternFrame(w, h, 0).Bytes(8), PatternFrame(w, h, 1).Bytes(8)], trailer: false);
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(2, decoded.Frames.Count);
        Assert.Empty(decoded.Info.Warnings);
        Assert.Empty(GifQa.Identify(file).Warnings);
        GifQa.AssertFrame(Fr.Make(w, h, (x, y) => PatternColour(w, 1, x, y)), decoded.Frames[1]);
    }

    // ===== A6: what fails and what decodes =============================================================================

    [Fact]
    public void a6_a_file_whose_only_image_is_cut_off_decodes_its_partial_frame_0_with_truncated()
    {
        const int w = 4,
            h = 8;
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        byte[] full = GifQa.File(w, h, palette, [PatternFrame(w, h, 0, sub: 4).Bytes(8)]);
        GifQa.FrameStruct frame = GifQa.Parse(full).Frames[0];
        int dataStart = frame.DescriptorOffset + 10 + 1;
        byte[] cut = full[..(dataStart + 5 + 5 + 3)];
        byte[] kept = [.. full[(dataStart + 1)..(dataStart + 5)], .. full[(dataStart + 6)..(dataStart + 10)]];
        int produced = GifQa.LzwProduced(frame.MinCode, kept);

        Decoded decoded = GifQa.DecodeAll(cut);
        Assert.Single(decoded.Frames);
        Assert.Equal(["gif.truncated"], decoded.WarningCodes);
        GifQa.AssertFrame(
            Fr.Make(w, h, (x, y) => (y * w) + x < produced ? PatternColour(w, 0, x, y) : Col.Clear),
            decoded.Frames[0]
        );
        Assert.Equal(1, GifQa.Identify(cut).FrameCount);
    }

    private static byte[] DescriptorBytes(int w, int h, byte packed) =>
        GifQa.Cat(GifQa.B(0x2C, 0, 0, 0, 0), GifQa.Le16(w), GifQa.Le16(h), GifQa.B(packed));

    public static IEnumerable<TheoryDataRow<string, byte[]>> NoFrameFiles()
    {
        byte[] table = GifQa.Table(4, Col.Red, Col.Green);
        byte[] header = GifQa.Cat(GifQa.Header(), GifQa.Lsd(2, 2, 4), table);
        yield return new("no image descriptor, a trailer", GifQa.Cat(header, GifQa.Trailer));
        yield return new("no image descriptor, only a graphic control extension", GifQa.Cat(header, GifQa.Gce(0, null, 5)));
        yield return new("no image descriptor, the end of input", header);
        yield return new(
            "first image cut off inside its local table",
            GifQa.Cat(header, DescriptorBytes(2, 2, 0x80 | 1), table[..6])
        );
        yield return new(
            "first image followed by two bytes after its table",
            GifQa.Cat(header, DescriptorBytes(2, 2, 0x80 | 1), table, GifQa.B(2, 2))
        );
        yield return new(
            "first image with no table followed by two bytes",
            GifQa.Cat(header, DescriptorBytes(2, 2, 0), GifQa.B(2, 2))
        );
        yield return new(
            "an unknown block before any frame",
            GifQa.Cat(header, GifQa.B(0x77), GifQa.Cat(DescriptorBytes(2, 2, 0), GifQa.B(2, 1, 0x44, 0)))
        );
        yield return new("a truncated logical screen descriptor", GifQa.Cat(GifQa.Header(), GifQa.B(2, 0, 2, 0)));
        yield return new("only the signature and a version", GifQa.Header());
        yield return new(
            "a header not starting GIF8: GIF7",
            GifQa.Cat(GifQa.Ascii("GIF79a"), GifQa.Lsd(2, 2, 4), table, GifQa.Trailer)
        );
        yield return new("a header that is another format", GifQa.Cat(GifQa.B(0x89), GifQa.Ascii("PNG"), new byte[40]));
        yield return new("an empty input", []);
    }

    [Theory]
    [MemberData(nameof(NoFrameFiles))]
    public void a6_a_walk_that_ends_with_no_frame_or_a_bad_header_fails_with_malformed_file(string name, byte[] file)
    {
        Assert.NotNull(name);
        Assert.Throws<MalformedFileException>(() => GifQa.Identify(file));
        Assert.Throws<MalformedFileException>(() => GifQa.DecodeAll(file));
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(source, new DecodeRequest(), new Collector().BeginFrame(0, TimeSpan.Zero)!, Ct)
        );
    }

    [Theory]
    [InlineData("87a")]
    [InlineData("89a")]
    [InlineData("800")]
    [InlineData("8zz")]
    [InlineData("8.0")]
    public void a6_any_two_version_bytes_after_gif8_decode(string version)
    {
        byte[] palette = GifQa.Table(2, Col.Red, Col.Blue);
        byte[] file = GifQa.File(
            2,
            2,
            palette,
            [
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = [0, 1, 1, 0],
                    WriteGce = false,
                }.Bytes(2),
            ],
            version: version
        );
        Assert.Equal(version, Encoding.ASCII.GetString(file, 3, 3));
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Empty(decoded.Info.Warnings);
        GifQa.AssertFrame(Fr.Make(2, 2, (x, y) => (x + y) % 2 == 0 ? Col.Red : Col.Blue), decoded.Frames[0]);
        Assert.Equal(1, GifQa.Identify(file).FrameCount);
    }

    [Fact]
    public void a6_two_arbitrary_version_bytes_decode()
    {
        byte[] palette = GifQa.Table(2, Col.Red, Col.Blue);
        byte[] ok = GifQa.File(
            1,
            1,
            palette,
            [
                new GifQa.Img
                {
                    W = 1,
                    H = 1,
                    Indices = [1],
                    WriteGce = false,
                }.Bytes(2),
            ]
        );
        ok[4] = 0x00;
        ok[5] = 0xFF;
        Decoded decoded = GifQa.DecodeAll(ok);
        GifQa.AssertFrame(new Fr(1, 1, [Col.Blue]), decoded.Frames[0]);
    }

    // ===== A7: the LZW minimum code size ================================================================================

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(255)]
    public void a7_an_lzw_minimum_code_size_outside_1_to_8_is_a_corrupt_frame_not_an_exception(int minCode)
    {
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        byte[] file = GifQa.File(
            4,
            4,
            palette,
            [
                PatternFrame(4, 4, 0).Bytes(8),
                new GifQa.Img
                {
                    W = 4,
                    H = 4,
                    Indices = GifQa.Fill(4, 4, 1),
                    MinCodeOverride = minCode,
                }.Bytes(8),
                PatternFrame(4, 4, 2).Bytes(8),
            ]
        );

        Decoded all = GifQa.DecodeAll(file);
        Assert.Equal(3, all.Frames.Count);
        DecodeWarning warning = Assert.Single(all.Info.Warnings);
        Assert.Equal("gif.corrupt-frame-data", warning.Code);
        GifQa.AssertFrame(
            Fr.Make(4, 4, (x, y) => PatternColour(4, 0, x, y)),
            all.Frames[1],
            "the frame keeps its region as it was"
        );
        GifQa.AssertFrame(Fr.Make(4, 4, (x, y) => PatternColour(4, 2, x, y)), all.Frames[2], "the next frame decodes");

        Got single = GifQa.DecodeOne(file, 1);
        Assert.Equal(all.Frames[1].Data, single.Data);
        Got viaRegistry = GifQa.DecodeOneRegistry(file, 1);
        Assert.Equal(all.Frames[1].Data, viaRegistry.Data);
        Assert.Empty(GifQa.Identify(file).Warnings);
    }

    // ===== A8: limits, before any allocation sized by the offending value ============================================

    // Runs the action with AllocationHook recording the largest request, whatever the action throws.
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

    private static byte[] OneByOne(int index = 1) =>
        new GifQa.Img
        {
            W = 1,
            H = 1,
            Indices = [(byte)index],
            WriteGce = false,
        }.Bytes(2);

    private static readonly byte[] Pal2 = GifQa.Table(2, Col.Red, Col.Blue);

    private static void AssertLimit(byte[] file, DecodeLimits limits, long smallerThan, bool identifyToo = true)
    {
        (Exception? thrown, long largest) = Probe(() => GifQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(largest < smallerThan, $"decode requested {largest} bytes before refusing");
        if (!identifyToo)
            return;
        (thrown, largest) = Probe(() => GifQa.Identify(file, limits));
        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(largest < smallerThan, $"identify requested {largest} bytes before refusing");
    }

    [Fact]
    public void a8_a_frame_count_past_max_frames_is_refused_and_a_count_at_the_limit_is_not()
    {
        byte[] Frames(int count) => GifQa.File(2, 2, Pal2, Enumerable.Range(0, count).Select(i => OneByOne(i % 2)));
        AssertLimit(Frames(6), new DecodeLimits { MaxFrames = 5 }, 64 * 1024);
        Assert.Equal(
            5,
            GifQa.DecodeAll(Frames(5), new DecodeRequest { Limits = new DecodeLimits { MaxFrames = 5 } }).Frames.Count
        );
        Assert.Equal(5, GifQa.Identify(Frames(5), new DecodeLimits { MaxFrames = 5 }).FrameCount);
    }

    [Theory]
    [InlineData(40_000, 2, "width")]
    [InlineData(2, 40_000, "height")]
    [InlineData(3_000, 3_000, "pixels")]
    public void a8_a_logical_screen_past_the_limits_is_refused_before_the_canvas_is_allocated(int width, int height, string which)
    {
        byte[] file = GifQa.File(width, height, Pal2, [OneByOne()]);
        var limits = new DecodeLimits
        {
            MaxWidth = which == "width" ? 1_000 : 65_535,
            MaxHeight = which == "height" ? 1_000 : 65_535,
            MaxPixels = which == "pixels" ? 1_000_000 : 268_435_456,
        };
        AssertLimit(file, limits, 1 << 20);
    }

    [Theory]
    [InlineData(40_000, 2, "width")]
    [InlineData(2, 40_000, "height")]
    [InlineData(3_000, 3_000, "pixels")]
    public void a8_a_frame_descriptor_past_the_limits_is_refused_before_the_frame_is_decoded(int width, int height, string which)
    {
        // A small screen, then a second frame whose descriptor is far larger than the limits allow.
        byte[] file = GifQa.File(
            4,
            4,
            Pal2,
            [
                new GifQa.Img
                {
                    W = 4,
                    H = 4,
                    Indices = GifQa.Fill(4, 4, 0),
                }.Bytes(2),
                new GifQa.Img
                {
                    W = width,
                    H = height,
                    Indices = [],
                    RawLzw = GifQa.PackCodes((4, 3), (5, 3)),
                    MinCodeOverride = 2,
                }.Bytes(2),
            ]
        );
        var limits = new DecodeLimits
        {
            MaxWidth = which == "width" ? 1_000 : 65_535,
            MaxHeight = which == "height" ? 1_000 : 65_535,
            MaxPixels = which == "pixels" ? 1_000_000 : 268_435_456,
        };
        AssertLimit(file, limits, 1 << 20);
    }

    // 10x10 canvas (400 bytes), a full first frame, then 19 frames of 5x5 that restore to previous (3) or read as it (4).
    private static byte[] RestoringAnimation()
    {
        var parts = new List<byte[]>
        {
            new GifQa.Img
            {
                W = 10,
                H = 10,
                Indices = GifQa.Fill(10, 10, 0),
            }.Bytes(2),
        };
        for (int i = 0; i < 19; i++)
            parts.Add(
                new GifQa.Img
                {
                    W = 5,
                    H = 5,
                    Indices = GifQa.Fill(5, 5, 1),
                    Disposal = 3 + (i % 2),
                }.Bytes(2)
            );
        return GifQa.File(10, 10, Pal2, parts);
    }

    [Fact]
    public void a8_a_long_animation_restoring_on_every_frame_is_charged_one_copy_not_one_per_frame()
    {
        // Canvas 10 x 10 x 4 = 400; frame areas 100 + 19 x 25 = 575; one 5x5 copy is 25 bytes of indices-equivalent
        // or 100 bytes of RGBA. 1,075 admits any single copy; a copy per frame would need at least 19 x 25 = 475 more.
        byte[] file = RestoringAnimation();
        var limits = new DecodeLimits { MaxDecompressedBytes = 1_075 };
        Decoded decoded = GifQa.DecodeAll(file, new DecodeRequest { Limits = limits });
        Assert.Equal(20, decoded.Frames.Count);
    }

    [Theory]
    [InlineData(975)]
    [InlineData(999)]
    public void a8_a_decode_whose_canvas_copy_and_frame_areas_pass_max_decompressed_bytes_is_refused(long limit)
    {
        // 400 + 575 = 975 is the canvas and the frame areas alone; the restore copy is on top, and 999 is below even a
        // copy of 25 bytes (1,000), so both limits refuse.
        byte[] file = RestoringAnimation();
        Assert.Throws<ImageLimitExceededException>(() =>
            GifQa.DecodeAll(file, new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = limit } })
        );
    }

    [Fact]
    public void a8_a_canvas_past_max_decompressed_bytes_is_refused_before_it_is_allocated()
    {
        // 2,000 x 2,000 is below the 2,048 side limit past which a screen is replaced (Decision 7 (c)); 16 MB of canvas.
        byte[] file = GifQa.File(2_000, 2_000, Pal2, [OneByOne()]);
        var limits = new DecodeLimits { MaxDecompressedBytes = 1_000_000 };
        AssertLimit(file, limits, 1 << 20, identifyToo: false);
    }

    [Fact]
    public void a8_a_canvas_past_array_max_length_is_refused_under_raised_limits_without_allocating_it()
    {
        // The screen is 1x1; the first frame's 65,535 x 8,200 extent grows the canvas to 2,149,554,000 bytes (Decision 7 (d1)).
        long canvasBytes = 65_535L * 8_200 * 4;
        Assert.True(canvasBytes > (long)Array.MaxLength);
        byte[] file = GifQa.File(
            1,
            1,
            Pal2,
            [
                new GifQa.Img
                {
                    W = 65_535,
                    H = 8_200,
                    Indices = [],
                    RawLzw = GifQa.PackCodes((4, 3), (5, 3)),
                    MinCodeOverride = 2,
                }.Bytes(2),
            ]
        );
        var limits = new DecodeLimits { MaxPixels = long.MaxValue, MaxDecompressedBytes = long.MaxValue };
        (Exception? thrown, long largest) = Probe(() => GifQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(largest < 1 << 20, $"requested {largest} bytes before refusing");
    }

    private static byte[] XmpBlock(byte[] packet, bool trailer = true) =>
        GifQa.AppExtension("XMP DataXMP", GifQa.Cat(packet, trailer ? GifQa.MagicTrailer() : [], GifQa.B(0)));

    private static byte[] IccBlock(byte[] profile) => GifQa.AppExtension("ICCRGBG1012", GifQa.SubBlocks(profile));

    private static byte[] Filled(int count, byte value) => [.. Enumerable.Repeat(value, count)];

    [Fact]
    public void a8_xmp_plus_icc_past_max_metadata_bytes_is_refused_and_each_alone_is_not()
    {
        byte[] xmp = Filled(600, (byte)'x');
        byte[] icc = Filled(600, 0x11);
        byte[] Build(bool withXmp, bool withIcc) =>
            GifQa.File(2, 2, Pal2, [withXmp ? XmpBlock(xmp) : [], withIcc ? IccBlock(icc) : [], OneByOne()]);
        var limits = new DecodeLimits { MaxMetadataBytes = 1_000 };

        AssertLimit(Build(true, true), limits, 8_192);
        Assert.Equal(xmp, GifQa.Identify(Build(true, false), limits).Xmp);
        Assert.Equal(icc, GifQa.Identify(Build(false, true), limits).IccProfile);
    }

    [Fact]
    public void a8_a_huge_xmp_is_refused_before_a_buffer_the_size_of_the_offending_value_is_allocated()
    {
        byte[] file = GifQa.File(2, 2, Pal2, [XmpBlock(Filled(3_000_000, 0xFF)), OneByOne()]);
        var limits = new DecodeLimits { MaxMetadataBytes = 1_000 };
        AssertLimit(file, limits, 1 << 20);
    }

    [Fact]
    public void a8_a_second_xmp_block_is_skipped_with_no_allocation_over_one_kibibyte()
    {
        byte[] first = Filled(100, (byte)'a');
        byte[] file = GifQa.File(2, 2, Pal2, [XmpBlock(first), XmpBlock(Filled(400_000, 0xFF)), OneByOne()]);
        var limits = new DecodeLimits { MaxMetadataBytes = 64 * 1024 * 1024 };

        (Exception? thrown, long largest) = Probe(() => Assert.Equal(first, GifQa.Identify(file, limits).Xmp));
        Assert.Null(thrown);
        Assert.True(largest <= 1_024, $"identify requested {largest} bytes");
        (thrown, largest) = Probe(() => GifQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.Null(thrown);
        Assert.True(largest <= 1_024, $"decode requested {largest} bytes");
    }

    [Fact]
    public void a8_decode_of_frame_0_of_a_500_frame_file_succeeds_though_the_frames_together_pass_the_limit()
    {
        byte[] file = GifQa.File(
            10,
            10,
            Pal2,
            Enumerable
                .Range(0, 500)
                .Select(i =>
                    new GifQa.Img
                    {
                        W = 10,
                        H = 10,
                        Indices = GifQa.Fill(10, 10, i % 2),
                        WriteGce = false,
                    }.Bytes(2)
                )
        );
        // Canvas 400 + frame 0's 100 = 500 fits; 500 frames of 100 do not.
        var limits = new DecodeLimits { MaxDecompressedBytes = 600 };
        Assert.Equal(500, GifQa.Identify(file, limits).FrameCount);
        Got first = GifQa.DecodeOne(file, 0, limits: limits);
        GifQa.AssertFrame(Fr.Make(10, 10, (_, _) => Col.Red), first);
        Assert.Throws<ImageLimitExceededException>(() => GifQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Assert.Throws<ImageLimitExceededException>(() => GifQa.DecodeOne(file, 499, limits: limits));
    }

    // ===== A9: cancellation ===========================================================================================

    private static byte[] CommentBlocks(int count, int payload) =>
        GifQa.Cat([
            .. Enumerable
                .Range(0, count)
                .Select(_ =>
                    GifQa.Cat(
                        GifQa.B(0x21, 0xFE),
                        payload == 0 ? [] : GifQa.SubBlocks(Filled(payload, 0x20)),
                        payload == 0 ? GifQa.B(0) : []
                    )
                ),
        ]);

    private static void AssertCancelled(byte[] file, long mustReadLessThanAfterCancel, long triggerAt = 100)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var spy = new SpySource(file, triggerAt, cts.Cancel);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.DecodeFrames(spy, new DecodeRequest(), new Collector(), cts.Token)
        );
        Assert.True(
            spy.BytesAfterMarker < mustReadLessThanAfterCancel,
            $"read {spy.BytesAfterMarker} bytes after the token was cancelled; the file is {file.Length} bytes"
        );
        using var cts2 = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var spy2 = new SpySource(file, triggerAt, cts2.Cancel);
        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Identify(spy2, DecodeLimits.Default, cts2.Token));
        Assert.True(
            spy2.BytesAfterMarker < mustReadLessThanAfterCancel,
            $"identify read {spy2.BytesAfterMarker} bytes after cancel"
        );
    }

    [Fact]
    public void a9_a_token_cancelled_during_the_walk_stops_it_within_4096_blocks()
    {
        byte[] head = GifQa.Cat(GifQa.Header(), GifQa.Lsd(2, 2, 2), Pal2);
        byte[] file = GifQa.Cat(head, CommentBlocks(200_000, 0), OneByOne(), GifQa.Trailer);
        // 3-byte blocks: 4,096 of them are 12 KiB. Anything near the 600 KB file would mean no block-count check.
        AssertCancelled(file, 200_000);
    }

    [Fact]
    public void a9_a_token_cancelled_during_the_walk_stops_it_within_a_mebibyte_of_input()
    {
        byte[] head = GifQa.Cat(GifQa.Header(), GifQa.Lsd(2, 2, 2), Pal2);
        byte[] file = GifQa.Cat(head, CommentBlocks(2_100, 5_000), OneByOne(), GifQa.Trailer);
        Assert.True(file.Length > 8 * 1024 * 1024);
        // 5,000-byte comments are 20 blocks each; 1 MiB passes well before 4,096 blocks do.
        AssertCancelled(file, 3L * 1024 * 1024);
    }

    [Fact]
    public void a9_a_token_cancelled_during_metadata_assembly_stops_it_within_64_kibibytes()
    {
        byte[] file = GifQa.File(2, 2, Pal2, [XmpBlock(Filled(600_000, 0xFF)), OneByOne()]);
        // Sub-blocks of 255 bytes: 600 KB is about 2,350 of them, below 4,096, and under 1 MiB, so only the
        // metadata check can stop it early.
        AssertCancelled(file, 300_000, triggerAt: 1_000);
    }

    [Fact]
    public void a9_a_token_cancelled_inside_frame_2s_lzw_rows_stops_within_256_rows()
    {
        const int w = 64,
            h = 2_560;
        byte[] noise = GifQa.Indices(
            w,
            h,
            (x, y) => (int)(((uint)(((y * 7919) + (x * 104729)) ^ (x * y * 31)) * 2654435761u) >> 28) & 15
        );
        byte[] palette = GifQa.Table(16, [.. Enumerable.Range(0, 16).Select(i => new Col(i * 16, 255 - (i * 16), i))]);
        byte[] file = GifQa.File(
            w,
            h,
            palette,
            [
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = GifQa.Fill(w, h, 1),
                }.Bytes(16),
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = GifQa.Fill(w, h, 2),
                }.Bytes(16),
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = noise,
                }.Bytes(16),
            ]
        );
        GifQa.FrameStruct frame2 = GifQa.Parse(file).Frames[2];
        long dataBytes = file.Length - frame2.DescriptorOffset;
        Assert.True(dataBytes > 30_000, $"frame 2's data is {dataBytes} bytes");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var spy = new SpySource(file);
        var sink = new Collector
        {
            OnBegin = index =>
            {
                if (index == 2)
                    spy.Arm(3, cts.Cancel);
            },
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Codec.DecodeFrames(spy, new DecodeRequest(), sink, cts.Token));
        Assert.Equal(["begin 0", "begin-pixels 0"], sink.Events.Take(2));
        // 256 rows of 2,560 are a tenth of the data; allow three tenths.
        Assert.True(
            spy.BytesAfterMarker < dataBytes * 3 / 10,
            $"read {spy.BytesAfterMarker} of frame 2's {dataBytes} bytes after cancel"
        );
    }

    [Fact]
    public void a9_a_token_cancelled_after_a_frame_is_delivered_stops_in_the_next_frames_disposal()
    {
        const int w = 8,
            h = 1_200;
        byte[] file = GifQa.File(
            w,
            h,
            Pal2,
            [
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = GifQa.Fill(w, h, 0),
                }.Bytes(2),
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = GifQa.Fill(w, h, 1),
                    Disposal = 2,
                }.Bytes(2),
                new GifQa.Img
                {
                    W = w,
                    H = h,
                    Indices = GifQa.Fill(w, h, 0),
                }.Bytes(2),
            ]
        );
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int rowsOfFrame1 = 0;
        var sink = new Collector
        {
            AfterRows = (frame, _, rows) =>
            {
                if (frame == 1)
                    rowsOfFrame1 += rows;
            },
        };
        // The cancel comes from frame 1's disposal at row 256, so only the every-256-rows disposal check can stop it.
        var disposalRows = new List<long>();
        using IByteSource source = ByteSource.FromMemory(file);
        try
        {
            GifCheckpoints.Hook = (point, value) =>
            {
                if (point == GifCheckpoint.Disposal)
                {
                    disposalRows.Add(value);
                    if (value == 256)
                        cts.Cancel();
                }
            };
            Assert.ThrowsAny<OperationCanceledException>(() => Codec.DecodeFrames(source, new DecodeRequest(), sink, cts.Token));
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal(h, rowsOfFrame1);
        Assert.Equal([0L, 256L], disposalRows);
        Assert.DoesNotContain("begin 2", sink.Events);
    }

    // ===== A10: only the typed failures ===============================================================================

    private static DecodeLimits FuzzLimits =>
        new()
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxFrames = 16,
            MaxDecompressedBytes = 67_108_864,
        };

    private static bool IsTyped(Exception ex) =>
        ex is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException;

    private static void RunAll(string name, byte[] file, List<string> failures, bool registry)
    {
        DecodeLimits limits = FuzzLimits;
        void Try(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (IsTyped(ex)) { }
            catch (Exception ex)
            {
                failures.Add($"{name} {what}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Try("Identify", () => GifQa.Identify(file, limits));
        Try("DecodeFrames", () => GifQa.DecodeAll(file, new DecodeRequest { Limits = limits }));
        Try(
            "Decode last",
            () =>
            {
                ImageInfo info = GifQa.Identify(file, limits);
                GifQa.DecodeOne(file, (info.FrameCount ?? 1) - 1, limits: limits);
            }
        );
        if (!registry)
            return;
        Try(
            "registry Identify",
            () =>
            {
                using var source = ByteSource.FromMemory(file);
                GifQa.Registry.Identify(source, limits, null, Ct);
            }
        );
        Try("registry DecodeFrames", () => GifQa.DecodeAllRegistry(file, new DecodeRequest { Limits = limits }));
    }

    [Fact]
    public void a10_every_fuzz_seed_and_every_conformance_case_fails_only_with_a_typed_exception()
    {
        var failures = new List<string>();
        int files = 0;
        foreach (string part in new[] { "seeds", "corpus", "repros" })
        {
            string directory = VerificationAssets.Path($"fuzz/gif-decode/{part}");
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
                byte[] file = part == "seeds" ? bytes : bytes[1..];
                RunAll($"{part}/{Path.GetFileName(path)}", file, failures, registry: false);
                files++;
            }
        }
        Assert.True(files >= 5, $"only {files} fuzz inputs found");
        foreach (ConformanceCase row in GifManifest.Cases)
        {
            RunAll($"conformance/{row.Id}", File.ReadAllBytes(Path.Combine(GifDir, row.Input)), failures, registry: true);
            files++;
        }
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} of {files} inputs failed untyped:\n" + string.Join("\n", failures.Take(20))
        );
    }

    [Fact]
    public void a10_the_damaged_cases_of_the_corpus_decode_or_fail_typed_through_the_registry_too()
    {
        var failures = new List<string>();
        foreach (ConformanceCase row in GifManifest.Cases.Where(c => c.Warnings is { Count: > 0 } || c.Outcome == "refuse"))
            RunAll($"conformance/{row.Id}", File.ReadAllBytes(Path.Combine(GifDir, row.Input)), failures, registry: true);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.Contains(GifManifest.Cases, c => c.Warnings is { Count: > 0 });
    }

    // ===== A11: DecodeFrames and its sink ===============================================================================

    private static byte[] FourPatternFrames(int w, int h) =>
        GifQa.File(
            w,
            h,
            GifQa.Table(8, [Col.Black, .. Five]),
            Enumerable.Range(0, 4).Select(k => PatternFrame(w, h, k).Bytes(8))
        );

    [Fact]
    public void a11_decode_frames_from_frame_2_delivers_frames_2_onwards_only()
    {
        byte[] file = FourPatternFrames(6, 5);
        Decoded decoded = GifQa.DecodeAll(file, new DecodeRequest { Frame = 2 });
        Assert.Equal([2, 3], decoded.Frames.Select(f => f.Index));
        Assert.Equal(["begin 2", "begin-pixels 2"], decoded.Events.Take(2));
        Assert.DoesNotContain("begin 0", decoded.Events);
        Assert.DoesNotContain("begin 1", decoded.Events);
        // They are the frames of a full decode, composited from frame 0.
        Decoded full = GifQa.DecodeAll(file);
        Assert.Equal(full.Frames[2].Data, decoded.Frames[0].Data);
        Assert.Equal(full.Frames[3].Data, decoded.Frames[1].Data);
        Assert.Equal(4, decoded.Info.FrameCount);
    }

    [Fact]
    public void a11_a_sink_returning_null_for_frame_3_ends_the_decode_with_only_frame_2_written()
    {
        byte[] file = FourPatternFrames(6, 5);
        var collector = new Collector { StopAt = 3 };
        using IByteSource source = ByteSource.FromMemory(file);
        Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, collector, Ct);
        Assert.Equal([2], collector.Frames.Select(f => f.Index));
        Assert.Equal(5, collector.Frames[0].RowsWritten);
        Assert.Equal("begin 3", collector.Events[^1]);

        var fromStart = new Collector { StopAt = 3 };
        using IByteSource again = ByteSource.FromMemory(file);
        Codec.DecodeFrames(again, new DecodeRequest(), fromStart, Ct);
        Assert.Equal([0, 1, 2], fromStart.Frames.Select(f => f.Index));
    }

    [Fact]
    public void a11_every_row_of_a_frame_is_written_before_the_next_begin_frame_or_the_return()
    {
        const int w = 4,
            h = 600;
        byte[] file = GifQa.File(
            w,
            h,
            GifQa.Table(8, [Col.Black, .. Five]),
            Enumerable.Range(0, 3).Select(k => PatternFrame(w, h, k).Bytes(8))
        );
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(3, decoded.Frames.Count);
        int writtenRows = 0;
        int current = -1;
        foreach (string entry in decoded.Events)
        {
            string[] parts = entry.Split(' ');
            if (parts[0] == "begin")
            {
                if (current >= 0)
                    Assert.Equal(h, writtenRows);
                current = int.Parse(parts[1], CultureInfo.InvariantCulture);
                writtenRows = 0;
            }
            else if (parts[0] == "rows")
            {
                Assert.Equal(current, int.Parse(parts[1], CultureInfo.InvariantCulture));
                Assert.Equal(writtenRows, int.Parse(parts[2], CultureInfo.InvariantCulture));
                writtenRows += int.Parse(parts[3], CultureInfo.InvariantCulture);
            }
        }
        Assert.Equal(h, writtenRows);
        Assert.All(decoded.Frames, f => Assert.Equal(h, f.RowsWritten));
    }

    [Fact]
    public void a11_region_crops_every_delivered_frame()
    {
        const int w = 6,
            h = 5;
        byte[] file = FourPatternFrames(w, h);
        var region = new RectI(1, 2, 3, 2);
        Decoded decoded = GifQa.DecodeAll(file, new DecodeRequest { Region = region });
        Assert.Equal(4, decoded.Frames.Count);
        for (int k = 0; k < 4; k++)
        {
            Got frame = decoded.Frames[k];
            Assert.Equal(region, frame.Header!.Extent);
            Assert.Equal((3, 2), (frame.Width, frame.Height));
            GifQa.AssertFrame(Fr.Make(3, 2, (x, y) => PatternColour(w, k, x + 1, y + 2)), frame, $"frame {k}");
        }
    }

    [Fact]
    public void a11_a_one_frame_gif_is_a_still_with_no_animation_and_a_zero_delay()
    {
        byte[] file = GifQa.File(
            3,
            3,
            Pal2,
            [
                new GifQa.Img
                {
                    W = 3,
                    H = 3,
                    Indices = GifQa.Fill(3, 3, 1),
                    Delay = 50,
                }.Bytes(2),
            ]
        );
        ImageInfo info = GifQa.Identify(file);
        Assert.Equal(1, info.FrameCount);
        Assert.Null(info.Animation);
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Null(decoded.Info.Animation);
        Assert.Equal(1, decoded.Info.FrameCount);
        Assert.Equal(TimeSpan.Zero, Assert.Single(decoded.Frames).Delay);
    }

    // ===== A12: a frame past the count ================================================================================

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(1_000)]
    [InlineData(9_999)]
    public void a12_a_frame_at_or_past_the_frame_count_is_an_argument_out_of_range_everywhere(int frame)
    {
        byte[] file = FourPatternFrames(6, 5);
        byte[] three = GifQa.File(
            4,
            4,
            GifQa.Table(8, [Col.Black, .. Five]),
            Enumerable.Range(0, 3).Select(k => PatternFrame(4, 4, k).Bytes(8))
        );
        Assert.NotEmpty(file);
        Assert.Equal(3, GifQa.Identify(three).FrameCount);
        var request = new DecodeRequest { Frame = frame };
        var region = new RectI(0, 0, 2, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => GifQa.DecodeOneRegistry(three, frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => GifQa.DecodeAllRegistry(three, request));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using IByteSource source = ByteSource.FromMemory(three);
            GifQa.Registry.DecodeToBuffer(source, frame, cancellationToken: Ct);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            using IByteSource source = ByteSource.FromMemory(three);
            GifQa.Registry.DecodeRegion(source, frame, region, cancellationToken: Ct);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => GifQa.DecodeOne(three, frame));
        Assert.Throws<ArgumentOutOfRangeException>(() => GifQa.DecodeAll(three, request));
    }

    // ===== A13: delays are stored centiseconds x 10 ms ===================================================================

    [Fact]
    public void a13_the_delays_of_a_three_frame_animation_read_back_as_stored_with_no_floor()
    {
        byte[] file = GifQa.File(
            2,
            2,
            Pal2,
            [
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 0),
                    Delay = 0,
                }.Bytes(2),
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 1),
                    Delay = 1,
                }.Bytes(2),
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 0),
                    Delay = 7,
                }.Bytes(2),
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 1),
                    WriteGce = false,
                }.Bytes(2),
                new GifQa.Img
                {
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 1),
                    Delay = 65_535,
                }.Bytes(2),
            ]
        );
        TimeSpan[] expected =
        [
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(70),
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(655_350),
        ];
        ImageInfo info = GifQa.Identify(file);
        Assert.Equal(expected, info.Animation!.FrameDelays);
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(expected, decoded.Info.Animation!.FrameDelays);
        Assert.Equal(expected, decoded.Frames.Select(f => f.Delay));
        Assert.Equal(expected, GifQa.DecodeAllRegistry(file).Frames.Select(f => f.Delay));
    }

    // ===== A14: XMP and ICC ==========================================================================================

    private static readonly byte[] XmpPacket = Encoding.UTF8.GetBytes(
        "<?xpacket begin='﻿' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta><?xpacket end='w'?>"
    );

    private static byte[] IccProfile(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)((i * 37) + (i >> 3)))];

    [Fact]
    public void a14_a_gif_with_xmp_and_icc_blocks_reports_both_exactly_without_the_xmp_magic_trailer()
    {
        byte[] icc = IccProfile(700);
        byte[] file = GifQa.File(2, 2, Pal2, [IccBlock(icc), XmpBlock(XmpPacket), OneByOne()]);
        ImageInfo info = GifQa.Identify(file);
        Assert.Equal(XmpPacket, info.Xmp);
        Assert.Equal(icc, info.IccProfile);
        Decoded decoded = GifQa.DecodeAll(file);
        Assert.Equal(XmpPacket, decoded.Info.Xmp);
        Assert.Equal(icc, decoded.Info.IccProfile);
        Assert.Equal(icc, decoded.Frames[0].Header!.IccProfile);
        Assert.Empty(decoded.Info.Warnings);
    }

    [Fact]
    public void a14_an_xmp_block_without_the_magic_trailer_reports_its_raw_bytes_length_bytes_included()
    {
        byte[] payload = [.. Enumerable.Range(0, 300).Select(i => (byte)('a' + (i % 20)))];
        // Two sub-blocks, 255 and 45 bytes: the raw packet is [255] + 255 bytes + [45] + 45 bytes, without the terminator.
        byte[] raw = [.. GifQa.SubBlocks(payload)[..^1]];
        Assert.Equal(300 + 2, raw.Length);
        byte[] file = GifQa.File(2, 2, Pal2, [GifQa.AppExtension("XMP DataXMP", GifQa.SubBlocks(payload)), OneByOne()]);
        Assert.Equal(raw, GifQa.Identify(file).Xmp);
        Assert.Equal(raw, GifQa.DecodeAll(file).Info.Xmp);
    }

    [Fact]
    public void a14_encoding_with_icc_and_xmp_and_decoding_returns_both_byte_identical()
    {
        byte[] icc = IccProfile(1_000);
        Fr frame = Fr.Make(6, 4, (x, y) => (x + y) % 2 == 0 ? Col.Red : Col.Blue);
        foreach (GifPaletteMode mode in new[] { GifPaletteMode.Local, GifPaletteMode.Global })
        {
            byte[] gif = GifQa.Enc(
                [frame, frame],
                new GifEncoderOptions { Metadata = new ImageMetadata(IccProfile: icc, Xmp: XmpPacket), Palette = mode }
            );
            ImageInfo info = GifQa.Identify(gif);
            Assert.Equal(icc, info.IccProfile);
            Assert.Equal(XmpPacket, info.Xmp);
            Decoded decoded = GifQa.DecodeAll(gif);
            Assert.Equal(icc, decoded.Info.IccProfile);
            Assert.Equal(XmpPacket, decoded.Info.Xmp);
            string text = Encoding.Latin1.GetString(gif);
            Assert.Contains("ICCRGBG1012", text, StringComparison.Ordinal);
            Assert.Contains("XMP DataXMP", text, StringComparison.Ordinal);
            Assert.True(gif.AsSpan().IndexOf(GifQa.MagicTrailer()) >= 0, "the XMP packet is followed by the magic trailer");
        }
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

    private static readonly byte[] TinyExif =
    [
        0x49,
        0x49,
        0x2A,
        0x00,
        0x08,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
    ];

    private static async Task<(byte[] Gif, ExportResult Result)> ExportGifAsync(
        DocumentMetadata metadata,
        MetadataPolicy policy,
        GifOptions? options = null
    )
    {
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), text: null);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-gifqa-{Guid.NewGuid():N}.gif");
        try
        {
            var settings = new ExportSettings(
                "gif",
                options ?? new GifOptions(Dither: false),
                Resize: null,
                policy,
                ExportColorMode.KeepWorkingProfile
            );
            ExportResult result = await service.ExportAsync(Revision(metadata), path, settings, null, Ct);
            return (await File.ReadAllBytesAsync(path, Ct), result);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a14_an_export_with_preserve_writes_the_xmp_and_warns_for_the_exif()
    {
        var metadata = new DocumentMetadata { ExifBlock = TinyExif, XmpBlock = XmpPacket };
        var (gif, result) = await ExportGifAsync(metadata, MetadataPolicy.Preserve);

        Assert.Equal(XmpPacket, GifQa.Identify(gif).Xmp);
        var notCarried = result.Warnings.Where(w => w.Code == "export.metadata-not-carried").ToArray();
        var warning = Assert.Single(notCarried);
        Assert.Contains("EXIF", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
    }

    // ===== A15: the exact path ============================================================================================

    // Three frames of 16x12 on a six-colour palette, with transparent pixels, one alpha of 127 and one of 128.
    private static Fr[] ExactFrames()
    {
        Col[] colours = [Col.Red, Col.Green, Col.Blue, Col.Yellow, new(10, 200, 30), new(90, 40, 160)];
        Fr Frame(int k) =>
            Fr.Make(
                16,
                12,
                (x, y) =>
                {
                    if ((x + (y * 3) + k) % 7 == 0)
                        return new Col(1, 2, 3, 0);
                    if (x == 4 && y == 4)
                        return new Col(200, 100, 50, 127);
                    if (x == 5 && y == 4)
                        return colours[4] with { A = 128 };
                    return colours[((x / 3) + (y / 2) + k) % 6];
                }
            );
        return [Frame(0), Frame(1), Frame(2)];
    }

    public static IEnumerable<TheoryDataRow<PaletteQuantizer, PaletteDither, GifPaletteMode, int>> ExactMatrix() =>
        from q in new[] { PaletteQuantizer.MedianCut, PaletteQuantizer.Wu }
        from d in new[] { PaletteDither.None, PaletteDither.FloydSteinberg, PaletteDither.Ordered }
        from m in new[] { GifPaletteMode.Local, GifPaletteMode.Global }
        from c in new[] { 256, 8 }
        select new TheoryDataRow<PaletteQuantizer, PaletteDither, GifPaletteMode, int>(q, d, m, c);

    [Theory]
    [MemberData(nameof(ExactMatrix))]
    public void a15_frames_that_fit_max_colors_decode_back_to_the_thresholded_input_exactly(
        PaletteQuantizer quantizer,
        PaletteDither dither,
        GifPaletteMode palette,
        int maxColors
    )
    {
        Fr[] frames = ExactFrames();
        var options = new GifEncoderOptions
        {
            Quantizer = quantizer,
            Dither = dither,
            Palette = palette,
            MaxColors = maxColors,
        };
        byte[] gif = GifQa.Enc(frames, options);
        Decoded decoded = GifQa.DecodeAll(gif);
        Assert.Equal(3, decoded.Frames.Count);
        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(frames[k].Thresholded(), decoded.Frames[k], $"frame {k}");
        Assert.Empty(decoded.Info.Warnings);
    }

    [Fact]
    public void a15_the_exact_path_holds_for_rgba8_input_and_single_frames_with_transparency()
    {
        Fr[] frames = ExactFrames();
        byte[] gif = GifQa.Enc([frames[0]], format: PixelFormat.Rgba8);
        GifQa.AssertFrame(frames[0].Thresholded(), GifQa.DecodeAll(gif).Frames[0]);
    }

    private static Fr ColourImage(int colours, bool opaque = true)
    {
        // 16x16 = 256 pixels; the first `colours` pixels take their own colour, the rest repeat the last one.
        Col Of(int i) => new(((i * 53) % 251) + 2, ((i * 97) % 241) + 2, ((i * 29) % 233) + 2);
        return Fr.Make(16, 16, (x, y) => Of(Math.Min(((y * 16) + x), colours - 1)));
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    public void a15_an_opaque_image_of_255_or_256_colours_keeps_its_palette_exactly(int colours)
    {
        Fr image = ColourImage(colours);
        Assert.Equal(colours, image.Px.Distinct().Count());
        byte[] gif = GifQa.Enc([image]);
        GifQa.FileStruct parsed = GifQa.Parse(gif);
        byte[] table = parsed.GlobalTable ?? parsed.Frames[0].LocalTable ?? throw new InvalidOperationException("no table");
        Assert.Equal(256 * 3, table.Length);
        HashSet<Col> palette =
        [
            .. Enumerable.Range(0, 256).Select(i => new Col(table[i * 3], table[(i * 3) + 1], table[(i * 3) + 2])),
        ];
        Assert.True(image.Px.Distinct().All(palette.Contains), "every colour of the image is in the palette");
        GifQa.AssertFrame(image, GifQa.DecodeAll(gif).Frames[0]);
        Assert.True(parsed.Frames[0].Indices.Distinct().Count() == colours);
    }

    // ===== A16: frame optimisation ======================================================================================

    private static GifQa.FrameStruct[] FramesOf(byte[] gif) => [.. GifQa.Parse(gif).Frames];

    [Fact]
    public void a16_a_moving_sprite_on_a_static_background_writes_the_bounding_box_of_the_changed_pixels()
    {
        const int w = 32,
            h = 24;
        Col sprite = Col.Blue;
        Fr Frame(int spriteX) =>
            Fr.Make(
                w,
                h,
                (x, y) =>
                    x >= spriteX && x < spriteX + 10 && y >= 3 && y < 13 ? sprite
                    : (x / 4) % 2 == 0 ? Col.Green
                    : Col.White
            );
        Fr[] frames = [Frame(2), Frame(7), Frame(12)];
        byte[] gif = GifQa.Enc(frames);
        GifQa.FrameStruct[] written = FramesOf(gif);
        Assert.Equal(3, written.Length);

        Assert.Equal(new RectI(0, 0, w, h), written[0].Rect);
        // Frame 1: the sprite leaves x 2-6 and enters x 12-16; x 7-11 is sprite in both frames.
        Assert.Equal(new RectI(2, 3, 15, 10), written[1].Rect);
        // Frame 2: it leaves x 7-11 and enters x 17-21; x 12-16 is sprite in both.
        Assert.Equal(new RectI(7, 3, 15, 10), written[2].Rect);
        Assert.All(written.Skip(1), f => Assert.Equal(1, f.Disposal));

        GifQa.FrameStruct f1 = written[1];
        Assert.True(f1.HasTransparency);
        for (int y = 0; y < f1.H; y++)
        for (int x = 0; x < f1.W; x++)
        {
            bool unchanged = x + f1.X is >= 7 and <= 11;
            Assert.Equal(unchanged, f1.Indices[(y * f1.W) + x] == f1.TransparentIndex);
        }
        GifQa.FrameStruct f2 = written[2];
        Assert.True(f2.HasTransparency);
        for (int y = 0; y < f2.H; y++)
        for (int x = 0; x < f2.W; x++)
        {
            bool unchanged = x + f2.X is >= 12 and <= 16;
            Assert.Equal(unchanged, f2.Indices[(y * f2.W) + x] == f2.TransparentIndex);
        }

        Decoded decoded = GifQa.DecodeAll(gif);
        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(frames[k], decoded.Frames[k], $"frame {k}");
    }

    [Fact]
    public void a16_a_frame_followed_by_one_that_makes_a_drawn_pixel_transparent_is_a_clearing_frame_even_when_opaque()
    {
        const int w = 8,
            h = 6;
        Col[] pattern = [Col.Red, Col.Green, Col.Blue];
        Fr f0 = Fr.Make(w, h, (x, y) => pattern[(x + y) % 3]);
        Fr f1 = Fr.Make(w, h, (x, y) => x is 2 or 3 && y is 1 or 2 ? Col.Yellow : pattern[(x + y) % 3]);
        Fr f2 = Fr.Make(w, h, (x, y) => x == 5 && y == 4 ? Col.Clear : f1.At(x, y));
        byte[] gif = GifQa.Enc([f0, f1, f2]);
        GifQa.FrameStruct[] written = FramesOf(gif);
        Assert.Equal(3, written.Length);

        // Frame 1 is fully opaque: its changed and opaque pixels cover the whole screen.
        Assert.Equal(new RectI(0, 0, w, h), written[1].Rect);
        Assert.Equal(2, written[1].Disposal);
        Assert.True(written[1].HasTransparency);
        // Frame 2 follows a cleared canvas, so it is drawn from its opaque pixels, and frame 0 had no transparency.
        Assert.Equal(1, written[2].Disposal);

        Decoded decoded = GifQa.DecodeAll(gif);
        GifQa.AssertFrame(f0, decoded.Frames[0]);
        GifQa.AssertFrame(f1, decoded.Frames[1]);
        GifQa.AssertFrame(f2, decoded.Frames[2]);
    }

    [Fact]
    public void a16_a_clearing_frame_covers_the_bounding_box_of_its_changed_and_opaque_pixels()
    {
        const int w = 12,
            h = 8;
        // Frame 0: a red 3x3 block at (1,1). Frame 1 keeps it and adds a blue 3x3 block at (4,2). Frame 2 makes the
        // blue block's corner pixel (4,2) transparent, so frame 1 must be a clearing frame.
        Fr f0 = Fr.Make(w, h, (x, y) => x is >= 1 and <= 3 && y is >= 1 and <= 3 ? Col.Red : Col.Clear);
        Fr f1 = Fr.Make(w, h, (x, y) => x is >= 4 and <= 6 && y is >= 2 and <= 4 ? Col.Blue : f0.At(x, y));
        Fr f2 = Fr.Make(w, h, (x, y) => x == 4 && y == 2 ? Col.Clear : f1.At(x, y));
        byte[] gif = GifQa.Enc([f0, f1, f2]);
        GifQa.FrameStruct[] written = FramesOf(gif);
        Assert.Equal(3, written.Length);

        var screen = new RectI(0, 0, w, h);
        Assert.Equal(screen, written[0].Rect);
        Assert.Equal(1, written[0].Disposal);
        // Frame 1's changed pixels are the blue block, x 4-6, y 2-4; its opaque pixels are both blocks, x 1-6, y 1-4.
        // A clearing frame covers the bounding box of the two together.
        Assert.Equal(new RectI(1, 1, 6, 4), written[1].Rect);
        Assert.Equal(2, written[1].Disposal);
        Assert.True(written[1].HasTransparency);
        // Frame 0 holds transparent pixels, so the last frame covers the screen and clears it for the loop restart.
        Assert.Equal(screen, written[2].Rect);
        Assert.Equal(2, written[2].Disposal);

        Decoded decoded = GifQa.DecodeAll(gif);
        GifQa.AssertFrame(f0, decoded.Frames[0]);
        GifQa.AssertFrame(f1, decoded.Frames[1]);
        GifQa.AssertFrame(f2, decoded.Frames[2]);
    }

    [Fact]
    public void a16_a_sprite_on_a_transparent_canvas_writes_only_frame_0_and_the_last_over_the_whole_screen()
    {
        const int w = 20,
            h = 12;
        Fr Sprite(int x0) => Fr.Make(w, h, (x, y) => x >= x0 && x < x0 + 4 && y >= 4 && y < 8 ? Col.Blue : Col.Clear);
        Fr[] frames = [Sprite(1), Sprite(6), Sprite(11)];
        byte[] gif = GifQa.Enc(frames);
        GifQa.FrameStruct[] written = FramesOf(gif);
        Assert.Equal(3, written.Length);

        var screen = new RectI(0, 0, w, h);
        Assert.Equal(screen, written[0].Rect);
        Assert.Equal(screen, written[2].Rect);
        Assert.Equal(2, written[2].Disposal);
        Assert.NotEqual(screen, written[1].Rect);
        // Frame 1 is drawn against a cleared canvas, so it is its own opaque pixels: the 4x4 sprite.
        Assert.Equal(new RectI(6, 4, 4, 4), written[1].Rect);
        Assert.Equal(2, written[1].Disposal);

        Decoded decoded = GifQa.DecodeAll(gif);
        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(frames[k], decoded.Frames[k], $"frame {k}");
    }

    // ===== A17: quantizers and dithers ====================================================================================

    private static Fr Gradient(bool hole = false) =>
        Fr.Make(
            64,
            64,
            (x, y) => hole && x is >= 20 and < 30 && y is >= 20 and < 30 ? Col.Clear : new Col(x * 4, y * 4, ((x + y) * 2) % 256)
        );

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut, 256)]
    [InlineData(PaletteQuantizer.MedianCut, 16)]
    [InlineData(PaletteQuantizer.MedianCut, 2)]
    [InlineData(PaletteQuantizer.Wu, 256)]
    [InlineData(PaletteQuantizer.Wu, 16)]
    [InlineData(PaletteQuantizer.Wu, 2)]
    public void a17_a_frame_of_more_than_256_colours_reduces_to_at_most_max_colors_entries(PaletteQuantizer kind, int maxColors)
    {
        foreach (bool hole in new[] { false, true })
        {
            Fr image = Gradient(hole);
            Assert.True(image.Px.Distinct().Count() > 256);
            byte[] gif = GifQa.Enc([image], new GifEncoderOptions { Quantizer = kind, MaxColors = maxColors });
            GifQa.FrameStruct frame = GifQa.Parse(gif).Frames[0];
            Assert.True(frame.Indices.Distinct().Count() <= maxColors, $"{frame.Indices.Distinct().Count()} entries used");
            Got decoded = GifQa.DecodeAll(gif).Frames[0];
            HashSet<Col> seen = [.. decoded.ToFr().Px];
            Assert.True(seen.Count <= maxColors, $"{seen.Count} colours decoded, hole={hole}");
            if (hole)
                Assert.Equal(Col.Clear, decoded.At(25, 25));
        }
    }

    [Theory]
    [InlineData(PaletteDither.Ordered)]
    [InlineData(PaletteDither.FloydSteinberg)]
    public void a17_ordered_and_floyd_steinberg_are_deterministic_differ_from_none_and_keep_transparent_pixels_transparent(
        PaletteDither dither
    )
    {
        Fr image = Gradient(hole: true);
        GifEncoderOptions Options(PaletteDither d) =>
            new()
            {
                Quantizer = PaletteQuantizer.MedianCut,
                MaxColors = 16,
                Dither = d,
            };
        byte[] first = GifQa.Enc([image], Options(dither));
        byte[] second = GifQa.Enc([image], Options(dither));
        Assert.Equal(first, second);

        byte[] plain = GifQa.Enc([image], Options(PaletteDither.None));
        Assert.NotEqual(GifQa.Parse(plain).Frames[0].Indices, GifQa.Parse(first).Frames[0].Indices);

        Got decoded = GifQa.DecodeAll(first).Frames[0];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            bool hole = x is >= 20 and < 30 && y is >= 20 and < 30;
            Assert.Equal(hole, decoded.At(x, y).A == 0);
        }
    }

    // ===== A18: Wu against median cut on the photographs ====================================================================

    [Fact]
    [Trait("Category", "Corpus")]
    public void a18_wu_has_a_mean_squared_error_no_larger_than_median_cut_over_the_24_photographs()
    {
        string directory = VerificationAssets.Path("benchmark/png/images");
        string[] photographs = [.. Directory.EnumerateFiles(directory, "*.png").Order(StringComparer.Ordinal)];
        Assert.Equal(24, photographs.Length);

        double wu = 0,
            medianCut = 0;
        foreach (string path in photographs)
        {
            using IByteSource source = ByteSource.FromFile(path);
            using PixelBuffer photo = GifQa.Registry.DecodeToBuffer(source, 0, null, PixelFormat.Rgba8, null, Ct);
            foreach (PaletteQuantizer kind in new[] { PaletteQuantizer.Wu, PaletteQuantizer.MedianCut })
            {
                using var output = new MemoryStream();
                Codec.Encode(
                    [new EncodeFrame(photo)],
                    output,
                    new GifEncoderOptions
                    {
                        Quantizer = kind,
                        MaxColors = 256,
                        Dither = PaletteDither.None,
                    },
                    Ct
                );
                Got decoded = GifQa.DecodeAll(output.ToArray()).Frames[0];
                Assert.Equal((photo.Width, photo.Height), (decoded.Width, decoded.Height));
                double squares = 0;
                for (int y = 0; y < photo.Height; y++)
                {
                    ReadOnlySpan<byte> row = photo.GetRow(0, y);
                    for (int x = 0; x < photo.Width; x++)
                    {
                        Col c = decoded.At(x, y);
                        double dr = row[x * 4] - c.R,
                            dg = row[(x * 4) + 1] - c.G,
                            db = row[(x * 4) + 2] - c.B;
                        squares += (dr * dr) + (dg * dg) + (db * db);
                    }
                }
                double mse = squares / (3.0 * photo.Width * photo.Height);
                if (kind == PaletteQuantizer.Wu)
                    wu += mse;
                else
                    medianCut += mse;
            }
        }
        wu /= photographs.Length;
        medianCut /= photographs.Length;
        Assert.True(wu <= medianCut, $"Wu MSE {wu:F3} exceeds median cut MSE {medianCut:F3}");
    }

    // ===== A19: global and local tables ===================================================================================

    private sealed class FirstWriteStream(int[] pulled) : MemoryStream
    {
        public int PulledAtFirstWrite { get; private set; } = -1;

        private void Note()
        {
            if (PulledAtFirstWrite < 0)
                PulledAtFirstWrite = pulled[0];
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Note();
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Note();
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Note();
            base.WriteByte(value);
        }
    }

    private static IEnumerable<EncodeFrame> Pulling(Fr[] frames, int[] counter, Action<int>? beforeYield = null)
    {
        for (int i = 0; i < frames.Length; i++)
        {
            counter[0]++;
            beforeYield?.Invoke(i);
            yield return new EncodeFrame(GifQa.Buffer(frames[i], PixelFormat.Bgra8), TimeSpan.FromMilliseconds(50));
        }
    }

    private static Fr[] ThreeColourFrames() =>
        [
            Fr.Make(6, 6, (x, _) => x < 3 ? Col.Red : Col.Green),
            Fr.Make(6, 6, (_, y) => y < 3 ? Col.Blue : Col.Yellow),
            Fr.Make(6, 6, (x, y) => (x + y) % 2 == 0 ? Col.White : Col.Black),
        ];

    [Fact]
    public void a19_global_mode_writes_one_global_table_and_no_local_table_and_pulls_every_frame_before_the_first_byte()
    {
        Fr[] frames = ThreeColourFrames();
        var pulled = new int[1];
        using var output = new FirstWriteStream(pulled);
        Codec.Encode(Pulling(frames, pulled), output, new GifEncoderOptions { Palette = GifPaletteMode.Global }, Ct);

        Assert.Equal(3, output.PulledAtFirstWrite);
        GifQa.FileStruct parsed = GifQa.Parse(output.ToArray());
        Assert.NotNull(parsed.GlobalTable);
        Assert.Equal(3, parsed.Frames.Count);
        Assert.All(parsed.Frames, f => Assert.Null(f.LocalTable));
        Decoded decoded = GifQa.DecodeAll(output.ToArray());
        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(frames[k], decoded.Frames[k]);
    }

    [Fact]
    public void a19_local_mode_writes_a_local_table_on_every_frame_and_no_global_table()
    {
        Fr[] frames = ThreeColourFrames();
        byte[] gif = GifQa.Enc(frames, new GifEncoderOptions { Palette = GifPaletteMode.Local });
        GifQa.FileStruct parsed = GifQa.Parse(gif);
        Assert.Null(parsed.GlobalTable);
        Assert.Equal(3, parsed.Frames.Count);
        Assert.All(parsed.Frames, f => Assert.NotNull(f.LocalTable));
        Decoded decoded = GifQa.DecodeAll(gif);
        for (int k = 0; k < 3; k++)
            GifQa.AssertFrame(frames[k], decoded.Frames[k]);
    }

    // ===== A20: options and encode errors ====================================================================================

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(257)]
    public void a20_max_colors_outside_2_to_256_is_refused(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { MaxColors = value });

    [Theory]
    [InlineData(-1)]
    [InlineData(65_537)]
    [InlineData(int.MinValue)]
    public void a20_a_loop_count_below_0_or_over_65536_is_refused(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { LoopCount = value });

    [Fact]
    public void a20_undefined_enum_values_are_refused_and_the_boundaries_are_accepted()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { Quantizer = (PaletteQuantizer)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { Quantizer = (PaletteQuantizer)(-1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { Dither = (PaletteDither)99 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifEncoderOptions { Palette = (GifPaletteMode)99 });
        var ok = new GifEncoderOptions { MaxColors = 2, LoopCount = 65_536 };
        Assert.Equal((2, 65_536), (ok.MaxColors, ok.LoopCount));
        Assert.Equal(256, new GifEncoderOptions { MaxColors = 256 }.MaxColors);
        Assert.Equal(0, new GifEncoderOptions().LoopCount);
    }

    private static EncodeFrame Ef(Fr frame, PixelFormat? format = null, TimeSpan? delay = null) =>
        new(GifQa.Buffer(frame, format ?? PixelFormat.Bgra8), delay ?? TimeSpan.FromMilliseconds(50));

    private static IEnumerable<EncodeFrame> Sequence(int count, int badIndex, Func<EncodeFrame> bad, int size = 6)
    {
        for (int i = 0; i < count; i++)
            yield return i == badIndex ? bad() : Ef(Fr.Make(size, size, (x, y) => (x + y + i) % 2 == 0 ? Col.Red : Col.Blue));
    }

    public static IEnumerable<TheoryDataRow<string>> BadFrameKinds() =>
        new[] { "size", "format", "negative delay", "delay over 65535 cs" }.Select(k => new TheoryDataRow<string>(k));

    private static EncodeFrame BadFrame(string kind) =>
        kind switch
        {
            "size" => Ef(Fr.Make(7, 6, (_, _) => Col.Red)),
            "format" => new EncodeFrame(PixelBuffer.Allocate(6, 6, PixelFormat.Rgba16), TimeSpan.FromMilliseconds(50)),
            "negative delay" => Ef(Fr.Make(6, 6, (_, _) => Col.Red), delay: TimeSpan.FromMilliseconds(-10)),
            _ => Ef(Fr.Make(6, 6, (_, _) => Col.Red), delay: TimeSpan.FromSeconds(656)),
        };

    [Theory]
    [MemberData(nameof(BadFrameKinds))]
    public void a20_a_bad_frame_is_an_argument_exception_and_global_mode_writes_nothing(string kind)
    {
        foreach (int badIndex in new[] { 0, 1, 3 })
        {
            using var output = new MemoryStream();
            Assert.ThrowsAny<ArgumentException>(() =>
                Codec.Encode(
                    Sequence(5, badIndex, () => BadFrame(kind)),
                    output,
                    new GifEncoderOptions { Palette = GifPaletteMode.Global },
                    Ct
                )
            );
            Assert.Equal(0, output.Length);
        }
    }

    [Theory]
    [MemberData(nameof(BadFrameKinds))]
    public void a20_in_local_mode_a_bad_frame_3_throws_before_any_byte_of_it_is_written(string kind)
    {
        foreach (int badIndex in new[] { 2, 3 })
        {
            using var output = new MemoryStream();
            Assert.ThrowsAny<ArgumentException>(() =>
                Codec.Encode(Sequence(5, badIndex, () => BadFrame(kind)), output, new GifEncoderOptions(), Ct)
            );
            byte[] written = output.ToArray();
            int images = written.Length == 0 ? 0 : GifQa.Parse(written).Frames.Count;
            Assert.True(images <= badIndex, $"{images} images written before the bad frame {badIndex}");
        }
    }

    [Fact]
    public void a20_an_empty_sequence_is_an_argument_exception_and_writes_nothing()
    {
        foreach (GifPaletteMode mode in new[] { GifPaletteMode.Local, GifPaletteMode.Global })
        {
            using var output = new MemoryStream();
            Assert.ThrowsAny<ArgumentException>(() => Codec.Encode([], output, new GifEncoderOptions { Palette = mode }, Ct));
            Assert.Equal(0, output.Length);
        }
    }

    // ===== A21: loop counts ==================================================================================================

    [Theory]
    [InlineData(1, -1)]
    [InlineData(0, 0)]
    [InlineData(3, 2)]
    public void a21_the_loop_count_is_written_as_the_netscape_count_and_reads_back(int loopCount, int expectedField)
    {
        Fr[] frames = [Fr.Make(4, 4, (_, _) => Col.Red), Fr.Make(4, 4, (_, _) => Col.Blue)];
        byte[] gif = GifQa.Enc(frames, new GifEncoderOptions { LoopCount = loopCount });
        GifQa.FileStruct parsed = GifQa.Parse(gif);
        if (expectedField < 0)
        {
            Assert.Empty(parsed.NetscapeCounts);
            Assert.DoesNotContain("NETSCAPE2.0", Encoding.Latin1.GetString(gif), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal([expectedField], parsed.NetscapeCounts);
        }
        Assert.Equal(loopCount, GifQa.Identify(gif).Animation!.LoopCount);
        Assert.Equal(loopCount, GifQa.DecodeAll(gif).Info.Animation!.LoopCount);
    }

    // ===== A22: the gif-encode corpus ========================================================================================

    private static string EncodeDir => GifQa.ConformanceDir("gif-encode");

    public static IEnumerable<TheoryDataRow<string>> EncodeCases() =>
        GifEncodeCorpus.Load(EncodeDir).Cases.Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(EncodeCases))]
    public void a22_every_gif_encode_case_encodes_to_its_recorded_sha256(string id)
    {
        GifEncodeCorpus corpus = GifEncodeCorpus.Load(EncodeDir);
        GifEncodeCase row = corpus.Cases.Single(c => c.Id == id);
        byte[] encoded = corpus.Encode(EncodeDir, row, GifQa.Registry);
        Assert.Equal(row.Sha256, GifQa.Sha256(encoded));
        Assert.Equal(row.Sha256, GifQa.Sha256(File.ReadAllBytes(Path.Combine(EncodeDir, row.Output))));
    }

    private static Fr ReadPam8(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int end = bytes.AsSpan().IndexOf("ENDHDR\n"u8);
        string[] header = Encoding.ASCII.GetString(bytes, 0, end).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int Field(string name) =>
            int.Parse(
                header.Single(l => l.StartsWith(name + " ", StringComparison.Ordinal))[(name.Length + 1)..],
                CultureInfo.InvariantCulture
            );
        int w = Field("WIDTH"),
            h = Field("HEIGHT");
        Assert.Equal(4, Field("DEPTH"));
        Assert.Equal(255, Field("MAXVAL"));
        int at = end + 7;
        return Fr.Make(
            w,
            h,
            (x, y) =>
            {
                int p = at + (((y * w) + x) * 4);
                return new Col(bytes[p], bytes[p + 1], bytes[p + 2], bytes[p + 3]);
            }
        );
    }

    [Theory]
    [MemberData(nameof(EncodeCases))]
    public void a22_exact_cases_decode_to_the_thresholded_source_frames_and_the_metadata_case_keeps_its_bytes(string id)
    {
        GifEncodeCorpus corpus = GifEncodeCorpus.Load(EncodeDir);
        GifEncodeCase row = corpus.Cases.Single(c => c.Id == id);
        GifEncodeSource source = corpus.SourceOf(row);
        byte[] gif = File.ReadAllBytes(Path.Combine(EncodeDir, row.Output));
        Decoded decoded = GifQa.DecodeAll(gif);
        Assert.Equal(source.Frames.Count, decoded.Frames.Count);
        if (row.Exact)
            for (int k = 0; k < source.Frames.Count; k++)
                GifQa.AssertFrame(
                    ReadPam8(Path.Combine(EncodeDir, source.Frames[k])).Thresholded(),
                    decoded.Frames[k],
                    $"{id} frame {k}"
                );
        if (source.Icc is not null)
            Assert.Equal(File.ReadAllBytes(Path.Combine(EncodeDir, source.Icc)), decoded.Info.IccProfile);
        if (source.Xmp is not null)
            Assert.Equal(File.ReadAllBytes(Path.Combine(EncodeDir, source.Xmp)), decoded.Info.Xmp);
        Assert.Equal(row.LoopCount, source.Frames.Count > 1 ? decoded.Info.Animation!.LoopCount : row.LoopCount);
    }

    // ===== A23: one codec on parallel threads ================================================================================

    [Fact]
    public void a23_one_codec_decoding_eight_corpus_files_on_parallel_threads_equals_decoding_them_one_by_one()
    {
        ConformanceCase[] decodable = [.. GifManifest.Cases.Where(c => c.Outcome == "decode")];
        ConformanceCase[] animated = [.. decodable.Where(c => c.Frames is { Count: > 2 })];
        ConformanceCase[] stills = [.. decodable.Where(c => c.Frames is null && c.Warnings is null)];
        ConformanceCase[] chosen = [.. animated.Take(4), .. stills.Skip(10).Take(4)];
        Assert.Equal(8, chosen.Length);
        byte[][] files = [.. chosen.Select(c => File.ReadAllBytes(Path.Combine(GifDir, c.Input)))];

        var shared = new GifCodec();
        byte[][] serial = [.. files.Select(f => AllData(GifQa.DecodeAll(f, codec: shared)))];
        Assert.Contains(chosen, c => c.Frames is not null);

        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        for (int round = 0; round < 30; round++)
        {
            Parallel.For(
                0,
                8,
                new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Ct },
                i =>
                {
                    byte[] data = AllData(GifQa.DecodeAll(files[i], codec: shared));
                    if (!data.AsSpan().SequenceEqual(serial[i]))
                        failures.Add($"round {round} file {chosen[i].Id}");
                }
            );
        }
        Assert.Empty(failures);
    }

    private static byte[] AllData(Decoded decoded) => [.. decoded.Frames.SelectMany(f => f.Data)];

    // ===== A24: the gif-decode fuzz target ================================================================================

    private static FuzzTarget GifFuzz =>
        FuzzTargets.Find("gif-decode") ?? throw new InvalidOperationException("no gif-decode target");

    private static byte[] FuzzInput(byte selector, byte[] file) => [selector, .. file];

    [Fact]
    public void a24_the_target_decodes_every_frame_or_one_frame_by_its_selector_byte()
    {
        byte[] file = FourPatternFrames(6, 5);
        var seenFrames = new HashSet<int>();
        for (int selector = 0; selector < 16; selector++)
        {
            var calls = new List<(string Kind, int Frame)>();
            GifDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                GifFuzz.Run(FuzzInput((byte)selector, file), new FuzzContext(Ct));
            }
            finally
            {
                GifDecodeTarget.RunHook = null;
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
    public void a24_the_target_lowers_max_frames_from_the_png_targets_16_at_most_and_is_seeded_by_ci_from_the_corpus_and_worst_seed()
    {
        Assert.InRange(GifDecodeTarget.Limits().MaxFrames, 1, 16);
        string workflow = File.ReadAllText(Path.Combine(GifQa.RepoRoot(), ".github", "workflows", "ci.yml"));
        Assert.Contains("--seeds tests/assets/verification/conformance/gif/cases", workflow, StringComparison.Ordinal);
        Assert.Contains("--seeds tests/assets/verification/fuzz/gif-decode/seeds", workflow, StringComparison.Ordinal);
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/gif-decode/seeds/fuzz-worst.gif")));
        Assert.NotEmpty(Directory.EnumerateFiles(GifQa.ConformanceDir("gif") + "/cases", "*.gif"));
    }

    [Fact]
    public void a24_the_worst_case_seed_runs_in_under_two_seconds_and_passes_the_oracle()
    {
        byte[] seed = File.ReadAllBytes(VerificationAssets.Path("fuzz/gif-decode/seeds/fuzz-worst.gif"));
        var elapsed = new TimeSpan[2];
        foreach (byte selector in new byte[] { 0, 1 })
        {
            using var oracle = new FuzzOracle();
            var clock = Stopwatch.StartNew();
            FuzzVerdict verdict = oracle.Evaluate(GifFuzz, FuzzInput(selector, seed), FuzzOracle.TheoryDeadline);
            clock.Stop();
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
            Assert.True(verdict.ExceptionType is null, $"selector {selector}: {verdict.ExceptionType}: {verdict.Message}");
            elapsed[selector] = clock.Elapsed;
        }
        Assert.SkipWhen(
            typeof(GifCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The two-second bound holds for a Release build; this is a Debug build."
        );
        for (int selector = 0; selector < elapsed.Length; selector++)
            Assert.True(
                elapsed[selector] < TimeSpan.FromSeconds(2),
                $"selector {selector}: {elapsed[selector].TotalMilliseconds:F0} ms"
            );
    }

    private sealed class DisagreeingCodec(GifCodec inner) : IImageCodec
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
        byte[] file = FourPatternFrames(6, 5);
        FuzzTarget honest = GifFuzz;
        FuzzTarget liar = GifDecodeTarget.TargetFor(() => new DisagreeingCodec(new GifCodec()));
        foreach (byte selector in new byte[] { 0, 1 })
        {
            using var oracle = new FuzzOracle();
            Assert.Equal(FuzzKind.Pass, oracle.Evaluate(honest, FuzzInput(selector, file), FuzzOracle.ReplayDeadline).Kind);
            FuzzVerdict verdict = oracle.Evaluate(liar, FuzzInput(selector, file), FuzzOracle.ReplayDeadline);
            Assert.NotEqual(FuzzKind.Pass, verdict.Kind);
        }
    }

    [Fact]
    public void a24_the_ledger_holds_a_clean_campaign_of_at_least_61_minutes_and_the_fuzz_floor_is_met()
    {
        string root = GifQa.RepoRoot();
        string[] lines = File.ReadAllLines(
            Path.Combine(root, "tests", "assets", "verification", "fuzz", "gif-decode", "campaigns.jsonl")
        );
        Assert.NotEmpty(lines);
        bool clean = false;
        foreach (string line in lines.Where(l => l.Length > 0))
        {
            using JsonDocument entry = JsonDocument.Parse(line);
            if (
                entry.RootElement.GetProperty("seconds").GetDouble() >= 61 * 60
                && entry.RootElement.GetProperty("findings").GetInt32() == 0
            )
                clean = true;
        }
        Assert.True(clean, "no ledger line of 61 minutes or more with no findings");

        var start = new ProcessStartInfo("python3")
        {
            WorkingDirectory = root,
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

    // ===== A25: bench rows ================================================================================================

    [Fact]
    public void a25_the_bench_table_has_exact_gif_rows_against_a_gif_native_and_keeps_the_existing_rows()
    {
        string root = GifQa.RepoRoot();
        using JsonDocument table = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json"))
        );
        JsonElement rows = table.RootElement.GetProperty("rows");
        foreach (string id in new[] { "gif.decode", "gif.encode" })
        {
            JsonElement row = rows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            Assert.Equal("exact", row.GetProperty("compare").GetString());
            Assert.Equal("gif", row.GetProperty("native").GetString());
        }
        Assert.True(table.RootElement.GetProperty("natives").TryGetProperty("gif", out JsonElement native));
        string natives = native.GetRawText();
        Assert.Contains("libnsgif", natives, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("giflib", natives, StringComparison.OrdinalIgnoreCase);

        // The rows above are the epic's deliverable and must still be in the current tree. The old rows are judged at the
        // epic's end (GifQa.EndSha), against the rows as master last gave the branch: the latest first-parent merge's second
        // parent, else the fork point. Rows master or a later epic changed are theirs, not this epic's.
        string[] parents =
            GitQa
                .TryRun("log", "--merges", "--first-parent", "-1", "--format=%P", GifQa.EndSha)
                ?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? [];
        string? before = GitQa.TryShow(parents.Length == 2 ? parents[1] : GifQa.BaseSha, "tests/Darkraise.Benchmarks/rows.json");
        string? atEnd = GitQa.TryShow(GifQa.EndSha, "tests/Darkraise.Benchmarks/rows.json");
        if (before is null || atEnd is null)
        {
            Assert.Skip("the epic's revisions are not in this clone");
            return;
        }
        using JsonDocument old = JsonDocument.Parse(before);
        using JsonDocument end = JsonDocument.Parse(atEnd);
        JsonElement endRows = end.RootElement.GetProperty("rows");
        string[] now = [.. endRows.EnumerateArray().Select(r => r.GetProperty("id").GetString()!)];
        foreach (JsonElement oldRow in old.RootElement.GetProperty("rows").EnumerateArray())
        {
            string id = oldRow.GetProperty("id").GetString()!;
            Assert.Contains(id, now);
            JsonElement current = endRows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            // Structural, not raw text: a Windows checkout's CRLF differs from git show's LF.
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

    // ===== A26: the NativeAOT checks, run under the JIT here ====================================================================

    [Fact]
    public void a26_the_gif_checks_exist_and_pass_under_the_check_host_with_both_simd_widths_expected_where_the_host_has_them()
    {
        Platform platform = Platform.Current();
        Check[] gifChecks = [.. CheckRegistry.All.Where(c => c.Module == "Imaging/Codecs/Gif")];
        Assert.Contains(
            gifChecks,
            c =>
                c.Name.Contains("decode", StringComparison.OrdinalIgnoreCase)
                && c.Name.Contains("frames", StringComparison.OrdinalIgnoreCase)
        );
        Assert.Contains(gifChecks, c => c.Name.Contains("round-trip", StringComparison.OrdinalIgnoreCase));

        string[] arguments = platform.Vector256
            ? ["--expect", "v128,v256", "--module", "Imaging/Codecs/Gif"]
            : ["--expect", "v128", "--module", "Imaging/Codecs/Gif"];
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = CheckHost.Run(arguments, CheckRegistry.All, platform, output, error, () => DateTimeOffset.UtcNow);
        Assert.True(exit == 0, output.ToString() + error);
        foreach (Check check in gifChecks)
            Assert.Contains(check.Name, output.ToString(), StringComparison.Ordinal);
    }

    // ===== A27: no project, no native import, no warnings ===============================================================

    [Fact]
    public void a27_the_change_adds_no_project_to_src()
    {
        string root = GifQa.RepoRoot();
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

        // What the epic added is judged over its own range (GifQa.BaseSha..GifQa.EndSha): diffing the base against the
        // current tree would judge every later epic's projects as this one's.
        string[]? added = GitQa.AddedSrcProjects(GifQa.BaseSha, GifQa.EndSha);
        if (added is null)
        {
            Assert.Skip("the epic's range is not in this clone");
            return;
        }
        Assert.Empty(added);
    }

    // A range that adds src projects: 436ef3b04 "feat(testing): add the two framework projects" added Darkraise.Testing and
    // its generator, and their lines in tools/gates/src-projects.txt (git log --diff-filter=A -- 'src/*.csproj').
    [Fact]
    public void a27_the_range_check_names_a_project_its_range_adds()
    {
        string[]? added = GitQa.AddedSrcProjects(
            "f43847c96f3e0dff5f506d2979a45cd2fa33f1c2",
            "436ef3b04929021c89072cb312c34b58f7b1d750"
        );
        if (added is null)
        {
            Assert.Skip("the range is not in this clone");
            return;
        }
        // Once from the added file and once from the added list line.
        Assert.Equal(2, added.Count(p => p == "src/Darkraise.Testing/Darkraise.Testing.csproj"));
        Assert.Equal(2, added.Count(p => p == "src/Darkraise.Testing.Generators/Darkraise.Testing.Generators.csproj"));
    }

    [Fact]
    public void a27_the_gif_sources_import_no_native_code()
    {
        string folder = Path.Combine(GifQa.RepoRoot(), "src", "Darkraise", "Imaging", "Codecs", "Gif");
        foreach (string path in Directory.EnumerateFiles(folder, "*.cs"))
        {
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("DllImport", text, StringComparison.Ordinal);
            Assert.DoesNotContain("LibraryImport", text, StringComparison.Ordinal);
            Assert.DoesNotContain("NativeLibrary", text, StringComparison.Ordinal);
        }
    }

    // ===== A28: documentation ===============================================================================================

    [Fact]
    public void a28_cs1591_is_an_error_over_the_codecs_folder_and_every_public_gif_member_has_an_xml_doc()
    {
        string root = GifQa.RepoRoot();
        string config = File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", ".editorconfig"));
        Assert.Contains("dotnet_diagnostic.CS1591.severity = error", config, StringComparison.Ordinal);

        System.Reflection.Assembly assembly = typeof(GifCodec).Assembly;
        string xmlPath = Path.ChangeExtension(assembly.Location, ".xml");
        Assert.True(File.Exists(xmlPath), $"no documentation file at {xmlPath}");
        var documented = new HashSet<string>(
            System.Xml.Linq.XDocument.Load(xmlPath).Descendants("member").Select(m => (string)m.Attribute("name")!)
        );
        var missing = new List<string>();
        foreach (Type type in assembly.GetExportedTypes().Where(t => t.Namespace == "Darkraise.Imaging.Codecs.Gif"))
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
        Assert.Contains(typeof(GifEncoderOptions).FullName, assembly.GetExportedTypes().Select(t => t.FullName));
    }

    [Fact]
    public void a28_the_readme_gif_sample_equals_the_body_of_a_test()
    {
        string root = GifQa.RepoRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, l => l.Trim() == "## GIF");
        Assert.True(section >= 0, "no ## GIF section");
        int fence = Array.FindIndex(readme, section, l => l.StartsWith("```csharp", StringComparison.Ordinal));
        int fenceEnd = Array.FindIndex(readme, fence + 1, l => l.StartsWith("```", StringComparison.Ordinal));
        int next = Array.FindIndex(readme, section + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        Assert.True(fence > section && fence < next && fenceEnd > fence, "no sample in the GIF section");
        string[] sample = [.. readme[(fence + 1)..fenceEnd].Select(l => l.Trim()).Where(l => l.Length > 0)];
        Assert.Contains(sample, l => l.Contains("DecodeFrames", StringComparison.Ordinal));
        Assert.Contains(sample, l => l.Contains("PaletteQuantizer.Wu", StringComparison.Ordinal));
        Assert.Contains(sample, l => l.Contains("PaletteDither.Ordered", StringComparison.Ordinal));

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
            int start = Array.FindIndex(lines, l => l.Trim() == "// README:gif");
            if (start < 0)
                continue;
            int end = Array.FindIndex(lines, start + 1, l => l.Trim() == "// README:end");
            string[] body = [.. lines[(start + 1)..end].Select(l => l.Trim()).Where(l => l.Length > 0)];
            if (body.SequenceEqual(sample))
                held = true;
        }
        Assert.True(held, "no test holds the README's GIF sample between // README:gif and // README:end");
    }

    // ===== A29: the editor opens frame 0 ===================================================================================

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<(
        EngineRuntime Engine,
        DocumentRevision Revision,
        ImmutableArray<ImportWarning> Warnings
    )> OpenGifAsync(byte[] bytes)
    {
        EngineRuntime engine = NewEngine();
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-gifqa-{Guid.NewGuid():N}.gif");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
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

    [Fact]
    public async Task a29_the_editor_opens_a_three_frame_gif_as_its_composited_frame_0_with_one_first_frame_only_warning()
    {
        byte[] palette = GifQa.Table(4, Col.Red, Col.Green, Col.Blue);
        // Frame 0 is a green 2x2 square at (1,1) on a 4x4 screen: the composited frame 0 is transparent elsewhere.
        byte[] file = GifQa.File(
            4,
            4,
            palette,
            [
                new GifQa.Img
                {
                    X = 1,
                    Y = 1,
                    W = 2,
                    H = 2,
                    Indices = GifQa.Fill(2, 2, 1),
                    Delay = 10,
                }.Bytes(4),
                new GifQa.Img
                {
                    W = 4,
                    H = 4,
                    Indices = GifQa.Fill(4, 4, 2),
                    Delay = 10,
                }.Bytes(4),
                new GifQa.Img
                {
                    W = 4,
                    H = 4,
                    Indices = GifQa.Fill(4, 4, 0),
                    Delay = 10,
                }.Bytes(4),
            ]
        );
        var (engine, revision, warnings) = await OpenGifAsync(file);
        await using EngineRuntime engineToDispose = engine;
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.FirstFrameOnly, warning.Kind);
        Assert.Equal(new SizeI(4, 4), revision.CanvasSize);
        byte[] pixels = FirstTilePixels(revision);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            ReadOnlySpan<byte> px = pixels.AsSpan(((y * 4) + x) * 4, 4);
            if (x is 1 or 2 && y is 1 or 2)
                Assert.Equal(new byte[] { 0, 255, 0, 255 }, px.ToArray());
            else
                Assert.Equal(0, px[3]);
        }
    }

    [Fact]
    public async Task a29_a_gif_with_corrupt_lzw_data_in_frame_0_opens_with_a_recovered_corrupt_data_warning()
    {
        byte[] palette = GifQa.Table(4, Col.Red, Col.Green, Col.Blue);
        byte[] bad = GifQa.PackCodes((4, 3), (1, 3), (7, 3), (5, 3));
        byte[] file = GifQa.File(
            4,
            4,
            palette,
            [
                new GifQa.Img
                {
                    W = 4,
                    H = 4,
                    Indices = [],
                    RawLzw = bad,
                    MinCodeOverride = 2,
                }.Bytes(4),
            ]
        );
        var (engine, revision, warnings) = await OpenGifAsync(file);
        await using EngineRuntime engineToDispose = engine;
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.RecoveredCorruptData, warning.Kind);
        Assert.Contains("gif.corrupt-frame-data", warning.Message, StringComparison.Ordinal);
        Assert.Equal(new SizeI(4, 4), revision.CanvasSize);
    }

    // ===== A31: single-frame exports are byte-for-byte what master wrote ====================================================

    // SHA-256 of the files the editor export wrote on master (714aa1992) for solid documents, GifOptions(Dither: false).
    private static readonly Dictionary<string, string> MasterExports = new()
    {
        ["white 1x1"] = "98b8ccb691cf0a54cbfa5f9ae84d141ba017a90a3f23016b3a4b47c167a64a78",
        ["white 8x6"] = "0737897538503900026eab3de9e917989e1f1634dd624889b6893ec71d70f1e6",
        ["white 64x64"] = "f299ed272ba8ffd2ca292aeef437e2586a391d53f0d888152abfee7d256c7451",
        ["white 300x200"] = "38802047f2e25b1f98424f9c1e43ff4cab1b1c609d95c64cb1856e27d4d1dac9",
        ["blue 1x1"] = "20113ddfe2ca2bbda1473061f69130f3b0ec993cc757111d866433b03afbd640",
        ["blue 8x6"] = "c1a087a17184bb2c25cc3da5c3d977b5708ea31923d3302669a18f56eb91b507",
        ["blue 64x64"] = "603da28f963627d64798f3f57780a7ce79c264027ae75891e44e939bb8e83d4c",
        ["blue 300x200"] = "26b7ff4a09aee01d466f10a24e382db041526d573261e7c4214bb88214c72338",
        ["black 1x1"] = "2d187b0b650417c45e4655135b5053d99510b306c209809e26dff24ea884fd0f",
        ["black 8x6"] = "e9a8a8b3cbdbc38e7ed45235cc1aa04f0061dd0111beb9f2f94971c59355dc7b",
        ["black 64x64"] = "705cf7262823da3f3ef1da68c913714c61b26164e6ddce4eef912a25a6aeec3a",
        ["black 300x200"] = "79275a8c4dc7d19ef9e9d92e96b2c5974ef63fc281033faccc310f6702e8d0a4",
        ["transparent 1x1"] = "590796b1387616df0a7fdf11510cfe15ee365c1fdef826bc334ae4a2f5d2b80a",
        ["transparent 8x6"] = "fa681ca332f8111a017af0b5e9f7efeae9f1dae07b749306d97fa2e46facf979",
        ["transparent 64x64"] = "efd940323a60d97f2a0a6e1e7a618d051780b4e6e1515735ef062e36fedee1cb",
        ["transparent 300x200"] = "07b2174111bbed0aa8d538e0fa95f1c642270095e45ad923751afe7db48c437a",
    };

    public static IEnumerable<TheoryDataRow<string>> MasterExportCases() =>
        MasterExports.Keys.Select(k => new TheoryDataRow<string>(k));

    [Theory]
    [MemberData(nameof(MasterExportCases))]
    public async Task a31_an_editor_export_of_a_single_frame_with_dither_off_writes_the_bytes_master_wrote(string name)
    {
        string[] parts = name.Split(' ', 2);
        string[] size = parts[1].Split('x');
        BackgroundFill fill = parts[0] switch
        {
            "white" => BackgroundFill.White,
            "blue" => BackgroundFill.Color(0xFFCC6633),
            "black" => BackgroundFill.Color(0xFF000000),
            _ => BackgroundFill.Transparent,
        };
        await using EngineRuntime engine = NewEngine();
        var document = await engine.Documents.CreateAsync(
            new SizeI(int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture)),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            fill,
            Ct
        );
        using var pin = document.PinForComposite();
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-gifqa-{Guid.NewGuid():N}.gif");
        try
        {
            var settings = new ExportSettings(
                "gif",
                new GifOptions(Dither: false),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await engine.Export.ExportAsync(pin.Revision, path, settings, null, Ct);
            Assert.Equal(MasterExports[name], GifQa.Sha256(await File.ReadAllBytesAsync(path, Ct)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PixelBuffer Pixels(int w, int h, Func<int, int, Col> at) => GifQa.Buffer(Fr.Make(w, h, at), PixelFormat.Bgra8);

    private static Col Indexed(int i) => new(((i * 37) + 11) % 256, ((i * 91) + 5) % 256, ((i * 53) + 7) % 256);

    // The same single frames master encoded with LoopForever = false, Dither = false (what the export maps GifOptions to).
    private static readonly Dictionary<string, string> MasterEncodes = new()
    {
        ["p255"] = "f4b729e33890bce8493084e8e453ea1a68d76aa8f94b87c1ba80c5419274c51b",
        ["p3t"] = "9123d3f941cbaa531c33045851f7ef3d43297b775e4feeb30318027b28e8e5bc",
        ["p200noise"] = "acd32a54763e3f519919c796daa034d679ec13f6e380366515735f70e11f0577",
        ["p1"] = "f933c275f56b0757b4fe43ad95e6c384b09390e7e61b4ebc4eeac5170897231a",
        ["p2"] = "d2a635c177711e6ce922ce0860dc52013f9bb6e79838e1052f93582e0985ca4b",
    };

    [Fact]
    public void a31_a_single_frame_of_at_most_255_colours_encodes_to_the_bytes_master_wrote()
    {
        var random = new Random(1234);
        var cases = new (string Name, PixelBuffer Buffer)[]
        {
            ("p255", Pixels(40, 30, (x, y) => Indexed(((x * 7) + (y * 13)) % 255))),
            ("p3t", Pixels(17, 9, (x, y) => (x + y) % 5 == 0 ? new Col(1, 2, 3, 0) : Indexed((x + y) % 3))),
            ("p200noise", Pixels(200, 150, (_, _) => Indexed(random.Next(200)))),
            ("p1", Pixels(1, 1, (_, _) => Indexed(3))),
            ("p2", Pixels(33, 65, (x, y) => ((x / 4) + (y / 5)) % 2 == 0 ? Indexed(0) : Indexed(1))),
        };
        foreach (var (name, buffer) in cases)
        {
            using (buffer)
            {
                using var stream = new MemoryStream();
                GifQa.Registry.Encode(
                    "gif",
                    [new EncodeFrame(buffer)],
                    stream,
                    new GifEncoderOptions { LoopCount = 1, Dither = PaletteDither.None },
                    Ct
                );
                Assert.Equal(MasterEncodes[name], GifQa.Sha256(stream.ToArray()));
            }
        }
    }

    [Fact]
    public void a31_every_single_frame_golden_of_the_encode_golden_tests_is_unchanged_from_master()
    {
        string path = "tests/Darkraise.Tests/Imaging/Codecs/Gif/GifEncodeGoldenTests.cs";
        string? before = GitQa.TryShow(GifQa.BaseSha, path);
        if (before is null)
        {
            Assert.Skip("the master revision is not in this clone");
            return;
        }
        // The goldens are judged at the epic's end (GifQa.EndSha): a later epic may regenerate one for its own change.
        string? now = GitQa.TryShow(GifQa.EndSha, path);
        if (now is null)
        {
            Assert.Skip("the epic's end revision is not in this clone");
            return;
        }
        var pattern = new System.Text.RegularExpressions.Regex("\\[\"(?<name>[a-z0-9-]+)\"\\] = \"(?<hash>[0-9a-f]{64})\"");
        Dictionary<string, string> Goldens(string text) =>
            pattern.Matches(text).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["hash"].Value);
        Dictionary<string, string> was = Goldens(before),
            is_ = Goldens(now);
        string[] multiFrame = ["three-frames-loop", "three-frames-once", "two-frames"];
        Assert.True(was.Count >= 17);
        foreach ((string name, string hash) in was.Where(g => !multiFrame.Contains(g.Key)))
        {
            Assert.True(is_.TryGetValue(name, out string? current), $"golden {name} was removed");
            Assert.Equal(hash, current);
        }
    }

    // ===== A32: dispose to background clears to transparent ===================================================================

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void a32_dispose_to_background_clears_the_region_to_0_0_0_0_whatever_the_flag_or_the_global_table(
        bool withGlobal,
        bool transparencyFlag
    )
    {
        // Background index 1 is blue in the global table; the region must still clear to (0, 0, 0, 0).
        byte[] global = GifQa.Table(4, Col.Red, Col.Blue, Col.Green, Col.Yellow);
        GifQa.Img Frame(int x, int y, int w, int h, int index, int disposal, int? transparent) =>
            new()
            {
                X = x,
                Y = y,
                W = w,
                H = h,
                Indices = GifQa.Fill(w, h, index),
                Disposal = disposal,
                Transparent = transparent,
                Local = withGlobal ? null : global,
            };
        byte[] file = GifQa.File(
            4,
            4,
            withGlobal ? global : null,
            [
                Frame(0, 0, 4, 4, 0, 0, null).Bytes(4),
                Frame(1, 1, 2, 2, 2, 2, transparencyFlag ? 3 : null).Bytes(4),
                Frame(3, 3, 1, 1, 3, 0, null).Bytes(4),
            ],
            background: 1
        );
        Decoded decoded = GifQa.DecodeAll(file);
        Cv expected = new Cv(4, 4).Fill(0, 0, 4, 4, Col.Red).Fill(1, 1, 2, 2, Col.Clear).Set(3, 3, Col.Yellow);
        GifQa.AssertCanvas(new Cv(4, 4).Fill(0, 0, 4, 4, Col.Red).Fill(1, 1, 2, 2, Col.Green), decoded.Frames[1]);
        GifQa.AssertCanvas(expected, decoded.Frames[2]);
    }

    [Fact]
    public void a32_every_case_where_libnsgif_clears_to_the_background_colour_is_listed_as_excluded_with_a_reason()
    {
        using JsonDocument source = JsonDocument.Parse(File.ReadAllText(Path.Combine(GifDir, "source.json")));
        JsonElement[] excluded = [.. source.RootElement.GetProperty("excluded").EnumerateArray()];
        string[] ids = [.. excluded.Select(e => e.GetProperty("id").GetString()!)];
        Assert.Contains("d7-a-notrans-global", ids);
        Assert.Contains("d7-a-notrans-noglobal", ids);
        foreach (
            JsonElement entry in excluded.Where(e =>
                e.GetProperty("id").GetString()!.Contains("notrans", StringComparison.Ordinal)
            )
        )
        {
            string reason = entry.GetProperty("reason").GetString()!;
            Assert.Contains("background colour", reason, StringComparison.Ordinal);
            Assert.Contains("(0, 0, 0, 0)", reason, StringComparison.Ordinal);
        }
        // An excluded case is not in the manifest, where every row must equal libnsgif at zero tolerance.
        Assert.DoesNotContain(GifManifest.Cases, c => ids.Contains(c.Id));
    }

    // ===== A33: loop count mapping =============================================================================================

    [Theory]
    [InlineData("NETSCAPE2.0", 1, 2)]
    [InlineData("NETSCAPE2.0", 3, 4)]
    [InlineData("NETSCAPE2.0", 65_534, 65_535)]
    [InlineData("NETSCAPE2.0", 0, 0)]
    [InlineData("ANIMEXTS1.0", 2, 3)]
    [InlineData("ANIMEXTS1.0", 0, 0)]
    [InlineData(null, 0, 1)]
    public void a33_a_stored_count_n_of_1_or_more_reads_as_n_plus_1_a_count_of_0_as_0_and_none_as_1(
        string? identifier,
        int stored,
        int expected
    )
    {
        byte[] loop = identifier is null
            ? []
            : GifQa.AppExtension(identifier, GifQa.Cat(GifQa.B(3, 1), GifQa.Le16(stored), GifQa.B(0)));
        byte[] file = GifQa.File(
            2,
            2,
            Pal2,
            [
                loop,
                .. new[] { 0, 1 }.Select(i =>
                    new GifQa.Img
                    {
                        W = 2,
                        H = 2,
                        Indices = GifQa.Fill(2, 2, i),
                        Delay = 5,
                    }.Bytes(2)
                ),
            ]
        );
        Assert.Equal(expected, GifQa.Identify(file).Animation!.LoopCount);
        Assert.Equal(expected, GifQa.DecodeAll(file).Info.Animation!.LoopCount);
    }

    // ===== A34: a caller that rewrites its buffer ==============================================================================

    private static IEnumerable<EncodeFrame> Reusing(Fr[] frames, PixelBuffer buffer)
    {
        foreach (Fr frame in frames)
        {
            GifQa.Fill(buffer, frame, PixelFormat.Bgra8);
            yield return new EncodeFrame(buffer, TimeSpan.FromMilliseconds(40));
        }
        // The caller is free to reuse the buffer once the last frame has been pulled and the sequence ended.
        GifQa.Fill(buffer, Fr.Make(frames[0].W, frames[0].H, (_, _) => new Col(9, 99, 199)), PixelFormat.Bgra8);
    }

    [Theory]
    [InlineData(GifPaletteMode.Local)]
    [InlineData(GifPaletteMode.Global)]
    public void a34_frames_encoded_from_one_rewritten_buffer_decode_to_the_frames_as_they_were_when_pulled(GifPaletteMode mode)
    {
        Fr[] frames = ThreeColourFrames();
        Fr[] four = [.. frames, Fr.Make(6, 6, (x, y) => (x * y) % 3 == 0 ? Col.Yellow : Col.Red)];
        using PixelBuffer buffer = PixelBuffer.Allocate(6, 6, PixelFormat.Bgra8);
        using var output = new MemoryStream();
        Codec.Encode(Reusing(four, buffer), output, new GifEncoderOptions { Palette = mode }, Ct);
        Decoded decoded = GifQa.DecodeAll(output.ToArray());
        Assert.Equal(4, decoded.Frames.Count);
        for (int k = 0; k < four.Length; k++)
            GifQa.AssertFrame(four[k], decoded.Frames[k], $"{mode} frame {k}");
    }

    // ===== A35: XMP with a 0x00 byte ===========================================================================================

    [Fact]
    public void a35_xmp_holding_a_zero_byte_is_refused_with_nothing_written()
    {
        byte[][] packets =
        [
            [.. XmpPacket, 0x00, .. "tail"u8.ToArray()],
            Encoding.Unicode.GetBytes("<x:xmpmeta/>"),
            [0x00],
        ];
        foreach (byte[] packet in packets)
        foreach (GifPaletteMode mode in new[] { GifPaletteMode.Local, GifPaletteMode.Global })
        {
            Fr[] frames = [Fr.Make(4, 4, (_, _) => Col.Red), Fr.Make(4, 4, (_, _) => Col.Blue)];
            using var output = new MemoryStream();
            var buffers = frames.Select(f => GifQa.Buffer(f, PixelFormat.Bgra8)).ToArray();
            try
            {
                Assert.ThrowsAny<ArgumentException>(() =>
                    Codec.Encode(
                        buffers.Select(b => new EncodeFrame(b)),
                        output,
                        new GifEncoderOptions { Palette = mode, Metadata = new ImageMetadata(Xmp: packet) },
                        Ct
                    )
                );
                Assert.Equal(0, output.Length);
            }
            finally
            {
                foreach (PixelBuffer b in buffers)
                    b.Dispose();
            }
        }
    }

    [Fact]
    public async Task a35_an_export_with_preserve_of_xmp_holding_a_zero_byte_succeeds_without_it_and_warns()
    {
        byte[] bad = [.. XmpPacket, 0x00, 0x41];
        var (gif, result) = await ExportGifAsync(new DocumentMetadata { XmpBlock = bad }, MetadataPolicy.Preserve);
        Assert.Null(GifQa.Identify(gif).Xmp);
        Assert.NotEmpty(GifQa.DecodeAll(gif).Frames);
        OperationWarning warning = Assert.Single(result.Warnings, w => w.Code == "export.metadata-not-carried");
        Assert.Contains("XMP", warning.Message, StringComparison.Ordinal);

        var (kept, clean) = await ExportGifAsync(new DocumentMetadata { XmpBlock = XmpPacket }, MetadataPolicy.Preserve);
        Assert.Equal(XmpPacket, GifQa.Identify(kept).Xmp);
        Assert.DoesNotContain(clean.Warnings, w => w.Code == "export.metadata-not-carried");
    }

    // ===== A36: draw instead of skip at exactly MaxColors ======================================================================

    [Fact]
    public void a36_a_changed_region_of_exactly_max_colors_draws_its_unchanged_pixels_and_stays_exact()
    {
        Col a = Col.Red,
            b = Col.Green,
            c = Col.Blue,
            d = Col.Yellow;
        // Frame 1 changes pixels 0, 1 and 3 to C, D and B (three colours = MaxColors); pixel 2 (B) is unchanged inside.
        Fr f0 = new(5, 1, [a, a, b, a, a]);
        Fr f1 = new(5, 1, [c, d, b, b, a]);
        foreach (GifPaletteMode mode in new[] { GifPaletteMode.Local })
        {
            byte[] gif = GifQa.Enc([f0, f1], new GifEncoderOptions { MaxColors = 3, Palette = mode });
            Decoded decoded = GifQa.DecodeAll(gif);
            GifQa.AssertFrame(f0, decoded.Frames[0]);
            GifQa.AssertFrame(f1, decoded.Frames[1]);
            GifQa.FrameStruct written = FramesOf(gif)[1];
            Assert.Equal(new RectI(0, 0, 4, 1), written.Rect);
            Assert.False(
                written.HasTransparency && written.Indices.Contains((byte)written.TransparentIndex),
                "no pixel is skipped"
            );
        }
    }

    // ===== A37: where the input can end ==========================================================================================

    private static byte[] TwoFramesHead() =>
        GifQa.Cat(
            GifQa.Header(),
            GifQa.Lsd(4, 4, 8),
            GifQa.Table(8, [Col.Black, .. Five]),
            PatternFrame(4, 4, 0).Bytes(8),
            PatternFrame(4, 4, 1).Bytes(8)
        );

    private static byte[] LocalHeader(int tableEntries) =>
        GifQa.Cat(GifQa.B(0x2C, 0, 0, 0, 0, 4, 0, 4, 0, 0x80 | (GifQa.BitsFor(tableEntries) - 1)));

    public static IEnumerable<TheoryDataRow<string, byte[], int, int?>> TruncationCases()
    {
        byte[] head = TwoFramesHead();
        // inside a graphic control extension
        yield return new("a graphic control extension", GifQa.Cat(head, GifQa.Gce(0, null, 5)[..5]), 2, null);
        // inside an application extension
        yield return new(
            "an application extension",
            GifQa.Cat(head, GifQa.B(0x21, 0xFF, 0x0B), GifQa.Ascii("MYAPP123")),
            2,
            null
        );
        // inside a comment (any other extension)
        yield return new("a comment extension", GifQa.Cat(head, GifQa.B(0x21, 0xFE, 0x05), GifQa.Ascii("ab")), 2, null);
        // inside the first sub-block of a NETSCAPE2.0 block: no loop count is kept
        yield return new(
            "a loop block's first sub-block",
            GifQa.Cat(head, GifQa.B(0x21, 0xFF, 0x0B), GifQa.Ascii("NETSCAPE2.0"), GifQa.B(3, 1, 2)),
            2,
            null
        );
        // a loop block whose first sub-block is complete keeps its count (stored 2 plays 3 times)
        yield return new(
            "a loop block after its first sub-block",
            GifQa.Cat(head, GifQa.B(0x21, 0xFF, 0x0B), GifQa.Ascii("NETSCAPE2.0"), GifQa.B(3, 1, 2, 0)),
            2,
            3
        );
        // inside a local colour table: the frame does not exist
        yield return new(
            "a local colour table",
            GifQa.Cat(head, GifQa.Gce(1, null, 5), LocalHeader(4), GifQa.Table(4, Col.Red, Col.Green)[..5]),
            2,
            null
        );
        // after the local table, fewer than three bytes: the frame does not exist
        yield return new(
            "fewer than three bytes after a local table",
            GifQa.Cat(head, GifQa.Gce(1, null, 5), LocalHeader(4), GifQa.Table(4, Col.Red, Col.Green), GifQa.B(2, 5)),
            2,
            null
        );
        yield return new(
            "no byte after a local table",
            GifQa.Cat(head, LocalHeader(4), GifQa.Table(4, Col.Red, Col.Green)),
            2,
            null
        );
    }

    [Theory]
    [MemberData(nameof(TruncationCases))]
    public void a37_an_input_ending_inside_a_block_keeps_the_complete_frames_with_one_truncated_warning_everywhere(
        string what,
        byte[] file,
        int frames,
        int? loopCount
    )
    {
        Assert.NotNull(what);
        ImageInfo identified = GifQa.Identify(file);
        Decoded decoded = GifQa.DecodeAll(file);
        Got last = GifQa.DecodeOne(file, frames - 1);
        Assert.NotNull(last.Header);

        foreach (ImageInfo info in new[] { identified, decoded.Info })
        {
            Assert.Equal(frames, info.FrameCount);
            Assert.Equal(["gif.truncated"], info.Warnings.Select(w => w.Code));
            Assert.Null(info.Xmp);
            Assert.Null(info.IccProfile);
            Assert.Equal(loopCount ?? 1, info.Animation!.LoopCount);
        }
        Assert.Equal(frames, decoded.Frames.Count);
        GifQa.AssertFrame(Fr.Make(4, 4, (x, y) => PatternColour(4, 1, x, y)), decoded.Frames[1]);
        Assert.Equal(decoded.Frames[1].Data, GifQa.DecodeOne(file, 1).Data);
    }

    [Fact]
    public void a37_an_input_ending_inside_xmp_or_icc_keeps_no_partial_metadata()
    {
        byte[] head = TwoFramesHead();
        byte[] icc = GifQa.Cat(head, GifQa.B(0x21, 0xFF, 0x0B), GifQa.Ascii("ICCRGBG1012"), GifQa.B(0x0A), GifQa.Ascii("12345"));
        byte[] xmp = GifQa.Cat(head, GifQa.B(0x21, 0xFF, 0x0B), GifQa.Ascii("XMP DataXMP"), GifQa.Ascii("<x:xmpmeta>partial"));
        foreach (byte[] file in new[] { icc, xmp })
        {
            ImageInfo identified = GifQa.Identify(file);
            ImageInfo decoded = GifQa.DecodeAll(file).Info;
            foreach (ImageInfo info in new[] { identified, decoded })
            {
                Assert.Equal(2, info.FrameCount);
                Assert.Equal(["gif.truncated"], info.Warnings.Select(w => w.Code));
                Assert.Null(info.Xmp);
                Assert.Null(info.IccProfile);
            }
        }
    }

    [Fact]
    public void a37_an_input_ending_inside_data_sub_blocks_keeps_what_the_complete_sub_blocks_decoded()
    {
        const int w = 4,
            h = 8;
        byte[] palette = GifQa.Table(8, [Col.Black, .. Five]);
        // Pick a sub-block size whose first block ends inside a code, found with this file's own LZW decoder, so a
        // code that ends exactly on the block's last bit (which libnsgif's reader drops, Decision 7 (m)) is not in play.
        byte[] probe = GifQa.File(w, h, palette, [PatternFrame(w, h, 1).Bytes(8)]);
        GifQa.FrameStruct whole = GifQa.Parse(probe).Frames[0];
        byte[] allData = [.. GifQa.Lzw(whole.MinCode, whole.Indices)];
        int size = Enumerable
            .Range(3, 8)
            .First(n =>
            {
                GifQa.LzwProduced(whole.MinCode, allData[..n]);
                return GifQa.LeftoverBits != 0;
            });

        byte[] full = GifQa.File(w, h, palette, [PatternFrame(w, h, 0).Bytes(8), PatternFrame(w, h, 1, sub: size).Bytes(8)]);
        GifQa.FrameStruct frame = GifQa.Parse(full).Frames[1];
        int dataStart = frame.DescriptorOffset + 10 + 1;
        byte[] cut = full[..(dataStart + 1 + size + 2)];
        byte[] kept = full[(dataStart + 1)..(dataStart + 1 + size)];
        int produced = GifQa.LzwProduced(frame.MinCode, kept);
        Assert.NotEqual(0, GifQa.LeftoverBits);
        Assert.InRange(produced, 1, (w * h) - 1);

        foreach (ImageInfo info in new[] { GifQa.Identify(cut), GifQa.DecodeAll(cut).Info })
        {
            Assert.Equal(2, info.FrameCount);
            Assert.Equal(["gif.truncated"], info.Warnings.Select(x => x.Code));
        }
        Decoded decoded = GifQa.DecodeAll(cut);
        GifQa.AssertFrame(
            Fr.Make(w, h, (x, y) => (y * w) + x < produced ? PatternColour(w, 1, x, y) : PatternColour(w, 0, x, y)),
            decoded.Frames[1]
        );
    }

    // ===== A38: the Wu quantizer's origin header ===============================================================================

    [Fact]
    public void a38_the_wu_file_names_the_gem_its_published_c_code_and_the_attestation_and_the_notices_list_it()
    {
        string root = GifQa.RepoRoot();
        string wu = File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "Gif", "GifWuQuantizer.cs"));
        string header = string.Join('\n', wu.Split('\n').Take(40)).ToLowerInvariant();
        Assert.Contains("graphics gems ii", header, StringComparison.Ordinal);
        Assert.True(
            header.Contains("quantizer.c", StringComparison.Ordinal)
                || header.Contains("c code", StringComparison.Ordinal)
                || header.Contains("c implementation", StringComparison.Ordinal),
            "the header names the published C code"
        );
        Assert.Contains("attest", header, StringComparison.Ordinal);

        string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("GifWuQuantizer", notices, StringComparison.Ordinal);
        Assert.Contains("Graphics Gems II", notices, StringComparison.Ordinal);
    }

    // ===== A39: Rgba8 and Bgra8 ================================================================================================

    [Fact]
    public void a39_an_rgba8_frame_encodes_to_the_same_bytes_as_its_bgra8_twin()
    {
        Fr[] frames = ExactFrames();
        Fr noisy = Fr.Make(
            24,
            18,
            (x, y) => new Col((x * 11) % 256, (y * 17) % 256, ((x * y) + 3) % 256, (x + y) % 9 == 0 ? 0 : 255)
        );
        foreach (Fr[] set in new[] { frames, [noisy], [frames[0], frames[1]] })
        foreach (GifPaletteMode mode in new[] { GifPaletteMode.Local, GifPaletteMode.Global })
        foreach (PaletteDither dither in new[] { PaletteDither.None, PaletteDither.FloydSteinberg, PaletteDither.Ordered })
        {
            var options = new GifEncoderOptions
            {
                Palette = mode,
                Dither = dither,
                MaxColors = 32,
            };
            byte[] bgra = GifQa.Enc(set, options, PixelFormat.Bgra8);
            byte[] rgba = GifQa.Enc(set, options, PixelFormat.Rgba8);
            Assert.Equal(bgra, rgba);
        }
    }

    [Fact]
    public void a39_a_sink_choosing_bgra8_receives_the_rgba8_rows_with_red_and_blue_swapped()
    {
        byte[] file = FourPatternFrames(6, 5);
        Decoded rgba = GifQa.DecodeAll(file);
        Decoded bgra = GifQa.DecodeAll(file, bgra: true);
        Assert.Equal(rgba.Frames.Count, bgra.Frames.Count);
        for (int k = 0; k < rgba.Frames.Count; k++)
        {
            Assert.Equal(PixelFormat.Rgba8, rgba.Frames[k].Header!.Format);
            Assert.Equal(PixelFormat.Bgra8, bgra.Frames[k].Header!.Format);
            byte[] want = [.. rgba.Frames[k].Data];
            for (int at = 0; at < want.Length; at += 4)
                (want[at], want[at + 2]) = (want[at + 2], want[at]);
            Assert.Equal(want, bgra.Frames[k].Data);
        }
        Assert.Equal(rgba.Info.FrameCount, bgra.Info.FrameCount);
    }
}

internal static class GitQa
{
    public static string? TryRun(params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = GifQa.RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return process.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public static string? TryShow(string sha, string path) => TryRun("show", $"{sha}:{path}");

    // The files under roots that the range's own commits touched, or null when the range is not in this clone: the epic
    // branch's merges of master, and what they carried, are left out, so later epics are not judged as this one's.
    public static string[]? OwnPaths(string start, string end, params string[] roots) =>
        TryRun("log", "--first-parent", "--no-merges", "--name-only", "--format=", $"{start}..{end}") is string log
            ?
            [
                .. log.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Distinct(StringComparer.Ordinal)
                    .Where(p => roots.Any(r => p == r || p.StartsWith(r + "/", StringComparison.Ordinal)))
                    .Order(StringComparer.Ordinal),
            ]
            : null;

    // The projects a range's own commits added under src, and the lines they added to tools/gates/src-projects.txt; null
    // when the range is not in this clone. Asserts the range's own commits touched src, so an empty range cannot pass.
    public static string[]? AddedSrcProjects(string start, string end)
    {
        const string List = "tools/gates/src-projects.txt";
        string[]? own = OwnPaths(start, end, "src", List);
        if (own is null)
            return null;
        Assert.Contains(own, p => p.StartsWith("src/", StringComparison.Ordinal));
        string? added = TryRun(["diff", "--name-only", "--diff-filter=A", start, end, "--", .. own]);
        Assert.NotNull(added);
        string[] projects = [.. added.Split('\n').Where(l => l.EndsWith(".csproj", StringComparison.Ordinal))];
        if (!own.Contains(List, StringComparer.Ordinal))
            return projects;
        string[] atEnd = (TryShow(end, List) ?? "").Split('\n');
        string[] atStart = (TryShow(start, List) ?? "").Split('\n');
        return [.. projects, .. atEnd.Except(atStart, StringComparer.Ordinal).Where(l => l.Trim().Length > 0)];
    }
}

public sealed partial class GifCodecQaAcceptanceTests
{
    // @@NEXT@@
}
