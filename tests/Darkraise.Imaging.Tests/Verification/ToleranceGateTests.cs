using System.Diagnostics;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

// D23: a tolerance row may loosen only with a new decisionRef. The baseline is the row set on
// origin/master; until this file first reaches origin/master there is none, and the gate passes
// with a notice (spec §3.4). A checkout without origin/master is broken, not passing.
public sealed class ToleranceGateTests
{
    private const string BaseRef = "origin/master";

    private const string TolerancesPath = "tests/Darkraise.Imaging.Tests/assets/verification/tolerances.json";

    [Fact]
    public void NoToleranceIsLoosenedWithoutANewDecision()
    {
        string root = RepositoryRoot();
        Assert.True(
            Git(root, "rev-parse", "--verify", "--quiet", BaseRef) is not null,
            $"{BaseRef} is not available; fetch it (a CI checkout needs fetch-depth: 0)."
        );
        string? baseline = Git(root, "show", $"{BaseRef}:{TolerancesPath}");
        if (baseline is null)
        {
            TestContext.Current.SendDiagnosticMessage($"No {TolerancesPath} on {BaseRef} yet; nothing to compare against.");
            return;
        }

        var offenders = ToleranceLoosening.Compare(baseline, File.ReadAllText(Path.Combine(root, TolerancesPath)));

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }

    private static string? Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(root);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var git = Process.Start(start)!;
        var error = git.StandardError.ReadToEndAsync();
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        _ = error.Result;
        return git.ExitCode == 0 ? output : null;
    }
}
