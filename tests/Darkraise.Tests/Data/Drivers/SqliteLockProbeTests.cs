using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace Darkraise.Tests.Data.Drivers;

// A throwaway measurement for the SQLite storage plan (branch feat/data-sqlite-lock-probe, never merged): what
// FileStream.Lock does to native SQLite on this system. On Windows it fails on purpose so that the dispatch keeps the
// table: the assertion message, the test output in the TRX and test-results/core/sqlite-lock-probe.md.
[UnsupportedOSPlatform("macos")]
public sealed class SqliteLockProbeTests(ITestOutputHelper output)
{
    private const long Pending = 0x40000000;
    private const long Reserved = Pending + 1;
    private const long SharedFirst = Pending + 2;
    private const long SharedSize = 510;

    private const string NativeScript = """
        import sqlite3, sys
        path, op = sys.argv[1], sys.argv[2]
        try:
            if op == 'version':
                print('ok', sqlite3.sqlite_version, sys.version.split()[0])
                sys.exit(0)
            c = sqlite3.connect(path, timeout=0, isolation_level=None)
            if op == 'init':
                c.execute('create table if not exists t(x)')
                c.execute('insert into t values(1)')
                print('ok')
            elif op == 'read':
                print('ok', c.execute('select count(*) from t').fetchone()[0])
            elif op == 'write':
                c.execute('insert into t values(2)')
                print('ok')
            elif op in ('hold-read', 'hold-write'):
                c.execute('begin' if op == 'hold-read' else 'begin immediate')
                c.execute('select count(*) from t').fetchone()
                print('held', flush=True)
                sys.stdin.readline()
                c.execute('commit')
                print('released')
        except Exception as e:
            print('error', type(e).__name__, str(e).replace('\n', ' '))
        """;

    private readonly List<(string Row, string Result)> _rows = [];
    private string _dir = "";
    private string _script = "";
    private int _files;

