using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Faults.FaultDatabase;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// The three ways a rollback journal is finalized, and WAL mode, as PRAGMA journal_mode names them.
internal sealed record FaultMode(string Name, JournalMode Journal, bool IsWal)
{
    public static readonly FaultMode[] All =
    [
        new("TRUNCATE", JournalMode.Truncate, false),
        new("PERSIST", JournalMode.Persist, false),
        new("DELETE", JournalMode.Delete, false),
        new("WAL", JournalMode.Truncate, true),
    ];

    public SqliteEngineOptions Options { get; } = new() { NewPageSize = 1024, JournalMode = Journal };

    public static FaultMode Named(string name) => All.Single(mode => mode.Name == name);
}

// A sequence of atomic steps on FaultDatabase. Every run opens the database before them and closes it after them, so
// each workload covers reading a live log at open and, in WAL mode, the checkpoint of the last close.
internal sealed record FaultWorkload(string Name, params (string Name, Func<FaultRun, Task> Action)[] Steps)
{
    private const int SmallCache = 4;

    // Null where the workload runs in every mode.
    public bool? InWal { get; init; }

    public Func<SqliteEngineOptions, SqliteEngineOptions> Configure { get; init; } = options => options;

    public Func<FaultMode, Task<FaultStart>> StartAsync { get; init; } = FaultDatabase.StartAsync;

    // The operation at which every run of the workload meets an I/O error, picked in a run without it.
    public Func<FaultRun, int>? Fault { get; init; }

    public static IReadOnlyList<FaultWorkload> All { get; } =
    [
        new("split", ("commit", run => run.CommitAsync(tx => InsertManyAsync(run, tx, 1_001, 40, _ => 70)))),
        new("overflow", ("commit", run => run.CommitAsync(tx => InsertManyAsync(run, tx, 1_001, 5, i => 1_100 + i * 1_900)))),
        new("free", ("commit", run => run.CommitAsync(tx => DeleteManyAsync(run, tx, 1, 50)))),
        new("reuse", ("commit", run => run.CommitAsync(tx => ReuseAsync(run, tx)))),
        new("reuse-rolled-back", ("roll back", run => run.RollBackAsync(tx => ReuseAsync(run, tx))), Marker),
        new("drop", ("commit", run => run.CommitAsync(run.DropAsync))),
        new("drop-rolled-back", ("roll back", run => run.RollBackAsync(run.DropAsync)), Marker),
        new("spill", ("commit", run => run.CommitAsync(tx => SpillAsync(run, tx)))) { Configure = Spilling },
        new("spill-rolled-back", ("roll back", run => run.RollBackAsync(tx => SpillAsync(run, tx))), Marker)
        {
            Configure = Spilling,
        },
        new("savepoint", ("commit", run => run.CommitAsync(tx => SavepointAsync(run, tx)))) { Configure = Spilling },
        new("schema", ("commit", run => run.CommitAsync(tx => SchemaAsync(run, tx)))),
        new(
            "switch-to-wal-and-back",
            ("enter", run => run.SwitchAsync(toWal: true)),
            Marker,
            ("leave", run => run.SwitchAsync(toWal: false))
        )
        {
            InWal = false,
        },
        new(
            "switch-from-wal-and-back",
            ("leave", run => run.SwitchAsync(toWal: false)),
            Marker,
            ("enter", run => run.SwitchAsync(toWal: true)),
            ("commit in the log", run => run.CommitAsync(tx => InsertManyAsync(run, tx, 1_001, 3, _ => 500)))
        )
        {
            InWal = true,
        },
        // The commit after the checkpoint starts the log again from the front; the last one checkpoints by itself.
        new(
            "checkpoint",
            ("commit", run => run.CommitAsync(tx => InsertManyAsync(run, tx, 1_001, 20, _ => 300))),
            ("checkpoint", run => run.CheckpointAsync()),
            ("restart", run => run.CommitAsync(tx => DeleteManyAsync(run, tx, 1_001, 10))),
            ("automatic", run => run.CommitAsync(tx => InsertManyAsync(run, tx, 2_001, 60, _ => 300)))
        )
        {
            InWal = true,
            Configure = options => options with { AutoCheckpointFrames = 30 },
        },
        new("failed-commit", ("failed commit", run => run.FailToCommitAsync(tx => SpillAsync(run, tx))), Marker)
        {
            Configure = Spilling,
            Fault = LastPageWriteOfTheFirstCommit,
        },
        new("hot-journal", Marker) { InWal = false, StartAsync = HotJournalAsync },
        new(
            "create",
            ("commit", run => run.CommitAsync(tx => run.CreateAsync(tx, "first", 1))),
            ("commit after it", run => run.CommitAsync(tx => run.CreateAsync(tx, "second", 2)))
        )
        {
            InWal = false,
            StartAsync = _ => Task.FromResult(new FaultStart(Empty(), [])),
        },
    ];

