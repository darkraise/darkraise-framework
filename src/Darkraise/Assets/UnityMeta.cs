using System.Text;
using Darkraise.IO;

namespace Darkraise.Assets;

// The parts of Unity's .meta files and project layout the catalogue reads.
internal static class UnityMeta
{
    public const string Extension = ".meta";

    // Unity writes the GUID on the second line, after "fileFormatVersion: 2".
    private const int HeaderLength = 256;
    private const int GuidLength = 32;

    public static bool IsMeta(ReadOnlySpan<char> path) =>
        Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder holding <c>Assets</c> and <c>ProjectSettings/ProjectVersion.txt</c>.</summary>
    public static bool IsProjectRoot(string folder) =>
        File.Exists(Path.Join(folder, "ProjectSettings", "ProjectVersion.txt")) && Directory.Exists(Path.Join(folder, "Assets"));

    /// <summary>The GUID a .meta file holds, in lowercase; null when it cannot be read or holds none.</summary>
    public static string? ReadGuid(Func<string, IByteSource> open, string path)
    {
        try
        {
            using IByteSource source = open(path);
            Span<byte> header = stackalloc byte[HeaderLength];
            int read = source.ReadAt(0, header);
            return ParseGuid(header[..read]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string? ParseGuid(ReadOnlySpan<byte> header)
    {
        foreach (Range line in header.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> text = header[line].TrimEnd((byte)'\r');
            if (!text.StartsWith("guid:"u8))
                continue;
            ReadOnlySpan<byte> value = text["guid:"u8.Length..].Trim((byte)' ');
            if (value.Length != GuidLength)
                return null;
            foreach (byte digit in value)
            {
                if (!char.IsAsciiHexDigit((char)digit))
                    return null;
            }

            return Encoding.ASCII.GetString(value).ToLowerInvariant();
        }

        return null;
    }

    public static bool IsGuid(string value) =>
        value.Length == GuidLength && value.All(c => char.IsAsciiHexDigit(c) && !char.IsAsciiLetterUpper(c));
}
