using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// Puts together and takes apart paths on an SFTP server, which are separated by <c>/</c> on every system. It looks at the text
/// alone: it asks no server, and leaves <c>.</c> and <c>..</c> as they are.
/// </summary>
/// <remarks>
/// Use it in place of <see cref="Path"/>, which goes by the rules of the system the application runs on.
/// </remarks>
[Experimental("DRREMOTE001")]
public static class SftpPath
{
    /// <summary>Puts a name, or a path below it, behind a directory, with one <c>/</c> between the two.</summary>
    /// <param name="directory">The directory. An empty one is <c>.</c>, the directory the session started in.</param>
    /// <param name="name">
    /// The name or path in the directory. Unlike with <see cref="Path.Combine(string, string)"/> it never takes the place of
    /// the directory, even when it starts with <c>/</c>. An empty one gives the directory as it is.
    /// </param>
    /// <returns>The path.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static string Combine(string directory, string name)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(name);
        string start = directory.Length == 0 ? "." : directory;
        ReadOnlySpan<char> rest = name.AsSpan().TrimStart('/');
        return rest.IsEmpty ? start : string.Concat(start.AsSpan().TrimEnd('/'), "/", rest);
    }

    /// <summary>The last name of a path: <c>b</c> for <c>/a/b</c>, and for <c>/a/b/</c> as well.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The name, or an empty string for a path without one, such as <c>/</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static string GetFileName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ReadOnlySpan<char> names = path.AsSpan().TrimEnd('/');
        return names[(names.LastIndexOf('/') + 1)..].ToString();
    }

    /// <summary>
    /// A path without its last name: <c>/a</c> for <c>/a/b</c>, and for <c>/a/b/</c> as well; <c>/</c> for <c>/a</c>.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The directory, or null for a path that names none, such as <c>a</c> and <c>/</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static string? GetDirectoryName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ReadOnlySpan<char> names = path.AsSpan().TrimEnd('/');
        int separator = names.LastIndexOf('/');
        if (separator < 0)
        {
            return null;
        }

        ReadOnlySpan<char> directory = names[..separator].TrimEnd('/');
        return directory.IsEmpty ? "/" : directory.ToString();
    }
}
