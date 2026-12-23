using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Sftp;

/// <summary>How files are downloaded and uploaded, one at a time or a whole tree.</summary>
/// <remarks>
/// A call copies the options and checks the copy before it does anything else. So one object serves any number of calls, also at
/// the same time, and changing it changes nothing about those that have begun. The properties themselves check nothing.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SftpTransferOptions
{
    private const int MostConcurrentFiles = 64;

    /// <summary>
    /// Whether a file that is there already is replaced. The default is true. With false it is left alone and reported: by an
    /// <see cref="SftpException"/> with <see cref="SftpError.FileAlreadyExists"/> for a single file, on either side, and as
    /// <see cref="SftpProblemKind.Exists"/> in a tree.
    /// </summary>
    public bool Overwrite { get; set; } = true;

    /// <summary>
    /// Whether a transfer that is cut off keeps what it has, and one that begins goes on from there. A tree also passes over the
    /// files that are complete, which it knows by their length and time, so it wants <see cref="PreserveTimes"/> as well. The
    /// default is false.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Until a file is complete it stands beside its target as <c>&lt;name&gt;.&lt;16 hex digits&gt;.part</c>. The digits belong
    /// to the two paths, the server, and the length and time of the source, so a later call finds what an earlier one of the same
    /// file left, and never what belongs to another file or to an earlier version of this one. A source without a time is always
    /// transferred as a whole. When the source changes after a transfer was cut off, no later call looks for what that one left,
    /// and it stays until somebody deletes it.
    /// </para>
    /// <para>
    /// A download goes on at the end of what is kept, and an upload 4 MiB before it, because a server may not have written the
    /// last of it in order. So an upload of which 4 MiB or less are kept starts from the beginning. The 256 KiB before the place
    /// where a transfer goes on are compared with the source first. What does not fit is deleted, and the transfer starts from
    /// the beginning.
    /// </para>
    /// <para>
    /// Let one call at a time transfer a file to the same place. A second download finds the unfinished file in use and fails, but
    /// a second upload cannot see that another one is writing it, and one of the two fails in the end.
    /// </para>
    /// <para>
    /// Four things it cannot see: a source that was rewritten within the same second, with the same length and the same bytes
    /// there; one that a program writes through a memory mapping, whose time Windows may leave as it was; a file of that name
    /// which somebody else put there who may write to the directory; and a crash or a power cut of the machine that keeps the
    /// unfinished file, which may then have its full length without all its bytes.
    /// </para>
    /// </remarks>
    public bool Resume { get; set; }

    /// <summary>
    /// For uploads: whether the target itself is written, instead of a new file that takes its place at the end. The default is
    /// false.
    /// </summary>
    /// <remarks>
    /// Written in place a file keeps its owner, its hard links, its access lists and its permissions, and it works in a directory
    /// that takes no new or no renamed files. The price is that the old content is gone from the first moment on, so an upload
    /// that fails leaves the file cut short, and whoever reads it meanwhile sees half of it. It does not go together with
    /// <see cref="Resume"/>.
    /// </remarks>
    public bool InPlace { get; set; }

    /// <summary>
    /// Whether the target gets the times of the source, the last access and the last write, in whole seconds. The default is
    /// false, with which it has the time of its transfer.
    /// </summary>
    public bool PreserveTimes { get; set; }

    /// <summary>
    /// Whether the target gets the permissions of the source, those that a file it replaces had notwithstanding. The default is
    /// false. The bits that change the user or group of a running program never travel. Windows has no such permissions, so
    /// this does nothing there.
    /// </summary>
    public bool PreservePermissions { get; set; }

    /// <summary>
    /// Whether the content is forced onto the disk before the file takes its name, so that not even a power cut leaves a name with
    /// half a file. The default is false, because it can take long. <see cref="SftpTransferResult.FlushedToDisk"/> says whether
    /// it was done: a server needs <see cref="SftpExtensions.FSync"/> for it.
    /// </summary>
    public bool FlushToDisk { get; set; }

    /// <summary>
    /// For trees: whether a symbolic link is transferred as the file or directory that it leads to. The default is false, with
    /// which links are passed over and reported. A single file is not affected: a link that is given as the source is followed.
    /// </summary>
    /// <remarks>
    /// A link that leads back to a directory it lies in is <see cref="SftpProblemKind.LinkLoop"/>. Which one that is a server has
    /// to say. One that does not say it has its links to directories reported as <see cref="SftpProblemKind.Failed"/>, and for
    /// one that says something wrong a directory behind a link is a loop too when it holds what one above it does. No more than
    /// eight links to directories are followed one inside the other, and the next is <see cref="SftpProblemKind.TooDeep"/>.
    /// </remarks>
    public bool FollowLinks { get; set; }

    /// <summary>
    /// For trees: how many files are transferred at the same time, from 1 to 64. The default is 8. It speeds up many small files
    /// and does nothing for large ones, which share one connection.
    /// </summary>
    public int MaxConcurrentFiles { get; set; } = 8;

    // The options that one call goes by: a copy, or the defaults, checked. The message starts with the property and its value.
    internal static SftpTransferOptions Checked(SftpTransferOptions? options, bool isUpload, bool isStream)
    {
        SftpTransferOptions copy = options is null ? new() : (SftpTransferOptions)options.MemberwiseClone();
        if (copy.InPlace)
        {
            Refuse(!isUpload, nameof(InPlace), "in a download, which never writes the target itself");
            Refuse(copy.Resume, nameof(InPlace), $"together with {nameof(Resume)}, which goes on with a file beside the target");
        }

        if (isStream)
        {
            const string Why = "for a stream, which has none of a file's properties";
            Refuse(copy.Resume, nameof(Resume), Why);
            Refuse(copy.PreserveTimes, nameof(PreserveTimes), Why);
            Refuse(copy.PreservePermissions, nameof(PreservePermissions), Why);
        }

        if (copy.MaxConcurrentFiles is < 1 or > MostConcurrentFiles)
        {
            throw Invalid(nameof(MaxConcurrentFiles), copy.MaxConcurrentFiles, $"from 1 to {MostConcurrentFiles}");
        }

        return copy;
    }

    private static void Refuse(bool isWrong, string property, string where)
    {
        if (isWrong)
        {
            throw Invalid(property, true, $"{false} {where}");
        }
    }

    private static ArgumentException Invalid(string property, object value, string rule) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{property} is {value}; it must be {rule}."));
}
