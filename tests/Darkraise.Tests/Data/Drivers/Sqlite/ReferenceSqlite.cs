using System.Diagnostics;

namespace Darkraise.Tests.Data.Drivers.Sqlite;

// The pinned reference sqlite3 that DARKRAISE_SQLITE3 names (python3 tools/data/sqlite_reference.py fetch). Unset, a
// test that needs it skips; set to a missing or failing tool, it fails.
internal static class ReferenceSqlite
{
    public const string Variable = "DARKRAISE_SQLITE3";
    public const string Category = "SqliteReference";

    private const int TimeoutMilliseconds = 30_000;

    private static readonly Lazy<string> Checked = new(() =>
    {
        string path = Environment.GetEnvironmentVariable(Variable)!;
        Assert.True(File.Exists(path), $"{Variable} names no file: {path}");
        Result version = RunArguments(path, ["--version"]);
        Assert.True(version.ExitCode == 0, $"{Variable} does not run: {version.Error}");
        return path;
    });

    public static string Executable
    {
        get
        {
            Assert.SkipWhen(
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)),
                $"{Variable} is not set (python3 tools/data/sqlite_reference.py fetch)"
            );
            return Checked.Value;
        }
    }

    public static Result Run(string database, string sql) => RunArguments(Executable, ["-bail", database, sql]);

    // A sqlite3 process that ran the statements and waits on its standard input, holding what they took, until disposed.
    public static Held Hold(string database, string sql)
    {
        var info = Info(Executable, ["-bail", database]);
        info.RedirectStandardInput = true;
        var process = Process.Start(info) ?? throw new InvalidOperationException("sqlite3 did not start");
        var held = new Held(process);
        process.StandardInput.WriteLine(sql);
        process.StandardInput.WriteLine(".print held");
        process.StandardInput.Flush();
        held.WaitForMarker();
        return held;
    }

    // Creates a database holding table t with one row.
    public static void Create(string database)
    {
        Result result = Run(database, "CREATE TABLE t(x); INSERT INTO t VALUES (1);");
        Assert.True(result.ExitCode == 0, result.Error);
    }

    private static Result RunArguments(string executable, string[] arguments)
    {
        using var process =
            Process.Start(Info(executable, arguments)) ?? throw new InvalidOperationException("sqlite3 did not start");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeoutMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("sqlite3 did not exit within 30 s");
        }
        return new Result(process.ExitCode, output.Result.Trim(), error.Result.Trim());
    }

    private static ProcessStartInfo Info(string executable, string[] arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    public sealed record Result(int ExitCode, string Output, string Error)
    {
        public bool IsLocked => ExitCode != 0 && Error.Contains("database is locked", StringComparison.Ordinal);
    }

    public sealed class Held(Process process) : IDisposable
    {
        public void WaitForMarker()
        {
            while (true)
            {
                Task<string?> line = process.StandardOutput.ReadLineAsync();
                if (!line.Wait(TimeoutMilliseconds) || line.Result is null)
                {
                    string error = process.StandardError.ReadToEnd();
                    Dispose();
                    Assert.Fail("sqlite3 did not hold its transaction: " + error);
                }
                if (line.Result == "held")
                    return;
            }
        }

        public void Dispose()
        {
            try
            {
                process.StandardInput.WriteLine("COMMIT;");
                process.StandardInput.WriteLine(".quit");
                process.StandardInput.Flush();
            }
            catch (IOException) { }
            if (!process.WaitForExit(TimeoutMilliseconds))
                process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }
}
