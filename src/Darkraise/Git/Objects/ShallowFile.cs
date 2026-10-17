using System.Text;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Objects;

internal static class ShallowFile
{
    // git reads the file with fgets into a 1024-byte buffer, so a longer line splits into several lines.
    private const int MaxLineLength = 1022;

    // The commits whose parents a shallow clone cut, from <common dir>/shallow; null when the repository is
    // not shallow. Like git, only the first 40 bytes of a line are read. InvalidDataException for anything git
    // would reject (including a byte-order mark) or read differently (a line longer than git's buffer).
    public static HashSet<string>? Read(RepositoryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var path = Path.Combine(layout.CommonDir, "shallow");
        var bytes = SharedFile.ReadAll(path);
        if (bytes is null)
            return null;

        var commits = new HashSet<string>(StringComparer.Ordinal);
        var position = 0;
        while (position < bytes.Length)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', position);
            var end = newline < 0 ? bytes.Length : newline;
            var line = bytes.AsSpan(position, end - position);
            if (line.Length > MaxLineLength || line.Length < ObjectId.HexLength || !IsHex(line[..ObjectId.HexLength]))
                throw new InvalidDataException($"Bad shallow line in '{path}': '{Encoding.Latin1.GetString(line)}'.");
            commits.Add(Encoding.ASCII.GetString(line[..ObjectId.HexLength]).ToLowerInvariant());
            position = end + 1;
        }
        return commits;
    }

    private static bool IsHex(ReadOnlySpan<byte> digits)
    {
        foreach (var digit in digits)
        {
            if (!char.IsAsciiHexDigit((char)digit))
                return false;
        }
        return true;
    }
}
