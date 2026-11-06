namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Diagnostics;

/// <summary>
/// Runs Klei's scml.exe on projects the tests copied, as the reference compiler. With KraneOracle the only place a test
/// may start a process. scml.exe only ever runs from a copy of its folder under the temp root. A missing compiler, or
/// one that cannot start, skips with "no-oracle" unless DARKRAISE_REQUIRE_ORACLE=1.
/// </summary>
internal static class ScmlOracle
{
    private const int DllNotFound = unchecked((int)0xC0000135);
    private static readonly object CopyLock = new();

    // Every run uses the one copy, and scml.exe stages build.xml and animation.xml in a temp folder beside it, so two
    // runs at once compile each other's files.
    private static readonly object RunLock = new();
    private static string? _copy;

    public static string RequireCompiler()
    {
        string folder = Environment.GetEnvironmentVariable("DARKRAISE_SCML_COMPILER") is { Length: > 0 } v
            ? v
            : "D:/Games Modding/DST/Tools/scml compiler";
        if (!File.Exists(Path.Combine(folder, "scml.exe")))
            NoOracle($"scml.exe not found at {folder}");
        return folder;
    }

    public static string CopyCompiler(string tempRoot)
    {
        lock (CopyLock)
        {
            if (_copy is not null && File.Exists(Path.Combine(_copy, "scml.exe")))
                return _copy;
            string source = RequireCompiler();
            // scml.exe stages its intermediate files in <its folder>/../../temp; the extra level keeps that inside this holder.
            string holder = Path.Combine(tempRoot, "scml-compiler-" + Guid.NewGuid().ToString("N")[..8]);
            string copy = Path.Combine(holder, "compiler");
            CopyDirectory(source, copy);
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    Directory.Delete(holder, recursive: true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
            _copy = copy;
            return copy;
        }
    }

    public static ScmlOracleRun Compile(string compilerCopy, string scmlPath, string modDir, bool force, bool ignoreSelfDate)
    {
        Directory.CreateDirectory(modDir);
        var psi = new ProcessStartInfo(Path.Combine(compilerCopy, "scml.exe"))
        {
            WorkingDirectory = modDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (force)
            psi.ArgumentList.Add("-f");
        if (ignoreSelfDate)
            psi.ArgumentList.Add("--ignore-self-date");
        psi.ArgumentList.Add(scmlPath);
        psi.ArgumentList.Add(modDir);
        lock (RunLock)
        {
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(600_000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("scml.exe did not finish within 600 s");
            }
            if (process.ExitCode == DllNotFound)
                NoOracle("scml.exe cannot start (a runtime DLL is missing)");
            // scml.exe draws progress bars with carriage returns.
            string output = (stdout.Result + "\n" + stderr.Result).Replace('\r', '\n');
            string zip = Path.Combine(modDir, "anim", Path.GetFileNameWithoutExtension(scmlPath) + ".zip");
            return new ScmlOracleRun(process.ExitCode, output, File.Exists(zip) ? zip : null);
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (string dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    private static void NoOracle(string reason)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_ORACLE") == "1")
            Assert.Fail($"no-oracle: {reason}");
        Assert.Skip($"no-oracle: {reason}");
    }
}

internal sealed record ScmlOracleRun(int ExitCode, string Output, string? ZipPath);
