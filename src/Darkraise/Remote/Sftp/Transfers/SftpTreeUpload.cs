using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Enumeration;
using Darkraise.Logging;
using Darkraise.Remote.Sftp.Protocol;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Remote.Sftp.Transfers;

// Uploads a tree. The names are this system's, so none of them has to be mistrusted, and one that a server cannot have is
// reported. What is held of a folder has no limit here, since nobody but its owner decides how much lies in it.
[Experimental("DRREMOTE001")]
internal sealed class SftpTreeUpload(SftpTransferContext context, CancellationToken cancellationToken)
    : SftpTreeWalk(context, cancellationToken)
{
    // Left to itself .NET passes over hidden and system files, and over what it may not look at.
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    protected override Task ListAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries)
    {
        // It opens the folder at once, so what is not there or closed to this user is reported as just that.
        var listing = new FileSystemEnumerable<SftpTreeEntry>(folder.Source, Read, Everything);

        // Before the listing, which is an access too. A link has permissions and times of its own, which say nothing about the
        // folder.
        bool mayBeLink = folder.Parent is null || folder.IsLink;
        folder.Attributes = Describe(mayBeLink ? SftpTreeRealPath.Of(folder.Source) : folder.Source);
        foreach (SftpTreeEntry entry in listing)
        {
            Stopping.ThrowIfCancellationRequested();
            entries.Add(entry);
        }

        return Task.CompletedTask;
    }

    protected override async Task<bool> MakeAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries)
    {
        // Null on Windows, and then the server gives a new directory what it gives everybody's.
        UnixFileMode? permissions = (folder.Attributes.Permissions & AccessBits) | OwnerBits;
        folder.IsNew = await Client.CreateDirectoryAsync(folder.Target, permissions, Stopping).ConfigureAwait(false);
        return true;
    }

    protected override async Task FinishAsync(SftpTreeFolder folder)
    {
        if (ChangesPermissions(folder))
        {
            SftpAttributes? present = await Client
                .TryGetAttributesAsync(folder.Target, followLinks: folder.Parent is null, Stopping)
                .ConfigureAwait(false);
            UnixFileMode wanted = FinalPermissions(folder, present?.Permissions);
            if (wanted != present?.Permissions)
            {
                await SetAsync(folder, follows => Client.SetPermissionsAsync(folder.Target, wanted, follows, Stopping))
                    .ConfigureAwait(false);
            }
        }

        if (Options.PreserveTimes && folder.Attributes is { LastAccessTime: { } read, LastWriteTime: { } written })
        {
            await SetAsync(folder, follows => Client.SetTimesAsync(folder.Target, read, written, follows, Stopping))
                .ConfigureAwait(false);
        }
    }

    // A reparse point of Windows is a link only when it names a target: a file that a cloud keeps is one too, and read like any
    // other.
    protected override Task<SftpTreeEntry> ResolveAsync(string source, SftpTreeEntry entry)
    {
        bool isLink = new FileInfo(source).LinkTarget is not null;
        if (isLink && !Options.FollowLinks)
        {
            return Task.FromResult(entry);
        }

        // It looks at what a link leads to. A link that leads nowhere counts as a file, which then cannot be opened.
        SftpFileType type = Directory.Exists(source) ? SftpFileType.Directory : SftpFileType.File;
        return Task.FromResult(new SftpTreeEntry(entry.Name, type, IsLink: isLink));
    }

    protected override async Task<bool> IsUnchangedAsync(SftpTreeEntry file, string source, string target)
    {
        SftpAttributes? present;
        try
        {
            present = await Client.TryGetAttributesAsync(target, followLinks: true, Stopping).ConfigureAwait(false);
        }
        catch (SftpException)
        {
            // Some directories take files and tell nothing about them.
            return false;
        }

        if (
            present is not { Length: { } length, LastWriteTime: { } written }
            || present.Type is not (SftpFileType.File or SftpFileType.Unknown)
        )
        {
            return false;
        }

        (long Length, DateTime LastWriteTimeUtc) here = Measure(source);
        long seconds = new DateTimeOffset(here.LastWriteTimeUtc).ToUnixTimeSeconds();
        return here.Length == length && seconds == written.ToUnixTimeSeconds() && seconds != 0;
    }

    protected override Task<SftpTransferResult?> TransferAsync(
        SftpTreeFolder folder,
        SftpTreeEntry file,
        string source,
        string target
    ) => SftpUpload.RunAsync(Context, source, target, folder.IsNew, Stopping);

    protected override string JoinSource(string directory, string name) => Path.Join(directory, name);

    protected override string JoinTarget(SftpTreeFolder folder, SftpTreeEntry entry) =>
        SftpPath.Combine(folder.Target, entry.Name);

    protected override Task<string> ResolvePathAsync(SftpTreeFolder folder) =>
        Task.FromResult(SftpTreeRealPath.Of(folder.Source));

    protected override bool IsSamePath(string path, string other) => SftpLocalNames.Comparer.Equals(path, other);

    // Here it is the server that cannot have them.
    protected override void LogRefusedNames(ISimpleLogger? logger, string source)
    {
        SftpRefusedNames names = Report.RefusedNames;
        if (names.First is not { } first || !RemoteDiagnostics.IsEnabled(logger, LogLevel.Warning))
        {
            return;
        }

        string message = string.Create(
            CultureInfo.InvariantCulture,
            $"Names in \"{RemoteText.EscapeShort(source)}\" cannot be sent to the SFTP server and were passed over:"
                + $" {names.Count}, the first of them \"{RemoteText.EscapeShort(first)}\"."
        );
        RemoteDiagnostics.Log(logger, LogLevel.Warning, message);
    }

    private static SftpTreeEntry Read(ref FileSystemEntry entry)
    {
        FileAttributes attributes = entry.Attributes;
        SftpFileType type =
            attributes.HasFlag(FileAttributes.ReparsePoint) ? SftpFileType.SymbolicLink
            : attributes.HasFlag(FileAttributes.Directory) ? SftpFileType.Directory
            : SftpFileType.File;
        return new SftpTreeEntry(entry.FileName.ToString(), type);
    }

    private static SftpAttributes Describe(string directory)
    {
        var info = new DirectoryInfo(directory);
        return new SftpAttributes
        {
            Type = SftpFileType.Directory,
            Permissions = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(directory),
            LastAccessTime = info.LastAccessTimeUtc,
            LastWriteTime = info.LastWriteTimeUtc,
        };
    }

    // Windows lists a file that is being written with the length it had when it was last closed, so there the open file is
    // asked. On Unix the name tells the truth, and to open a FIFO would wait for a writer for good.
    private static (long Length, DateTime LastWriteTimeUtc) Measure(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            const FileShare Everyone = FileShare.ReadWrite | FileShare.Delete;
            using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, Everyone);
            return (RandomAccess.GetLength(handle), File.GetLastWriteTimeUtc(handle));
        }

        var file = new FileInfo(path);
        if (file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target)
        {
            file = target;
        }

        return (file.Length, file.LastWriteTimeUtc);
    }

    // Somebody who may write to the directory above can have put a link in the place of this one, and a SETSTAT would follow it.
    // The root is the caller's own path, which may be a link.
    private async Task SetAsync(SftpTreeFolder folder, Func<bool, Task> set)
    {
        if (folder.Parent is not null && Client.Extensions.HasFlag(SftpExtensions.LSetStat))
        {
            try
            {
                await set(false).ConfigureAwait(false);
                return;
            }
            catch (SftpException e) when (e.Reason is SftpError.Failure or SftpError.OperationUnsupported)
            {
                // OpenSSH refuses permissions this way for every path where its C library can only set them following links:
                // glibc before 2.32, and a later one in a chroot, which has no /proc. So it is asked whether there is a link.
                SftpAttributes? there = await Client
                    .TryGetAttributesAsync(folder.Target, followLinks: false, Stopping)
                    .ConfigureAwait(false);
                if (there?.Type != SftpFileType.Directory)
                {
                    throw;
                }
            }
        }

        await set(true).ConfigureAwait(false);
    }
}
