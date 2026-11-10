namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim.Scml;
using Xunit.Sdk;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

public sealed class ScmlRuleCaseTests
{
    [Fact]
    public void A3_EveryRuleCaseCompilesToTheFramesTheRuleStates()
    {
        foreach (var rule in ScmlRuleCases.All())
        {
            try
            {
                var images = ImagesFor(rule.Project);
                if (rule.Refusal is not null)
                {
                    Assert.Equal(rule.Refusal, Refusal(() => Compile(rule.Project, images)));
                    continue;
                }
                rule.Check?.Invoke(Compile(rule.Project, images, composeOnly: true));
            }
            catch (Exception ex) when (ex is not XunitException || !ex.Message.StartsWith(rule.Name, StringComparison.Ordinal))
            {
                throw new XunitException($"{rule.Name}: {ex.Message}", ex);
            }
        }
    }

    [Fact]
    [Trait("Category", "Corpus")]
    public void A3_EveryRuleCaseAgreesWithScmlExe()
    {
        ScmlOracle.RequireCompiler();
        string temp = DstCorpus.TempDir("scml-rules");
        var failures = new List<string>();
        try
        {
            string compiler = ScmlOracle.CopyCompiler(temp);
            foreach (var rule in ScmlRuleCases.All())
            {
                string scml = ScmlParity.WriteProject(Path.Combine(temp, "in-" + rule.Name), rule.Project);
                string modDir = Directory.CreateDirectory(Path.Combine(temp, "out-" + rule.Name)).FullName;
                var run = ScmlOracle.Compile(compiler, scml, modDir, force: true, ignoreSelfDate: false);
                if (rule.Refusal is not null)
                {
                    if (run.ExitCode == 0 || !ScmlParity.SameCause(rule.Refusal, ScmlParity.OracleCause(run.Output)))
                        failures.Add(
                            $"{rule.Name}: scml.exe exit {run.ExitCode}, cause '{ScmlParity.OracleCause(run.Output)}', expected '{rule.Refusal}'"
                        );
                    continue;
                }
                if (run.ExitCode != 0 || run.ZipPath is null)
                {
                    failures.Add($"{rule.Name}: scml.exe refused: {run.Output}");
                    continue;
                }
                var ours = ScmlParity.CompileFile(scml, out var project);
                var klei = ScmlParity.ReadZip(run.ZipPath);
                var unnamed = project
                    .Entities.SelectMany(e => e.Animations)
                    .Where(a => a.Timelines.Any(t => string.IsNullOrEmpty(t.Name)))
                    .Select(a => ScmlLayerNames.Facing(a.Name).Name)
                    .ToHashSet();
                var diffs = ScmlParity.CompareAnim(ours.Anim, klei.Anim, klei.Build, unnamed, out _);
                diffs.AddRange(ScmlParity.CompareBuild(ours.Build, klei.Build));
                failures.AddRange(diffs.Take(5).Select(d => $"{rule.Name}: {d}"));
            }
        }
        finally
        {
            TryDelete(temp);
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    internal static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
