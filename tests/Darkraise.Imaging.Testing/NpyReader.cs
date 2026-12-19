using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Imaging.Testing;

/// <summary>A NumPy array of 32-bit floats: its shape and its samples in C order.</summary>
public sealed record NpyArray(IReadOnlyList<int> Shape, float[] Samples);

/// <summary>
/// Reads the <c>.npy</c> files of the JPEG XL corpora: format version 1, 2 or 3, little-endian <c>float32</c>
/// (<c>&lt;f4</c>), C order, as libjxl's <c>djxl</c> writes them (frames × rows × columns × channels).
/// </summary>
public static class NpyReader
{
    // 0x93 then "NUMPY"; a u8 literal would encode U+0093 as two bytes.
    private static ReadOnlySpan<byte> Magic => [0x93, (byte)'N', (byte)'U', (byte)'M', (byte)'P', (byte)'Y'];

    public static NpyArray Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Read(File.ReadAllBytes(path));
    }

    public static NpyArray Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 10 || !file[..6].SequenceEqual(Magic))
            throw new InvalidDataException("not a .npy file");
        int major = file[6];
        int length;
        int start;
        switch (major)
        {
            case 1:
                length = BinaryPrimitives.ReadUInt16LittleEndian(file[8..]);
                start = 10;
                break;
            case 2 or 3 when file.Length >= 12:
                length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file[8..]));
                start = 12;
                break;
            default:
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $".npy version {major}"));
        }
        if (start + length > file.Length)
            throw new InvalidDataException(".npy header runs past the file");
        string header = Encoding.Latin1.GetString(file.Slice(start, length));
        if (Value(header, "descr") != "'<f4'")
            throw new InvalidDataException($".npy dtype {Value(header, "descr")}, not '<f4'");
        if (Value(header, "fortran_order") != "False")
            throw new InvalidDataException(".npy in Fortran order");
        int[] shape = ParseShape(Value(header, "shape"));
        long count = 1;
        foreach (int dimension in shape)
            count = checked(count * dimension);
        ReadOnlySpan<byte> body = file[(start + length)..];
        if (body.Length != count * sizeof(float))
            throw new InvalidDataException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $".npy body holds {body.Length} bytes, not the {count * sizeof(float)} of its shape"
                )
            );
        var samples = new float[count];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadSingleLittleEndian(body[(i * sizeof(float))..]);
        return new NpyArray(shape, samples);
    }

    // The text after 'key': up to the next top-level comma or the closing brace.
    private static string Value(string header, string key)
    {
        string quoted = $"'{key}':";
        int at = header.IndexOf(quoted, StringComparison.Ordinal);
        if (at < 0)
            throw new InvalidDataException($".npy header has no {key}");
        int i = at + quoted.Length;
        int depth = 0;
        int begin = i;
        for (; i < header.Length; i++)
        {
            char c = header[i];
            if (c == '(')
                depth++;
            else if (c == ')')
                depth--;
            else if (depth == 0 && (c == ',' || c == '}'))
                break;
        }
        return header[begin..i].Trim();
    }

    private static int[] ParseShape(string tuple)
    {
        if (tuple.Length < 2 || tuple[0] != '(' || tuple[^1] != ')')
            throw new InvalidDataException($".npy shape {tuple}");
        return tuple[1..^1]
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture))
            .ToArray();
    }
}
