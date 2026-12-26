using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp;

/// <summary>
/// What the transfer of a tree has done. What it left out is in <see cref="Problems"/>, but for a name that no file can have
/// (empty, longer than 1,024 bytes, with <c>/</c> or U+0000), which every listing leaves out and the log counts.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed record SftpTreeResult
{
    /// <summary>
    /// The files that were transferred, those included that have a problem of the kind <see cref="SftpProblemKind.SourceChanged"/>
    /// or <see cref="SftpProblemKind.AttributesRefused"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int FileCount
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// The files that <see cref="SftpTransferOptions.Resume"/> passed over, because the target has the same length and time.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int UnchangedFileCount
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>The directories that were walked, the root included.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int DirectoryCount
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// The bytes that this call has moved, of the files counted in <see cref="FileCount"/>. What a resumed transfer found is not among
    /// them, and neither are those of files that failed, which <see cref="SftpProgress.BytesTransferred"/> does count.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long BytesTransferred
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(BytesTransferred));
            field = value;
        }
    }

    /// <summary>How many problems there were. <see cref="Problems"/> holds the first 1,000 of them.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int ProblemCount
    {
        get;
        init => field = Checked(value);
    }

    /// <summary>
    /// The entries that were left out, and those that were transferred with a flaw: the first 1,000 in the order they were met.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<SftpTransferProblem> Problems
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Problems));
            field = [.. value];
        }
    } = [];

    // In an init accessor the caller's name is the property's, which is the name the exception has to carry.
    private static int Checked(int value, [CallerMemberName] string property = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, property);
        return value;
    }
}
