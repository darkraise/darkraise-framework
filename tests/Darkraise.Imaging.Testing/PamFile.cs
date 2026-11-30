using System.Globalization;
using System.Text;

namespace Darkraise.Imaging.Testing;

public static class PamFile
{
    public static PixelBuffer Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int pos = 0;

        Expect(NextLine(bytes, ref pos), "P7", "P7");
        int width = PositiveField(NextLine(bytes, ref pos), "WIDTH");
        int height = PositiveField(NextLine(bytes, ref pos), "HEIGHT");
        Expect(NextLine(bytes, ref pos), "DEPTH 4", "DEPTH");
        Expect(NextLine(bytes, ref pos), "MAXVAL 65535", "MAXVAL");
        Expect(NextLine(bytes, ref pos), "TUPLTYPE RGB_ALPHA", "TUPLTYPE");
        if (NextLine(bytes, ref pos) != "ENDHDR")
            throw new InvalidDataException("PAM ENDHDR: missing");

        long expected = (long)width * height * 8;
        if (bytes.Length - pos != expected)
            throw new InvalidDataException($"PAM samples: expected {expected} bytes, found {bytes.Length - pos}");
        var buffer = PixelBuffer.Allocate(width, height, 4, BitDepth.Sixteen);

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        for (int c = 0; c < 4; c++)
        {
            buffer.SetSample(x, y, c, (bytes[pos] << 8) | bytes[pos + 1]);
            pos += 2;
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
