using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Jpeg;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;
using Seg = Darkraise.Imaging.Tests.JpegAcc.Seg;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests;

// Acceptance tests for the JPEG codec spec (docs/dforge/specs/2026-12-01-jpeg-codec-design.md), written from its
// statements (A<n> -> a<n>_...). Everything goes through the public surface except the two seams the spec names:
// AllocationHook (A8) and the per-MCU-row hook of section 9 (A9).
internal static class JpegAcc
{
    public static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    public static readonly JpegCodec Codec = new();
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public sealed record Row(
        string Dir,
        string Id,
        string Input,
        string Outcome,
        string? Reference,
        string? Scale,
        string? Message
    );

    public static string Dir(string name) => VerificationAssets.Path(Path.Combine("conformance", name));

    public static IReadOnlyList<Row> Rows(string name)
    {
        string dir = Dir(name);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
        var rows = new List<Row>();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string? scale = c.TryGetProperty("decode", out JsonElement d) ? d.GetProperty("scale").GetString() : null;
            rows.Add(
                new Row(
                    name,
                    c.GetProperty("id").GetString()!,
                    c.GetProperty("input").GetString()!,
                    c.GetProperty("outcome").GetString()!,
                    c.TryGetProperty("reference", out JsonElement r) ? r.GetString() : null,
                    scale,
                    c.TryGetProperty("referenceMessage", out JsonElement m) ? m.GetString() : null
                )
            );
        }
        return rows;
    }

    public static readonly string[] DecodeDirs = ["jpeg", "jpeg-full"];

    public static IEnumerable<Row> AllRows() => DecodeDirs.SelectMany(Rows);

    public static IEnumerable<TheoryDataRow<string, string>> Data(Func<Row, bool> filter) =>
        AllRows()
            .Where(filter)
            .Select(r => new TheoryDataRow<string, string>(r.Dir, r.Id) { TestDisplayName = $"{r.Dir}/{r.Id}" });

    public static Row Find(string dir, string id) => Rows(dir).First(r => r.Id == id);

    public static bool IsPointer(byte[] bytes) => bytes.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8);

    // Reads a corpus file, skipping the test when the corpus is not on disk (jpeg-full is generated) or LFS is not fetched.
    public static byte[] ReadInput(Row row)
    {
        string path = Path.Combine(Dir(row.Dir), row.Input);
        Assert.SkipUnless(File.Exists(path), $"corpus not generated: {row.Input}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.SkipWhen(IsPointer(bytes), $"LFS object not fetched: {row.Input}");
        return bytes;
    }

    public static byte[] Corpus(string dir, string file)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(Dir(dir), "cases", file));
        Assert.SkipWhen(IsPointer(bytes), $"LFS object not fetched: {file}");
        return bytes;
    }

    public sealed class Pam
    {
        public int Width,
            Height,
            Depth,
            Max,
            Start;
        public string Tuple = "";
        public byte[] Data = [];

        public ushort Sample(long index)
        {
            if (Max > 255)
            {
                long o = Start + (2 * index);
                return (ushort)((Data[o] << 8) | Data[o + 1]);
            }
            return Data[Start + index];
        }
    }

    public static Pam ReadPam(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        Assert.SkipWhen(IsPointer(data), $"LFS object not fetched: {path}");
        var pam = new Pam { Data = data };
        int p = 0;
        while (true)
        {
            int eol = Array.IndexOf(data, (byte)'\n', p);
            string line = Encoding.ASCII.GetString(data, p, eol - p);
            p = eol + 1;
            string[] parts = line.Split(' ', 2);
            switch (parts[0])
            {
                case "WIDTH":
                    pam.Width = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "HEIGHT":
                    pam.Height = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "DEPTH":
                    pam.Depth = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "MAXVAL":
                    pam.Max = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    break;
                case "TUPLTYPE":
                    pam.Tuple = parts[1];
                    break;
            }
            if (parts[0] == "ENDHDR")
                break;
        }
        pam.Start = p;
        return pam;
    }

    public sealed class RecordingSink : IPixelSink
    {
        public ImageHeader? Header;
        public byte[] Pixels = [];
        public bool[] Covered = [];
        public int Calls;
        public int RowBytes;
        public Action<int, int>? OnWrite;

        public void Begin(ImageHeader header)
        {
            Header = header;
            RowBytes = header.Format.MinStride(0, header.Extent.Width);
            Pixels = new byte[(long)RowBytes * header.Extent.Height];
            Covered = new bool[header.Extent.Height];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(0, plane);
            Calls++;
            for (int r = 0; r < rowCount; r++)
            {
                rows.Slice(r * stride, RowBytes).CopyTo(Pixels.AsSpan((y + r) * RowBytes, RowBytes));
                Covered[y + r] = true;
            }
            OnWrite?.Invoke(y, rowCount);
        }

        public bool AllRowsDelivered => Covered.Length > 0 && Covered.All(c => c);
    }

    public static (ImageInfo Info, RecordingSink Sink) Run(
        IImageCodec codec,
        byte[] file,
        DecodeRequest? request = null,
        CancellationToken ct = default
    )
    {
        var sink = new RecordingSink();
        ImageInfo info = codec.Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink, ct);
        return (info, sink);
    }

    public static (ImageInfo Info, RecordingSink Sink) RunRegistry(byte[] file, DecodeRequest? request = null)
    {
        var sink = new RecordingSink();
        ImageInfo info = Registry.Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink);
        return (info, sink);
    }

    // Null when the decoded rows equal the reference sample for sample: gray and RGB against RGB_ALPHA, CMYK against
    // CMYK, 8-bit samples widened to the reference's 16 bits by replication (v * 257).
    public static string? Diff(RecordingSink sink, Pam pam)
    {
        ImageHeader header = sink.Header ?? throw new InvalidOperationException("the sink never began");
        int w = header.Extent.Width,
            h = header.Extent.Height;
        if (pam.Width != w || pam.Height != h)
            return $"decoded {w}x{h}, reference {pam.Width}x{pam.Height}";
        if (pam.Max != 65535 || pam.Depth != 4)
            return $"unexpected reference header MAXVAL {pam.Max} DEPTH {pam.Depth}";
        PixelFormat f = header.Format;
        bool cmyk = f.ColorModel == ColorModel.Cmyk;
        if (cmyk != (pam.Tuple == "CMYK"))
            return $"decoded {f}, reference tuple {pam.Tuple}";
        bool wide = f.SampleType == SampleType.UInt16;
        int channels = f.ColorModel switch
        {
            ColorModel.Gray => 1,
            ColorModel.Rgb => 3,
            ColorModel.Cmyk => 4,
            _ => throw new InvalidOperationException($"unexpected format {f}"),
        };
        var actual = new ushort[4];
        for (int y = 0; y < h; y++)
        {
            ReadOnlySpan<byte> row = sink.Pixels.AsSpan(y * sink.RowBytes, sink.RowBytes);
            for (int x = 0; x < w; x++)
            {
                for (int c = 0; c < channels; c++)
                    actual[c] = wide
                        ? MemoryMarshal.Read<ushort>(row[(((x * channels) + c) * 2)..])
                        : (ushort)(row[(x * channels) + c] * 257);
                if (channels == 1)
                    (actual[1], actual[2], actual[3]) = (actual[0], actual[0], 65535);
                else if (channels == 3)
                    actual[3] = 65535;
                long index = (((long)y * w) + x) * 4;
                for (int c = 0; c < 4; c++)
                    if (pam.Sample(index + c) != actual[c])
                        return $"({x},{y}) channel {c}: decoded {actual[c]}, reference {pam.Sample(index + c)}";
            }
        }
        return null;
    }

    public static string? DiffAgainst(Row row, RecordingSink sink) =>
        Diff(sink, ReadPam(Path.Combine(Dir(row.Dir), row.Reference!)));

    public static int Ceil(int a, int d) => (a + d - 1) / d;

    public static DecodeRequest ScaledRequest(string scale, int w, int h)
    {
        int d = int.Parse(scale.Split('/')[1], CultureInfo.InvariantCulture);
        return new DecodeRequest { TargetSize = new SizeI(Ceil(w, d), Ceil(h, d)) };
    }

    public static int ExpectedDenominator(int w, int h, SizeI target)
    {
        int best = 1;
        foreach (int d in new[] { 1, 2, 4, 8 })
            if (Ceil(w, d) >= target.Width && Ceil(h, d) >= target.Height)
                best = d;
        return best;
    }

    // ---- a marker walk of the file's own bytes: the oracle for sizes, precision, scan counts and offsets ----

    public sealed record Seg(int Marker, int Offset, int Length);

    public sealed class Layout
    {
        public List<Seg> Segments = [];
        public List<(int Start, int End)> Entropy = [];
        public int SofMarker = -1,
            SofOffset = -1,
            Precision,
            Height,
            Width,
            FirstSosEnd = -1,
            FirstSosOffset = -1,
            Scans,
            AdobeTransform = -1;
        public List<(int Id, int H, int V, int Q)> Components = [];
        public bool Adobe;
        public int Count => Components.Count;
        public bool IsDct => SofMarker is 0xC0 or 0xC1 or 0xC2 or 0xC9 or 0xCA;
        public bool IsLossless => SofMarker is 0xC3 or 0xCB;
        public bool IsProgressive => SofMarker is 0xC2 or 0xCA;
    }

    public static Layout Parse(byte[] f)
    {
        var l = new Layout();
        int n = f.Length;
        int p = 2;
        while (p + 1 < n)
        {
            if (f[p] != 0xFF)
            {
                p++;
                continue;
            }
            int m = f[p + 1];
            if (m == 0xFF)
            {
                p++;
                continue;
            }
            if (m == 0 || m == 0x01 || (m >= 0xD0 && m <= 0xD8))
            {
                p += 2;
                continue;
            }
            if (m == 0xD9)
            {
                l.Segments.Add(new Seg(m, p, 0));
                break;
            }
            if (p + 3 >= n)
                break;
            int len = (f[p + 2] << 8) | f[p + 3];
            l.Segments.Add(new Seg(m, p, len));
            bool sof = m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC);
            if (sof && l.SofMarker < 0 && p + 10 <= n)
            {
                l.SofMarker = m;
                l.SofOffset = p;
                l.Precision = f[p + 4];
                l.Height = (f[p + 5] << 8) | f[p + 6];
                l.Width = (f[p + 7] << 8) | f[p + 8];
                int c = f[p + 9];
                for (int i = 0; i < c && p + 10 + (i * 3) + 2 < n; i++)
                    l.Components.Add(
                        (f[p + 10 + (i * 3)], f[p + 11 + (i * 3)] >> 4, f[p + 11 + (i * 3)] & 15, f[p + 12 + (i * 3)])
                    );
            }
            if (m == 0xEE && len >= 14 && p + 15 < n && Encoding.ASCII.GetString(f, p + 4, 5) == "Adobe")
            {
                l.Adobe = true;
                l.AdobeTransform = f[p + 15];
            }
            p += 2 + len;
            if (m == 0xDA)
            {
                l.Scans++;
                if (l.FirstSosEnd < 0)
                {
                    l.FirstSosEnd = p;
                    l.FirstSosOffset = p - 2 - len;
                }
                int entropyStart = p;
                while (
                    p + 1 < n && !(f[p] == 0xFF && f[p + 1] != 0 && f[p + 1] != 0xFF && !(f[p + 1] >= 0xD0 && f[p + 1] <= 0xD7))
                )
                    p++;
                l.Entropy.Add((entropyStart, p));
            }
        }
        return l;
    }

    // ---- building segments ----

    public static byte[] Segment(int marker, byte[] payload) =>
        [0xFF, (byte)marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];

    public static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    public static byte[] ExifSegment(byte[] tiff) => Segment(0xE1, [.. Ascii("Exif\0\0"), .. tiff]);

    public static byte[] XmpSegment(byte[] xmp) => Segment(0xE1, [.. Ascii("http://ns.adobe.com/xap/1.0/\0"), .. xmp]);

    public static byte[] IccSegment(int seq, int total, byte[] chunk) =>
        Segment(0xE2, [.. Ascii("ICC_PROFILE\0"), (byte)seq, (byte)total, .. chunk]);

    public static byte[] Resource0404(byte[] datasets)
    {
        var r = new List<byte>();
        r.AddRange(Ascii("8BIM"));
        r.AddRange([0x04, 0x04, 0x00, 0x00]);
        r.AddRange([
            (byte)(datasets.Length >> 24),
            (byte)(datasets.Length >> 16),
            (byte)(datasets.Length >> 8),
            (byte)datasets.Length,
        ]);
        r.AddRange(datasets);
        if (datasets.Length % 2 == 1)
            r.Add(0);
        return [.. r];
    }

    public static byte[] PhotoshopSegment(byte[] body) => Segment(0xED, [.. Ascii("Photoshop 3.0\0"), .. body]);

    // IPTC-IIM datasets: record 2 dataset 5 (object name) and dataset 120 (caption), n bytes in all (n >= 12).
    public static byte[] Iptc(int total)
    {
        var d = new List<byte>();
        d.AddRange([0x1C, 0x02, 0x05, 0x00, 0x05, .. Ascii("Title")]);
        int remaining = total - d.Count;
        // A caption dataset of header 5 bytes plus text.
        int text = remaining - 5;
        d.AddRange([0x1C, 0x02, 0x78, (byte)(text >> 8), (byte)text]);
        for (int i = 0; i < text; i++)
            d.Add((byte)('a' + (i % 26)));
        return [.. d];
    }

    public static byte[] Tiff(bool little, params (ushort Tag, ushort Type, uint Count, byte[] Field)[] entries)
    {
        var b = new List<byte>();
        void U16(int v)
        {
            if (little)
                b.AddRange([(byte)v, (byte)(v >> 8)]);
            else
                b.AddRange([(byte)(v >> 8), (byte)v]);
        }
        void U32(uint v)
        {
            if (little)
                b.AddRange([(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)]);
            else
                b.AddRange([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
        }
        b.AddRange(little ? new byte[] { 0x49, 0x49, 0x2A, 0x00 } : new byte[] { 0x4D, 0x4D, 0x00, 0x2A });
        U32(8);
        U16(entries.Length);
        foreach (var e in entries.OrderBy(e => e.Tag))
        {
            U16(e.Tag);
            U16(e.Type);
            U32(e.Count);
            b.AddRange(e.Field);
        }
        U32(0);
        return [.. b];
    }

    public static byte[] ShortField(bool little, int v) =>
        little ? [(byte)v, (byte)(v >> 8), 0, 0] : [(byte)(v >> 8), (byte)v, 0, 0];

    public static byte[] TiffWithOrientation(
        bool little,
        int orientation,
        params (ushort Tag, ushort Type, uint Count, byte[] Field)[] more
    ) => Tiff(little, [(0x0112, 3, 1, ShortField(little, orientation)), .. more]);

    // The file with its APP segments (other than JFIF APP0 and Adobe APP14) replaced by extra, put after APP0.
    public static byte[] Rebuild(byte[] file, IEnumerable<byte[]> extra, Func<Seg, bool>? drop = null)
    {
        Layout l = Parse(file);
        var o = new List<byte> { 0xFF, 0xD8 };
        var tail = new List<byte[]>();
        bool inserted = false;
        void Insert()
        {
            if (!inserted)
            {
                foreach (byte[] e in extra)
                    o.AddRange(e);
                inserted = true;
            }
        }
        foreach (Seg s in l.Segments)
        {
            if (s.Offset >= l.FirstSosOffset)
                break;
            bool app = s.Marker is >= 0xE0 and <= 0xEF;
            if (app && s.Marker is not (0xE0 or 0xEE))
                continue;
            if (drop?.Invoke(s) == true)
                continue;
            o.AddRange(file.AsSpan(s.Offset, s.Length + 2).ToArray());
            if (s.Marker == 0xE0)
                Insert();
        }
        Insert();
        o.AddRange(file.AsSpan(l.FirstSosOffset).ToArray());
        return [.. o];
    }

    public static byte[] Noise(int length, int seed)
    {
        var data = new byte[length];
        uint s = (uint)seed * 2654435761u + 1;
        for (int i = 0; i < length; i++)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            data[i] = (byte)(s >> 8);
        }
        return data;
    }

    public static PixelBuffer Image(int w, int h, PixelFormat format, int seed = 1)
    {
        var b = PixelBuffer.Allocate(w, h, format);
        int bpp = format.BytesPerPixel(0);
        for (int y = 0; y < h; y++)
        {
            Span<byte> row = b.GetRow(0, y);
            byte[] n = Noise(w * bpp, seed + y);
            for (int x = 0; x < w * bpp; x++)
                row[x] = (byte)(((x / bpp * 7) + (y * 5) + (n[x] >> 3)) & 0xFF);
        }
        return b;
    }

    public static byte[] Encode(PixelBuffer frame, JpegEncoderOptions? options = null)
    {
        using var ms = new MemoryStream();
        Codec.Encode([new EncodeFrame(frame)], ms, options ?? new JpegEncoderOptions(), Ct);
        return ms.ToArray();
    }

    public static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    public static byte[] FromHex(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    public sealed class CountingSource(byte[] data, Action<long, int>? onRead = null) : IByteSource
    {
        public long MaxEnd;
        public int Reads;
        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (offset >= data.Length)
                return 0;
            int n = (int)Math.Min(destination.Length, data.Length - offset);
            data.AsSpan((int)offset, n).CopyTo(destination);
            Reads++;
            MaxEnd = Math.Max(MaxEnd, offset + n);
            onRead?.Invoke(offset, n);
            return n;
        }

        public void Dispose() { }
    }

    public static string Names(int marker) =>
        marker switch
        {
            0xC0 => "SOF0",
            0xC1 => "SOF1",
            0xC2 => "SOF2",
            0xC3 => "SOF3",
            0xC4 => "DHT",
            0xC5 => "SOF5",
            0xC6 => "SOF6",
            0xC7 => "SOF7",
            0xC9 => "SOF9",
            0xCA => "SOF10",
            0xCB => "SOF11",
            0xCC => "DAC",
            0xCD => "SOF13",
            0xCE => "SOF14",
            0xCF => "SOF15",
            0xD8 => "SOI",
            0xD9 => "EOI",
            0xDA => "SOS",
            0xDB => "DQT",
            0xDC => "DNL",
            0xDD => "DRI",
            >= 0xE0 and <= 0xEF => $"APP{marker - 0xE0}",
            0xFE => "COM",
            _ => $"0x{marker:X2}",
        };

    public static bool MentionsMarker(string message, int marker)
    {
        string hex = marker.ToString("X2", CultureInfo.InvariantCulture);
        return Regex.IsMatch(message, $@"(?<![A-Za-z0-9]){Regex.Escape(Names(marker))}(?![0-9])", RegexOptions.IgnoreCase)
            || message.Contains("0xFF" + hex, StringComparison.OrdinalIgnoreCase)
            || message.Contains("FF" + hex, StringComparison.OrdinalIgnoreCase)
            || message.Contains("0x" + hex, StringComparison.OrdinalIgnoreCase);
    }

    public static bool MentionsOffset(string message, params int[] offsets)
    {
        foreach (Match m in Regex.Matches(message, @"0[xX][0-9A-Fa-f]+|\b\d+\b"))
        {
            long value = m.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? long.Parse(m.Value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : long.Parse(m.Value, CultureInfo.InvariantCulture);
            if (offsets.Contains((int)value))
                return true;
        }
        return false;
    }

    public static T Fails<T>(Action action)
        where T : Exception
    {
        Exception? ex = Record.Exception(action);
        Assert.NotNull(ex);
        return Assert.IsType<T>(ex);
    }
}

public sealed class JpegCodecAcceptanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string, string>> DecodeRows() => JpegAcc.Data(r => r.Outcome == "decode");

    public static IEnumerable<TheoryDataRow<string, string>> RefuseRows() => JpegAcc.Data(r => r.Outcome == "refuse");

    public static IEnumerable<TheoryDataRow<string, string>> ScaledRows() =>
        JpegAcc.Data(r => r.Outcome == "decode" && r.Scale is not null);

    public static IEnumerable<TheoryDataRow<string, string>> TruncatedRows() =>
        JpegAcc.Data(r => r.Id.Contains("-trunc-", StringComparison.Ordinal));

    // Register row 7: A6's warning is unsettled for these rows until libjpeg-turbo 3.1.4.1's own count is known.
    private static readonly HashSet<string> A6Unsettled =
    [
        "jpeg/photo-huff-base-420-q90-rst1-flip-huffman",
        "jpeg-full/grayphoto-huff-base-gray-q90-rst1-flip-huffman",
        "jpeg-full/grayphoto-huff-prog-gray-q90-flip-huffman",
        "jpeg-full/synthetic-huff-base-420-q90-rst1-flip-huffman",
        "jpeg-full/synthetic-huff-prog-420-q90-flip-huffman",
        "jpeg-full/grayphoto-arith-prog-gray-q90-garbage-before-marker",
    ];

    public static IEnumerable<TheoryDataRow<string, string>> CorruptedRows() =>
        JpegAcc
            .Data(r =>
                r.Outcome == "decode"
                && (
                    r.Id.EndsWith("-bad-restart", StringComparison.Ordinal)
                    || r.Id.EndsWith("-garbage-before-marker", StringComparison.Ordinal)
                    || r.Id.Contains("-flip-", StringComparison.Ordinal)
                )
            )
            .Select(row =>
            {
                if (A6Unsettled.Contains($"{row.Data.Item1}/{row.Data.Item2}"))
                    row.Skip = "deferred: register row 7 (A6 warning parity with libjpeg-turbo 3.1.4.1 unsettled)";
                return row;
            });

    // ===== A1 =====
    [Theory]
    [MemberData(nameof(DecodeRows))]
    public void a1_decode_row_equals_the_reference(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);
        DecodeRequest request = new();
        if (row.Scale is not null)
        {
            var layout = JpegAcc.Parse(file);
            request = JpegAcc.ScaledRequest(row.Scale, layout.Width, layout.Height);
        }

        var (_, sink) = JpegAcc.RunRegistry(file, request);

        Assert.Null(JpegAcc.DiffAgainst(row, sink));
    }

    // ===== A2 =====
    [Theory]
    [MemberData(nameof(RefuseRows))]
    public void a2_refuse_row_fails_with_a_file_format_exception(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);

        Exception? ex = Record.Exception(() => JpegAcc.RunRegistry(file));

        Assert.NotNull(ex);
        Assert.IsAssignableFrom<FileFormatException>(ex);
        Assert.IsNotType<CodecFaultException>(ex);
        Exception? direct = Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, file));
        Assert.IsAssignableFrom<FileFormatException>(direct);
        Assert.IsNotType<CodecFaultException>(direct);
    }

    [Fact]
    public void a2_no_corpus_or_fuzz_seed_input_raises_another_exception_type()
    {
        string seeds = VerificationAssets.Path("fuzz/jpeg-decode");
        var inputs = new List<string>();
        foreach (string dir in JpegAcc.DecodeDirs)
        {
            // jpeg-full is generated, so only hosts that ran its generation step have its cases folder.
            string cases = Path.Combine(JpegAcc.Dir(dir), "cases");
            if (dir == "jpeg-full" && !Directory.Exists(cases))
                continue;
            inputs.AddRange(Directory.EnumerateFiles(cases, "*.jp*g"));
        }
        inputs.AddRange(Directory.EnumerateFiles(Path.Combine(seeds, "corpus")));
        string repros = Path.Combine(seeds, "repros");
        if (Directory.Exists(repros))
            inputs.AddRange(Directory.EnumerateFiles(repros));
        var limits = new DecodeLimits
        {
            MaxWidth = 16_384,
            MaxHeight = 16_384,
            MaxPixels = 4_194_304,
            MaxDecompressedBytes = 67_108_864,
            MaxScans = 100,
        };
        var offenders = new List<string>();
        int checkedFiles = 0;
        foreach (string path in inputs.Distinct())
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (JpegAcc.IsPointer(bytes))
                continue;
            checkedFiles++;
            foreach (
                Action action in new Action[]
                {
                    () => JpegAcc.Codec.Identify(ByteSource.FromMemory(bytes), limits, Ct),
                    () => JpegAcc.Run(JpegAcc.Codec, bytes, new DecodeRequest { Limits = limits }),
                    () => JpegAcc.Run(JpegAcc.Codec, bytes, new DecodeRequest { Limits = limits, TargetSize = new SizeI(1, 1) }),
                }
            )
            {
                Exception? ex = Record.Exception(action);
                if (ex is not null && (ex is not FileFormatException || ex is CodecFaultException))
                    offenders.Add($"{Path.GetFileName(path)}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Assert.True(checkedFiles > 1000, $"only {checkedFiles} inputs were readable");
        Assert.True(offenders.Count == 0, $"{offenders.Count} offenders:\n{string.Join("\n", offenders.Take(20))}");
    }

    // ===== A3 =====
    [Theory]
    [MemberData(nameof(ScaledRows))]
    public void a3_scaled_row_picks_the_scale_and_equals_the_reference(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);
        var layout = JpegAcc.Parse(file);
        int d = int.Parse(row.Scale!.Split('/')[1], CultureInfo.InvariantCulture);
        var request = JpegAcc.ScaledRequest(row.Scale, layout.Width, layout.Height);

        var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file, request);

        Assert.True(layout.IsDct);
        Assert.Equal(new SizeI(JpegAcc.Ceil(layout.Width, d), JpegAcc.Ceil(layout.Height, d)), sink.Header!.Size);
        Assert.Equal((layout.Width, layout.Height), (info.Width, info.Height));
        Assert.Null(JpegAcc.DiffAgainst(row, sink));
    }

    [Fact]
    public void a3_every_target_picks_the_largest_scale_that_covers_it()
    {
        int files = 0,
            targets = 0;
        foreach (var row in JpegAcc.Rows("jpeg").Where(r => r.Outcome == "decode" && r.Scale is null))
        {
            byte[] file = File.ReadAllBytes(Path.Combine(JpegAcc.Dir("jpeg"), row.Input));
            if (JpegAcc.IsPointer(file))
                continue;
            var l = JpegAcc.Parse(file);
            if (!l.IsDct || l.Width < 9 || l.Height < 9)
                continue;
            files++;
            int w = l.Width,
                h = l.Height;
            SizeI[] requested =
            [
                new(1, 1),
                new(JpegAcc.Ceil(w, 8), JpegAcc.Ceil(h, 8)),
                new(JpegAcc.Ceil(w, 8) + 1, JpegAcc.Ceil(h, 8)),
                new(JpegAcc.Ceil(w, 8), JpegAcc.Ceil(h, 8) + 1),
                new(JpegAcc.Ceil(w, 4), JpegAcc.Ceil(h, 4)),
                new(JpegAcc.Ceil(w, 4) + 1, 1),
                new(1, JpegAcc.Ceil(h, 4) + 1),
                new(JpegAcc.Ceil(w, 2), JpegAcc.Ceil(h, 2)),
                new(JpegAcc.Ceil(w, 2) + 1, JpegAcc.Ceil(h, 2)),
                new(w, h),
                new(w + 3, h),
            ];
            foreach (SizeI target in requested)
            {
                targets++;
                int d = JpegAcc.ExpectedDenominator(w, h, target);
                var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { TargetSize = target });
                var expected = new SizeI(JpegAcc.Ceil(w, d), JpegAcc.Ceil(h, d));
                Assert.True(
                    sink.Header!.Size == expected
                        && sink.Header.Extent.Width == expected.Width
                        && sink.Header.Extent.Height == expected.Height,
                    $"{row.Id} {w}x{h} target {target}: header {sink.Header.Size}, expected {expected} (1/{d})"
                );
                Assert.Equal((w, h), (info.Width, info.Height));
                Assert.True(sink.AllRowsDelivered);
            }
        }
        Assert.True(files >= 10 && targets >= 100, $"only {files} files / {targets} targets");
    }

    // ===== A4 =====
    [Fact]
    public void a4_a_target_that_needs_full_size_decodes_at_full_size()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var l = JpegAcc.Parse(file);
        int w = l.Width,
            h = l.Height;
        Assert.True(w >= 8 && h >= 8);
        var (_, reference) = JpegAcc.Run(JpegAcc.Codec, file);
        Assert.Equal(new SizeI(w, h), reference.Header!.Size);

        SizeI?[] fullSize = [null, new SizeI(JpegAcc.Ceil(w, 2) + 1, 1), new SizeI(1, JpegAcc.Ceil(h, 2) + 1), new SizeI(w, h)];
        foreach (SizeI? target in fullSize)
        {
            foreach (
                var (_, sink) in new[]
                {
                    JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { TargetSize = target }),
                    JpegAcc.RunRegistry(file, new DecodeRequest { TargetSize = target }),
                }
            )
            {
                Assert.Equal(new SizeI(w, h), sink.Header!.Size);
                Assert.Equal(reference.Pixels, sink.Pixels);
            }
        }
    }

    [Fact]
    public void a4_a_lossless_file_ignores_the_target()
    {
        foreach (
            string name in new[]
            {
                "synthetic-lossless-sel1-pt0-8bit.jpg",
                "synthetic-lossless-sel4-pt0-8bit.jpg",
                "synthetic-lossless-sel1-pt0-12bit.jpg",
            }
        )
        {
            byte[] file = JpegAcc.Corpus("jpeg", name);
            var l = JpegAcc.Parse(file);
            Assert.True(l.IsLossless, name);
            var (_, full) = JpegAcc.Run(JpegAcc.Codec, file);

            var (info, scaled) = JpegAcc.RunRegistry(file, new DecodeRequest { TargetSize = new SizeI(1, 1) });

            Assert.Equal(new SizeI(l.Width, l.Height), scaled.Header!.Size);
            Assert.Equal((l.Width, l.Height), (info.Width, info.Height));
            Assert.Equal(full.Pixels, scaled.Pixels);
        }
    }

    [Fact]
    public void a4_png_ignores_the_target()
    {
        using var image = JpegAcc.Image(20, 12, PixelFormat.Rgba8);
        using var ms = new MemoryStream();
        JpegAcc.Registry.Encode("png", [new EncodeFrame(image)], ms, new PngEncoderOptions());
        byte[] png = ms.ToArray();

        var (info, sink) = JpegAcc.RunRegistry(png, new DecodeRequest { TargetSize = new SizeI(1, 1) });

        Assert.Equal("png", info.FormatId);
        Assert.Equal(new SizeI(20, 12), sink.Header!.Size);
        Assert.True(sink.AllRowsDelivered);
    }

    [Fact]
    public void a4_region_with_a_target_is_refused_by_the_codec_and_the_registry()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var request = new DecodeRequest { Region = new RectI(0, 0, 4, 4), TargetSize = new SizeI(2, 2) };

        Assert.ThrowsAny<ArgumentException>(() => JpegAcc.Run(JpegAcc.Codec, file, request));
        Assert.ThrowsAny<ArgumentException>(() => JpegAcc.RunRegistry(file, request));
        using var png = JpegAcc.Image(8, 8, PixelFormat.Rgba8);
        using var ms = new MemoryStream();
        JpegAcc.Registry.Encode("png", [new EncodeFrame(png)], ms, new PngEncoderOptions());
        Assert.ThrowsAny<ArgumentException>(() => JpegAcc.RunRegistry(ms.ToArray(), request));
    }

    // ===== A5 =====
    [Theory]
    [MemberData(nameof(TruncatedRows))]
    public void a5_truncated_corpus_row(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);
        if (row.Outcome == "refuse")
        {
            Exception? ex = Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, file));
            Assert.IsType<MalformedFileException>(ex);
            return;
        }

        var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file);

        Assert.Equal(["jpeg.truncated"], info.Warnings.Select(w => w.Code));
        Assert.True(sink.AllRowsDelivered, "not every row reached the sink");
        Assert.Null(JpegAcc.DiffAgainst(row, sink));
    }

    [Fact]
    public void a5_a_cut_inside_or_before_the_first_sos_header_is_malformed()
    {
        foreach (
            string name in new[]
            {
                "photo-huff-base-420-q90.jpg",
                "synthetic-huff-prog-420-q90.jpg",
                "synthetic-arith-seq-420-q90.jpg",
            }
        )
        {
            byte[] file = JpegAcc.Corpus("jpeg", name);
            var l = JpegAcc.Parse(file);
            for (int length = 2; length < l.FirstSosEnd; length++)
            {
                byte[] cut = file[..length];
                Exception? ex = Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, cut));
                Assert.True(
                    ex is MalformedFileException,
                    $"{name} cut at {length} of header end {l.FirstSosEnd}: {ex?.GetType().Name ?? "no exception"}"
                );
            }
        }
    }

    [Fact]
    public void a5_a_cut_inside_entropy_data_delivers_every_row_with_one_truncated_warning()
    {
        foreach (
            string name in new[]
            {
                "photo-huff-base-420-q90.jpg",
                "synthetic-huff-prog-420-q90.jpg",
                "synthetic-arith-seq-420-q90.jpg",
                "grayphoto-huff-base-gray-q90.jpg",
            }
        )
        {
            byte[] file = JpegAcc.Corpus("jpeg", name);
            var l = JpegAcc.Parse(file);
            int cuts = 0;
            foreach (var (start, end) in l.Entropy.Where(e => e.End - e.Start >= 8))
            {
                for (int i = 1; i <= 6; i++)
                {
                    int length = start + 1 + ((end - start - 2) * i / 7);
                    var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file[..length]);
                    cuts++;
                    Assert.True(
                        info.Warnings.Select(w => w.Code).SequenceEqual(["jpeg.truncated"]),
                        $"{name} cut at {length} (entropy {start}..{end}): [{string.Join(",", info.Warnings.Select(w => w.Code))}]"
                    );
                    Assert.True(sink.AllRowsDelivered, $"{name} cut at {length}: missing rows");
                }
            }
            Assert.True(cuts >= 6, $"{name}: {cuts} cuts");
        }
    }

    // ===== A6 =====
    [Theory]
    [MemberData(nameof(CorruptedRows))]
    public void a6_corrupted_row_decodes_to_the_reference_with_one_corrupt_data_warning(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);

        var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file);

        Assert.Equal(["jpeg.corrupt-data"], info.Warnings.Select(w => w.Code));
        Assert.Null(JpegAcc.DiffAgainst(row, sink));
    }

    // ===== A7 =====
    [Theory]
    [MemberData(nameof(DecodeRows))]
    public void a7_identify_matches_the_files_own_header(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);
        var l = JpegAcc.Parse(file);

        ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);

        Assert.Equal("jpeg", info.FormatId);
        Assert.Equal((l.Width, l.Height), (info.Width, info.Height));
        Assert.Equal(l.Precision, info.BitsPerSample);
        bool wide = l.Precision > 8;
        PixelFormat expected = l.Count switch
        {
            1 => wide ? PixelFormat.Gray16 : PixelFormat.Gray8,
            3 => wide ? PixelFormat.Rgb16 : PixelFormat.Rgb8,
            4 => new PixelFormat(ColorModel.Cmyk, wide ? SampleType.UInt16 : SampleType.UInt8, inverted: l.Adobe),
            _ => throw new InvalidOperationException($"{l.Count} components"),
        };
        Assert.Equal(expected, info.PixelFormat);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void a7_identify_returns_orientation_and_every_metadata_block_and_stops_at_the_first_sos()
    {
        byte[] baseFile = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        byte[] exif = JpegAcc.TiffWithOrientation(little: false, 6, (0x010F, 2, 4, [0x43, 0x61, 0x6D, 0x00]));
        byte[] xmp = JpegAcc.Ascii("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF/></x:xmpmeta>");
        byte[] icc = JpegAcc.Noise(100_000, 7);
        byte[] iptc = JpegAcc.Iptc(61);
        byte[] file = JpegAcc.Rebuild(
            baseFile,
            [
                JpegAcc.ExifSegment(exif),
                JpegAcc.XmpSegment(xmp),
                JpegAcc.IccSegment(2, 2, icc[60_000..]),
                JpegAcc.IccSegment(1, 2, icc[..60_000]),
                JpegAcc.PhotoshopSegment(JpegAcc.Resource0404(iptc)),
            ]
        );
        var layout = JpegAcc.Parse(file);
        var source = new JpegAcc.CountingSource(file);

        ImageInfo info = JpegAcc.Codec.Identify(source, DecodeLimits.Default, Ct);

        Assert.Equal((layout.Width, layout.Height), (info.Width, info.Height));
        Assert.Equal(PixelFormat.Rgb8, info.PixelFormat);
        Assert.Equal(8, info.BitsPerSample);
        Assert.Equal(6, info.Orientation);
        Assert.Equal(exif, info.Exif);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(iptc, info.Iptc);
        Assert.True(
            source.MaxEnd <= layout.FirstSosEnd,
            $"read up to byte {source.MaxEnd}, the first SOS segment ends at {layout.FirstSosEnd}"
        );
        Assert.True(source.MaxEnd < file.Length);
    }

    [Fact]
    public void a7_identify_reads_nothing_beyond_the_first_sos_for_every_corpus_kind()
    {
        string[] names = Directory
            .GetFiles(Path.Combine(JpegAcc.Dir("jpeg"), "cases"), "*.jpg")
            .Select(Path.GetFileName)
            .Select(n => n!)
            .ToArray();
        int checkedFiles = 0;
        foreach (string name in names)
        {
            byte[] file = File.ReadAllBytes(Path.Combine(JpegAcc.Dir("jpeg"), "cases", name));
            if (JpegAcc.IsPointer(file) || name.Contains("trunc", StringComparison.Ordinal))
                continue;
            var layout = JpegAcc.Parse(file);
            var source = new JpegAcc.CountingSource(file);
            JpegAcc.Codec.Identify(source, DecodeLimits.Default, Ct);
            checkedFiles++;
            Assert.True(
                source.MaxEnd <= layout.FirstSosEnd,
                $"{name}: read up to {source.MaxEnd}, first SOS ends at {layout.FirstSosEnd}"
            );
        }
        Assert.True(checkedFiles > 40);
    }

    // ===== A8 =====
    private static byte[] ProgressiveGray(int acScans, int width = 64, int height = 64)
    {
        var eob = new JpegHuffmanSpec([1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0x60]);
        int blocks = ((width + 7) / 8) * ((height + 7) / 8);
        short[][] zero = [.. Enumerable.Range(0, blocks).Select(_ => new short[64])];
        JpegStreamBuilder b = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC2, 8, width, height, (1, 1, 1, 0))
            .Dht(0, 0, JpegHuffmanSpec.DcLuminance)
            .Dht(1, 0, eob)
            .Sos([(1, 0, 0)], 0, 0, 0, 0)
            .ProgressiveScan(JpegHuffmanSpec.DcLuminance, 0, 0, 0, 0, 0, zero);
        for (int i = 0; i < acScans; i++)
            b.Sos([(1, 0, 0)], 1, 5, 0, 0).ProgressiveScan(eob, 1, 5, 0, 0, 0, zero);
        return b.Eoi().ToArray();
    }

    private static long LargestAllocation(Action action, out Exception? thrown)
    {
        long largest = 0;
        JpegAcc.Codec.GetType();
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

    private static byte[] WithDimensions(byte[] file, int width, int height)
    {
        var l = JpegAcc.Parse(file);
        byte[] patched = [.. file];
        patched[l.SofOffset + 5] = (byte)(height >> 8);
        patched[l.SofOffset + 6] = (byte)height;
        patched[l.SofOffset + 7] = (byte)(width >> 8);
        patched[l.SofOffset + 8] = (byte)width;
        return patched;
    }

    [Fact]
    public void a8_a_declared_size_over_a_limit_is_refused_before_any_allocation_it_sizes()
    {
        byte[] baseFile = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        (byte[] File, DecodeLimits Limits, string Why)[] cases =
        [
            (WithDimensions(baseFile, 65_535, 8), new DecodeLimits { MaxWidth = 1000 }, "MaxWidth"),
            (WithDimensions(baseFile, 8, 65_535), new DecodeLimits { MaxHeight = 1000 }, "MaxHeight"),
            (WithDimensions(baseFile, 30_000, 30_000), DecodeLimits.Default, "MaxPixels"),
            (
                WithDimensions(baseFile, 10_000, 10_000),
                new DecodeLimits { MaxDecompressedBytes = 1_000_000 },
                "MaxDecompressedBytes"
            ),
        ];
        foreach (var (file, limits, why) in cases)
        {
            long largest = LargestAllocation(
                () => JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { Limits = limits }),
                out Exception? ex
            );

            Assert.True(ex is ImageLimitExceededException, $"{why}: {ex?.GetType().Name ?? "no exception"}");
            Assert.True(largest < 1_000_000, $"{why}: {largest} bytes were requested before the refusal");
        }
    }

    [Fact]
    public void a8_a_multi_scan_coefficient_store_over_the_cap_is_refused_before_it_is_allocated()
    {
        byte[] file = ProgressiveGray(acScans: 2);
        Assert.Equal(3, JpegAcc.Parse(file).Scans);
        var ok = JpegAcc.Run(
            JpegAcc.Codec,
            file,
            new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 1 << 20 } }
        );
        Assert.True(ok.Sink.AllRowsDelivered);

        // Output is 64 x 64 x 1 = 4096 bytes and passes; the store is 64 blocks x 64 x 2 = 8192 bytes.
        long largest = LargestAllocation(
            () =>
                JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 4096 } }),
            out Exception? ex
        );

        Assert.True(ex is ImageLimitExceededException, ex?.GetType().Name ?? "no exception");
        Assert.True(largest < 8192, $"{largest} bytes were requested before the refusal");
    }

    [Fact]
    public void a8_metadata_over_the_cap_is_refused_before_it_is_copied()
    {
        byte[] baseFile = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var limits = new DecodeLimits { MaxMetadataBytes = 1000 };

        // One 50,000-byte EXIF block.
        byte[] bigExif = JpegAcc.Rebuild(baseFile, [JpegAcc.ExifSegment(JpegAcc.Noise(50_000, 1))]);
        long largest = LargestAllocation(
            () => JpegAcc.Codec.Identify(ByteSource.FromMemory(bigExif), limits, Ct),
            out Exception? ex
        );
        Assert.IsType<ImageLimitExceededException>(ex);
        Assert.True(largest < 50_000, $"{largest} bytes were requested before the refusal");
        Assert.IsType<ImageLimitExceededException>(
            Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, bigExif, new DecodeRequest { Limits = limits }))
        );

        // ICC chunks that are small alone and over the cap once assembled.
        byte[] icc = JpegAcc.Rebuild(
            baseFile,
            [JpegAcc.IccSegment(1, 2, JpegAcc.Noise(600, 2)), JpegAcc.IccSegment(2, 2, JpegAcc.Noise(600, 3))]
        );
        Assert.IsType<ImageLimitExceededException>(
            Record.Exception(() => JpegAcc.Codec.Identify(ByteSource.FromMemory(icc), limits, Ct))
        );

        // EXIF and XMP together.
        byte[] both = JpegAcc.Rebuild(
            baseFile,
            [JpegAcc.ExifSegment(JpegAcc.Noise(600, 4)), JpegAcc.XmpSegment(JpegAcc.Noise(600, 5))]
        );
        Assert.IsType<ImageLimitExceededException>(
            Record.Exception(() => JpegAcc.Codec.Identify(ByteSource.FromMemory(both), limits, Ct))
        );

        // A skipped APPn costs nothing, and metadata under the cap is kept.
        byte[] skipped = JpegAcc.Rebuild(
            baseFile,
            [JpegAcc.Segment(0xE5, JpegAcc.Noise(60_000, 6)), JpegAcc.ExifSegment(JpegAcc.Noise(900, 8))]
        );
        ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(skipped), limits, Ct);
        Assert.Equal(900, info.Exif!.Length);
    }

    [Fact]
    public void a8_more_scans_than_the_cap_is_refused()
    {
        byte[] file = ProgressiveGray(acScans: 5);
        Assert.Equal(6, JpegAcc.Parse(file).Scans);

        Exception? over = Record.Exception(() =>
            JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { Limits = new DecodeLimits { MaxScans = 5 } })
        );
        var atCap = JpegAcc.Run(JpegAcc.Codec, file, new DecodeRequest { Limits = new DecodeLimits { MaxScans = 6 } });

        Assert.IsType<ImageLimitExceededException>(over);
        Assert.True(atCap.Sink.AllRowsDelivered);
    }

    [Fact]
    public void a8_scans_that_visit_more_than_64_blocks_per_block_are_refused()
    {
        // Each scan is a few bytes (one EOB run over all 64 blocks) but visits every block of the frame.
        byte[] conformant = ProgressiveGray(acScans: 9);
        byte[] flood = ProgressiveGray(acScans: 120);
        Assert.True(flood.Length < 2000, $"{flood.Length} bytes");

        var ok = JpegAcc.Run(JpegAcc.Codec, conformant);
        Exception? ex = Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, flood));

        Assert.True(ok.Sink.AllRowsDelivered);
        Assert.IsType<ImageLimitExceededException>(ex);
    }

    // ===== A9 =====
    private static List<string> HookEvents(Action<string, List<string>> onRow, Action run)
    {
        var events = new List<string>();
        JpegTestHooks.OnMcuRow = stage => onRow(stage, events);
        try
        {
            run();
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }
        return events;
    }

    [Fact]
    public void a9_cancelled_during_the_marker_walk()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var l = JpegAcc.Parse(file);
        Assert.True(l.Segments.Count > 5);
        using var cts = new CancellationTokenSource();
        bool cancelled = false;
        long startedBeyond = -1;
        var source = new JpegAcc.CountingSource(
            file,
            (offset, length) =>
            {
                if (cancelled && offset >= l.Segments[3].Offset && startedBeyond < 0)
                    startedBeyond = offset;
                if (!cancelled && offset + length > l.Segments[2].Offset)
                {
                    cancelled = true;
                    cts.Cancel();
                }
            }
        );

        Assert.ThrowsAny<OperationCanceledException>(() => JpegAcc.Codec.Identify(source, DecodeLimits.Default, cts.Token));

        Assert.True(cancelled);
        Assert.True(
            startedBeyond < 0,
            $"a read began at {startedBeyond}, past the segment being read when the token was cancelled"
        );
    }

    [Fact]
    public void a9_cancelled_during_a_sequential_scan()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        Assert.Equal(1, JpegAcc.Parse(file).Scans);
        using var cts = new CancellationTokenSource();
        int rows = 0;
        bool cancelled = false;
        var sink = new JpegAcc.RecordingSink();

        List<string> after = HookEvents(
            (stage, events) =>
            {
                if (cancelled)
                    events.Add(stage);
                else if (stage == "sequential" && ++rows == 2)
                {
                    cancelled = true;
                    cts.Cancel();
                }
            },
            () =>
                Assert.ThrowsAny<OperationCanceledException>(() =>
                    JpegAcc.Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cts.Token)
                )
        );

        Assert.True(cancelled);
        Assert.Empty(after);
        Assert.False(sink.AllRowsDelivered);
    }

    [Fact]
    public void a9_cancelled_during_a_progressive_scan()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "synthetic-huff-prog-420-q90.jpg");
        Assert.True(JpegAcc.Parse(file).IsProgressive);
        using var cts = new CancellationTokenSource();
        int rows = 0;
        bool cancelled = false;
        var sink = new JpegAcc.RecordingSink();

        List<string> after = HookEvents(
            (stage, events) =>
            {
                if (cancelled)
                    events.Add(stage);
                else if (stage == "progressive" && ++rows == 3)
                {
                    cancelled = true;
                    cts.Cancel();
                }
            },
            () =>
                Assert.ThrowsAny<OperationCanceledException>(() =>
                    JpegAcc.Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cts.Token)
                )
        );

        Assert.True(cancelled);
        Assert.Empty(after);
        Assert.Equal(0, sink.Calls);
    }

    [Fact]
    public void a9_cancelled_during_the_output_pass()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "synthetic-huff-prog-420-q90.jpg");
        using var cts = new CancellationTokenSource();
        int rows = 0;
        bool cancelled = false;
        var sink = new JpegAcc.RecordingSink();

        List<string> after = HookEvents(
            (stage, events) =>
            {
                if (cancelled)
                    events.Add(stage);
                else if (stage == "output" && ++rows == 1)
                {
                    cancelled = true;
                    cts.Cancel();
                }
            },
            () =>
                Assert.ThrowsAny<OperationCanceledException>(() =>
                    JpegAcc.Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cts.Token)
                )
        );

        Assert.True(cancelled);
        Assert.Empty(after);

        // And through a sink that cancels in WriteRows: no row is written after it.
        using var cts2 = new CancellationTokenSource();
        var sink2 = new JpegAcc.RecordingSink { OnWrite = (_, _) => cts2.Cancel() };
        Assert.ThrowsAny<OperationCanceledException>(() =>
            JpegAcc.Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink2, cts2.Token)
        );
        Assert.Equal(1, sink2.Calls);
        Assert.False(sink2.AllRowsDelivered);
    }

    // ===== A10 =====
    public static IEnumerable<TheoryDataRow<string>> EncodeCases()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(JpegAcc.Dir("jpeg-encode"), "encode.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
            yield return new TheoryDataRow<string>(c.GetProperty("id").GetString()!)
            {
                TestDisplayName = c.GetProperty("id").GetString()!,
            };
    }

    private static PixelBuffer ReadSourcePam(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        Assert.SkipWhen(JpegAcc.IsPointer(data), $"LFS object not fetched: {path}");
        var pam = JpegAcc.ReadPam(path);
        Assert.Equal(255, pam.Max);
        PixelFormat format = pam.Tuple switch
        {
            "GRAYSCALE" => PixelFormat.Gray8,
            "RGB" => PixelFormat.Rgb8,
            _ => throw new InvalidOperationException(pam.Tuple),
        };
        var buffer = PixelBuffer.Allocate(pam.Width, pam.Height, format);
        for (int y = 0; y < pam.Height; y++)
            pam.Data.AsSpan(pam.Start + (y * pam.Width * pam.Depth), pam.Width * pam.Depth).CopyTo(buffer.GetRow(0, y));
        return buffer;
    }

    [Theory]
    [MemberData(nameof(EncodeCases))]
    public void a10_encode_case_is_byte_identical_to_the_reference(string id)
    {
        string dir = JpegAcc.Dir("jpeg-encode");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "encode.json")));
        JsonElement c = doc.RootElement.GetProperty("cases").EnumerateArray().First(e => e.GetProperty("id").GetString() == id);
        using PixelBuffer image = ReadSourcePam(Path.Combine(dir, c.GetProperty("source").GetString()!));
        image.Orientation = c.GetProperty("orientation").GetInt32();
        byte[]? Meta(string key) =>
            c.TryGetProperty("metadata", out JsonElement m) && m.TryGetProperty(key, out JsonElement f)
                ? File.ReadAllBytes(Path.Combine(dir, f.GetString()!))
                : null;
        string mode = c.GetProperty("mode").GetString()!;
        ChromaSubsampling subsampling = c.TryGetProperty("subsampling", out JsonElement s)
            ? s.GetString() switch
            {
                "4:4:4" => ChromaSubsampling.Y444,
                "4:2:2" => ChromaSubsampling.Y422,
                "4:2:0" => ChromaSubsampling.Y420,
                var other => throw new InvalidOperationException(other),
            }
            : ChromaSubsampling.Y420;
        var options = new JpegEncoderOptions
        {
            Quality = c.GetProperty("quality").GetInt32(),
            Subsampling = subsampling,
            OptimizeHuffman = mode == "optimized",
            Progressive = mode == "progressive",
            Metadata = new ImageMetadata(Meta("icc"), Meta("exif"), Meta("xmp"), Meta("iptc")),
        };
        byte[] expected = File.ReadAllBytes(Path.Combine(dir, c.GetProperty("expected").GetString()!));
        Assert.SkipWhen(JpegAcc.IsPointer(expected), $"LFS object not fetched: {id}");

        using var ms = new MemoryStream();
        JpegAcc.Registry.Encode("jpeg", [new EncodeFrame(image)], ms, options);

        Assert.True(
            ms.ToArray().AsSpan().SequenceEqual(expected),
            $"{id}: {ms.Length} bytes, reference {expected.Length}; first difference at {FirstDifference(ms.ToArray(), expected)}"
        );
    }

    private static int FirstDifference(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i])
                return i;
        return n;
    }

    // ===== A11 =====
    [Fact]
    public void a11_metadata_round_trips_through_encode_and_decode()
    {
        foreach (bool little in new[] { true, false })
        {
            byte[] exif = JpegAcc.TiffWithOrientation(
                little,
                1,
                (0x010F, 2, 4, [0x43, 0x61, 0x6D, 0x00]),
                (0x0131, 2, 4, [0x53, 0x77, 0x31, 0x00])
            );
            byte[] xmp = JpegAcc.Ascii("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF/></x:xmpmeta>");
            byte[] iptc = JpegAcc.Iptc(40);
            foreach (int iccSize in new[] { 3000, 65_519, 65_520, 200_000 })
            {
                byte[] icc = JpegAcc.Noise(iccSize, iccSize);
                using var image = JpegAcc.Image(24, 16, PixelFormat.Rgb8);
                image.Orientation = 6;
                byte[] file = JpegAcc.Encode(
                    image,
                    new JpegEncoderOptions { Metadata = new ImageMetadata(icc, exif, xmp, iptc) }
                );

                ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
                var (decoded, _) = JpegAcc.Run(JpegAcc.Codec, file);

                foreach (ImageInfo i in new[] { info, decoded })
                {
                    Assert.Equal(icc, i.IccProfile);
                    Assert.Equal(xmp, i.Xmp);
                    Assert.Equal(iptc, i.Iptc);
                    Assert.Equal(6, i.Orientation);
                    byte[] got = i.Exif!;
                    Assert.Equal(exif.Length, got.Length);
                    // The orientation entry is the first of IFD0 sorted by tag: tag 0x010F comes first, so 0x0112 is entry 1.
                    int entry = 8 + 2 + (12 * 1);
                    byte[] expected = [.. exif];
                    byte[] stamped = little
                        ? [0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00]
                        : [0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00];
                    stamped.CopyTo(expected, entry);
                    Assert.Equal(expected, got);
                }
            }
        }
    }

    [Fact]
    public void a11_an_exif_block_without_the_tag_is_returned_byte_identical_at_orientation_1()
    {
        byte[] exif = JpegAcc.Tiff(little: true, (0x010F, 2, 4, [0x43, 0x61, 0x6D, 0x00]));
        using var image = JpegAcc.Image(16, 16, PixelFormat.Gray8);

        byte[] file = JpegAcc.Encode(image, new JpegEncoderOptions { Metadata = new ImageMetadata(null, exif, null, null) });

        Assert.Equal(exif, JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).Exif);
    }

    // ===== A12 =====
    private static void AssertRefused(PixelBuffer[] frames, JpegEncoderOptions? options = null)
    {
        using var ms = new MemoryStream();
        Exception? ex = Record.Exception(() =>
            JpegAcc.Codec.Encode([.. frames.Select(f => new EncodeFrame(f))], ms, options ?? new JpegEncoderOptions(), Ct)
        );
        Assert.IsAssignableFrom<ArgumentException>(ex);
        Assert.Equal(0, ms.Length);
    }

    private static byte[] ExifOfSize(int size)
    {
        byte[] tiff = JpegAcc.TiffWithOrientation(little: true, 1);
        byte[] block = new byte[size];
        tiff.CopyTo(block, 0);
        return block;
    }

    [Fact]
    public void a12_metadata_over_a_segment_limit_is_refused_and_nothing_is_written()
    {
        using var image = JpegAcc.Image(8, 8, PixelFormat.Rgb8);
        (string Name, int Limit, Func<int, ImageMetadata> Make)[] kinds =
        [
            ("EXIF", 65_527, n => new ImageMetadata(null, ExifOfSize(n), null, null)),
            ("XMP", 65_502, n => new ImageMetadata(null, null, JpegAcc.Noise(n, 1), null)),
            ("IPTC", 65_506, n => new ImageMetadata(null, null, null, JpegAcc.Iptc(n))),
            ("ICC", 16_707_345, n => new ImageMetadata(JpegAcc.Noise(n, 2), null, null, null)),
        ];
        foreach (var (name, limit, make) in kinds)
        {
            AssertRefused([image], new JpegEncoderOptions { Metadata = make(limit + 1) });

            byte[] file = JpegAcc.Encode(image, new JpegEncoderOptions { Metadata = make(limit) });
            ImageInfo info = JpegAcc.Codec.Identify(
                ByteSource.FromMemory(file),
                new DecodeLimits { MaxMetadataBytes = 64_000_000 },
                Ct
            );
            byte[]? got = name switch
            {
                "EXIF" => info.Exif,
                "XMP" => info.Xmp,
                "IPTC" => info.Iptc,
                _ => info.IccProfile,
            };
            Assert.True(got is not null && got.Length == limit, $"{name} at its limit {limit}: {got?.Length}");
        }
    }

    [Fact]
    public void a12_a_frame_outside_the_encode_formats_or_two_frames_are_refused_and_nothing_is_written()
    {
        foreach (
            PixelFormat format in new[]
            {
                PixelFormat.Rgb16,
                PixelFormat.Gray16,
                PixelFormat.Cmyk8,
                PixelFormat.Rgba16,
                PixelFormat.GrayAlpha8,
            }
        )
        {
            using var image = PixelBuffer.Allocate(8, 8, format);
            AssertRefused([image]);
        }
        using var one = JpegAcc.Image(8, 8, PixelFormat.Rgb8);
        using var two = JpegAcc.Image(8, 8, PixelFormat.Rgb8, 2);
        AssertRefused([one, two]);
        AssertRefused([]);
    }

    // ===== A13 =====
    [Fact]
    public void a13_a_progressive_encode_ignores_optimize_huffman()
    {
        foreach (
            var (w, h, format, subsampling, quality) in new[]
            {
                (33, 17, PixelFormat.Rgb8, ChromaSubsampling.Y420, 90),
                (64, 48, PixelFormat.Rgb8, ChromaSubsampling.Y444, 50),
                (31, 40, PixelFormat.Rgb8, ChromaSubsampling.Y422, 100),
                (40, 24, PixelFormat.Gray8, ChromaSubsampling.Y420, 75),
            }
        )
        {
            using var image = JpegAcc.Image(w, h, format, w);
            byte[] plain = JpegAcc.Encode(
                image,
                new JpegEncoderOptions
                {
                    Progressive = true,
                    OptimizeHuffman = false,
                    Quality = quality,
                    Subsampling = subsampling,
                }
            );
            byte[] optimized = JpegAcc.Encode(
                image,
                new JpegEncoderOptions
                {
                    Progressive = true,
                    OptimizeHuffman = true,
                    Quality = quality,
                    Subsampling = subsampling,
                }
            );

            Assert.Equal(optimized, plain);
            Assert.True(JpegAcc.Parse(plain).IsProgressive);
        }
    }

    // ===== A14 =====
    [Theory]
    [InlineData(ChromaSubsampling.Y444, 1, false)]
    [InlineData(ChromaSubsampling.Y422, 2, true)]
    [InlineData(ChromaSubsampling.Y420, 3, false)]
    public void a14_alpha_formats_encode_like_rgb(ChromaSubsampling subsampling, int seed, bool progressive)
    {
        const int w = 29,
            h = 19;
        using var rgb = JpegAcc.Image(w, h, PixelFormat.Rgb8, seed);
        using var rgba = PixelBuffer.Allocate(w, h, PixelFormat.Rgba8);
        using var bgra = PixelBuffer.Allocate(w, h, PixelFormat.Bgra8);
        byte[] alpha = JpegAcc.Noise(w * h, 99);
        for (int y = 0; y < h; y++)
        {
            ReadOnlySpan<byte> src = rgb.GetRow(0, y);
            Span<byte> a = rgba.GetRow(0, y);
            Span<byte> b = bgra.GetRow(0, y);
            for (int x = 0; x < w; x++)
            {
                (a[x * 4], a[(x * 4) + 1], a[(x * 4) + 2], a[(x * 4) + 3]) = (
                    src[x * 3],
                    src[(x * 3) + 1],
                    src[(x * 3) + 2],
                    alpha[(y * w) + x]
                );
                (b[x * 4], b[(x * 4) + 1], b[(x * 4) + 2], b[(x * 4) + 3]) = (
                    src[(x * 3) + 2],
                    src[(x * 3) + 1],
                    src[x * 3],
                    alpha[(y * w) + x]
                );
            }
        }
        var options = new JpegEncoderOptions
        {
            Subsampling = subsampling,
            Quality = 80,
            Progressive = progressive,
        };

        byte[] expected = JpegAcc.Encode(rgb, options);

        Assert.Equal(expected, JpegAcc.Encode(rgba, options));
        Assert.Equal(expected, JpegAcc.Encode(bgra, options));
    }

    // ===== A15 =====
    [Fact]
    public void a15_four_component_files_decode_to_cmyk_inverted_exactly_with_an_adobe_marker()
    {
        int with = 0,
            without = 0;
        foreach (var row in JpegAcc.AllRows().Where(r => r.Outcome == "decode" && r.Scale is null))
        {
            string path = Path.Combine(JpegAcc.Dir(row.Dir), row.Input);
            if (!File.Exists(path))
                continue;
            byte[] file = File.ReadAllBytes(path);
            if (JpegAcc.IsPointer(file))
                continue;
            var l = JpegAcc.Parse(file);
            if (l.Count != 4)
                continue;
            var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file);
            PixelFormat f = sink.Header!.Format;
            Assert.Equal(ColorModel.Cmyk, f.ColorModel);
            Assert.Equal(l.Precision > 8 ? SampleType.UInt16 : SampleType.UInt8, f.SampleType);
            Assert.True(f.Inverted == l.Adobe, $"{row.Id}: Inverted {f.Inverted}, Adobe marker {l.Adobe}");
            Assert.Equal(f, info.PixelFormat);
            Assert.Null(JpegAcc.DiffAgainst(row, sink));
            if (l.Adobe)
                with++;
            else
                without++;
        }
        Assert.True(with > 0 && without > 0, $"{with} files with APP14, {without} without");
    }

    [Fact]
    public void a15_adding_or_removing_the_adobe_marker_only_toggles_inverted()
    {
        byte[] plain = JpegAcc.Corpus("jpeg", "synthetic-huff-base-cmyk-noapp14-q90.jpg");
        Assert.False(JpegAcc.Parse(plain).Adobe);
        var adobe = JpegAcc.Segment(0xEE, [.. JpegAcc.Ascii("Adobe"), 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00]);
        byte[] marked = JpegAcc.Rebuild(plain, [adobe]);
        Assert.True(JpegAcc.Parse(marked).Adobe);

        var (_, a) = JpegAcc.Run(JpegAcc.Codec, plain);
        var (_, b) = JpegAcc.Run(JpegAcc.Codec, marked);

        Assert.False(a.Header!.Format.Inverted);
        Assert.True(b.Header!.Format.Inverted);
        Assert.Equal(ColorModel.Cmyk, b.Header.Format.ColorModel);
        Assert.Equal(a.Pixels, b.Pixels);

        byte[] withApp14 = JpegAcc.Corpus("jpeg", "synthetic-huff-base-cmyk-app14-q90.jpg");
        Assert.Equal(0, JpegAcc.Parse(withApp14).AdobeTransform);
        byte[] stripped = JpegAcc.Rebuild(withApp14, [], s => s.Marker == 0xEE);
        var (_, c) = JpegAcc.Run(JpegAcc.Codec, withApp14);
        var (_, d) = JpegAcc.Run(JpegAcc.Codec, stripped);
        Assert.True(c.Header!.Format.Inverted);
        Assert.False(d.Header!.Format.Inverted);
        Assert.Equal(c.Pixels, d.Pixels);
    }

    // ===== A16 =====
    private static int Replicate(int value, int bits, int to)
    {
        int result = 0;
        for (int shift = to - bits; ; shift -= bits)
        {
            result |= shift >= 0 ? value << shift : value >> -shift;
            if (shift <= 0)
                break;
        }
        return result;
    }

    [Theory]
    [MemberData(nameof(DecodeRows))]
    public void a16_samples_are_bit_replicated_to_their_container(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        if (row.Scale is not null)
            return;
        byte[] file = JpegAcc.ReadInput(row);
        var l = JpegAcc.Parse(file);
        var (info, sink) = JpegAcc.Run(JpegAcc.Codec, file);
        int p = l.Precision;
        bool wide = p > 8;
        Assert.Equal(wide ? SampleType.UInt16 : SampleType.UInt8, sink.Header!.Format.SampleType);
        Assert.Equal(p, info.BitsPerSample);
        int bits = wide ? 16 : 8;
        int low = Math.Min(p, bits);
        var seen = new HashSet<int>();
        if (wide)
        {
            ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(sink.Pixels);
            foreach (ushort s in samples)
                seen.Add(s);
        }
        else
        {
            foreach (byte s in sink.Pixels)
                seen.Add(s);
        }
        foreach (int s in seen)
        {
            int value = s >> (bits - low);
            Assert.True(
                Replicate(value, low, bits) == s,
                $"{id}: sample {s} is not the replication of {value} ({low} bits) to {bits} bits"
            );
        }
        Assert.Null(JpegAcc.DiffAgainst(row, sink));
    }

    // ===== A17 =====
    [Fact]
    public void a17_the_default_registry_decodes_and_encodes_jpeg_here()
    {
        IImageCodec? codec = JpegAcc.Registry.Find("jpeg", CodecCapabilities.Decode | CodecCapabilities.Encode);
        Assert.IsType<JpegCodec>(codec);
        Assert.Equal(
            CodecCapabilities.Decode | CodecCapabilities.Encode,
            codec.Capabilities & (CodecCapabilities.Decode | CodecCapabilities.Encode)
        );
        using var image = JpegAcc.Image(21, 13, PixelFormat.Rgb8);
        using var ms = new MemoryStream();
        JpegAcc.Registry.Encode(
            "jpeg",
            [new EncodeFrame(image)],
            ms,
            new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 }
        );

        using PixelBuffer decoded = JpegAcc.Registry.DecodeToBuffer(ByteSource.FromMemory(ms.ToArray()));

        Assert.Equal((21, 13), (decoded.Width, decoded.Height));
        Assert.Equal(PixelFormat.Rgb8, decoded.Format);
        Assert.Equal("jpeg", JpegAcc.Registry.Detect(ByteSource.FromMemory(ms.ToArray()))!.Id);
    }

    // ===== A19 =====
    [Fact]
    public async Task a19_one_codec_decodes_eight_files_in_parallel_like_it_does_serially()
    {
        string[] names =
        [
            "photo-huff-base-420-q90.jpg",
            "grayphoto-huff-base-gray-q90.jpg",
            "synthetic-huff-prog-420-q90.jpg",
            "synthetic-arith-seq-420-q90.jpg",
            "synthetic-arith-prog-420-q90.jpg",
            "synthetic-lossless-sel4-pt0-8bit.jpg",
            "synthetic-huff-seq-420-q90-p12.jpg",
            "synthetic-huff-base-ycck-app14-q90.jpg",
        ];
        byte[][] files = [.. names.Select(n => JpegAcc.Corpus("jpeg", n))];
        var codec = new JpegCodec();
        byte[][] serial = [.. files.Select(f => JpegAcc.Run(codec, f).Sink.Pixels)];
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var barrier = new Barrier(files.Length);

        Task[] tasks =
        [
            .. files.Select(
                (file, i) =>
                    Task.Factory.StartNew(
                        () =>
                        {
                            barrier.SignalAndWait(Ct);
                            for (int round = 0; round < 6; round++)
                            {
                                byte[] pixels = JpegAcc.Run(codec, file).Sink.Pixels;
                                if (!pixels.AsSpan().SequenceEqual(serial[i]))
                                    failures.Add($"{names[i]} round {round}");
                            }
                        },
                        Ct,
                        TaskCreationOptions.LongRunning,
                        TaskScheduler.Default
                    )
            ),
        ];
        await Task.WhenAll(tasks);

        Assert.Empty(failures);
    }

    // ===== A24 =====
    [Fact]
    public void a24_every_new_public_member_is_documented()
    {
        Assembly core = typeof(ImagingException).Assembly;
        var documented = XDocument
            .Load(Path.ChangeExtension(core.Location, ".xml"))
            .Descendants("member")
            .Where(m => m.Element("summary") is not null || m.Element("inheritdoc") is not null)
            .Select(m => (string)m.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        string[] required =
        [
            "T:Darkraise.Imaging.Codecs.Jpeg.JpegCodec",
            "M:Darkraise.Imaging.Codecs.Jpeg.JpegCodec.#ctor",
            "P:Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions.Progressive",
            "P:Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions.OptimizeHuffman",
            "P:Darkraise.Imaging.Codecs.DecodeRequest.TargetSize",
            "P:Darkraise.Imaging.Codecs.ImageInfo.Warnings",
            "T:Darkraise.Imaging.Codecs.DecodeWarning",
            "P:Darkraise.Imaging.Codecs.DecodeWarning.Code",
            "P:Darkraise.Imaging.Codecs.DecodeWarning.Message",
            "P:Darkraise.Imaging.Codecs.DecodeLimits.MaxMetadataBytes",
            "P:Darkraise.Imaging.Codecs.DecodeLimits.MaxScans",
            "F:Darkraise.Imaging.ImportWarningKind.RecoveredCorruptData",
        ];
        string[] missing = [.. required.Where(id => !documented.Contains(id))];
        Assert.True(missing.Length == 0, $"undocumented: {string.Join(", ", missing)}");

        var undocumented = new List<string>();
        foreach (Type type in core.GetExportedTypes().Where(t => t.Namespace == "Darkraise.Imaging.Codecs.Jpeg"))
        {
            if (!documented.Contains("T:" + type.FullName))
                undocumented.Add(type.FullName!);
            foreach (
                MemberInfo member in type.GetMembers(
                    BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
                )
            )
            {
                if (member is MethodInfo { IsSpecialName: true })
                    continue;
                string? id = member switch
                {
                    PropertyInfo p => $"P:{type.FullName}.{p.Name}",
                    FieldInfo f => $"F:{type.FullName}.{f.Name}",
                    EventInfo e => $"E:{type.FullName}.{e.Name}",
                    _ => null,
                };
                if (id is not null && !documented.Contains(id))
                    undocumented.Add(id);
            }
        }
        Assert.True(undocumented.Count == 0, $"undocumented: {string.Join(", ", undocumented)}");

        string root = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
        string config = File.ReadAllText(Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", ".editorconfig"));
        Assert.Contains("dotnet_diagnostic.CS1591.severity = error", config, StringComparison.Ordinal);
    }

    [Fact]
    public void a24_the_readme_jpeg_sample_equals_a_test_body()
    {
        string root = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## JPEG");
        Assert.True(section >= 0, "the README has no '## JPEG' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```csharp", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        Assert.True(open > section && close > open, "the JPEG section holds no code sample");
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];
        string nextHeading = readme.Skip(section + 1).FirstOrDefault(l => l.StartsWith("## ", StringComparison.Ordinal)) ?? "";
        Assert.True(Array.IndexOf(readme, nextHeading) > close || nextHeading == "", "the sample is outside the JPEG section");

        bool equal = false;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length && !equal; i++)
            {
                if (!lines[i].Trim().StartsWith("// README:", StringComparison.Ordinal) || lines[i].Trim() == "// README:end")
                    continue;
                int end = Array.FindIndex(lines, i + 1, l => l.Trim() == "// README:end");
                if (end > i && lines[(i + 1)..end].Select(l => l.Trim()).SequenceEqual(sample))
                    equal = true;
            }
        }
        Assert.True(equal, "no test body between '// README:<name>' and '// README:end' equals the README's JPEG sample");
    }

    // ===== A25 =====
    [Fact]
    public void a25_every_ported_file_carries_the_origin_header_for_3_1_4_1()
    {
        string root = Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));
        string dir = Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "Jpeg");
        // The units the spec's section 3 and 5 tables list as ported from libjpeg-turbo, and the optimal-table generator.
        string[] ported =
        [
            "JpegMarkerReader.cs",
            "JpegFrame.cs",
            "JpegColorSpaceRules.cs",
            "HuffmanScanDecoder.cs",
            "ArithmeticScanDecoder.cs",
            "LosslessScanDecoder.cs",
            "JpegCoefficientStore.cs",
            "JpegOutputStage.cs",
            "JpegEncoder.cs",
            "HuffmanScanEncoder.cs",
            "JpegMarkerWriter.cs",
            "JpegGenOptimalTable.cs",
        ];
        var faults = new List<string>();
        foreach (string name in ported)
        {
            string path = Path.Combine(dir, name);
            if (!File.Exists(path))
            {
                faults.Add($"{name}: missing");
                continue;
            }
            string[] head = [.. File.ReadLines(path).Take(5)];
            if (
                head.Length < 5
                || !head[0]
                    .StartsWith(
                        "// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/",
                        StringComparison.Ordinal
                    )
            )
                faults.Add($"{name}: line 1 is '{head.FirstOrDefault()}'");
            else if (!head[1].Contains("3.1.4.1", StringComparison.Ordinal))
                faults.Add($"{name}: line 2 is '{head[1]}'");
            else if (
                !head[3]
                    .StartsWith(
                        "// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use",
                        StringComparison.Ordinal
                    )
            )
                faults.Add($"{name}: line 4 is '{head[3]}'");
            else if (head[4] != "// and public NuGet distribution.")
                faults.Add($"{name}: line 5 is '{head[4]}'");
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // ===== A31 =====
    [Fact]
    public void a31_an_ungenerated_jpeg_full_row_skips_unless_the_nightly_gate_is_selected()
    {
        var assets = VerificationAssets.Locate();
        var gate = assets.Register.ById("conformance.jpeg-full").Gate;
        Assert.Equal(AssetGate.Nightly, gate);
        var manifest = ConformanceManifest.Load(Path.Combine(JpegAcc.Dir("jpeg-full"), "manifest.json"));
        var row = manifest.Cases.First(c => c.Outcome == "decode");
        string empty = Directory.CreateTempSubdirectory("darkraise-jpeg-full-").FullName;
        try
        {
            var unset = ConformanceRunner.Evaluate(
                JpegAcc.Registry,
                row,
                empty,
                assets.Tolerances,
                gate,
                ConformanceGates.Parse(null)
            );
            var skip = Assert.IsType<ConformanceVerdict.Skip>(unset);
            Assert.Contains("corpus not generated", skip.Reason, StringComparison.Ordinal);

            var selected = ConformanceRunner.Evaluate(
                JpegAcc.Registry,
                row,
                empty,
                assets.Tolerances,
                gate,
                ConformanceGates.Parse("nightly")
            );
            var fail = Assert.IsType<ConformanceVerdict.Fail>(selected);
            Assert.Contains("corpus not generated", fail.Message, StringComparison.Ordinal);

            var otherGate = ConformanceRunner.Evaluate(
                JpegAcc.Registry,
                row,
                empty,
                assets.Tolerances,
                gate,
                ConformanceGates.Parse("commit")
            );
            Assert.IsType<ConformanceVerdict.Skip>(otherGate);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }
}

// ===== A26, A27, A28: the engine's open and export =====
[Collection("VerificationHooks")]
public sealed class JpegCodecAcceptanceEngineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string TempPath() => Path.Combine(Path.GetTempPath(), $"darkraise-jpeg-acc-{Guid.NewGuid():N}.jpg");

    private static ExportSettings Jpeg() =>
        new(
            "jpeg",
            new JpegOptions(100, ChromaSubsampling.Y444),
            Resize: null,
            MetadataPolicy.Preserve,
            ExportColorMode.KeepWorkingProfile
        );

    private static int OrientationOf(byte[] tiff)
    {
        bool little = tiff[0] == 0x49;
        int U16(int o) => little ? tiff[o] | (tiff[o + 1] << 8) : (tiff[o] << 8) | tiff[o + 1];
        int ifd = little ? tiff[4] | (tiff[5] << 8) : (tiff[6] << 8) | tiff[7];
        int count = U16(ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (U16(entry) == 0x0112)
                return U16(entry + 8);
        }
        return -1;
    }

    [Fact]
    public async Task a26_an_orientation_6_jpeg_opens_and_exports_upright_with_orientation_1()
    {
        byte[] original = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var layout = JpegAcc.Parse(original);
        int w = layout.Width,
            h = layout.Height;
        Assert.NotEqual(w, h);
        byte[] stored = JpegAcc.Rebuild(original, [JpegAcc.ExifSegment(JpegAcc.TiffWithOrientation(little: true, 6))]);
        string source = TempPath(),
            destination = TempPath();
        await File.WriteAllBytesAsync(source, stored, Ct);
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        try
        {
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            using var pin = opened.Document.PinForComposite();

            await engine.Export.ExportAsync(pin.Revision, destination, Jpeg(), null, Ct);

            byte[] exported = await File.ReadAllBytesAsync(destination, Ct);
            ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(exported), DecodeLimits.Default, Ct);
            Assert.Equal(1, info.Orientation);
            Assert.NotNull(info.Exif);
            Assert.Equal(1, OrientationOf(info.Exif));
            Assert.Equal((h, w), (info.Width, info.Height));
            using PixelBuffer storedPixels = JpegAcc.Registry.DecodeToBuffer(
                ByteSource.FromMemory(stored),
                target: PixelFormat.Rgb8
            );
            using PixelBuffer upright = JpegAcc.Registry.DecodeToBuffer(
                ByteSource.FromMemory(exported),
                target: PixelFormat.Rgb8
            );
            Assert.Equal((w, h), (storedPixels.Width, storedPixels.Height));
            long total = 0;
            int max = 0;
            for (int y = 0; y < w; y++)
            {
                ReadOnlySpan<byte> row = upright.GetRow(0, y);
                for (int x = 0; x < h; x++)
                {
                    // Orientation 6 shows the stored image rotated 90 degrees clockwise: shown (x, y) is stored (y, h - 1 - x).
                    ReadOnlySpan<byte> want = storedPixels.GetRow(0, h - 1 - x).Slice(y * 3, 3);
                    for (int c = 0; c < 3; c++)
                    {
                        int d = Math.Abs(row[(x * 3) + c] - want[c]);
                        total += d;
                        max = Math.Max(max, d);
                    }
                }
            }
            double mean = total / (double)(w * h * 3);
            Assert.True(mean < 3 && max <= 40, $"mean difference {mean:F2}, max {max}");
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task a27_a_truncated_jpeg_opens_with_one_recovered_corrupt_data_warning()
    {
        byte[] file = JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");
        var layout = JpegAcc.Parse(file);
        byte[] cut = file[..(layout.FirstSosEnd + ((file.Length - layout.FirstSosEnd) / 2))];
        string path = TempPath();
        await File.WriteAllBytesAsync(path, cut, Ct);
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            ImportWarning warning = Assert.Single(result.Warnings);
            Assert.Equal(ImportWarningKind.RecoveredCorruptData, warning.Kind);
            Assert.Contains("jpeg.truncated", warning.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a28_a_200000_byte_xmp_is_left_out_of_a_jpeg_export_with_a_warning()
    {
        byte[] xmp = new byte[200_000];
        Array.Fill(xmp, (byte)' ');
        var size = new SizeI(8, 8);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            new DocumentMetadata { XmpBlock = xmp }
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = TempPath();
        try
        {
            var result = await service.ExportAsync(revision, path, Jpeg(), null, Ct);

            byte[] written = await File.ReadAllBytesAsync(path, Ct);
            ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(written), DecodeLimits.Default, Ct);
            Assert.Null(info.Xmp);
            Assert.True(written.AsSpan().IndexOf("http://ns.adobe.com/xap/1.0/"u8) < 0, "an XMP segment was written");
            var warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
            Assert.Contains(
                "Xmp",
                Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
                StringComparison.Ordinal
            );
            Assert.Equal("export.metadata-not-carried", warning.Code);
            Assert.Contains("XMP", warning.Message, StringComparison.Ordinal);
            Assert.True(
                warning.Message.Contains("200000", StringComparison.Ordinal)
                    || warning.Message.Contains("200,000", StringComparison.Ordinal),
                warning.Message
            );
        }
        finally
        {
            File.Delete(path);
        }
    }
}

// ===== A26 (second half) and A30: the orientation stamp =====
public sealed class JpegCodecAcceptanceOrientationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] EncodeWithExif(byte[]? exif, int orientation)
    {
        using var image = JpegAcc.Image(16, 8, PixelFormat.Rgb8);
        image.Orientation = orientation;
        return JpegAcc.Encode(
            image,
            new JpegEncoderOptions { Metadata = exif is null ? null : new ImageMetadata(null, exif, null, null) }
        );
    }

    private static byte[]? WrittenExif(byte[] file) =>
        JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).Exif;

    [Fact]
    public void a26_a_frame_with_orientation_3_and_no_exif_writes_the_26_byte_block()
    {
        byte[] file = EncodeWithExif(null, 3);

        byte[] expected = JpegAcc.FromHex("49492A00 08000000 0100 1201 0300 01000000 0300 0000 00000000");
        Assert.Equal(26, expected.Length);
        Assert.Equal(expected, WrittenExif(file));
        Assert.Equal(3, JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).Orientation);
        byte[] segment = [.. JpegAcc.Ascii("Exif\0\0"), .. expected];
        Assert.True(file.AsSpan().IndexOf(segment) > 0, "the APP1 payload is not 'Exif\\0\\0' followed by the 26 bytes");
    }

    [Fact]
    public void a30_case_1_the_tag_is_overwritten_in_place_as_a_short()
    {
        byte[] little = JpegAcc.FromHex(
            "49492A00 08000000 0200 0F01 0200 04000000 43616D00 1201 0100 01000000 01000000 00000000"
        );
        Assert.Equal(38, little.Length);
        Assert.Equal(
            JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 1201 0300 01000000 06000000 00000000"),
            WrittenExif(EncodeWithExif(little, 6))
        );

        byte[] big = JpegAcc.FromHex("4D4D002A 00000008 0002 010F 0002 00000004 43616D00 0112 0001 00000001 01000000 00000000");
        Assert.Equal(
            JpegAcc.FromHex("4D4D002A 00000008 0002 010F 0002 00000004 43616D00 0112 0003 00000001 00080000 00000000"),
            WrittenExif(EncodeWithExif(big, 8))
        );

        // Orientation 1 in the frame overwrites a stale 6 as well.
        byte[] stale = JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 1201 0300 01000000 06000000 00000000");
        Assert.Equal(
            JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 1201 0300 01000000 01000000 00000000"),
            WrittenExif(EncodeWithExif(stale, 1))
        );
    }

    [Fact]
    public void a30_case_2_without_the_tag_and_at_orientation_1_the_block_is_unchanged()
    {
        byte[] block = JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 3101 0200 04000000 53773100 00000000");
        Assert.Equal(38, block.Length);

        Assert.Equal(block, WrittenExif(EncodeWithExif(block, 1)));
    }

    [Fact]
    public void a30_case_3_without_the_tag_at_orientation_6_a_copy_of_ifd0_is_appended()
    {
        byte[] block = JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 3101 0200 04000000 53773100 30000000");
        Assert.Equal(38, block.Length);

        byte[] expected = JpegAcc.FromHex(
            "49492A00 26000000 "
                + "0200 0F01 0200 04000000 43616D00 3101 0200 04000000 53773100 30000000 "
                + "0300 0F01 0200 04000000 43616D00 1201 0300 01000000 06000000 3101 0200 04000000 53773100 30000000"
        );
        Assert.Equal(80, expected.Length);
        Assert.Equal(expected, WrittenExif(EncodeWithExif(block, 6)));

        byte[] big = JpegAcc.FromHex("4D4D002A 00000008 0002 010F 0002 00000004 43616D00 0131 0002 00000004 53773100 00000000");
        byte[] expectedBig = JpegAcc.FromHex(
            "4D4D002A 00000026 "
                + "0002 010F 0002 00000004 43616D00 0131 0002 00000004 53773100 00000000 "
                + "0003 010F 0002 00000004 43616D00 0112 0003 00000001 00060000 0131 0002 00000004 53773100 00000000"
        );
        Assert.Equal(expectedBig, WrittenExif(EncodeWithExif(big, 6)));
    }

    [Fact]
    public void a30_case_3_an_odd_length_block_gets_the_copy_at_the_next_even_offset()
    {
        byte[] block =
        [
            .. JpegAcc.FromHex("49492A00 08000000 0200 0F01 0200 04000000 43616D00 3101 0200 04000000 53773100 00000000"),
            0x00,
        ];
        Assert.Equal(39, block.Length);

        byte[] written = WrittenExif(EncodeWithExif(block, 6))!;

        Assert.Equal(82, written.Length);
        Assert.Equal(JpegAcc.FromHex("49492A00 28000000"), written[..8]);
        Assert.Equal(block[8..39], written[8..39]);
        Assert.Equal(
            JpegAcc.FromHex("0300 0F01 0200 04000000 43616D00 1201 0300 01000000 06000000 3101 0200 04000000 53773100 00000000"),
            written[40..]
        );
    }

    [Fact]
    public void a30_case_4_with_no_exif_the_block_is_exactly_26_bytes()
    {
        Assert.Equal(
            JpegAcc.FromHex("49492A00 08000000 0100 1201 0300 01000000 0600 0000 00000000"),
            WrittenExif(EncodeWithExif(null, 6))
        );
        Assert.Null(WrittenExif(EncodeWithExif(null, 1)));
    }

    [Fact]
    public void a30_an_exif_block_that_does_not_parse_is_written_unchanged()
    {
        byte[][] blocks =
        [
            JpegAcc.Ascii("NOT A TIFF AT ALL!!"),
            JpegAcc.FromHex("49492A00 FFFFFF00 0100 1201 0300 01000000 01000000 00000000"),
            JpegAcc.FromHex("49492A00 08000000 0500 0F01 0200"),
            JpegAcc.FromHex("4949 3333 08000000 0000 00000000"),
        ];
        foreach (byte[] block in blocks)
            Assert.Equal(block, WrittenExif(EncodeWithExif(block, 6)));
    }
}

