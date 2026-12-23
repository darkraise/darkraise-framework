using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Darkraise.Logging;

namespace Darkraise.Remote.Sftp.Transfers;

// Moves a tree, in either direction. One flow walks the directories, one at a time and each before those beside it, and up to
// MaxConcurrentFiles files move next to it. A directory is read whole before anything in it starts, so nothing stays open on the
// side that is read while files take their time, and its files go before the directories in it.
//
// What goes wrong with one entry is a problem in the report, and the walk goes on. Any other failure ends the tree: the first one
// stops the walk and the files under way, and is thrown when the last of them has ended, so that nothing moves or cleans up
// behind the caller's back.
[Experimental("DRREMOTE001")]
internal abstract class SftpTreeWalk : IDisposable
{
    // The bits that say who may read, write and enter. The others of a directory come from the one it lies in, and stay.
    protected const UnixFileMode AccessBits = (UnixFileMode)0x1FF;

    // Without these nobody could put a file into a directory that he has just made.
    protected const UnixFileMode OwnerBits = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // How many links to directories the walk follows one inside the other. IsLoopAsync goes by what the other side says of a path,
    // and what that does not tell ends here: two links back would double the work with each of them.
    private const int MostLinks = 8;

    private readonly CancellationToken _cancellationToken;
    private readonly CancellationTokenSource _stop;

    // One for each file that may move at the same time. The walk waits for one before it starts a file.
    private readonly SemaphoreSlim _slots;

    // The directories still to be walked, the next one on top. Each holds the one it lies in. The walk alone touches it.
    private readonly Stack<(SftpTreeFolder Parent, SftpTreeEntry Entry)> _waiting = new();

    // What ended the tree.
    private ExceptionDispatchInfo? _failure;

    protected SftpTreeWalk(SftpTransferContext context, CancellationToken cancellationToken)
    {
        Context = context;
        _cancellationToken = cancellationToken;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _slots = new SemaphoreSlim(context.Options.MaxConcurrentFiles);
        Stopping = _stop.Token;
    }

    protected SftpTransferContext Context { get; }

    protected SftpClient Client => Context.Client;

    protected SftpTransferOptions Options => Context.Options;

    protected RemoteLimits Limits => Client.Session.Settings.Limits;

    protected SftpTreeReport Report { get; } = new();

    // Cancelled when the caller cancels and when the tree has failed.
    protected CancellationToken Stopping { get; }

    // Once. `source` and `target` are the roots, each a path of its side.
    public async Task<SftpTreeResult> RunAsync(string source, string target)
    {
        try
        {
            var root = new SftpTreeFolder(parent: null, new SftpTreeEntry("", SftpFileType.Directory), source, target);
            await WalkAsync(root).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Stop(e);
        }

        // Who has every slot knows that no file is under way.
        for (int i = 0; i < Options.MaxConcurrentFiles; i++)
        {
            await _slots.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        LogRefusedNames(Client.Session.Settings.Logger, source);
        if (_failure is { } failure)
        {
            // The walk and the files see a token of their own, and the caller wants to see the one he knows.
            if (failure.SourceException is OperationCanceledException)
            {
                _cancellationToken.ThrowIfCancellationRequested();
            }

            failure.Throw();
        }

        return Report.ToResult();
    }

    public void Dispose()
    {
        _stop.Dispose();
        _slots.Dispose();
        GC.SuppressFinalize(this);
    }

    // Adds what lies in the source directory, and gives the folder its Attributes where it has none yet. What it has added when
    // it throws counts as held.
    protected abstract Task ListAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries);

    // Makes the target directory or goes into the one that is there. False: neither, and the report says why. `entries` are those
    // of ListAsync, for what has to be known of them there.
    protected abstract Task<bool> MakeAsync(SftpTreeFolder folder, List<SftpTreeEntry> entries);

    // Gives the target directory its own permissions and times. What it throws for one entry alone is AttributesRefused.
    protected abstract Task FinishAsync(SftpTreeFolder folder);

    // Finds out what an entry is that was listed as a link or without a type. A link that is not to be followed comes back as it
    // is.
    protected abstract Task<SftpTreeEntry> ResolveAsync(string source, SftpTreeEntry entry);

    // Whether the target of a file is there already, with the length and the time of its source.
    protected abstract Task<bool> IsUnchangedAsync(SftpTreeEntry file, string source, string target);

    // Null: the target is there and is to stay.
    protected abstract Task<SftpTransferResult?> TransferAsync(
        SftpTreeFolder folder,
        SftpTreeEntry file,
        string source,
        string target
    );

    // The path of a name in a directory of either side.
    protected abstract string JoinSource(string directory, string name);

    // It throws when the name cannot be used there.
    protected abstract string JoinTarget(SftpTreeFolder folder, SftpTreeEntry entry);

