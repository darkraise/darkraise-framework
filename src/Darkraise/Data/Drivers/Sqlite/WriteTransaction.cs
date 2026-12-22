using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Data.Drivers.Sqlite;

// The one write transaction of an engine at a time, at the page level. It sorts failures as D13 says: a failed or
// cancelled change leaves it rollback-only; an I/O error or a lost lock in a spill or before the commit point rolls it
// back from its journal, or forgets its frames in the write-ahead log; a failure at the commit point reports the outcome unknown; a rollback that fails, a commit
// point that fails and a lost lock leave the engine refusing every call, writing nothing more.
[Experimental("DRDATA001")]
internal sealed class WriteTransaction : IAsyncDisposable, IPageSource
{
    private readonly SqliteEngine _engine;
    private readonly PageWriter _writer;
    private State _state;
    private bool _rolledBack;
    private bool _spillGivenUp;
    private readonly Dictionary<uint, long> _treeChanges = [];
    private long _rollbacks;

    internal WriteTransaction(SqliteEngine engine, PageWriter writer)
    {
        _engine = engine;
        _writer = writer;
    }

    // Runs once the commit is durable, before the next transaction can start: a mode switch puts the new mode in place.
    internal Func<ValueTask>? Committed { get; init; }

    private enum State
    {
        Active,
        RollbackOnly,
        Ended,
    }

    public uint PageCount => _writer.PageCount;

    public int PageSize => _writer.PageSize;

    public bool IsRollbackOnly => _state == State.RollbackOnly;

    public int UsableSize => _engine.Store.UsableSize;

    public DatabaseLimits Limits => _engine.Store.Limits;

    public uint LockBytePage => _engine.Store.LockBytePage;

    public ValueTask<byte[]> GetPageAsync(uint number, CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        return ReadAsync(number, cancellationToken);
    }

