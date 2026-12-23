using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Speed;

// D14's two measures against the reference sqlite3 on the same files: 10,000 inserts in one transaction, commit
// included, and a 100,000-row scan reading each record. Each side runs on a fresh open (the engine) or a fresh process
// (sqlite3), so neither starts with a warm page cache, and both write in TRUNCATE mode, the engine's default (sqlite3
// keeps a rollback journal mode only for its session); the times are medians of seven runs after warm-up runs. The test
// reports the times and their ratio; D14's 1.5x bar is judged from them, not asserted, since a shared host's noise
// would make the assertion flaky.
[Trait("Category", "Timing")]
public sealed class SpeedTests : IDisposable
{
    private const int Warmups = 5;
    private static readonly TimeSpan WarmupTime = TimeSpan.FromSeconds(3);
    private const int Runs = 7;
    private const string Schema = "CREATE TABLE t(a INTEGER PRIMARY KEY, b TEXT, c INTEGER);";
    private const string Scan = "SELECT sum(length(b)) + sum(c) FROM t;";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DatabaseLimits Limits = new();

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-speed-" + Guid.NewGuid().ToString("N"));

    public SpeedTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Ten_thousand_inserts_in_one_transaction()
    {
        string executable = Prepare();
        string template = Path.Combine(_folder, "empty.db");
        Run(executable, template, Schema);
        string path = Path.Combine(_folder, "insert.db");

        double engine = await MedianAsync(
            async () =>
            {
                Fresh(template, path);
                await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, new SqliteEngineOptions(), None);
                long start = Stopwatch.GetTimestamp();
                await using WriteTransaction tx = await db.BeginWriteAsync(None);
                BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 2, None);
                for (long x = 1; x <= 10_000; x++)
                    await cursor.InsertAsync(x, Row(x), None);
                await tx.CommitAsync(None);
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            },
            jit: true
        );
        double reference = await MedianAsync(
            () =>
            {
                Fresh(template, path);
                string output = Run(
                    executable,
                    path,
                    "PRAGMA journal_mode=TRUNCATE;",
                    ".timer on",
                    "WITH RECURSIVE s(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM s WHERE x < 10000) "
                        + "INSERT INTO t SELECT x, printf('value %08d', x), x * 7 FROM s;"
                );
                return Task.FromResult(RealMilliseconds(output));
            },
            jit: false
        );

        Assert.Equal("10000", Run(executable, path, "PRAGMA integrity_check; SELECT count(*) FROM t;").Split('\n')[^1]);
        Report("10,000 inserts", engine, reference);
    }

    [Fact]
    public async Task A_scan_of_one_hundred_thousand_rows()
    {
        string executable = Prepare();
        string path = Path.Combine(_folder, "scan.db");
        Run(
            executable,
            path,
            Schema
                + "WITH RECURSIVE s(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM s WHERE x < 100000) "
                + "INSERT INTO t SELECT x, printf('value %08d', x), x * 7 FROM s;"
        );
        string expected = Run(executable, path, Scan);
        long sum = 0;

        double engine = await MedianAsync(
            async () =>
            {
                await using SqliteDatabase db = await SqliteDatabase.OpenAsync(path, new SqliteEngineOptions(), None);
                long start = Stopwatch.GetTimestamp();
                using ReadTransaction tx = await db.BeginReadAsync(None);
                BTreeCursor cursor = await BTreeCursor.OpenAsync(tx, 2, None);
                sum = 0;
                for (bool more = await cursor.FirstAsync(None); more; more = await cursor.NextAsync(None))
                {
                    RecordView record = await cursor.ReadRecordAsync(None);
                    sum += record.Bytes(1).Length + record.GetInt64(2);
                }
                return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            },
            jit: true
        );
        double reference = await MedianAsync(
            () => Task.FromResult(RealMilliseconds(Run(executable, path, ".timer on", Scan))),
            jit: false
        );

        Assert.Equal(expected, sum.ToString(CultureInfo.InvariantCulture));
        Report("100,000-row scan", engine, reference);
    }

    private static string Prepare()
    {
        string executable = ReferenceSqlite.Executable;
        Assert.SkipWhen(
            typeof(SqliteDatabase).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "D14 is measured on a Release build; this is a Debug build."
        );
        return executable;
    }

    private static byte[] Row(long x) =>
        RecordWriter.Write(
            [
                SqliteValue.Null,
                SqliteValue.Text(Encoding.UTF8.GetBytes("value " + x.ToString("D8", CultureInfo.InvariantCulture))),
                SqliteValue.FromInt64(x * 7),
            ],
            4,
            Limits
        );

    // The engine's runs warm up for WarmupTime first: tiered compilation reaches its optimized code only after about a
    // second of runs, and a measure taken earlier times the unoptimized code (measured: 30 ms a scan before, 5 ms after).
    private static async Task<double> MedianAsync(Func<Task<double>> run, bool jit)
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < Warmups || (jit && Stopwatch.GetElapsedTime(start) < WarmupTime); i++)
            await run();
        var times = new double[Runs];
        for (int i = 0; i < Runs; i++)
            times[i] = await run();
        Array.Sort(times);
        return times[Runs / 2];
    }

    private static void Fresh(string template, string path)
    {
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
            File.Delete(file);
        File.Copy(template, path);
    }

    private static string Run(string executable, string database, params string[] commands)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("-bail");
        info.ArgumentList.Add(database);
        foreach (string command in commands)
            info.ArgumentList.Add(command);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("sqlite3 did not start");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30_000), "sqlite3 did not exit within 30 s");
        Assert.True(process.ExitCode == 0, error.Result);
        return output.Result.Trim();
    }

    // sqlite3's ".timer on" line: "Run Time: real 0.004670 user ... sys ...".
    private static double RealMilliseconds(string output)
    {
        string line = output.Split('\n').Single(l => l.StartsWith("Run Time: real ", StringComparison.Ordinal));
        string seconds = line["Run Time: real ".Length..].Split(' ')[0];
        return double.Parse(seconds, CultureInfo.InvariantCulture) * 1000;
    }

    private static void Report(string measure, double engine, double reference) =>
        TestContext.Current.TestOutputHelper!.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"D14 {measure}: engine {engine:F1} ms, sqlite3 {reference:F1} ms, ratio {engine / reference:F2}x"
            )
        );
}
