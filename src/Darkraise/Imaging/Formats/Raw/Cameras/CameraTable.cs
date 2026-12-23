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
/// The facts of camera models that do not state them in the file. A row counts for every model whose name starts with it;
/// the longest such row wins. The rows are text in the assembly, read at each call: a decode asks once.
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
        byte[] name = Encoding.UTF8.GetBytes($"{make} {model}");
        ReadOnlySpan<byte> later = default;
        LaterRows(ref later);

        ReadOnlySpan<byte> found = Longest(Rows, name);
        ReadOnlySpan<byte> foundLater = Longest(later, name);
        if (NameLength(foundLater) >= NameLength(found))
            found = foundLater;

        entry = found.IsEmpty ? default : Parse(found);
        return !found.IsEmpty;
    }

    // The rows of LibRaw's table; without their file the call is not compiled.
    static partial void LaterRows(ref ReadOnlySpan<byte> rows);

    private static int NameLength(ReadOnlySpan<byte> row) => row.IsEmpty ? 0 : row.IndexOf((byte)'|');

    private static ReadOnlySpan<byte> Longest(ReadOnlySpan<byte> rows, ReadOnlySpan<byte> name)
    {
        ReadOnlySpan<byte> longest = default;
        int length = 0;
        foreach (Range range in rows.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> row = rows[range].TrimEnd((byte)'\r');
            int candidate = NameLength(row);
            if (candidate <= length || candidate > name.Length)
                continue;

            if (Ascii.EqualsIgnoreCase(row[..candidate], name[..candidate]))
            {
                longest = row;
                length = candidate;
            }
        }

        return longest;
    }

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