    [Fact]
    public void Measure_file_locks_against_native_sqlite()
    {
        _dir = Path.Combine(Path.GetTempPath(), "sqlite-lock-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _script = Path.Combine(_dir, "native.py");
        File.WriteAllText(_script, NativeScript);
        try
        {
            Row("native SQLite and Python", Native("version", "-"));
            LocksOnOneHandle();
            SecondHandle();
            CopyWhileLocked();
            ShareModes();
            ReadOnlyHandle();
            NativeHoldsLocks();
        }
        finally
        {
            try
            {
                Directory.Delete(_dir, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        var table = new StringBuilder();
        table.AppendLine(
            System.Globalization.CultureInfo.InvariantCulture,
            $"| Step ({System.Runtime.InteropServices.RuntimeInformation.OSDescription}, .NET {Environment.Version}) | Result |"
        );
        table.AppendLine("|---|---|");
        foreach (var (row, result) in _rows)
            table.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"| {row} | {result.Replace("|", "/")} |");
        var text = table.ToString();
        output.WriteLine(text);
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (!string.IsNullOrEmpty(workspace))
        {
            var folder = Path.Combine(workspace, "test-results", "core");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "sqlite-lock-probe.md"), text);
        }
        if (OperatingSystem.IsWindows())
            Assert.Fail("SQLite lock probe (fails on purpose to keep the table)\n" + text);
    }

    // (a) The three ranges on one read-write handle, then the same three again on the same handle.
    private void LocksOnOneHandle()
    {
        var path = NewDatabase();
        using var handle = Open(path, FileAccess.ReadWrite, FileShare.ReadWrite);
        Row("a1 read-write handle (share ReadWrite) locks pending, reserved, shared range", LockAll(handle));
        Row("a2 native read / write while held", Natives(path));
        Row("a3 same handle locks the same three again", LockAll(handle));
        Row(
            "a4 same handle reads and writes page 1 while it holds the locks",
            Try(() =>
            {
                var page = new byte[100];
                handle.Position = 0;
                handle.ReadExactly(page);
                handle.Position = 0;
                handle.Write(page);
                handle.Flush(true);
            })
        );
        Row(
            "a5 same handle unlocks the shared range, then native read / write",
            Try(() => handle.Unlock(SharedFirst, SharedSize)) + "; " + Natives(path)
        );
        Row("a6 same handle locks the shared range again after the unlock", Try(() => handle.Lock(SharedFirst, SharedSize)));
    }

    // (b) A second handle in the same process: its locks on the held range, and what closing it does to the first's.
    private void SecondHandle()
    {
        var path = NewDatabase();
        using var first = Open(path, FileAccess.ReadWrite, FileShare.ReadWrite);
        Row("b1 first handle locks the three ranges", LockAll(first));
        using (var second = Open(path, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Row("b2 second handle (same process) locks the shared range", Try(() => second.Lock(SharedFirst, SharedSize)));
            Row("b3 second handle locks the pending byte", Try(() => second.Lock(Pending, 1)));
            Row(
                "b4 second handle reads page 1",
                Try(() =>
                {
                    second.Position = 0;
                    second.ReadExactly(new byte[100]);
                })
            );
        }
        Row("b5 second handle closed: native read / write", Natives(path));
        Row("b6 second handle closed: first handle locks the shared range again", Try(() => first.Lock(SharedFirst, SharedSize)));
    }

    // (c) File.Copy of a locked file smaller than 1 GiB.
    private void CopyWhileLocked()
    {
        var path = NewDatabase();
        using var handle = Open(path, FileAccess.ReadWrite, FileShare.ReadWrite);
        Row("c1 handle locks the three ranges", LockAll(handle));
        Row("c2 File.Copy of the locked file (under 1 GiB)", Try(() => File.Copy(path, path + ".copy", overwrite: true)));
        Row("c3 after the copy: native read / write", Natives(path));
        Row("c4 after the copy: same handle locks the shared range again", Try(() => handle.Lock(SharedFirst, SharedSize)));
    }

    // (d) The share mode native SQLite needs while the engine-style handle holds its locks.
    private void ShareModes()
    {
        foreach (var share in new[] { FileShare.ReadWrite, FileShare.Read, FileShare.None })
        {
            var path = NewDatabase();
            FileStream handle;
            try
            {
                handle = Open(path, FileAccess.ReadWrite, share);
            }
            catch (Exception ex)
            {
                Row($"d share {share}: open", Describe(ex));
                continue;
            }
            using (handle)
            {
                Row($"d share {share}: native read / write, no lock held", Natives(path));
                Row($"d share {share}: lock the three ranges", LockAll(handle));
                Row($"d share {share}: native read / write while locked", Natives(path));
            }
        }
    }

    // (e) A read-only handle's lock.
    private void ReadOnlyHandle()
    {
        var path = NewDatabase();
        using (var handle = Open(path, FileAccess.Read, FileShare.ReadWrite))
        {
            Row("e1 read-only handle locks the shared range", Try(() => handle.Lock(SharedFirst, SharedSize)));
            Row("e2 native read / write while the read-only handle holds the shared range", Natives(path));
            Row(
                "e3 read-only handle locks pending and reserved",
                Try(() =>
                {
                    handle.Lock(Pending, 1);
                    handle.Lock(Reserved, 1);
                })
            );
            Row("e4 native read / write while it holds all three", Natives(path));
        }
        path = NewDatabase();
        using var one = Open(path, FileAccess.Read, FileShare.ReadWrite);
        Row("e5 read-only handle A locks the shared range", Try(() => one.Lock(SharedFirst, SharedSize)));
        using var two = Open(path, FileAccess.Read, FileShare.ReadWrite);
        Row("e6 read-only handle B (same process) locks the same range", Try(() => two.Lock(SharedFirst, SharedSize)));
    }

    // (f) Our locks while a native process holds a read transaction, then a write transaction (RESERVED).
    private void NativeHoldsLocks()
    {
        foreach (var op in new[] { "hold-read", "hold-write" })
        {
            var path = NewDatabase();
            using var native = StartNative(op, path, out var started);
            Row($"f {op}: native process", started);
            if (!started.StartsWith("held", StringComparison.Ordinal))
                continue;
            foreach (var share in new[] { FileShare.ReadWrite, FileShare.None })
            {
                FileStream handle;
                try
                {
                    handle = Open(path, FileAccess.ReadWrite, share);
                }
                catch (Exception ex)
                {
                    Row($"f {op}: open read-write, share {share}", Describe(ex));
                    continue;
                }
                using (handle)
                {
                    Row($"f {op}: share {share}: lock shared range", Try(() => handle.Lock(SharedFirst, SharedSize)));
                    Row($"f {op}: share {share}: lock reserved byte", Try(() => handle.Lock(Reserved, 1)));
                    Row($"f {op}: share {share}: lock pending byte", Try(() => handle.Lock(Pending, 1)));
                }
            }
            using (var ro = Open(path, FileAccess.Read, FileShare.ReadWrite))
                Row($"f {op}: read-only handle locks the shared range", Try(() => ro.Lock(SharedFirst, SharedSize)));
            native.StandardInput.WriteLine();
            native.StandardInput.Flush();
            Row($"f {op}: native commits after release", ReadLine(native, 30_000));
            if (!native.WaitForExit(30_000))
                native.Kill(entireProcessTree: true);
        }
    }

    private string NewDatabase()
    {
        var path = Path.Combine(_dir, $"db{++_files}.sqlite");
        var init = Native("init", path);
        if (init != "ok")
            throw new InvalidOperationException("native init failed: " + init);
        return path;
    }

    private static FileStream Open(string path, FileAccess access, FileShare share) =>
        new(path, FileMode.Open, access, share, bufferSize: 0);

    private static string LockAll(FileStream handle) =>
        $"pending {Try(() => handle.Lock(Pending, 1))}; reserved {Try(() => handle.Lock(Reserved, 1))}; shared {Try(() => handle.Lock(SharedFirst, SharedSize))}";

    private string Natives(string path) => $"read: {Native("read", path)}; write: {Native("write", path)}";

    private string Native(string op, string path)
    {
        using var process = Process.Start(Info(op, path)) ?? throw new InvalidOperationException("python did not start");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30_000))
        {
            process.Kill(entireProcessTree: true);
            return "timed out";
        }
        return text.Trim().ReplaceLineEndings(" ");
    }

    private Process StartNative(string op, string path, out string first)
    {
        var info = Info(op, path);
        info.RedirectStandardInput = true;
        var process = Process.Start(info) ?? throw new InvalidOperationException("python did not start");
        first = ReadLine(process, 30_000);
        return process;
    }

    private static string ReadLine(Process process, int milliseconds)
    {
        var line = process.StandardOutput.ReadLineAsync();
        return line.Wait(milliseconds) ? line.Result ?? "(end of output)" : "timed out";
    }

    private ProcessStartInfo Info(string op, string path)
    {
        var info = new ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(_script);
        info.ArgumentList.Add(path);
        info.ArgumentList.Add(op);
        return info;
    }

    private static string Try(Action action)
    {
        try
        {
            action();
            return "ok";
        }
        catch (Exception ex)
        {
            return Describe(ex);
        }
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message.ReplaceLineEndings(" ")}";

    private void Row(string row, string result) => _rows.Add((row, result));
}
