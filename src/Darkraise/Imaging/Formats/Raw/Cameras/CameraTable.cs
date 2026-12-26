using System.Globalization;
using System.Text;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>What the table holds of a camera model.</summary>
/// <param name="Black">The black level in stored units; 0 when the table states none.</param>
/// <param name="BlackIsFallback">The file's own black level counts before <paramref name="Black"/>; false: after it.</param>
/// <param name="White">The white level in stored units; 0 when the table states none. It counts before the file's.</param>
/// <param name="Matrix">
/// The matrix from XYZ (D65) to the camera's red, green and blue, nine numbers row by row; empty when the table has none.
/// </param>
internal readonly record struct CameraEntry(int Black, bool BlackIsFallback, int White, double[] Matrix)
{
    public bool HasMatrix => Matrix.Length != 0;
}

/// <summary>
/// The facts of camera models that do not state them in the file. A row counts for every model whose name starts with it,
/// whatever blanks and dashes either has; the longest such row wins. The rows are text in the assembly, read at each call: a
/// decode asks once.
/// </summary>
internal static partial class CameraTable
{
    private const int MatrixLength = 9;

    /// <summary>Finds a model, whatever the case of its letters.</summary>
    /// <param name="make">The maker's name as <see cref="VendorTiff.Make"/> gives it.</param>
    /// <param name="model">The model without the maker's name.</param>
    /// <param name="entry">The row, or default when the table has none.</param>
    public static bool TryFind(string make, string model, out CameraEntry entry)
    {
        byte[] name = Encoding.UTF8.GetBytes(ListedName(make, model));
        ReadOnlySpan<byte> later = default;
        LaterRows(ref later);

        ReadOnlySpan<byte> found = Longest(Rows, name, out int length);
        ReadOnlySpan<byte> foundLater = Longest(later, name, out int laterLength);
        if (length == 0 && laterLength == 0)
        {
            entry = default;
            return false;
        }

        if (laterLength < length)
        {
            entry = Parse(found);
            return true;
        }

        entry = Parse(foundLater);

        // LibRaw's table lists two cameras by name alone.
        if (laterLength == length && !entry.HasMatrix)
            entry = entry with { Matrix = Parse(found).Matrix };
        return true;
    }

    // The rows of LibRaw's table; without their file the call is not compiled.
    static partial void LaterRows(ref ReadOnlySpan<byte> rows);

    // Of two rows that differ by a blank or a dash alone, as Pentax's K-1 and K1 (the K100D and K110D), the one that is
    // spelled as the name is wins.
    private static ReadOnlySpan<byte> Longest(ReadOnlySpan<byte> rows, ReadOnlySpan<byte> name, out int length)
    {
        ReadOnlySpan<byte> longest = default;
        length = 0;
        foreach (Range range in rows.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> row = rows[range].TrimEnd((byte)'\r');
            int end = row.IndexOf((byte)'|');
            if (end <= 0)
                continue;

            int candidate = MatchedLength(row[..end], name, out bool isSpelledAlike);
            if (candidate > length || (candidate == length && candidate != 0 && isSpelledAlike))
            {
                longest = row;
                length = candidate;
            }
        }

        return longest;
    }

    // The letters and digits of a row's name when the camera's name starts with them, or 0.
    private static int MatchedLength(ReadOnlySpan<byte> row, ReadOnlySpan<byte> name, out bool isSpelledAlike)
    {
        isSpelledAlike = row.Length <= name.Length && Ascii.EqualsIgnoreCase(row, name[..row.Length]);
        int length = 0;
        int at = 0;
        byte last = 0;
        foreach (byte letter in row)
        {
            if (IsGap(letter))
                continue;
            while (at < name.Length && IsGap(name[at]))
                at++;
            if (at == name.Length || Lower(letter) != Lower(name[at]))
                return 0;
            last = letter;
            at++;
            length++;
        }

        // Samsung's GX-1 is no GX10.
        bool isOtherNumber = char.IsAsciiDigit((char)last) && at < name.Length && char.IsAsciiDigit((char)name[at]);
        return isOtherNumber && !isSpelledAlike ? 0 : length;
    }

    private static bool IsGap(byte letter) => letter is (byte)' ' or (byte)'-';

    private static byte Lower(byte letter) => letter is >= (byte)'A' and <= (byte)'Z' ? (byte)(letter | 0x20) : letter;

    private static CameraEntry Parse(ReadOnlySpan<byte> row)
    {
        string[] fields = Encoding.ASCII.GetString(row).Split('|');
        double[] matrix = new double[fields[3].Length == 0 ? 0 : MatrixLength];
        if (matrix.Length != 0)
        {
            string[] numbers = fields[3].Split(',');
            for (int i = 0; i < matrix.Length; i++)
                matrix[i] = Number(numbers[i]) / 10_000.0;
        }

        int black = Number(fields[1]);
        return new CameraEntry(Math.Abs(black), black < 0, Number(fields[2]), matrix);
    }

    private static int Number(string text) => int.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
}
