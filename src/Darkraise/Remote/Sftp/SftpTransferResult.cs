using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp;

/// <summary>What the transfer of one file has done. The file is there under its name, complete.</summary>
[Experimental("DRREMOTE001")]
public sealed record SftpTransferResult
{
    /// <summary>The bytes of the whole file, those that a resumed transfer found included.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Length
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// Where the transfer went on in the file that an earlier call had left, or 0 when it started from the beginning. An upload
    /// goes on up to 4 MiB before the end of that file, because a server may not have written the last of it in order.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long ResumedFrom
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// Whether the length or the time of the source changed while it was read. A log that grew arrives up to the end it had. A
    /// file that was rewritten may be a mixture of the two contents. Windows may leave the time of a file that a program writes
    /// through a memory mapping, and then nothing shows here. Always false for the upload of a stream, which nobody can look at
    /// again.
    /// </summary>
    public bool SourceChanged { get; init; }

    /// <summary>
    /// Whether times or permissions that the target should have got were refused, or the source had none to give. The content is
    /// not affected.
    /// </summary>
    public bool AttributesRefused { get; init; }

    /// <summary>
    /// Whether the content was forced onto the disk before the file took its name. It is false when
    /// <see cref="SftpTransferOptions.FlushToDisk"/> was not asked for and when the server cannot do it.
    /// </summary>
    public bool FlushedToDisk { get; init; }

    // In an init accessor the caller's name is the property's, which is the name the exception has to carry.
    private static long Checked(long value, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, property);
        return value;
    }
}
