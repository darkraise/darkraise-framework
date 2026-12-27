using System.Globalization;
using Darkraise.IO;

namespace Darkraise.Archives.Reading;

/// <summary>Finds the other files of an archive that was split.</summary>
internal static class ArchiveVolumes
{
    private const int MaxVolumes = 10_000;

    private static readonly string[] s_firstExtensions = [".rar", ".cbr"];

    /// <summary>All files of the archive that a file belongs to, the first one first; the file itself when it is alone.</summary>
    internal static List<string> Find(string path)
    {
        string name = Path.GetFileName(path),
            folder = path[..^name.Length],
            extension = Path.GetExtension(name),
            stem = name[..^extension.Length];
        if (
            extension.Length == 4
            && int.TryParse(extension.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int _)
        )
            return Collect(path, index => $"{folder}{stem}.{Number(index + 1, 3)}");

        int digits = stem.Length - stem.AsSpan().TrimEnd("0123456789").Length,
            mark = stem.Length - digits;
        if (digits > 0 && stem.AsSpan(0, mark).EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            return Collect(path, index => $"{folder}{stem[..mark]}{Number(index + 1, digits)}{extension}");

        // RAR once called them .rar, .r00 to .r99, .s00 and so on.
        bool isUpper = extension.Length == 4 && char.IsUpper(extension[1]);
        char letter = isUpper ? 'R' : 'r';
        string first = path;
        if (
            extension.Length == 4
            && char.ToLowerInvariant(extension[1]) is >= 'r' and <= 'z'
            && char.IsAsciiDigit(extension[2])
            && char.IsAsciiDigit(extension[3])
        )
            first =
                s_firstExtensions
                    .Select(end => $"{folder}{stem}{(isUpper ? end.ToUpperInvariant() : end)}")
                    .FirstOrDefault(File.Exists)
                ?? path;
        else if (extension.ToLowerInvariant() is not (".rar" or ".cbr"))
            return [path];
        return Collect(
            path,
            index => index == 0 ? first : $"{folder}{stem}.{(char)(letter + ((index - 1) / 100))}{Number((index - 1) % 100, 2)}"
        );
    }

    private static string Number(int value, int digits) => value.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');

    private static List<string> Collect(string path, Func<int, string> name)
    {
        var paths = new List<string>();
        while (paths.Count < MaxVolumes && File.Exists(name(paths.Count)))
            paths.Add(name(paths.Count));
        return paths.Contains(path) ? paths : [path];
    }
}

/// <summary>Sources behind each other as one.</summary>
internal sealed class JoinedSource : IByteSource
{
    private readonly IReadOnlyList<IByteSource> _parts;
    private readonly long[] _starts;

    internal JoinedSource(IReadOnlyList<IByteSource> parts)
    {
        _parts = parts;
        _starts = new long[parts.Count];
        foreach ((int index, IByteSource part) in parts.Index())
        {
            _starts[index] = Length;
            Length += part.Length;
        }
    }

    public long Length { get; }

    public int ReadAt(long offset, Span<byte> destination)
    {
        int read = 0;
        while (read < destination.Length && offset + read < Length)
        {
            long at = offset + read;
            int index = Array.BinarySearch(_starts, at);
            if (index < 0)
                index = ~index - 1;
            while (index + 1 < _starts.Length && _starts[index + 1] == at)
                index++;
            int count = _parts[index].ReadAt(at - _starts[index], destination[read..]);
            if (count == 0)
                break;
            read += count;
        }

        return read;
    }

    public void Dispose()
    {
        foreach (IByteSource part in _parts)
            part.Dispose();
    }
}

/// <summary>A source without its first bytes.</summary>
internal sealed class TailSource(IByteSource source, long start) : IByteSource
{
    public long Length => source.Length - start;

    public int ReadAt(long offset, Span<byte> destination) => source.ReadAt(start + offset, destination);

    public void Dispose() => source.Dispose();
}
