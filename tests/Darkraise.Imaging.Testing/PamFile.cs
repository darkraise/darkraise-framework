using System.Globalization;
using System.Text;

namespace Darkraise.Imaging.Testing;

public static class PamFile
{
    private const string TuplePrefix = "TUPLTYPE ";

    // The references' 16-bit RGB_ALPHA, their 8 and 16-bit CMYK, which is read as 16-bit samples either way, their 8 and
    // 16-bit LAB (L, a and b as the codec's Lab formats hold them), and the 8-bit RGB and GRAYSCALE of the encode corpus
    // inputs.
    private static readonly (string Tuple, int Depth, int MaxVal)[] Supported =
    [
        ("RGB_ALPHA", 4, 65535),
        ("CMYK", 4, 255),
        ("CMYK", 4, 65535),
        ("LAB", 3, 255),
        ("LAB", 3, 65535),
        ("RGB", 3, 255),
        ("GRAYSCALE", 1, 255),
    ];

    public static PixelBuffer Read(string path) => Read(path, out _);

    public static PixelBuffer Read(string path, out string tupleType)
    {
        var bytes = File.ReadAllBytes(path);
        int pos = 0;

        Expect(NextLine(bytes, ref pos), "P7", "P7");
        int width = PositiveField(NextLine(bytes, ref pos), "WIDTH");
        int height = PositiveField(NextLine(bytes, ref pos), "HEIGHT");
        int depth = PositiveField(NextLine(bytes, ref pos), "DEPTH");
        int maxVal = PositiveField(NextLine(bytes, ref pos), "MAXVAL");
        string? tuple = NextLine(bytes, ref pos);
        if (tuple is null || !tuple.StartsWith(TuplePrefix, StringComparison.Ordinal))
            throw new InvalidDataException($"PAM TUPLTYPE: expected '{TuplePrefix}<name>', found '{tuple}'");
        tupleType = tuple[TuplePrefix.Length..];
        if (!Supported.Contains((tupleType, depth, maxVal)))
            throw new InvalidDataException(
                $"PAM: TUPLTYPE {tupleType} with DEPTH {depth} and MAXVAL {maxVal} is not one this reader reads"
            );
        if (NextLine(bytes, ref pos) != "ENDHDR")
            throw new InvalidDataException("PAM ENDHDR: missing");

        int sampleBytes = maxVal > 255 ? 2 : 1;
        long expected = (long)width * height * depth * sampleBytes;
        if (bytes.Length - pos != expected)
            throw new InvalidDataException($"PAM samples: expected {expected} bytes, found {bytes.Length - pos}");
        bool widened = tupleType == "CMYK" && sampleBytes == 1;
        var buffer = PixelBuffer.Allocate(width, height, depth, sampleBytes == 2 || widened ? BitDepth.Sixteen : BitDepth.Eight);

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        for (int c = 0; c < depth; c++)
        {
            int sample =
                sampleBytes == 2 ? (bytes[pos] << 8) | bytes[pos + 1]
                : widened ? bytes[pos] * 257
                : bytes[pos];
            buffer.SetSample(x, y, c, sample);
            pos += sampleBytes;
        }
        return buffer;
    }

    private static string? NextLine(byte[] bytes, ref int pos)
    {
        int end = Array.IndexOf(bytes, (byte)'\n', pos);
        if (end < 0)
            return null;
        var line = Encoding.ASCII.GetString(bytes, pos, end - pos);
        pos = end + 1;
        return line;
    }

    private static void Expect(string? line, string want, string field)
    {
        if (line != want)
            throw new InvalidDataException($"PAM {field}: expected '{want}', found '{line}'");
    }

    private static int PositiveField(string? line, string field)
    {
        var prefix = field + " ";
        if (
            line is null
            || !line.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(line.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            || value <= 0
        )
            throw new InvalidDataException($"PAM {field}: expected a positive '{field} <n>', found '{line}'");
        return value;
    }
}
