namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Diagnostics;

/// <summary>
/// Runs krane (ktools 4.4.4) on files the tests wrote, as an independent reader. The only place a test may start a
/// process. A missing krane, or one that cannot start, skips with "no-oracle" unless DARKRAISE_REQUIRE_ORACLE=1.
/// </summary>
internal static class KraneOracle
{
    private const int DllNotFound = unchecked((int)0xC0000135);

    public static string RequireKrane()
    {
        string path = Environment.GetEnvironmentVariable("DARKRAISE_KRANE") is { Length: > 0 } v
            ? v
            : @"D:\Games Modding\DST\Tools\ktools-4.4.4\krane.exe";
        if (!File.Exists(path))
            NoOracle($"krane not found at {path}");
        return path;
    }

    public static (int ExitCode, string Output) Run(string krane, string zip, string outDir, string? companionZip = null)
    {
        // The temp folder is the working directory so krane never writes beside itself; its DLLs load from its own folder.
        var psi = new ProcessStartInfo(krane)
        {
            WorkingDirectory = Path.GetDirectoryName(outDir)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // krane reads build.bin and anim.bin from a directory and finds the atlases beside them; it does not open zips.
        string inDir = Path.Combine(Path.GetDirectoryName(outDir)!, "in");
        // An anim-only zip renders through the companion's build.bin and pages, extracted first.
        if (companionZip is not null)
            System.IO.Compression.ZipFile.ExtractToDirectory(companionZip, inDir);
        System.IO.Compression.ZipFile.ExtractToDirectory(zip, inDir, overwriteFiles: true);
        psi.ArgumentList.Add(inDir);
        psi.ArgumentList.Add(outDir);
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("krane did not finish within 120 s");
        }
        if (process.ExitCode == DllNotFound)
            NoOracle("krane cannot start: VCOMP120.DLL is missing (install the Visual C++ 2013 x86 redistributable)");
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private static void NoOracle(string reason)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_ORACLE") == "1")
            Assert.Fail($"no-oracle: {reason}");
        Assert.Skip($"no-oracle: {reason}");
    }
}
