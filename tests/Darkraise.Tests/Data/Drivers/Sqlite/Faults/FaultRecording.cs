using System.Collections.Concurrent;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Storage;
using static Darkraise.Tests.Data.Drivers.Sqlite.Pager.Pagers;
using static Darkraise.Tests.Data.Drivers.Sqlite.Wal.Logs;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// A workload run once in a mode without a failure of its own steps, and what A3 asks of it: the crash and failure checks
// compare with its steps.
internal sealed class FaultRecording
{
    private static readonly ConcurrentDictionary<(string, string), Lazy<Task<FaultRecording>>> Recordings = new();

    private readonly FaultWorkload _workload;
    private readonly FaultMode _mode;
    private readonly FaultStart _start;
    private readonly int? _fault;
    private readonly SqliteEngineOptions _options;
    private readonly FaultFileSystem _fs;
    private readonly IReadOnlyList<FaultFileSystem.FileOperation> _trace;

    private FaultRecording(FaultWorkload workload, FaultMode mode, FaultStart start, int? fault, FaultRun run)
    {
        _workload = workload;
        _mode = mode;
        _start = start;
        _fault = fault;
        _options = workload.Configure(mode.Options);
        _fs = run.Fs;
        _trace = run.Fs.Trace;
        Steps = run.Steps;
    }

    public IReadOnlyList<FaultStep> Steps { get; }

    // Every operation of the open, the workload's steps and the last close that can fail: not the reads between steps, and
    // not the delete of a temporary file, which goes with its close.
    public IEnumerable<int> Operations =>
        Steps
            .SelectMany(step => Enumerable.Range(step.Start, step.End - step.Start))
            .Except(
                _trace
                    .Where(op => op.Kind == FileOperationKind.Delete && !op.Path.StartsWith("db", StringComparison.Ordinal))
                    .Select(op => op.Index)
            );

    public static Task<FaultRecording> OfAsync(string workload, string mode) =>
        Recordings
            .GetOrAdd(
                (workload, mode),
                static key => new(() => RecordAsync(FaultWorkload.Named(key.Item1), FaultMode.Named(key.Item2)))
            )
            .Value;

    private static async Task<FaultRecording> RecordAsync(FaultWorkload workload, FaultMode mode)
    {
        FaultStart start = await workload.StartAsync(mode);
        SqliteEngineOptions options = workload.Configure(mode.Options);
        int? fault = null;
        if (workload.Fault is { } pick)
        {
            var clean = new FaultRun(FaultDatabase.Copy(start.Files), start.Image, options, None);
            await clean.ExecuteAsync(workload);
            Assert.Null(clean.Failure);
            fault = pick(clean);
        }
        FaultFileSystem fs = FaultDatabase.Copy(start.Files);
        if (fault is { } at)
            fs.Fail(at, FaultKind.IoError);
        var run = new FaultRun(fs, start.Image, options, None);
        await run.ExecuteAsync(workload);
        Assert.True(run.Failure is null, $"{workload.Name}, {mode.Name}: {run.Failure}");
        Assert.Equal(workload.Steps.Length + 2, run.Steps.Count);
        if (fault is not null)
            Assert.Equal(run.Steps[1].Before, run.Steps[1].After);
        Assert.Contains(run.Steps, step => !step.Before.AsSpan().SequenceEqual(step.After));
        foreach (FaultStep step in run.Steps.Where(step => step.After.Length > 0))
        {
            IntegrityReport report = await CheckAsync(step.After);
            Assert.True(report.IsSound, $"{workload.Name}, {mode.Name}, {step.Name}: {string.Join('\n', report.Problems)}");
        }
        return new FaultRecording(workload, mode, start, fault, run);
    }

    // Crashes before every logged operation of every step and at the step's end, under the pattern and each seed, and
    // opens the files left behind. A read changes nothing a crash could leave, so the crash points before two
    // consecutive logged operations are all the points between them.
    public async Task<CrashCount> CrashEverywhereAsync(LossPattern pattern, int seeds)
    {
        int points = 0;
        var exempt = new List<int>();
        foreach (FaultStep step in Steps)
        {
            foreach (int at in CrashPoints(step))
            {
                if (IsExempt(step, at, pattern))
                {
                    exempt.Add(at);
                    continue;
                }
                points++;
                for (int seed = 0; seed < seeds; seed++)
                    await AssertAtomicAsync(new CrashPoint(step, at, pattern, seed));
            }
        }
        return new CrashCount(points, exempt);
    }