    // The page to change in place; call it before every change (PageWriter.GetWritableAsync).
    public async ValueTask<byte[]> GetWritablePageAsync(uint number, CancellationToken cancellationToken)
    {
        return await MutateAsync(token => _writer.GetWritableAsync(number, token), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<uint> AllocatePageAsync(CancellationToken cancellationToken)
    {
        return await MutateAsync(_writer.AllocateAsync, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SetPageCountAsync(uint count, CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _writer.PageCount);
        await MutateAsync(
                async token =>
                {
                    await _writer.SetPageCountAsync(count, token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // One change of the trees (an insert, a delete, a tree created or dropped), then a spill point. A failure or a
    // cancellation inside it leaves the transaction rollback-only (D13), since a tree may be half changed.
    public async ValueTask ChangeAsync(Func<CancellationToken, ValueTask> change, CancellationToken cancellationToken)
    {
        await MutateAsync(
                async token =>
                {
                    await change(token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        await SpillIfNeededAsync(cancellationToken).ConfigureAwait(false);
    }

    // ChangeAsync for one tree, whose cursors lose their positions. The number moves before the change, since a failed
    // one may have moved cells.
    public ValueTask ChangeTreeAsync(uint root, Func<CancellationToken, ValueTask> change, CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        _treeChanges[root] = _treeChanges.GetValueOrDefault(root) + 1;
        return ChangeAsync(change, cancellationToken);
    }

    // What a cursor compares to know whether the pages it went through still are its tree's.
    public TreeVersion VersionOf(uint root) => new(_rollbacks, _treeChanges.GetValueOrDefault(root));

    public async ValueTask<uint> CreateTableAsync(CancellationToken cancellationToken) =>
        await CreateTreeAsync(BTreePage.TableLeaf, cancellationToken).ConfigureAwait(false);

    public async ValueTask<uint> CreateIndexAsync(CancellationToken cancellationToken) =>
        await CreateTreeAsync(BTreePage.IndexLeaf, cancellationToken).ConfigureAwait(false);

    // Frees every page of the tree; the caller removes its sqlite_schema row. Page 1, sqlite_schema's root, stays.
    public async ValueTask DropTreeAsync(uint root, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(root, 2u);
        ThrowIfNotActive();
        await ChangeTreeAsync(root, token => TreePages.DropAsync(this, root, token), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<DatabaseHeader> ReadHeaderAsync(CancellationToken cancellationToken) =>
        DatabaseHeader.Parse(await GetPageAsync(1, cancellationToken).ConfigureAwait(false));

    public async ValueTask SetHeaderFieldAsync(HeaderField field, uint value, CancellationToken cancellationToken)
    {
        if (field == HeaderField.SchemaFormat)
            ArgumentOutOfRangeException.ThrowIfNotEqual(value is >= 1 and <= 4, true, nameof(value));
        if (field == HeaderField.TextEncoding)
            ArgumentOutOfRangeException.ThrowIfNotEqual(value is >= 1 and <= 3, true, nameof(value));
        if (!Enum.IsDefined(field))
            throw new ArgumentOutOfRangeException(nameof(field));
        ThrowIfNotActive();
        await ChangeAsync(
                async token =>
                {
                    byte[] one = await GetWritablePageAsync(1, token).ConfigureAwait(false);
                    BinaryPrimitives.WriteUInt32BigEndian(one.AsSpan((int)field), value);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private async ValueTask<uint> CreateTreeAsync(byte type, CancellationToken cancellationToken)
    {
        uint root = 0;
        await ChangeAsync(
                async token => root = await TreePages.CreateAsync(this, type, token).ConfigureAwait(false),
                cancellationToken
            )
            .ConfigureAwait(false);
        return root;
    }

    public void Savepoint(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ThrowIfNotActive();
        _writer.OpenSavepoint(name);
    }

    public async ValueTask RollbackToAsync(string name, CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        if (!_writer.HasSavepoint(name))
            throw new InvalidOperationException("No savepoint of that name is open.");
        _rollbacks++;
        await MutateAsync(
                async token =>
                {
                    await _writer.RollbackToAsync(name, token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    public void Release(string name)
    {
        ThrowIfNotActive();
        if (!_writer.HasSavepoint(name))
            throw new InvalidOperationException("No savepoint of that name is open.");
        _writer.Release(name);
    }

    public async ValueTask CommitAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        if (!_writer.HasChanges)
        {
            End();
            return;
        }
        // A busy or cancelled wait leaves the transaction open, to commit again or roll back (D8).
        if (_writer.WritesDatabase && !await _engine.Gate.TryEnterExclusiveAsync(cancellationToken).ConfigureAwait(false))
            throw StorageErrors.Busy();
        await CheckBeforeWriteAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _writer.PrepareCommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            await RollBackAfterFailureAsync().ConfigureAwait(false);
            End();
            throw Wrap(e);
        }
        try
        {
            await _writer.FinalizeAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _engine.Refuse(StorageErrors.CommitOutcomeUnknown);
            End();
            throw StorageErrors.OutcomeUnknown(e);
        }
        _writer.Publish();
        if (_writer.WritesDatabase)
            _engine.Storage.ExpectChangeCounter(_writer.NewChangeCounter);
        try
        {
            if (Committed is not null)
                await Committed().ConfigureAwait(false);
            await _engine.CheckpointAfterCommitAsync().ConfigureAwait(false);
        }
        finally
        {
            End();
        }
    }

    public async ValueTask RollbackAsync(CancellationToken cancellationToken)
    {
        if (_state == State.Ended)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        if (_rolledBack || _engine.Storage.IsFailed)
        {
            End();
            return;
        }
        try
        {
            await RollBackPagesAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _engine.Refuse(StorageErrors.RollbackFailed);
            End();
            throw Wrap(e);
        }
        End();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DatabaseException)
        {
            // The engine refuses every call after a failed rollback; the next open recovers from the journal.
        }
    }

    private async ValueTask<byte[]> ReadAsync(uint number, CancellationToken cancellationToken)
    {
        try
        {
            return await _writer.GetPageAsync(number, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw StorageErrors.Io(e);
        }
    }

    private async ValueTask<T> MutateAsync<T>(Func<CancellationToken, ValueTask<T>> change, CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        try
        {
            return await change(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            MarkRollbackOnly();
            throw Wrap(e);
        }
    }

    // Spills the changed pages when they outgrow the cache. Called between changes, never inside one: a page returned
    // before it is fetched again before its next change, since a spill writes it and lets it go. In rollback mode a spill
    // needs the exclusive state (D8); when readers outlast the busy timeout the pages stay in memory, and this
    // transaction tries no more spills. A spill's failure rolls the transaction back as a commit's would (D13).
    public async ValueTask SpillIfNeededAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotActive();
        if (_spillGivenUp || _writer.DirtyPages <= _engine.Store.Options.PageCachePages)
            return;
        bool exclusive;
        try
        {
            exclusive =
                !_writer.WritesDatabase || await _engine.Gate.TryEnterExclusiveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            MarkRollbackOnly();
            throw;
        }
        if (!exclusive)
        {
            _spillGivenUp = true;
            return;
        }
        try
        {
            await CheckBeforeWriteAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            MarkRollbackOnly();
            throw;
        }
        try
        {
            if (await _writer.SpillAsync(CancellationToken.None).ConfigureAwait(false))
                _engine.Storage.ExpectChangeCounter(_writer.NewChangeCounter);
        }
        catch (Exception e)
        {
            await RollBackAfterFailureAsync().ConfigureAwait(false);
            MarkRollbackOnly();
            throw Wrap(e);
        }
    }

    // D2's checks; a lost engine writes nothing more, so the transaction ends unwritten. Any other failure here, before
    // the first write, rolls the transaction back.
    private async ValueTask CheckBeforeWriteAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _engine.CheckBeforeWriteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseConnectionException) when (_engine.Storage.IsFailed)
        {
            _engine.Journal.Abandon();
            End();
            throw;
        }
        catch (DatabaseConnectionException)
        {
            await RollBackAfterFailureAsync().ConfigureAwait(false);
            End();
            throw;
        }
    }

    // With the original pages the file has its change counter back, which a spill of page 1 had moved. A lost engine
    // writes nothing (D2): the journal is then another process's, or it rolled this one back.
    private async ValueTask RollBackPagesAsync()
    {
        await _engine.CheckBeforeRollbackAsync().ConfigureAwait(false);
        await _writer.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        if (_writer.WritesDatabase)
            _engine.Storage.ExpectChangeCounter(_engine.Store.Header.ChangeCounter);
    }

    private async ValueTask RollBackAfterFailureAsync()
    {
        _rolledBack = true;
        try
        {
            await RollBackPagesAsync().ConfigureAwait(false);
            _engine.Store.ClearCache();
        }
        catch (Exception)
        {
            _engine.Journal.Abandon();
            _engine.Refuse(StorageErrors.RollbackFailed);
        }
    }

    private void ThrowIfNotActive()
    {
        if (_state == State.Ended)
            throw new InvalidOperationException("The transaction has ended.");
        _engine.Storage.ThrowIfFailed();
        if (_state == State.RollbackOnly)
            throw StorageErrors.RollbackOnly();
    }

    // A failure that already ended the transaction (a lost engine, a rollback after a failed check) keeps it ended, so
    // a later RollbackAsync does not leave the write gate a second time.
    private void MarkRollbackOnly()
    {
        if (_state == State.Active)
            _state = State.RollbackOnly;
    }

    private void End()
    {
        if (_state == State.Ended)
            return;
        _state = State.Ended;
        if (_engine.Journal.IsActive)
            _engine.Journal.Abandon();
        _writer.Dispose();
        _engine.Gate.ExitWrite();
    }

    private static Exception Wrap(Exception e) => e is IOException or UnauthorizedAccessException ? StorageErrors.Io(e) : e;
}
