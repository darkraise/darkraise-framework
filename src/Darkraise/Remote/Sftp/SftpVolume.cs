using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp;

/// <summary>The file system on the server that holds a path, and the room in it, as the server says.</summary>
/// <remarks>A number that is too large for a member is the largest one the member can hold.</remarks>
[Experimental("DRREMOTE001")]
public sealed record SftpVolume
{
    /// <summary>Its size in bytes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long TotalBytes
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>The bytes that are free, those included that are kept for the administrator.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long FreeBytes
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>The bytes that are free for the user who is logged in.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long AvailableBytes
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// The most files and directories it can hold, or null for a file system that does not limit or does not count them.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long? TotalFiles
    {
        get;
        init => field = value is { } files ? Checked(files) : null;
    }

    /// <summary>
    /// How many more files and directories the user who is logged in can make, or null for a file system that does not limit
    /// or does not count them.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long? AvailableFiles
    {
        get;
        init => field = value is { } files ? Checked(files) : null;
    }

    /// <summary>The longest name that a file in it can have. Most systems count bytes, not characters.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long MaxNameLength
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>Whether nothing in it can be changed.</summary>
    public bool IsReadOnly { get; init; }

    // In an init accessor the caller's name is the property's, which is the name the exception has to carry.
    private static long Checked(long value, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, property);
        return value;
    }
}