    private IEnumerable<int> CrashPoints(FaultStep step) =>
        _trace.Where(op => op.Index >= step.Start && op.Index < step.End).Select(op => op.Index).Append(step.End);

    // A3's one exemption (decision 4): with directory entries lost, a transaction that created its rollback journal and
    // has written the database without syncing it yet has nothing to roll back from.
    private bool IsExempt(FaultStep step, int at, LossPattern pattern)
    {
        if (pattern != LossPattern.DirectoryLoss)
            return false;
        bool created = false;
        bool unsynced = false;
        foreach (FaultFileSystem.FileOperation op in _trace.Where(op => op.Index >= step.Start && op.Index < at))
        {
            if (op.Path == "db")
                unsynced = op.Kind != FileOperationKind.Sync;
            else if (op.Path == "db-journal")
                created |= op.Kind == FileOperationKind.Create;
        }
        return created && unsynced;
    }

    // Crash points drawn at random, exempt ones left out, for the checks too slow to run at each.
    public IEnumerable<CrashPoint> Sample(int count)
    {
        (FaultStep Step, int At)[] points = [.. Steps.SelectMany(step => CrashPoints(step).Select(at => (step, at)))];
        var random = new Random(points.Length);
        while (count > 0)
        {
            (FaultStep step, int at) = points[random.Next(points.Length)];
            var pattern = (LossPattern)random.Next(Enum.GetValues<LossPattern>().Length);
            if (IsExempt(step, at, pattern))
                continue;
            count--;
            yield return new CrashPoint(step, at, pattern, random.Next());
        }
    }

    public FaultFileSystem Crash(CrashPoint point) =>
        _fs.Crash(point.At, point.Pattern, point.Seed, inFlightFrom: point.Step.Start);

    // The open recovers one of the step's two states, the later one when the step had returned, and its last close leaves
    // that state in the database file alone.
    public Task<byte[]> AssertAtomicAsync(CrashPoint point) =>
        AssertReopensAsync(
            Crash(point),
            point.At == point.Step.End ? [point.Step.After] : [point.Step.Before, point.Step.After],
            Describe(point)
        );

    public string Describe(CrashPoint point) => $"{Describe(point.Step, point.At)}, {point.Pattern} seed {point.Seed}";

