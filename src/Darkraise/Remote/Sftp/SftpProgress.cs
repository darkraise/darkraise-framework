using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp;

/// <summary>How far a transfer is.</summary>
/// <remarks>
/// It is reported at most ten times a second and at the end of each file, by one call at a time. The calls come from the threads
/// that move the bytes, so an <see cref="IProgress{T}"/> that takes it must not block. What it throws is caught and ends nothing.
/// </remarks>
/// <param name="Path">
/// The file, on the side that is read. For a <see cref="Stream"/> it is the remote one. In a download of a tree a server chose
/// the names in it, so it is untrusted text.
/// </param>
/// <exception cref="ArgumentNullException"><paramref name="Path"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record SftpProgress(string Path)
{
    /// <summary>
    /// The file, on the side that is read. For a <see cref="Stream"/> it is the remote one. A remote path is untrusted text when a
    /// server chose the names in it.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string Path
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Path));
            field = value;
        }
    } = Path ?? throw new ArgumentNullException(nameof(Path));

    /// <summary>
    /// How many bytes of the file are there, those that a resumed transfer found included. An upload counts what the server has
    /// acknowledged.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long FileBytes
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// How long the file is, or null when nobody can say. A file that grows meanwhile can pass this length.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long? FileLength
    {
        get;
        init => field = value is { } length ? Checked(length) : null;
    }

    /// <summary>
    /// How many files the call has transferred whole. Those that failed, that were passed over or that were there already are not
    /// counted. For a single file that succeeds it is 1 in the last report.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int FilesCompleted
    {
        get;
        init => field = (int)Checked(value);
    }

    /// <summary>
    /// The bytes that this call has moved so far, over all its files. It is no size of the whole: a tree is not measured
    /// beforehand. What a resumed transfer found is not among them.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long BytesTransferred
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>The path and how much of the file is there, for a log.</summary>
    /// <returns>One line of text. The path in it is escaped.</returns>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{RemoteText.Escape(Path)}: {FileBytes} bytes");

    // In an init accessor the caller's name is the property's, which is the name the exception has to carry.
    private static long Checked(long value, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, property);
        return value;
    }
}