    public static TheoryData<string, string> Cases
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (FaultWorkload workload in All)
            {
                foreach (FaultMode mode in FaultMode.All.Where(mode => workload.InWal is null || workload.InWal == mode.IsWal))
                    data.Add(workload.Name, mode.Name);
            }
            return data;
        }
    }

    // A commit after the step under test, so what that one left behind is written over.
    private static (string, Func<FaultRun, Task>) Marker =>
        ("commit after it", run => run.CommitAsync(tx => run.InsertAsync(tx, 3_001, 40)));

    public static FaultWorkload Named(string name) => All.Single(workload => workload.Name == name);

    private static SqliteEngineOptions Spilling(SqliteEngineOptions options) =>
        options with
        {
            PageCachePages = SmallCache,
            SubJournalMemoryBytes = 2_048,
        };

    private static async Task InsertManyAsync(FaultRun run, WriteTransaction tx, long first, int count, Func<int, int> size)
    {
        for (int i = 0; i < count; i++)
            await run.InsertAsync(tx, first + i, size(i));
    }

    private static async Task DeleteManyAsync(FaultRun run, WriteTransaction tx, long first, int count)
    {
        for (int i = 0; i < count; i++)
            await run.DeleteAsync(tx, first + i);
    }

    private static async Task ReuseAsync(FaultRun run, WriteTransaction tx)
    {
        await DeleteManyAsync(run, tx, 1, 40);
        await InsertManyAsync(run, tx, 1_001, 12, i => i % 3 == 0 ? 2_600 : 90);
    }

    // The long row takes every free page and grows the file, which a rollback has to cut again.
    private static async Task SpillAsync(FaultRun run, WriteTransaction tx)
    {
        await DeleteManyAsync(run, tx, 5, 12);
        await InsertManyAsync(run, tx, 1_001, 8, i => i == 4 ? 20_000 : 120);
    }

    // The savepoint's changes free and reuse pages, spill and outgrow the sub-journal's memory before they are undone.
    private static async Task SavepointAsync(FaultRun run, WriteTransaction tx)
    {
        await InsertManyAsync(run, tx, 1_001, 4, _ => 200);
        tx.Savepoint("undone");
        await DeleteManyAsync(run, tx, 8, 6);
        await InsertManyAsync(run, tx, 2_001, 5, i => i == 2 ? 2_700 : 150);
        await run.RollBackToAsync(tx, "undone");
        await run.DeleteAsync(tx, 30);
        tx.Release("undone");
        await run.InsertAsync(tx, 2_501, 80);
    }

    private static async Task SchemaAsync(FaultRun run, WriteTransaction tx)
    {
        await run.CreateAsync(tx, "added", 4);
        await run.SetAsync(tx, HeaderField.SchemaCookie, 101);
        await run.SetAsync(tx, HeaderField.UserVersion, 7);
    }

    private static int LastPageWriteOfTheFirstCommit(FaultRun clean)
    {
        FaultStep step = clean.Steps[1];
        string path = clean.Fs.Exists("db-wal") ? "db-wal" : "db";
        FaultFileSystem.FileOperation[] writes =
        [
            .. clean.Fs.Trace.Where(op =>
                op.Index >= step.Start && op.Index < step.End && op.Kind == FileOperationKind.Write && op.Path == path
            ),
        ];
        // The log's last write is the frame that ends the commit, its commit point.
        return path == "db" ? writes[^1].Index : writes[^2].Index;
    }

    // A crash just before the sync of a spilled transaction's pages: the journal is hot and has several headers.
    private static async Task<FaultStart> HotJournalAsync(FaultMode mode)
    {
        FaultStart start = await FaultDatabase.StartAsync(mode);
        FaultFileSystem fs = Copy(start.Files);
        var run = new FaultRun(fs, start.Image, Spilling(mode.Options), CancellationToken.None);
        await run.ExecuteAsync(Named("spill"));
        Assert.Null(run.Failure);
        int sync = fs.Trace.Last(op => op.Kind == FileOperationKind.Sync && op.Path == "db").Index;
        FaultFileSystem crashed = fs.Crash(sync, LossPattern.KeepUnsynced, seed: 0, inFlightFrom: 0);
        Assert.NotEqual(start.Image, crashed.ReadFile("db"));
        Assert.True(await RollbackJournal.IsHotAsync(Copy(crashed), "db-journal", CancellationToken.None));
        return new FaultStart(crashed, start.Image);
    }

    private static FaultFileSystem Empty()
    {
        var fs = new FaultFileSystem();
        fs.AddFile("db", []);
        return fs;
    }
}