    // Runs the workload again with an I/O error at the operation, or a cancellation just before it, and checks the
    // engine, the files a power loss would leave at that moment, and the next open, as D5 and D13 say.
    public async Task FailAsync(int operation, bool cancel)
    {
        FaultFileSystem fs = FaultDatabase.Copy(_start.Files);
        using var source = new CancellationTokenSource();
        if (_fault is { } own)
            fs.Fail(own, FaultKind.IoError);
        if (cancel)
            fs.CancelAt(operation, source);
        else
            fs.Fail(operation, FaultKind.IoError);
        var run = new FaultRun(fs, _start.Image, _options, source.Token);
        await run.ExecuteAsync(_workload, stopAt: operation);
        fs.ClearFaults();
        FaultStep step = Steps[run.Failure is null ? run.Steps.Count - 1 : run.Steps.Count];
        string where = $"{(cancel ? "cancellation" : "I/O error")} at {Describe(step, operation)}";
        Assert.True(operation >= step.Start && operation < step.End, $"{where}: ended in another step: {run.Failure}");

        bool unknown = false;
        bool refusing = run.Db?.Engine.Storage.IsFailed ?? false;
        if (run.Failure is null)
        {
            Assert.True(run.Steps[^1].After.AsSpan().SequenceEqual(step.After), $"{where}: returned without its change");
            Assert.False(refusing, where);
            // An error the call survives is one the engine works around, and says so; the step that a workload's own fault
            // ends survives any error.
            bool expected = cancel || (_fault is not null && step == Steps[1]);
            Assert.True(expected || run.Warnings.Count > 0, $"{where}: passed over in silence");
        }
        else if (run.Failure is DatabaseConnectionException error && !cancel)
        {
            unknown = error.OutcomeUnknown;
            Assert.False(error.IsTransient, where);
            Assert.IsType<IOException>(error.InnerException);
            Assert.True(refusing || !unknown, $"{where}: works on after an unknown outcome");
        }
        else
        {
            Assert.True(cancel && run.Failure is OperationCanceledException, $"{where}: {run.Failure}");
            // The rollback after the cancellation may meet the workload's own fault.
            Assert.False(refusing && _fault is null, $"{where}: refuses calls");
        }

        byte[][] allowed =
            run.Failure is null ? [step.After]
            : unknown ? [step.Before, step.After]
            : [step.Before];
        foreach (LossPattern pattern in (LossPattern[])[LossPattern.DropUnsynced, LossPattern.Seeded])
        {
            FaultFileSystem crashed = fs.Crash(fs.Operations, pattern, seed: operation, inFlightFrom: step.Start);
            await AssertReopensAsync(crashed, allowed, $"{where}, then a power loss ({pattern})");
        }
        if (run.Db is { } db)
        {
            if (refusing)
            {
                await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginReadAsync(None));
                await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.BeginWriteAsync(None));
                await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await db.CheckpointAsync(None));
                int logged = fs.Trace.Count;
                await run.CloseAsync();
                Assert.True(fs.Trace.Count == logged, $"{where}: a refusing engine wrote at its close");
            }
            else
            {
                byte[] live = await ImageAsync(db);
                Assert.True(live.AsSpan().SequenceEqual(allowed[0]), $"{where}: the engine reads another state");
                await using (WriteTransaction next = await db.BeginWriteAsync(None))
                {
                    await next.SetHeaderFieldAsync(HeaderField.ApplicationId, 0x5EED, None);
                    await next.CommitAsync(None);
                }
                allowed = [await ImageAsync(db)];
                Assert.False(live.AsSpan().SequenceEqual(allowed[0]), where);
                await run.CloseAsync();
            }
        }
        await AssertReopensAsync(fs, allowed, $"{where}, then an open");
    }

    private async Task<byte[]> AssertReopensAsync(FaultFileSystem fs, byte[][] allowed, string where)
    {
        byte[] image;
        try
        {
            await using SqliteDatabase db = await SqliteDatabase.OpenAsync(fs, "db", _options, None);
            image = await ImageAsync(db);
        }
        catch (DatabaseException e)
        {
            throw new InvalidOperationException($"{where}: the open fails", e);
        }
        Assert.True(allowed.Any(state => state.AsSpan().SequenceEqual(image)), $"{where}: neither state{await Problems(image)}");
        Assert.True(fs.ReadFile("db").AsSpan().SequenceEqual(image), $"{where}: the closed file holds another state");
        return image;
    }

    private static async Task<string> Problems(byte[] image)
    {
        if (image.Length == 0)
            return ", an empty database";
        IntegrityReport report = await CheckAsync(image);
        return report.IsSound ? ", yet sound" : ": " + string.Join("; ", report.Problems.Take(5));
    }

    private static async Task<IntegrityReport> CheckAsync(byte[] image)
    {
        await using SqliteFixtures.Opened opened = await SqliteFixtures.OpenAsync(image);
        return await IntegrityCheck.RunAsync(opened.Store, FaultDatabase.Shapes, None);
    }

    private string Describe(FaultStep step, int at)
    {
        FaultFileSystem.FileOperation? op = _trace.FirstOrDefault(op => op.Index >= at && op.Index < step.End);
        string next = op is null ? "the end" : $"{(op.Index == at ? "" : "a read before ")}{Line(op)}";
        return $"{_workload.Name}, {_mode.Name}, step '{step.Name}', operation {at} of {step.Start}-{step.End} ({next})";
    }
}

// A power loss just before operation At, which lies in the step or is its end.
internal sealed record CrashPoint(FaultStep Step, int At, LossPattern Pattern, int Seed);

internal sealed record CrashCount(int Points, IReadOnlyList<int> Exempt);
