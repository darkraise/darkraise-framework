using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Sftp.Transfers;

// The file on the server that an upload or a copy makes. It stands beside its target, which stays as it is, and takes the
// target's name once it is whole; with InPlace it is the target itself. Disposing one that is not whole deletes it, or leaves it
// for a later call that goes on with it, and waits for neither.
//
// Nothing may send a request for the handle once this is disposed: a server gives the number of a closed handle to the next file
// that it opens.
[Experimental("DRREMOTE001")]
internal sealed class SftpUploadTarget : IDisposable
{
    // How far before the end of an unfinished file an upload goes on. A server that writes out of order may have left a gap up
    // to there, so an upload that can be resumed never has more than this under way without an answer.
    private const int KeptBack = 4 * 1024 * 1024;

    // The longest path that Linux takes.
    private const int MaxPathLength = 4_096;

    // 0777 and 0600.
    private const UnixFileMode AccessBits = (UnixFileMode)0x1FF;
    private const UnixFileMode OwnerBits = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const string Hint =
        $"With {nameof(SftpTransferOptions.InPlace)} an upload writes to the file itself and needs no second one beside it.";

    private readonly SftpTransferContext _context;
    private readonly bool _isCopy;

    // What the target is as of now. Null when nothing is there and when the server does not tell, and _isFree is true only when
    // it says that nothing is.
    private readonly SftpAttributes? _replaced;
    private readonly bool _isFree;

    private SftpAttributes _source = new();
    private string _writtenPath;
    private SftpHandle? _handle;
    private SftpWritePipeline? _writer;

    // The finished file's bits, or null when they are the server's affair. Not exact: less what the umask takes from a new file,
    // and _present shows what that was. It is null in it when the server does not say.
    private UnixFileMode? _bits;
    private bool _areBitsExact;
    private Task<UnixFileMode?> _present = Task.FromResult<UnixFileMode?>(null);

    // How long the file was that an earlier call has left, and where this one goes on in it.
    private long _keptLength;
    private long _resumedFrom;
    private bool _isResumable;

    // This call owes the file beside the target an end: it deletes it, unless it is to be kept.
    private bool _isOwed;

    private SftpUploadTarget(SftpTransferContext context, string path, SftpAttributes? replaced, bool isFree, bool isCopy)
    {
        _context = context;
        Path = path;
        _writtenPath = path;
        _replaced = replaced;
        _isFree = isFree;
        _isCopy = isCopy;
    }

    // Where the file will be. When a link was given, what it leads to.
    public string Path { get; }

    // The file that is written, from OpenAsync on.
    public SftpHandle Handle => _handle ?? throw new InvalidOperationException("The file is not open.");

    // Null: something is there and is not to be replaced. `isNew`: this call has made the directory, so nothing can be there and
    // nobody asks. What the end of the transfer would refuse is refused here, before the first byte.
    public static async Task<SftpUploadTarget?> FindAsync(
        SftpTransferContext context,
        string path,
        bool isNew,
        bool isCopy,
        CancellationToken cancellationToken
    )
    {
        if (path.EndsWith('/'))
        {
            throw context.Refusal(path, "is the path of a directory, and a file needs one of its own");
        }

        if (isNew)
        {
            return new SftpUploadTarget(context, path, replaced: null, isFree: true, isCopy);
        }

        SftpTransferOptions options = context.Options;
        (SftpAttributes? there, bool isFree) = await LookAsync(context, path, cancellationToken).ConfigureAwait(false);
        ExpectNoDirectory(context, path, there);
        if (there is not null && !options.Overwrite)
        {
            return null;
        }

        string target = path;
        if (there?.Type == SftpFileType.SymbolicLink)
        {
            target = await ResolveAsync(context, path, cancellationToken).ConfigureAwait(false);
            (there, isFree) = await LookAsync(context, target, cancellationToken).ConfigureAwait(false);
            ExpectNoDirectory(context, path, there);
        }

        if (!options.InPlace && there?.Type is SftpFileType.SymbolicLink or SftpFileType.Other)
        {
            // Some servers clean the path of a link and do not follow it. Then the new file would take the place of the link, and
            // what that leads to would keep its old content without a word.
            string fault =
                there?.Type == SftpFileType.Other
                    ? "is no regular file, and a file would take its place"
                    : "is a link, and the server does not say what it leads to";
            throw context.Refusal(path, isCopy ? fault : $"{fault}. {Hint.TrimEnd('.')}");
        }

        return new SftpUploadTarget(context, target, there, isFree, isCopy);
    }

