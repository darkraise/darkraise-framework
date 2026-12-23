using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Logging;

namespace Darkraise.Remote.Sftp.Transfers;

// Downloads a tree. Every name in it is the server's word: SftpLocalNames decides which of them become a local path, no local
// link below the root is gone through, and all that is held of the listings, on every level together, stays under two limits.
[Experimental("DRREMOTE001")]
internal sealed class SftpTreeDownload(SftpTransferContext context, CancellationToken cancellationToken)
    : SftpTreeWalk(context, cancellationToken)
{
    // What an entry counts for beside the characters of its name.
    private const int EntrySize = 64;

    // Left to itself .NET passes over hidden and system files, and over what it may not look at.
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    // The walk alone touches them.
    private int _heldEntries;
    private long _heldBytes;

    protected override async Task ListAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries)
    {
        if (folder.Parent is null)
        {
            folder.Attributes = await ReadRootAsync(folder.Source).ConfigureAwait(false);
        }

        using var content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        bool hasTimes = false;
        var names = new HashSet<string>(SftpLocalNames.Comparer);
        await foreach (SftpEntry listed in Client.EnumerateAsync(folder.Source, Stopping).ConfigureAwait(false))
        {
            Append(content, listed);
            hasTimes |= listed.Attributes.LastWriteTime is not null;
            bool isUsable = SftpLocalNames.TryResolve(folder.Target, listed.Name, out _);
            if (!isUsable && SftpLocalNames.Refusal(listed.Name, OperatingSystem.IsWindows()) is not null)
            {
                Report.AddRefusedName(listed.Path, listed.Name);
            }
            else if (!isUsable || !names.Add(listed.Name))
            {
                // Nothing is wrong with a name that is not usable here: the disk has it as the short one of a file that is there.
                Report.Add(listed.Path, SftpProblemKind.NameCollision);
            }
            else
            {
                var entry = new SftpTreeEntry(listed.Name, listed.Attributes.Type, listed.Attributes);
                Hold(entry, folder.Source);
                entries.Add(entry);
            }
        }

        // Without a time a directory "a" that holds nothing but another "a" would look like that one.
        folder.Listing = hasTimes ? Convert.ToHexString(content.GetHashAndReset()) : null;
    }

    protected override Task<bool> MakeAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries) =>
        Task.FromResult(TryMake(folder, entries));

    protected override Task FinishAsync(SftpTreeFolder folder)
    {
        // A link has permissions and times of its own. Of all the folders only the caller's own path can be one.
        string target = folder.Parent is null ? SftpTreeRealPath.Of(folder.Target) : folder.Target;
        if (!OperatingSystem.IsWindows() && ChangesPermissions(folder))
        {
            UnixFileMode present = File.GetUnixFileMode(target);
            UnixFileMode wanted = FinalPermissions(folder, present);
            if (wanted != present)
            {
                File.SetUnixFileMode(target, wanted);
            }
        }

        if (Options.PreserveTimes && folder.Attributes is { LastAccessTime: { } read, LastWriteTime: { } written })
        {
            Directory.SetLastAccessTimeUtc(target, read.UtcDateTime);
            Directory.SetLastWriteTimeUtc(target, written.UtcDateTime);
        }

        return Task.CompletedTask;
    }

    protected override async Task<SftpTreeEntry> ResolveAsync(string source, SftpTreeEntry entry)
    {
        bool isLink = false;
        bool mayBeLink = false;
        SftpAttributes attributes = entry.Attributes!;
        if (attributes.Type == SftpFileType.Unknown)
        {
            attributes = await Client.GetAttributesAsync(source, followLinks: false, Stopping).ConfigureAwait(false);
        }

        if (attributes.Type == SftpFileType.SymbolicLink && Options.FollowLinks)
        {
            attributes = await Client.GetAttributesAsync(source, followLinks: true, Stopping).ConfigureAwait(false);
            isLink = true;
        }

        SftpFileType type = attributes.Type;
        if (type == SftpFileType.Unknown)
        {
            // A server that sends no permissions says of nothing what it is. Only a directory can be listed, and only a link can be
            // read.
            type = await IsListedAsync(source).ConfigureAwait(false) ? SftpFileType.Directory : SftpFileType.File;
            if (type == SftpFileType.Directory && !isLink)
            {
                bool? answer = await IsLinkAsync(source).ConfigureAwait(false);
                isLink = answer ?? false;
                mayBeLink = answer is null;
            }
        }

        return entry with
        {
            Type = type,
            Attributes = attributes,
            IsLink = isLink,
            MayBeLink = mayBeLink,
        };
    }

    protected override Task<bool> IsUnchangedAsync(SftpTreeEntry file, string source, string target)
    {
        if (file.Attributes is not { Length: { } length, LastWriteTime: { } written } || written.ToUnixTimeSeconds() == 0)
        {
            return Task.FromResult(false);
        }

        // A link at the target is replaced by the file, so it is none that is there already.
        var present = new FileInfo(target);
        return Task.FromResult(
            present.Exists
                && present.LinkTarget is null
                && present.Length == length
                && new DateTimeOffset(present.LastWriteTimeUtc).ToUnixTimeSeconds() == written.ToUnixTimeSeconds()
        );
    }

    protected override Task<SftpTransferResult?> TransferAsync(
        SftpTreeFolder folder,
        SftpTreeEntry file,
        string source,
        string target
    ) => SftpDownload.RunAsync(Context, source, file.Attributes, target, isFree: !file.IsPresent, Stopping);

    protected override string JoinSource(string directory, string name) => SftpPath.Combine(directory, name);

    // No disk has to be known for this: what the local folder did not have under this very name when the walk came to it, and what is
    // there under it now, is another file, mostly one of this tree. It has the name as its short one on Windows, or in other
    // letters on a disk that Linux has from there. It must not be written over, nor taken for the file itself. TryResolve knows
    // the short names too.
    protected override string JoinTarget(SftpTreeFolder folder, SftpTreeEntry entry) =>
        SftpLocalNames.TryResolve(folder.Target, entry.Name, out string? path)
        && (entry.IsPresent || !SftpDownloadTarget.IsTaken(path))
            ? path
            : throw SftpDownloadTarget.Taken(path ?? Path.Join(folder.Target, entry.Name));

    protected override async Task<string> ResolvePathAsync(SftpTreeFolder folder)
    {
        // To GetRealPathAsync, and to it alone, "~" is a home directory.
        string source = folder.Source;
        string path = await Client
            .GetRealPathAsync(source.StartsWith('~') ? "./" + source : source, Stopping)
            .ConfigureAwait(false);
        if (folder is { IsLink: true, Parent: { } parent })
        {
            // Some servers clean a path and do not resolve it. A link that leads back would then look like a directory of its own.
            string own = JoinSource(await RealPathOfAsync(parent).ConfigureAwait(false), folder.Name);
            if (IsSamePath(path, own))
            {
                throw Context.Refusal(source, "is a link, and the server does not say what it leads to");
            }
        }

        return path;
    }

    protected override bool IsSamePath(string path, string other) => string.Equals(path, other, StringComparison.Ordinal);

    protected override void Forget(SftpTreeEntry entry)
    {
        _heldEntries--;
        _heldBytes -= SizeOf(entry);
    }

    protected override void LogRefusedNames(ISimpleLogger? logger, string source) => Report.RefusedNames.Log(logger, source);

    // What a listing says of an entry, but for the time of the last access, which the listing itself changes.
    private static void Append(IncrementalHash content, SftpEntry listed)
    {
        SftpAttributes attributes = listed.Attributes;
        ReadOnlySpan<long> numbers =
        [
            listed.Name.Length,
            (long)attributes.Type,
            attributes.Length ?? -1,
            attributes.LastWriteTime?.UtcTicks ?? -1,
        ];
        content.AppendData(MemoryMarshal.AsBytes(numbers));
        content.AppendData(MemoryMarshal.AsBytes(listed.Name.AsSpan()));
    }

    private static long SizeOf(SftpTreeEntry entry) => EntrySize + sizeof(char) * (long)entry.Name.Length;

    private void Hold(SftpTreeEntry entry, string directory)
    {
        _heldEntries++;
        _heldBytes += SizeOf(entry);
        if (_heldEntries > Limits.MaxDirectoryEntries)
        {
            throw Exceeded(nameof(RemoteLimits.MaxDirectoryEntries), Limits.MaxDirectoryEntries, directory);
        }

        if (_heldBytes > Limits.MaxDirectoryBytes)
        {
            throw Exceeded(nameof(RemoteLimits.MaxDirectoryBytes), Limits.MaxDirectoryBytes, directory);
        }
    }

    private async Task<SftpAttributes> ReadRootAsync(string path)
    {
        SftpAttributes attributes = await Client.GetAttributesAsync(path, followLinks: true, Stopping).ConfigureAwait(false);
        return attributes.Type is SftpFileType.Directory or SftpFileType.Unknown
            ? attributes
            : throw Context.Refusal(path, "is no directory");
    }

    private async Task<bool> IsListedAsync(string path)
    {
        try
        {
            await foreach (SftpEntry _ in Client.EnumerateAsync(path, Stopping).ConfigureAwait(false))
            {
                break;
            }

            return true;
        }
        catch (SftpException)
        {
            return false;
        }
    }

    // Null: nobody can say. A server refuses to read what is no link with BadMessage, as OpenSSH does, or with Failure, which
    // stands for whatever has no code of its own. Any other code says that it reads no links, or not for this user.
    private async Task<bool?> IsLinkAsync(string path)
    {
        try
        {
            _ = await Client.ReadSymbolicLinkAsync(path, Stopping).ConfigureAwait(false);
            return true;
        }
        catch (SftpException e)
        {
            return e.Reason is SftpError.BadMessage or SftpError.Failure ? false : null;
        }
    }

    private bool TryMake(SftpTreeFolder folder, List<SftpTreeEntry> entries)
    {
        var directory = new DirectoryInfo(folder.Target);

        // The caller's own path may lead through links. One that stands in the tree leads out of it, and who put it there is
        // unknown.
        if (folder.Parent is not null && directory.LinkTarget is not null)
        {
            Report.Add(folder.Source, SftpProblemKind.LocalLink);
            return false;
        }

        if (directory.Exists)
        {
            MarkPresent(directory, entries);
            return true;
        }

        if (OperatingSystem.IsWindows() || folder.Attributes.Permissions is not { } source)
        {
            directory.Create();
        }
        else
        {
            Directory.CreateDirectory(folder.Target, (source & AccessBits) | OwnerBits);
        }

        folder.IsNew = true;
        return true;
    }

    // A folder that takes files and does not let itself be listed leaves every name free. What has one of them all the same is
    // found when the turn of the name comes, and stays.
    private static void MarkPresent(DirectoryInfo directory, List<SftpTreeEntry> entries)
    {
        var present = new HashSet<string>(entries.Select(static entry => entry.Name), SftpLocalNames.Comparer);
        try
        {
            present.IntersectWith(directory.EnumerateFileSystemInfos("*", Everything).Select(static there => there.Name));
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            entries[i] = entries[i] with { IsPresent = present.Contains(entries[i].Name) };
        }
    }

    private RemoteProtocolException Exceeded(string limit, long value, string directory)
    {
        RemoteDiagnostics.Log(
            Client.Session.Settings.Logger,
            LogLevel.Warning,
            $"SFTP: the download of a tree ended in {SftpTransferContext.Quote(directory)} because {limit} was passed."
        );
        return RemoteProtocolException.Exceeds(limit, value, Client.Session.Settings.Endpoint);
    }
}
