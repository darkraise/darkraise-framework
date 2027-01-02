using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Filters;

/// <summary>Adds up rows of samples that were stored as differences, as TIFF or PNG does.</summary>
internal static class Predictor
{
    private const int MaxColors = 32;

    internal static ReadOnlyMemory<byte> Undo(ReadOnlyMemory<byte> data, PdfDictionary parameters, PdfWork work)
    {
        int kind = parameters.GetInt32("Predictor", 1);
        if (kind < 2)
            return data;
        int colors = parameters.GetInt32("Colors", 1),
            bits = parameters.GetInt32("BitsPerComponent", 8),
            columns = parameters.GetInt32("Columns", 1);
        if (colors is < 1 or > MaxColors || bits is not (1 or 2 or 4 or 8 or 16) || columns < 1)
            throw new MalformedFileException("A stream of the PDF file has impossible parameters of its predictor.");
        long rowBits = (long)colors * bits * columns;
        if (rowBits / 8 >= Array.MaxLength)
            throw new LimitExceededException("The rows of a stream of the PDF file are too long.");
        int row = (int)((rowBits + 7) / 8),
            pixel = ((colors * bits) + 7) / 8;
        work.Charge(data.Length);
        return kind == 2 ? AddTiff(data.ToArray(), row, colors, bits) : AddPng(data.Span, row, pixel);
    }

    private static byte[] AddTiff(byte[] data, int row, int colors, int bits)
    {
        for (long start = 0; start < data.Length; start += row)
        {
            Span<byte> samples = data.AsSpan((int)start, (int)Math.Min(row, data.Length - start));
            switch (bits)
            {
                case 8:
                    for (int i = colors; i < samples.Length; i++)
                        samples[i] += samples[i - colors];
                    break;
                case 16:
                    for (int i = colors * 2; i + 1 < samples.Length; i += 2)
                    {
                        int before = i - (colors * 2),
                            sum = (samples[i] << 8) + samples[i + 1] + (samples[before] << 8) + samples[before + 1];
                        samples[i] = (byte)(sum >> 8);
                        samples[i + 1] = (byte)sum;
                    }

                    break;
                default:
                    AddSmallSamples(samples, colors, bits);
                    break;
            }
        }

        return data;
    }

    private static void AddSmallSamples(Span<byte> samples, int colors, int bits)
    {
        Span<int> before = stackalloc int[MaxColors];
        before.Clear();
        int mask = (1 << bits) - 1,
            color = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            ref byte packed = ref samples[i];
            for (int shift = 8 - bits; shift >= 0; shift -= bits)
            {
                int value = ((packed >> shift) + before[color]) & mask;
                before[color] = value;
                packed = (byte)((packed & ~(mask << shift)) | (value << shift));
                color = color + 1 < colors ? color + 1 : 0;
            }
        }
    }

    // Each row begins with a byte that names its filter; the last one may be short.
    private static ReadOnlyMemory<byte> AddPng(ReadOnlySpan<byte> data, int row, int pixel)
    {
        long rows = ((long)data.Length + row) / (row + 1L);
        byte[] result = new byte[data.Length - rows];
        int written = 0;
        Span<byte> above = [];
        while (data.Length > 1)
        {
            int filter = data[0],
                length = Math.Min(row, data.Length - 1);
            Span<byte> current = result.AsSpan(written, length);
            data.Slice(1, length).CopyTo(current);
            data = data[(length + 1)..];
            for (int i = 0; i < length; i++)
            {
                int left = i >= pixel ? current[i - pixel] : 0,
                    up = i < above.Length ? above[i] : 0,
                    corner = i >= pixel && i < above.Length ? above[i - pixel] : 0;
                current[i] += filter switch
                {
                    1 => (byte)left,
                    2 => (byte)up,
                    3 => (byte)((left + up) / 2),
                    4 => Paeth(left, up, corner),
                    _ => 0,
                };
            }

            above = current;
            written += length;
        }

        return result.AsMemory(0, written);
    }

    private static byte Paeth(int left, int up, int corner)
    {
        int estimate = left + up - corner,
            toLeft = Math.Abs(estimate - left),
            toUp = Math.Abs(estimate - up),
            toCorner = Math.Abs(estimate - corner);
        return (byte)(
            toLeft <= toUp && toLeft <= toCorner ? left
            : toUp <= toCorner ? up
            : corner
        );
    }
}