    // Where the transfer goes on: at 0, or in what an earlier call has left. `source` is the file as of now. `resumable` reads it
    // to compare the two, and is null for what is never resumed.
    public async Task<long> OpenAsync(SftpAttributes source, SftpUploadFileSource? resumable, CancellationToken cancellationToken)
    {
        _source = source;
        SftpTransferOptions options = _context.Options;
        UnixFileMode? sourceBits = source.Permissions & AccessBits;
        UnixFileMode? replacedBits = _replaced?.Permissions & AccessBits;
        bool preserves = options.PreservePermissions && sourceBits is not null;
        if (options.InPlace)
        {
            // An old file keeps its bits. The server passes over those of the OPEN then, so they go with it where nobody knows
            // whether the file is new.
            _bits = preserves || _isFree ? sourceBits : null;
            _areBitsExact = preserves;
            SftpOpenFlags flags = options.Overwrite ? SftpOpenFlags.Truncate : SftpOpenFlags.Exclusive;
            _handle = await _context
                .Session.OpenHandleAsync(
                    Path,
                    SftpOpenFlags.Write | SftpOpenFlags.Create | flags,
                    _replaced is null ? sourceBits | OwnerBits : null,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        else
        {
            _bits = preserves ? sourceBits : replacedBits ?? sourceBits;
            _areBitsExact = preserves || replacedBits is not null;
            string targetName = SftpPath.GetFileName(Path);
            (string name, _isResumable) = _context.NamePartial(targetName, resumable?.Path ?? "", Path, source);
            _writtenPath = Beside(name);
            if (_isResumable && resumable is not null)
            {
                await ResumeAsync(resumable, cancellationToken).ConfigureAwait(false);
            }

            if (_handle is null)
            {
                await CreateAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await RestrictAsync(cancellationToken).ConfigureAwait(false);
        return _resumedFrom;
    }

    // Writes from the offset on. Once a file, and what is under way is given up when this is disposed.
    public SftpWritePipeline StartWriting(SftpWindow window, long offset)
    {
        _writer = new SftpWritePipeline(window, Handle, offset, _isResumable ? KeptBack : long.MaxValue);
        return _writer;
    }

    // The source has ended at `length`, and the server has acknowledged every byte. What is left goes out together, for each
    // step would cost a small file a round trip, and only when all of it is right does the file get the target's name.
    public async Task<SftpTransferResult> CompleteAsync(long length, bool sourceChanged, CancellationToken cancellationToken)
    {
        SftpTransferOptions options = _context.Options;
        SftpHandle handle = Handle;
        UnixFileMode? present = await _present.ConfigureAwait(false);
        UnixFileMode? wanted = _areBitsExact ? _bits : _bits & present;

        // What an earlier call has left is longer than a source that shrank meanwhile.
        Task cutting =
            _keptLength > length
                ? handle.SetAttributesAsync(new SftpAttributes { Length = length }, cancellationToken)
                : Task.CompletedTask;
        Task<bool> bits =
            wanted is not null && wanted != present
                ? TrySetAsync(handle, new SftpAttributes { Permissions = wanted }, cancellationToken)
                : Task.FromResult(true);
        Task<bool> times = options.PreserveTimes ? TrySetTimesAsync(handle, cancellationToken) : Task.FromResult(true);
        Task<bool> flushing =
            options.FlushToDisk && _context.Client.Extensions.HasFlag(SftpExtensions.FSync)
                ? TryFlushAsync(handle, cancellationToken)
                : Task.FromResult(false);
        Task closing = handle.CloseAsync(cancellationToken);
        Task<long?> measuring = MeasureAsync(cancellationToken);
        await Task.WhenAll(cutting, bits, times, flushing, closing, measuring)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        bool isFlushed;
        try
        {
            await cutting.ConfigureAwait(false);
            isFlushed = await flushing.ConfigureAwait(false);
            await closing.ConfigureAwait(false);
        }
        catch (SftpException)
        {
            // A disk that fails here may have lost what was written long before, so then nothing is kept to go on with.
            _isResumable = false;
            throw;
        }

        bool hasAttributes = await bits.ConfigureAwait(false) & await times.ConfigureAwait(false);
        if (await measuring.ConfigureAwait(false) is { } there && there != length)
        {
            _isResumable = false;
            string fault = string.Create(
                CultureInfo.InvariantCulture,
                $"has {there} bytes on the server and not the {length} that it should have"
            );
            throw _context.Refusal(Path, fault);
        }

        if (!options.InPlace)
        {
            await TakeNameAsync(cancellationToken).ConfigureAwait(false);
        }

        return new SftpTransferResult
        {
            Length = length,
            ResumedFrom = _resumedFrom,
            SourceChanged = sourceChanged,
            AttributesRefused = !hasAttributes,
            FlushedToDisk = isFlushed,
        };
    }

    public void Dispose()
    {
        _writer?.Abandon();
        _handle?.Leave();
        bool isKept = _isResumable && (_writer?.Acknowledged ?? _resumedFrom) > 0;
        if (_isOwed && !isKept)
        {
            Remove(_writtenPath);
        }

        _isOwed = false;
    }

    // What has the name, itself and not what it leads to, and whether the server says that nothing has it. Some directories take
    // files and tell nothing about them. That counts as nothing there, unless nothing may be replaced.
    private static async Task<(SftpAttributes? There, bool IsFree)> LookAsync(
        SftpTransferContext context,
        string path,
        CancellationToken cancellationToken
    )
    {
        try
        {
            SftpAttributes? there = await context
                .Client.TryGetAttributesAsync(path, followLinks: false, cancellationToken)
                .ConfigureAwait(false);
            return (there, there is null);
        }
        catch (SftpException) when (context.Options.Overwrite)
        {
            return (null, false);
        }
    }

    private static void ExpectNoDirectory(SftpTransferContext context, string path, SftpAttributes? there)
    {
        if (there?.Type == SftpFileType.Directory)
        {
            SftpError reason = context.Options.Overwrite ? SftpError.Failure : SftpError.FileAlreadyExists;
            throw context.Refusal(path, "is a directory, and a file needs a path of its own", reason);
        }
    }

    // What a link leads to, for the new file goes beside that one and takes its place. The answer becomes a path in the next
    // requests, so one that cannot be a path ends the call here.
    private static async Task<string> ResolveAsync(SftpTransferContext context, string path, CancellationToken cancellationToken)
    {
        string target = await context
            .Session.AskAsync(
                new SftpMessage(SftpMessageType.RealPath).Path(path),
                SftpMessageType.Name,
                body => SftpAnswers.Name(body, context.Settings.Endpoint),
                "resolve",
                path,
                cancellationToken
            )
            .ConfigureAwait(false);
        return target.Length is > 0 and <= MaxPathLength && !target.Contains('\0')
            ? target
            : throw context.Refusal(path, "is a link, and the server gave no usable path for what it leads to");
    }

    private string Beside(string name)
    {
        string? directory = SftpPath.GetDirectoryName(Path);
        return directory is null ? name : SftpPath.Combine(directory, name);
    }

    // Opens what an earlier call has left, when it is of use. When it is not, it is deleted, for it would be in the way of every
    // later call.
    private async Task ResumeAsync(SftpUploadFileSource source, CancellationToken cancellationToken)
    {
        string? fault;
        try
        {
            fault = await OpenKeptAsync(source, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException e)
        {
            fault = $"the server refused a request for it with the code {e.Reason:D}";
        }

        if (fault is null)
        {
            return;
        }

        _context.LogUnused(_writtenPath, fault);
        _handle?.Leave();
        _handle = null;
        try
        {
            await _context.Client.DeleteFileAsync(_writtenPath, cancellationToken).ConfigureAwait(false);
        }
        catch (SftpException)
        {
            // It stays, and so the new file needs a name that no later call will look for.
            _writtenPath = Beside(SftpPartialName.Random(SftpPath.GetFileName(Path)));
            _isResumable = false;
        }
    }

    // Null when nothing is there, and when it was opened and goes with the source up to _resumedFrom. Else what is wrong with it.
    private async Task<string?> OpenKeptAsync(SftpUploadFileSource source, CancellationToken cancellationToken)
    {
        SftpAttributes? kept = await _context
            .Client.TryGetAttributesAsync(_writtenPath, followLinks: false, cancellationToken)
            .ConfigureAwait(false);
        if (kept is null)
        {
            return null;
        }

        if (kept.Type is not (SftpFileType.File or SftpFileType.Unknown))
        {
            // The name stands in the directory for all to see, and an OPEN would follow a link that somebody has put there.
            return "it is no regular file";
        }

        if (kept.Permissions is { } bits && !bits.HasFlag(OwnerBits))
        {
            // A call that was ended behind its last byte has left the finished file's, which may not let even its owner write.
            await _context
                .Client.SetPermissionsAsync(_writtenPath, (bits & AccessBits) | OwnerBits, followLinks: true, cancellationToken)
                .ConfigureAwait(false);
        }

        _handle = await _context
            .Session.OpenHandleAsync(_writtenPath, SftpOpenFlags.Read | SftpOpenFlags.Write, permissions: null, cancellationToken)
            .ConfigureAwait(false);
        SftpAttributes open = await _handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
        if (open.Length is not { } length)
        {
            return "the server does not say how long it is";
        }

        if (length > source.Attributes.Length)
        {
            return "it is longer than its source";
        }

        long offset = length - KeptBack;
        if (offset <= 0)
        {
            return "too little of it is known to be right";
        }

        if (!await _context.IsSameAsync(_handle, offset, source.ReadAsync, cancellationToken).ConfigureAwait(false))
        {
            return "it does not go with what its source has there";
        }

        await ProbeAsync(_handle, offset, source, cancellationToken).ConfigureAwait(false);
        _keptLength = length;
        _resumedFrom = offset;
        _isOwed = true;
        return null;
    }

    // Some servers write a file from its beginning to its end and in no other way. One byte shows it, and it is the right one.
    private async Task ProbeAsync(
        SftpHandle handle,
        long offset,
        SftpUploadFileSource source,
        CancellationToken cancellationToken
    )
    {
        byte[] next = new byte[1];
        if (await source.ReadAsync(offset, next, cancellationToken).ConfigureAwait(false) == 0)
        {
            return;
        }

        SftpMessage request = new SftpMessage(SftpMessageType.Write).Bytes(handle.Value.Span).UInt64((ulong)offset).Bytes(next);
        await TellAsync(request, "write to", cancellationToken).ConfigureAwait(false);
    }

    // A new file and no other, open to nobody who may not read the finished one, and always to its owner, or nobody could go on
    // with it.
    private async Task CreateAsync(CancellationToken cancellationToken)
    {
        const SftpOpenFlags NewFile = SftpOpenFlags.Write | SftpOpenFlags.Create | SftpOpenFlags.Exclusive;
        cancellationToken.ThrowIfCancellationRequested();

        // Without the token, because a server that has the request makes the file whether anybody waits or not.
        Task<SftpHandle> opening = _context.Session.OpenHandleAsync(
            _writtenPath,
            NewFile,
            _bits | OwnerBits,
            CancellationToken.None
        );
        try
        {
            _handle = await opening.WaitAsync(cancellationToken).ConfigureAwait(false);
            _isOwed = true;
        }
        catch (OperationCanceledException)
        {
            _ = RemoveLaterAsync(opening);
            throw;
        }
        catch (SftpException e)
            when (!_isCopy && e.Reason is SftpError.PermissionDenied or SftpError.Failure or SftpError.OperationUnsupported)
        {
            throw Reword(e, $"{e.Message} {Hint}");
        }
    }

    private async Task RemoveLaterAsync(Task<SftpHandle> opening)
    {
        try
        {
            SftpHandle late = await opening.ConfigureAwait(false);
            late.Leave();
            Remove(late.Path);
        }
        catch (Exception e) when (e is RemoteException or ObjectDisposedException)
        {
            // There is no file then, or no session.
        }
    }

    // Some servers give a new file other bits than the OPEN asked for. Where not everybody may read the finished file, those are
    // taken away before the first byte is there to be read. Elsewhere nobody waits for the answer.
    private async Task RestrictAsync(CancellationToken cancellationToken)
    {
        if (_bits is not { } bits)
        {
            return;
        }

        _present = ReadBitsAsync(Handle, cancellationToken);
        if (bits.HasFlag(UnixFileMode.OtherRead) && _resumedFrom == 0)
        {
            return;
        }

        UnixFileMode? present = await _present.ConfigureAwait(false);
        UnixFileMode? allowed = present & (bits | OwnerBits);
        if (
            allowed != present
            && await TrySetAsync(Handle, new SftpAttributes { Permissions = allowed }, cancellationToken).ConfigureAwait(false)
        )
        {
            _present = Task.FromResult(allowed);
        }
    }

    // Null when the server does not say. Nobody may be waiting for this when it fails, and what ends the session or the call
    // comes out of the next request as well.
    private static async Task<UnixFileMode?> ReadBitsAsync(SftpHandle handle, CancellationToken cancellationToken)
    {
        try
        {
            SftpAttributes now = await handle.GetAttributesAsync(cancellationToken).ConfigureAwait(false);
            return now.Permissions & AccessBits;
        }
        catch (Exception e) when (e is RemoteException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }

    // False: the server refused, which costs no byte.
    private static async Task<bool> TrySetAsync(SftpHandle handle, SftpAttributes attributes, CancellationToken cancellationToken)
    {
        try
        {
            await handle.SetAttributesAsync(attributes, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SftpException)
        {
            return false;
        }
    }

    // The times that the source had when it was opened. False as well when it has none.
    private Task<bool> TrySetTimesAsync(SftpHandle handle, CancellationToken cancellationToken) =>
        _source is { LastAccessTime: { } access, LastWriteTime: { } write }
            ? TrySetAsync(handle, new SftpAttributes { LastAccessTime = access, LastWriteTime = write }, cancellationToken)
            : Task.FromResult(false);

    // False when the server cannot do it after all. Another refusal says that the disk has failed.
    private async Task<bool> TryFlushAsync(SftpHandle handle, CancellationToken cancellationToken)
    {
        SftpMessage request = new SftpMessage(SftpMessageType.Extended).Text("fsync@openssh.com").Bytes(handle.Value.Span);
        try
        {
            await TellAsync(request, "flush to its disk", cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SftpException e) when (e.Reason == SftpError.OperationUnsupported)
        {
            return false;
        }
    }

    // How long the file is now that it is closed. Null when the server does not say, for it has acknowledged every byte, and for
    // what has no length, such as a device that is written in place.
    private async Task<long?> MeasureAsync(CancellationToken cancellationToken)
    {
        try
        {
            SftpAttributes now = await _context
                .Client.GetAttributesAsync(_writtenPath, followLinks: true, cancellationToken)
                .ConfigureAwait(false);
            return now.Type == SftpFileType.Other ? null : now.Length;
        }
        catch (SftpException)
        {
            return null;
        }
    }

    // The bytes are all there by now, so a name that cannot be had costs nobody the transfer.
    private async Task TakeNameAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context
                .Client.MoveAsync(_writtenPath, Path, _context.Options.Overwrite, cancellationToken)
                .ConfigureAwait(false);
            _isOwed = false;
        }
        catch (SftpException e) when (e.Reason != SftpError.NoSuchFile)
        {
            _isOwed = false;
            string kept = $"The new content is whole and is kept as {SftpTransferContext.Quote(_writtenPath)}.";
            bool mayHelp = !_isCopy && e.Reason is SftpError.PermissionDenied or SftpError.OperationUnsupported;
            throw Reword(e, mayHelp ? $"{e.Message} {kept} {Hint}" : $"{e.Message} {kept}");
        }
        catch (RemoteException)
        {
            // Somebody has taken the file away, or a replacement in several steps has stopped and names the files that are left,
            // of which this is one.
            _isOwed = false;
            throw;
        }
    }

    private static SftpException Reword(SftpException e, string message) =>
        new(message, e.Reason, e.Path, e.Endpoint, e.ServerMessage);

    private Task<bool> TellAsync(SftpMessage request, string operation, CancellationToken cancellationToken) =>
        _context.Session.AskAsync(request, SftpMessageType.Status, static _ => true, operation, _writtenPath, cancellationToken);

    private void Remove(string path) => _context.Session.Post(new SftpMessage(SftpMessageType.Remove).Path(path));
}
