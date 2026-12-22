using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.BTree.Trees;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// One atomic unit of a workload (an open, a transaction, a switch of modes, a checkpoint, the last close): its
// operations, Start to End - 1, and the database as a read saw it before and after.
internal sealed record FaultStep(string Name, int Start, int End, byte[] Before, byte[] After);

// One execution of a workload: the steps that completed, and the failure that ended it, if any. Between steps it reads
// the whole database and drops the page cache, so each step starts by reading the file and every run of a workload
// numbers its operations alike.
internal sealed class FaultRun(FaultFileSystem fs, byte[] image, SqliteEngineOptions options, CancellationToken token)
{
    private byte[] _image = image;
    private bool _changing;

    public FaultFileSystem Fs { get; } = fs;

    public SqliteDatabase? Db { get; private set; }

    public List<FaultStep> Steps { get; } = [];

    public Exception? Failure { get; private set; }

    public List<string> Warnings { get; } = [];

    // Runs the open, the workload's steps and the last close, up to the step that contains the operation stopAt.
    public async Task ExecuteAsync(FaultWorkload workload, int stopAt = int.MaxValue)
    {
        SqliteEngineOptions own = options with { Warning = Warnings.Add };
        List<(string Name, Func<FaultRun, Task> Action)> steps =
        [
            ("open", async run => run.Db = await SqliteDatabase.OpenAsync(run.Fs, "db", own, token)),
            .. workload.Steps,
            ("close", run => run.CloseAsync()),
        ];
        foreach ((string name, Func<FaultRun, Task> action) in steps)
        {
            int start = Fs.Operations;
            try
            {
                await action(this);
            }
            catch (Exception e)
            {
                Failure = e;
                return;
            }
            int end = Fs.Operations;
            if (stopAt < end)
                Fs.ClearFaults();
            byte[] before = _image;
            if (Db is not null)
            {
                _image = await ImageAsync(Db);
                Db.Engine.Store.ClearCache();
            }
            Steps.Add(new FaultStep(name, start, end, before, _image));
            if (stopAt < end)
                return;
        }
    }

    public async Task CloseAsync()
    {
        SqliteDatabase db = Db!;
        Db = null;
        await db.DisposeAsync();
    }

    // D5: a commit is cancelled before its first write or not at all, so the transaction is still open (D8).
    public Task CommitAsync(Func<WriteTransaction, Task> changes) =>
        TransactionAsync(
            changes,
            async tx =>
            {
                try
                {
                    await tx.CommitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    await tx.ReadHeaderAsync(CancellationToken.None);
                    throw;
                }
            }
        );

    public Task RollBackAsync(Func<WriteTransaction, Task> changes) => TransactionAsync(changes, tx => tx.RollbackAsync(token));

    // A transaction whose commit fails at the fault the workload set, and which the engine rolls back.
    public Task FailToCommitAsync(Func<WriteTransaction, Task> changes) =>
        TransactionAsync(
            changes,
            async tx =>
            {
                try
                {
                    await tx.CommitAsync(token);
                }
                catch (DatabaseConnectionException e) when (!e.OutcomeUnknown && !Db!.Engine.Storage.IsFailed) { }
            }
        );

    public async Task SwitchAsync(bool toWal) => await (toWal ? Db!.SwitchToWalAsync(token) : Db!.SwitchToRollbackAsync(token));

    public async Task CheckpointAsync() => await Db!.CheckpointAsync(token);

    public async Task InsertAsync(WriteTransaction tx, long id, int size)
    {
        BTreeCursor table = await BTreeCursor.OpenAsync(tx, FaultDatabase.Table, token);
        await ChangeAsync(() => table.InsertAsync(id, FaultDatabase.Row(id, size), token));
        BTreeCursor index = await BTreeCursor.OpenAsync(tx, FaultDatabase.Index, token);
        await ChangeAsync(() => index.InsertAsync(FaultDatabase.Key(id), IndexShape.Binary, SqliteTextEncoding.Utf8, token));
    }

    public async Task DeleteAsync(WriteTransaction tx, long id)
    {
        BTreeCursor table = await BTreeCursor.OpenAsync(tx, FaultDatabase.Table, token);
        Assert.True(await table.SeekAsync(id, token));
        await ChangeAsync(() => table.DeleteAsync(token));
        BTreeCursor index = await BTreeCursor.OpenAsync(tx, FaultDatabase.Index, token);
        RecordView key = RecordView.Parse(FaultDatabase.Key(id), Limits);
        Assert.True(await index.SeekAsync(key, IndexShape.Binary, SqliteTextEncoding.Utf8, token));
        await ChangeAsync(() => index.DeleteAsync(token));
    }

    // The table named `dropped` and its schema row.
    public async Task DropAsync(WriteTransaction tx)
    {
        await ChangeAsync(() => tx.DropTreeAsync(FaultDatabase.Dropped, token));
        BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, token);
        Assert.True(await schema.SeekAsync(FaultDatabase.DroppedSchemaRow, token));
        await ChangeAsync(() => schema.DeleteAsync(token));
        await SetAsync(tx, HeaderField.SchemaCookie, 101);
    }

    public async Task CreateAsync(WriteTransaction tx, string table, long schemaRow)
    {
        uint root = 0;
        await ChangeAsync(async () => root = await tx.CreateTableAsync(token));
        BTreeCursor schema = await BTreeCursor.OpenAsync(tx, 1, token);
        await ChangeAsync(() => schema.InsertAsync(schemaRow, FaultDatabase.TableSchema(table, root), token));
        BTreeCursor rows = await BTreeCursor.OpenAsync(tx, root, token);
        for (long id = 1; id <= 12; id++)
            await ChangeAsync(() => rows.InsertAsync(id, FaultDatabase.Row(id, id == 6 ? 3_000 : 60), token));
    }

    public Task SetAsync(WriteTransaction tx, HeaderField field, uint value) =>
        ChangeAsync(() => tx.SetHeaderFieldAsync(field, value, token));

    public Task RollBackToAsync(WriteTransaction tx, string savepoint) => ChangeAsync(() => tx.RollbackToAsync(savepoint, token));

    // D13: whatever failed inside a change leaves nothing but the rollback, a commit least of all. A failed read outside
    // one may leave the transaction usable.
    private async Task TransactionAsync(Func<WriteTransaction, Task> changes, Func<WriteTransaction, ValueTask> end)
    {
        await using WriteTransaction tx = await Db!.BeginWriteAsync(token);
        _changing = false;
        try
        {
            await changes(tx);
        }
        catch (Exception e) when (_changing && e is DatabaseException or OperationCanceledException)
        {
            Exception? refused = await Xunit.Record.ExceptionAsync(async () => await tx.CommitAsync(CancellationToken.None));
            Assert.True(refused is DatabaseConnectionException or InvalidOperationException, $"commit after {e}");
            throw;
        }
        await end(tx);
    }

    private async Task ChangeAsync(Func<ValueTask> change)
    {
        _changing = true;
        await change();
        _changing = false;
    }
}
