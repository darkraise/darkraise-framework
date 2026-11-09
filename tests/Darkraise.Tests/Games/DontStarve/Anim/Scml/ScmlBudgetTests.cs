namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Diagnostics;
using Darkraise.Games.DontStarve.Anim.Scml;
using Xunit;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ScmlBudgetCollectionDefinition
{
    public const string Name = "ScmlBudget";
}

// Runs with nothing beside it: inside the parallel suite the import read 7159 ms against a limit measured on an idle
// machine, which measures the load rather than the code.
[Collection(ScmlBudgetCollectionDefinition.Name)]
public sealed class ScmlBudgetTests
{
    // The limit Step 3 sets: the slower of two measured runs of the import alone, times 1.25.
    private const int ImportBudgetMs = 1242;

    [Fact]
    [Trait("Category", "Corpus")]
    [Trait("Category", "Timing")]
    public void HertaImportStaysWithinItsBudget()
    {
        string? herta = ScmlCorpus.Projects().FirstOrDefault(p => Path.GetFileName(p) == "herta.scml");
        if (herta is null)
        {
            // The test script exits 0 on a skip, so a run that must measure fails instead.
            const string reason = "no-corpus: herta.scml is not in the SCML corpus";
            if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_CORPUS") == "1")
                Assert.Fail(reason);
            Assert.Skip(reason);
        }
        string temp = Directory.CreateTempSubdirectory("scmlbudget-").FullName;
        try
        {
            string copy = ScmlCorpus.CopyProject(herta, temp);
            string folder = Path.GetDirectoryName(copy)!;
            ScmlProject project;
            using (var stream = File.OpenRead(copy))
                project = ScmlReader.Read(stream, "herta.scml");
            byte[]? Read(string relative) =>
                ScmlImport.ImagePathRefusal("herta.scml", relative) is null && File.Exists(Path.Combine(folder, relative))
                    ? File.ReadAllBytes(Path.Combine(folder, relative))
                    : null;
            ScmlImport.Compile(project, "herta.scml", Read, null, new ScmlImportOptions(), CancellationToken.None);
            var times = new long[3];
            for (int i = 0; i < times.Length; i++)
            {
                var clock = Stopwatch.StartNew();
                ScmlImport.Compile(project, "herta.scml", Read, null, new ScmlImportOptions(), CancellationToken.None);
                times[i] = clock.ElapsedMilliseconds;
            }
            Array.Sort(times);
            Assert.True(
                times[1] <= ImportBudgetMs,
                $"herta.scml imported in {times[1]} ms, over the {ImportBudgetMs} ms budget."
            );
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
