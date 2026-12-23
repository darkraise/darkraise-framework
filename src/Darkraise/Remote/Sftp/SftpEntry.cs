using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>A file, directory or link in a directory of an SFTP server, as the server listed it.</summary>
/// <remarks>
/// The name, the path and the long name are untrusted text. They can hold control characters that drive a terminal, and
/// characters that turn round or hide what stands beside them: escape them with <see cref="RemoteText"/> before they are shown
/// or logged. A name can also be one that the local system reads in another way, such as <c>..\x</c>, <c>C:x</c> or <c>NUL</c>
/// on Windows: never make a local path of it unchecked. The download of a tree checks each one.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SftpEntry
{
    private readonly string _directory;

    /// <summary>Creates an entry, for an application that tests its own code without a server.</summary>
    /// <param name="directory">The directory that was listed.</param>
    /// <param name="name">The name in it.</param>
    /// <param name="attributes">What the server says about it.</param>
    /// <param name="longName">The line that the server wrote for it, or an empty string.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty or holds <c>/</c> or U+0000, which no name does.
    /// </exception>
    public SftpEntry(string directory, string name, SftpAttributes attributes, string longName = "")
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(longName);
        if (name.AsSpan().ContainsAny('/', '\0'))
        {
            throw new ArgumentException("The name holds '/' or U+0000.", nameof(name));
        }

        _directory = directory;
        Name = name;
        Attributes = attributes;
        LongName = longName;
    }

    /// <summary>
    /// Its name in the directory. A byte that is not valid UTF-8 stands in it as one unpaired surrogate from U+DC80 to U+DCFF.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The path that the server knows it by: the directory as it was given to the listing, <c>/</c> and the name.
    /// </summary>
    public string Path => SftpPath.Combine(_directory, Name);

    /// <summary>
    /// What the server says about it. Those of a link are its own and not those of what it leads to.
    /// </summary>
    public SftpAttributes Attributes { get; }

    /// <summary>
    /// The line that <c>ls -l</c> would show for it, in a form of the server's own and cut behind 1,024 bytes, or an empty
    /// string. From some servers this is the only place where the owners have names.
    /// </summary>
    public string LongName { get; }
}
