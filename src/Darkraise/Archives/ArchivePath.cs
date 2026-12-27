using System.Text;

namespace Darkraise.Archives;

/// <summary>Makes a path of an archive one that cannot lead out of the folder it is put into.</summary>
internal static class ArchivePath
{
    private static readonly string[] s_devices = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"];

    internal static string Clean(string path)
    {
        var clean = new StringBuilder(Math.Min(path.Length, 1024));
        for (int start = 0; start <= path.Length; )
        {
            int length = path.AsSpan(start).IndexOfAny('/', '\\');
            if (length < 0)
                length = path.Length - start;
            ReadOnlySpan<char> name = path.AsSpan(start, length);
            start += length + 1;
            if (clean.Length == 0 && name is [var drive, ':', ..] && char.IsAsciiLetter(drive))
                name = name[2..];
            // Windows leaves out dots and spaces at the end of a name, so that ".. " would lead upwards.
            if (name.TrimEnd(" .").IsEmpty)
                continue;
            if (clean.Length > 0)
                clean.Append('/');
            AppendName(clean, name);
        }

        return clean.ToString();
    }

    private static void AppendName(StringBuilder clean, ReadOnlySpan<char> name)
    {
        int dot = name.IndexOf('.'),
            start = clean.Length;
        ReadOnlySpan<char> stem = dot < 0 ? name : name[..dot];
        clean.Append(stem);
        if (IsDevice(stem.TrimEnd(' ')))
            clean.Append('_');
        clean.Append(name[stem.Length..]).Replace('\0', '_', start, clean.Length - start);
        clean.Replace(':', '_', start, clean.Length - start);
    }

    // Windows opens a device for these names in every folder, whatever stands behind a dot.
    private static bool IsDevice(ReadOnlySpan<char> name)
    {
        if (name.Length == 4 && name[3] is (>= '1' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3')
        {
            return name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase);
        }

        foreach (string device in s_devices)
        {
            if (name.Equals(device, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