    // The path of a source directory with every link on the way resolved, and whether two such paths are one.
    protected abstract Task<string> ResolvePathAsync(SftpTreeFolder folder);

    protected abstract bool IsSamePath(string path, string other);

    // An entry that ListAsync gave is no longer held.
    protected virtual void Forget(SftpTreeEntry entry) { }

    // One line for all the names together, when the tree has ended.
    protected abstract void LogRefusedNames(ISimpleLogger? logger, string source);

    // Whether the target directory has to get permissions at the end: the source's when they are preserved, and else when this
    // call made it with more than the source has, so that its files could go in.
    protected bool ChangesPermissions(SftpTreeFolder folder) =>
        folder.Attributes.Permissions is { } source
        && (Options.PreservePermissions || (folder.IsNew && (source & OwnerBits) != OwnerBits));

    // Which ones. `present` is what it has, or null when nobody can say. Not preserved they are the source's as far as the umask
    // granted them, and that shows in what the directory has.
    protected UnixFileMode FinalPermissions(SftpTreeFolder folder, UnixFileMode? present)
    {
        UnixFileMode source = folder.Attributes.Permissions.GetValueOrDefault();
        UnixFileMode has = present ?? (source & AccessBits);
        return Options.PreservePermissions ? (source & AccessBits) | (has & ~AccessBits) : has & (source | ~AccessBits);
    }

    private async Task WalkAsync(SftpTreeFolder root)
    {
        // Without its root there is no tree, so what goes wrong here is the call's.
        await EnterAsync(root).ConfigureAwait(false);
        await LeaveAsync(root).ConfigureAwait(false);
        while (_waiting.TryPop(out (SftpTreeFolder Parent, SftpTreeEntry Entry) next))
        {
            Forget(next.Entry);
            string name = next.Entry.Name;
            string source = JoinSource(next.Parent.Source, name);

            // What has one thing less under way afterwards. The directory above, should this one get no path.
            SftpTreeFolder last = next.Parent;
            try
            {
                last = new SftpTreeFolder(next.Parent, next.Entry, source, JoinTarget(next.Parent, next.Entry));
                await EnterAsync(last).ConfigureAwait(false);
            }
            catch (Exception e) when (SftpTreeReport.IsOfOneEntry(e))
            {
                Report.AddFailure(source, name, e);
            }

            await LeaveAsync(last).ConfigureAwait(false);
        }
    }

    // Starts the files of a directory and lets the directories in it wait for their turn.
    private async Task EnterAsync(SftpTreeFolder folder)
    {
        Stopping.ThrowIfCancellationRequested();
        if (await IsLoopAsync(folder).ConfigureAwait(false))
        {
            Report.Add(folder.Source, SftpProblemKind.LinkLoop);
            return;
        }

        var entries = new List<SftpTreeEntry>();
        try
        {
            await ListAsync(folder, entries).ConfigureAwait(false);
            if (IsListedAbove(folder))
            {
                Report.Add(folder.Source, SftpProblemKind.LinkLoop);
            }
            else
            {
                folder.IsEntered = await MakeAsync(folder, entries).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!folder.IsEntered)
            {
                entries.ForEach(Forget);
            }
        }

        if (!folder.IsEntered)
        {
            return;
        }

        Report.AddDirectory();
        var folders = new List<SftpTreeEntry>();
        foreach (SftpTreeEntry entry in entries)
        {
            Stopping.ThrowIfCancellationRequested();
            if (await StartAsync(folder, entry).ConfigureAwait(false) is { } inner)
            {
                folders.Add(inner);
            }
            else
            {
                Forget(entry);
            }
        }

        // The last one first, so that they come off the stack in the order of the listing.
        for (int i = folders.Count - 1; i >= 0; i--)
        {
            folder.Hold();
            _waiting.Push((folder, folders[i]));
        }
    }

    // Starts a file, reports what is passed over, and returns a directory, which is walked when the files have started.
    private async ValueTask<SftpTreeEntry?> StartAsync(SftpTreeFolder folder, SftpTreeEntry entry)
    {
        string source = JoinSource(folder.Source, entry.Name);
        if (entry.Type is SftpFileType.SymbolicLink or SftpFileType.Unknown)
        {
            try
            {
                entry = await ResolveAsync(source, entry).ConfigureAwait(false);
            }
            catch (Exception e) when (SftpTreeReport.IsOfOneEntry(e))
            {
                Report.AddFailure(source, entry.Name, e);
                return null;
            }
        }

        switch (entry.Type)
        {
            case SftpFileType.File:
                await _slots.WaitAsync(Stopping).ConfigureAwait(false);
                folder.Hold();
                _ = Task.Run(() => RunFileAsync(folder, entry, source), CancellationToken.None);
                return null;
            case SftpFileType.Directory
                when folder.Depth < Limits.MaxDirectoryDepth && (!entry.IsLink || folder.Links < MostLinks):
                return entry;
            case SftpFileType.Directory:
                Report.Add(source, SftpProblemKind.TooDeep);
                return null;
            case SftpFileType.SymbolicLink:
                Report.Add(source, SftpProblemKind.LinkSkipped);
                return null;
            default:
                Report.Add(source, SftpProblemKind.NotRegular);
                return null;
        }
    }

