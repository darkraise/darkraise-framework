using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// One case of conformance/raw-vendor-<part> (tools/conformance/raw_vendor_cut.py): a camera's file with a few rows, and what
// LibRaw reads from it.
internal sealed class VendorCase
{
    private const string Root = "conformance/raw-vendor-";
    private readonly JsonElement _row;
    private readonly string _part;

    private VendorCase(string part, JsonElement row)
    {
        _part = part;
        _row = row;
    }

    public string Id => _row.GetProperty("id").GetString()!;

    public string Extension => _row.GetProperty("extension").GetString()!;

    public string Sha256 => _row.GetProperty("sha256").GetString()!;

    public IReadOnlyList<(int Offset, int Length)> Ranges =>
        [.. _row.GetProperty("ranges").EnumerateArray().Select(range => (range[0].GetInt32(), range[1].GetInt32()))];

    public long Length => _row.GetProperty("length").GetInt64();

    public JsonElement Facts => _row.GetProperty("facts");

    // Of a whole file: its place in the corpus, whether its form is one the decoder names and does not read, and the SHA-256
    // of all rows of a stage.
    public string File => _row.GetProperty("file").GetString()!;

    public bool IsRefused => _row.TryGetProperty("outcome", out _);

    public string Hash(string stage) => _row.GetProperty(stage).GetProperty("sha256").GetString()!;

    public static IReadOnlyList<VendorCase> Load(string part)
    {
        byte[] json = System.IO.File.ReadAllBytes(VerificationAssets.Path($"{Root}{part}/cases.json"));
        return
        [
            .. JsonDocument
                .Parse(json)
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Select(row => new VendorCase(part, row)),
        ];
    }

    // The camera's file: the kept ranges in their places, every other byte zero.
    public IByteSource Open()
    {
        byte[] kept = System.IO.File.ReadAllBytes(VerificationAssets.Path($"{Root}{_part}/{File}"));
        return new CutSource(kept, Ranges, Length);
    }

    // LibRaw's black levels of a pattern at the active area's corner, row by row, its common level included. A SuperCCD's
    // facts are those of the turned picture, so its pattern on the stored frame is the caller's to derive.
    public int[] Black(int columns = 2, int rows = 2)
    {
        long common = Facts.GetProperty("black").GetInt64();
        long[] all = Integers(Facts.GetProperty("cblack"));
        int patternRows = (int)all[4];
        int patternColumns = (int)all[5];
        uint filters = Facts.GetProperty("filters").GetUInt32();
        int[] black = new int[columns * rows];
        for (int place = 0; place < black.Length; place++)
        {
            int row = place / columns;
            int column = place % columns;
            // Below 1000 LibRaw's number names a sensor without a 2x2 pattern.
            int color = filters < 1000 ? 0 : (int)(filters >> (((row << 1) & 14 | column & 1) << 1)) & 3;
            long pattern =
                patternRows * patternColumns == 0 ? 0 : all[6 + row % patternRows * patternColumns + column % patternColumns];
            black[place] = (int)(common + all[color] + pattern);
        }

        return black;
    }

    public RectI Area(string name)
    {
        long[] values = Integers(Facts.GetProperty(name));
        return new RectI((int)values[0], (int)values[1], (int)values[2], (int)values[3]);
    }

    // Fails naming the first row that differs.
    public void AssertSamples(RawFrame frame) =>
        AssertRows("samples", frame.Width, frame.Height, frame.Channels, y => frame.Row(y));

    // A Phase One's samples after the frame's stored corrections.
    public void AssertCorrected(RawPicture picture) =>
        AssertRows("corrected", picture.Width, picture.Height, picture.Channels, y => picture.Row(y));

    private void AssertRows(string stage, int width, int height, int channels, Func<int, ReadOnlySpan<ushort>> row)
    {
        JsonElement reference = _row.GetProperty(stage);
        Assert.Equal((reference.GetProperty("width").GetInt32(), reference.GetProperty("height").GetInt32()), (width, height));
        Assert.Equal(reference.GetProperty("channels").GetInt32(), channels);
        int y = 0;
        foreach (JsonElement expected in reference.GetProperty("rows").EnumerateArray())
        {
            string actual = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(row(y))));
            Assert.True(
                expected.GetString() == actual[..8],
                string.Create(CultureInfo.InvariantCulture, $"{Id}: row {y} of {stage} differs.")
            );
            y++;
        }
    }

    public override string ToString() => Id;

    private static long[] Integers(JsonElement values) => [.. values.EnumerateArray().Select(value => value.GetInt64())];

    private sealed class CutSource(byte[] kept, IReadOnlyList<(int Offset, int Length)> ranges, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = (int)Math.Clamp(length - offset, 0, buffer.Length);
            buffer = buffer[..count];
            buffer.Clear();
            long place = 0;
            foreach ((int start, int size) in ranges)
            {
                long from = Math.Max(offset, start);
                long to = Math.Min(offset + count, start + size);
                if (from < to)
                    kept.AsSpan((int)(place + from - start), (int)(to - from)).CopyTo(buffer[(int)(from - offset)..]);
                place += size;
            }

            return count;
        }

        public void Dispose() { }
    }
}
