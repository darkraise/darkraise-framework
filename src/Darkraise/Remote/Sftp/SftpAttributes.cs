using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>What an SFTP server says about a file, a directory or a link.</summary>
/// <remarks>
/// A server leaves out what it does not know or does not want to tell, and the member is null then. Nothing here is more than
/// the server's word: the file can change at any time, and a length is no reason to make room for it beforehand.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SftpAttributes
{
    // The read, write and execute bits of the three classes, the two set-id bits and the sticky bit.
    private const UnixFileMode EveryPermission = (UnixFileMode)0x0FFF;

    /// <summary>
    /// What it is. <see cref="SftpFileType.Unknown"/> when <see cref="Permissions"/> is null, since the server sends both as
    /// one number.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of the types.</exception>
    public SftpFileType Type
    {
        get;
        init =>
            field = value is >= SftpFileType.Unknown and <= SftpFileType.Other
                ? value
                : throw new ArgumentOutOfRangeException(nameof(Type), value, "There is no such type of file.");
    }

    /// <summary>The length in bytes, or null when the server did not send one that a file can have.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long? Length
    {
        get;
        init
        {
            if (value is { } length)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(length, nameof(Length));
            }

            field = value;
        }
    }

    /// <summary>
    /// The number of the user who owns it, or null. The server sends it together with <see cref="GroupId"/>.
    /// </summary>
    public uint? UserId { get; init; }

    /// <summary>The number of the group that owns it, or null.</summary>
    public uint? GroupId { get; init; }

    /// <summary>Who may do what with it, or null.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value has bits that are no permission.</exception>
    public UnixFileMode? Permissions
    {
        get;
        init =>
            field =
                value is { } permissions && (permissions & ~EveryPermission) != 0
                    ? throw new ArgumentOutOfRangeException(nameof(Permissions), value, "There are no such permissions.")
                    : value;
    }

    /// <summary>
    /// The time of the last access, to the second and from 1970 to 2106, or null. The server sends it together with
    /// <see cref="LastWriteTime"/>.
    /// </summary>
    public DateTimeOffset? LastAccessTime { get; init; }

    /// <summary>The time of the last write, to the second and from 1970 to 2106, or null.</summary>
    public DateTimeOffset? LastWriteTime { get; init; }
}
