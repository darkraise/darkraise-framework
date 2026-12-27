using System.Text;

namespace Darkraise.Archives;

internal static class ArchivePath
{
    internal static string Clean(string path)
    {
        var parts = new List<string>();
        foreach (string part in path.Split('/', '\\'))
        {
            string name = part;
            if (parts.Count == 0 && name is [var drive, ':', ..] && char.IsAsciiLetter(drive))
                name = name[2..];
            // Windows leaves out dots and spaces at the end of a name, so that ".. " would lead upwards.
            if (name.AsSpan().TrimEnd(" .").IsEmpty)
                continue;
            parts.Add(CleanName(name));
        }

        return string.Join('/', parts);
    }

    private static string CleanName(string name)
    {
        if (!name.AsSpan().ContainsAny("\0:"))
            return name;
        var clean = new StringBuilder(name);
        return clean.Replace('\0', '_').Replace(':', '_').ToString();
    }
}
