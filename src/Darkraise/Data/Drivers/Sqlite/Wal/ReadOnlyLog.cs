using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// The log beside a read-only engine (D3), which writes nothing: native processes may append to the log, checkpoint it
// and restart it meanwhile, since in WAL mode they lock a file this engine never opens. Every read transaction looks at
// the path again; a commit or a run it has not seen, and a log that holds no commit, give it a new snapshot with an
// empty page cache, and transactions already running keep theirs.
[Experimental("DRDATA001")]
internal sealed class ReadOnlyLog(PageStore store, string path, SqliteFile? file, ScannedLog? scanned) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<SqliteFile> _replaced = [];
    private SqliteFile? _file = file;
    private ScannedLog? _scanned = scanned;

    // The gate counts every read that holds a snapshot, the caller's included.
    public async ValueTask<Snapshot> RefreshAsync(TransactionGate gate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        SqliteFile? now = null;
        try
        {
            now = await OpenAsync(cancellationToken).ConfigureAwait(false);
            byte[] header = now is null ? [] : await ScannedLog.ReadHeaderAsync(now, cancellationToken).ConfigureAwait(false);
            long length = now is null ? 0 : await now.GetLengthAsync(cancellationToken).ConfigureAwait(false);
            if (_scanned is null ? header.Length == 0 : _scanned.HasHeader(header) && _scanned.Fits(length))
            {
                // The marks are compared, not only what this scan found: an earlier refresh may have failed between its
                // scan and its reload.
                if (_scanned is not null)
                    await _scanned.ContinueAsync(cancellationToken).ConfigureAwait(false);
                // A log without a commit does not show one that was checkpointed and cut from it since the last read, and
                // no field of the database file has to move for it.
                if (_scanned is not { Mark: > 0 } || _scanned.Mark != store.Current.Mark)
                    await store.ReloadAsync(_scanned, cancellationToken).ConfigureAwait(false);
                return store.Current;
            }
            if (now is not null && await IsCurrentFileAsync(header, cancellationToken).ConfigureAwait(false))
            {
                now.Dispose();
                now = _file;
            }
            ScannedLog? scanned = now is null
                ? null
                : await ScannedLog.ReadAsync(now, verify: true, cancellationToken).ConfigureAwait(false);
            await store.ReloadAsync(scanned, cancellationToken).ConfigureAwait(false);
            if (_file is not null && !ReferenceEquals(_file, now))
                _replaced.Add(_file);
            _file = now;
            _scanned = scanned;
            if (gate.Readers == 1)
                DisposeReplaced();
            return store.Current;
        }
        finally
        {
            if (!ReferenceEquals(now, _file))
                now?.Dispose();
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _file?.Dispose();
        DisposeReplaced();
        _gate.Dispose();
    }

    private void DisposeReplaced()
    {
        foreach (SqliteFile replaced in _replaced)
            replaced.Dispose();
        _replaced.Clear();
    }

    // The handle already open reads the path's header, so both name one file; the usual restart keeps the file.
    private async ValueTask<bool> IsCurrentFileAsync(byte[] header, CancellationToken cancellationToken)
    {
        if (_file is null || header.Length == 0)
            return false;
        byte[] own = await ScannedLog.ReadHeaderAsync(_file, cancellationToken).ConfigureAwait(false);
        return own.AsSpan().SequenceEqual(header);
    }

    private async ValueTask<SqliteFile?> OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await store.File.FileSystem.OpenAsync(path, SqliteOpenMode.ReadOnly, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