    // One file, from its slot on. Nobody awaits it, so it keeps what it throws.
    private async Task RunFileAsync(SftpTreeFolder folder, SftpTreeEntry file, string source)
    {
        try
        {
            await MoveAsync(folder, file, source).ConfigureAwait(false);
            await LeaveAsync(folder).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Stop(e);
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task MoveAsync(SftpTreeFolder folder, SftpTreeEntry file, string source)
    {
        try
        {
            string target = JoinTarget(folder, file);

            // Without the times nothing tells a complete file from an old one of the same length.
            bool mayBeThere = Options.Resume && Options.PreserveTimes && !folder.IsNew;
            if (mayBeThere && await IsUnchangedAsync(file, source, target).ConfigureAwait(false))
            {
                Report.AddUnchanged();
                return;
            }

            SftpTransferResult? result = await TransferAsync(folder, file, source, target).ConfigureAwait(false);
            if (result is null)
            {
                Report.Add(source, SftpProblemKind.Exists);
            }
            else
            {
                Report.AddFile(source, result);
            }
        }
        catch (Exception e) when (SftpTreeReport.IsOfOneEntry(e))
        {
            Report.AddFailure(source, file.Name, e);
        }
    }

    // One thing less is under way in the directory. The last one finishes it, and with it perhaps those above.
    private async ValueTask LeaveAsync(SftpTreeFolder last)
    {
        SftpTreeFolder? folder = last;
        while (folder is not null && folder.Release())
        {
            if (folder.IsEntered)
            {
                try
                {
                    await FinishAsync(folder).ConfigureAwait(false);
                }
                catch (Exception e) when (SftpTreeReport.IsOfOneEntry(e))
                {
                    Report.Add(folder.Source, SftpProblemKind.AttributesRefused, e);
                }
            }

            folder = folder.Parent;
        }
    }

    // A link can lead back to a directory that it lies in, and then the walk would have no end. Such a directory is known by its
    // path without links. Any directory below a link can be one, so when links are followed, or may have been, each is looked at.
    private async ValueTask<bool> IsLoopAsync(SftpTreeFolder folder)
    {
        if (folder.Parent is null || (!folder.IsBehindLink && !Options.FollowLinks))
        {
            return false;
        }

        string path = await RealPathOfAsync(folder).ConfigureAwait(false);
        for (SftpTreeFolder? above = folder.Parent; above is not null; above = above.Parent)
        {
            if (IsSamePath(path, await RealPathOfAsync(above).ConfigureAwait(false)))
            {
                return true;
            }
        }

        return false;
    }

    // The same by what this side has seen itself, for a server can be wrong about a path: behind a link stands a directory that
    // holds what one above it does, with the same lengths and times. None of its files has started by then.
    private static bool IsListedAbove(SftpTreeFolder folder)
    {
        bool isBehindLink = false;
        for (SftpTreeFolder below = folder; below.Parent is { } above; below = above)
        {
            isBehindLink |= below.MayBeLink;
            if (isBehindLink && folder.Listing is { } listing && listing == above.Listing)
            {
                return true;
            }
        }

        return false;
    }

    // Asked for once where a link can be on the way, and put together for the directories below.
    protected async ValueTask<string> RealPathOfAsync(SftpTreeFolder folder)
    {
        if (folder.RealPath is not { } path)
        {
            path =
                folder.Parent is null || folder.MayBeLink
                    ? await ResolvePathAsync(folder).ConfigureAwait(false)
                    : JoinSource(await RealPathOfAsync(folder.Parent).ConfigureAwait(false), folder.Name);
            folder.RealPath = path;
        }

        return path;
    }

    // One failure can be thrown, and those behind it are mostly what it has led to. But a replacement in several steps that was
    // cut off, which alone throws a RemoteException of no other type, names the files that it has left, and the caller has to
    // hear of each.
    private void Stop(Exception failure)
    {
        if (Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(failure), null) is null)
        {
            _stop.Cancel();
        }
        else if (failure.GetType() == typeof(RemoteException))
        {
            RemoteDiagnostics.Log(Client.Session.Settings.Logger, LogLevel.Warning, $"SFTP: {failure.Message}");
        }
    }
}
