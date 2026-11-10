namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

/// <summary>
/// Runs the syntax check on every .lua in the configured install's scripts.zip and fails on any file it reports (an
/// ErrorStatement or an unfinished long bracket). Runs only when DARKRAISE_DST_INSTALL names a Don't Starve Together
/// install; the report also goes to %TEMP%\dst-corpus-sweep.txt, because a passing run prints nothing.
/// </summary>
public class DstCorpusSweepTests(ITestOutputHelper output)
{
    // Files proven not to be Lua 5.1, each with the construct and line that proves it. Nothing else may be listed.
    private static readonly Dictionary<string, string> NotLua51 = new(StringComparer.Ordinal)
    {
        ["nis/xbnyn"] = "precompiled Lua 5.1 bytecode (ESC 'Lua' 0x51 header) at line 1",
    };

    [Fact]
    public void A15_EveryCorpusFile_PassesTheSyntaxCheck()
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_DST_INSTALL") is not { Length: > 0 } install)
            return;
        var source = DstScriptSource.Find(install);
        Assert.NotNull(source);
        var clock = Stopwatch.StartNew();
        var failing = new List<string>();
        int files = 0;
        foreach (var file in source.ReadAll())
        {
            files++;
            var problems = LuaSyntaxCheck.Check(LuaParsedText.Parse(file.Text));
            if (problems.Count > 0 && !NotLua51.ContainsKey(file.ModulePath))
            {
                var first = problems[0];
                failing.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{file.ModulePath}.lua:{first.Line + 1}:{first.StartColumn + 1}: {first.Message}"
                    )
                );
            }
        }
        clock.Stop();
        var report = new StringBuilder();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"source={source.Path} files={files} skipped={source.SkippedEntries} parseMs={clock.ElapsedMilliseconds}"
        );
        report.AppendLine(CultureInfo.InvariantCulture, $"errorFiles={failing.Count} allowlisted={NotLua51.Count}");
        foreach (string line in failing)
            report.AppendLine(line);
        output.WriteLine(report.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "dst-corpus-sweep.txt"), report.ToString());
        Assert.True(files > 3000, $"only {files} scripts were read from {source.Path}");
        Assert.Equal(0, source.SkippedEntries);
        Assert.True(failing.Count == 0, report.ToString());
    }
}