// ===== A29: segments and refusals =====
public sealed class JpegCodecAcceptanceSegmentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] Base() => JpegAcc.Corpus("jpeg", "photo-huff-base-420-q90.jpg");

    [Fact]
    public void a29_with_two_exif_segments_the_first_is_returned()
    {
        byte[] first = JpegAcc.TiffWithOrientation(little: true, 6, (0x010F, 2, 4, [0x41, 0x41, 0x41, 0x00]));
        byte[] second = JpegAcc.TiffWithOrientation(little: false, 3, (0x010F, 2, 4, [0x42, 0x42, 0x42, 0x00]));
        byte[] file = JpegAcc.Rebuild(Base(), [JpegAcc.ExifSegment(first), JpegAcc.ExifSegment(second)]);

        ImageInfo identified = JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        var (decoded, _) = JpegAcc.Run(JpegAcc.Codec, file);

        foreach (ImageInfo info in new[] { identified, decoded })
        {
            Assert.Equal(first, info.Exif);
            Assert.Equal(6, info.Orientation);
        }
    }

    [Fact]
    public void a29_iptc_split_across_two_app13_segments_is_returned_whole()
    {
        byte[] datasets = JpegAcc.Iptc(3000);
        byte[] resource = JpegAcc.Resource0404(datasets);
        byte[] file = JpegAcc.Rebuild(
            Base(),
            [JpegAcc.PhotoshopSegment(resource[..1000]), JpegAcc.PhotoshopSegment(resource[1000..])]
        );

        ImageInfo info = JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);

        Assert.Equal(datasets, info.Iptc);
    }

    private static void AssertRefusal(byte[] file, Type expected, int marker, int offset, string what)
    {
        foreach (
            var (name, action, required) in new (string, Action, bool)[]
            {
                ("Decode", () => JpegAcc.Run(JpegAcc.Codec, file), true),
                ("Identify", () => JpegAcc.Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct), false),
            }
        )
        {
            Exception? ex = Record.Exception(action);
            if (ex is null && !required)
                continue;
            Assert.True(ex?.GetType() == expected, $"{what} ({name}): {ex?.GetType().Name ?? "no exception"}: {ex?.Message}");
            Assert.True(
                JpegAcc.MentionsMarker(ex!.Message, marker),
                $"{what} ({name}) does not name {JpegAcc.Names(marker)}: {ex.Message}"
            );
            Assert.True(
                JpegAcc.MentionsOffset(ex.Message, offset, offset + 1),
                $"{what} ({name}) does not name offset {offset}: {ex.Message}"
            );
        }
    }

    [Fact]
    public void a29_a_refusal_names_the_marker_and_its_byte_offset()
    {
        byte[] file = Base();
        var l = JpegAcc.Parse(file);

        byte[] hierarchical = [.. file];
        hierarchical[l.SofOffset + 1] = 0xC5;
        AssertRefusal(hierarchical, typeof(UnsupportedFormatException), 0xC5, l.SofOffset, "hierarchical SOF5");

        var twoComponents = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC0, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0));
        AssertRefusal(
            twoComponents.ToArray(),
            typeof(UnsupportedFormatException),
            0xC0,
            twoComponents.LastOffset,
            "two components"
        );

        var fiveComponents = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 8, 8, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0), (4, 1, 1, 0), (5, 1, 1, 0));
        AssertRefusal(
            fiveComponents.ToArray(),
            typeof(UnsupportedFormatException),
            0xC0,
            fiveComponents.LastOffset,
            "five components"
        );

        byte[] zeroWidth = JpegAcc.Rebuild(file, []);
        var lz = JpegAcc.Parse(zeroWidth);
        zeroWidth[lz.SofOffset + 7] = 0;
        zeroWidth[lz.SofOffset + 8] = 0;
        AssertRefusal(zeroWidth, typeof(MalformedFileException), 0xC0, lz.SofOffset, "zero width");

        Seg dqt = l.Segments.First(s => s.Marker == 0xDB);
        AssertRefusal(file[..(dqt.Offset + 20)], typeof(MalformedFileException), 0xDB, dqt.Offset, "a cut inside DQT");

        Seg dht = l.Segments.First(s => s.Marker == 0xC4);
        byte[] counts = [.. file];
        for (int i = 0; i < 16; i++)
            counts[dht.Offset + 5 + i] = 0xFF;
        AssertRefusal(counts, typeof(MalformedFileException), 0xC4, dht.Offset, "DHT with more than 256 codes");

        byte[] selector = [.. file];
        selector[l.FirstSosOffset + 5] = 0x77;
        AssertRefusal(selector, typeof(MalformedFileException), 0xDA, l.FirstSosOffset, "SOS naming a component the frame lacks");

        byte[] arithmeticLossless = JpegAcc.Corpus("jpeg", "synthetic-lossless-sel1-pt0-8bit.jpg");
        var ll = JpegAcc.Parse(arithmeticLossless);
        byte[] sof11 = [.. arithmeticLossless];
        sof11[ll.SofOffset + 1] = 0xCB;
        AssertRefusal(sof11, typeof(UnsupportedFormatException), 0xCB, ll.SofOffset, "arithmetic lossless SOF11");
    }

    public static IEnumerable<TheoryDataRow<string, string>> RefuseRows() => JpegAcc.Data(r => r.Outcome == "refuse");

    [Theory]
    [MemberData(nameof(RefuseRows))]
    public void a29_every_corpus_refusal_names_a_marker_and_a_number(string dir, string id)
    {
        var row = JpegAcc.Find(dir, id);
        byte[] file = JpegAcc.ReadInput(row);

        Exception? ex = Record.Exception(() => JpegAcc.Run(JpegAcc.Codec, file));

        Assert.True(ex is MalformedFileException or UnsupportedFormatException, ex?.GetType().Name ?? "no exception");
        Assert.Matches(
            @"\b(SOF\d+|DHT|DQT|DAC|DRI|SOS|SOI|EOI|DNL|APP\d+|COM|RST\d|entropy data|marker 0x[0-9A-Fa-f]{2}|0[xX]?FF[0-9A-Fa-f]{2}) at offset \d+\b",
            ex!.Message
        );
    }
}
