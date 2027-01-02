namespace Darkraise.IO;

/// <summary>
/// Tells from a path's text alone whether Windows may contact another computer for it. Nothing is asked of the file
/// system, because asking is what makes the contact, and the answer is the same on every system, because a path in a file
/// may come from any of them.
/// </summary>
internal static class NetworkPath
{
    /// <summary>
    /// Whether the path is a UNC path with either slash (also <c>\\host@SSL\…</c>, which is WebDAV), a <c>file:</c> address,
    /// or a device path (<c>\\?\</c>, <c>\\.\</c>, <c>\??\</c>) of anything but a file on a drive letter. A drive letter is
    /// local, also one that is mapped to a share. A path that is not fully qualified is local.
    /// </summary>
    public static bool IsNetwork(string path)
    {
        string normalized = path.TrimStart().Replace('\\', '/');
        if (normalized.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return true;
        if (
            normalized.StartsWith("//?/", StringComparison.Ordinal)
            || normalized.StartsWith("//./", StringComparison.Ordinal)
            || normalized.StartsWith("/??/", StringComparison.Ordinal)
        )
            return !IsOnDriveLetter(normalized.AsSpan(4));
        return normalized.StartsWith("//", StringComparison.Ordinal);
    }

    // The drive letter is not the root of a device path, so \\.\C:\..\UNC\server\share is a share. Windows also drops the
    // spaces and dots a name ends with, hence every component of nothing else.
    private static bool IsOnDriveLetter(ReadOnlySpan<char> path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '/')
            return false;
        foreach (Range part in path.Split('/'))
        {
            ReadOnlySpan<char> component = path[part];
            if (component.Length > 0 && component.Trim(" .").IsEmpty)
                return false;
        }
        return true;
    }
}
