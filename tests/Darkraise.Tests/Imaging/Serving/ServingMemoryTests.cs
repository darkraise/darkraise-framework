using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

// A8: every case of the serving corpus, served under the smallest budget that does not refuse it, peaks within it.
// Its probe child processes run alone, as MemoryProbeTests' do, to keep the capped core run within its memory.
[Collection(ServingMemoryGroup.Name)]
[Trait("Category", "Conformance")]
public sealed class ServingMemoryTests
{
    private const long MiB = 1024 * 1024;

    public static IEnumerable<TheoryDataRow<string>> Cases() => ServingConformanceTests.Cases();

    [Theory]
    [MemberData(nameof(Cases))]
    public void Peak_within_budget(string id)
    {
        ServingCase row = ServingCorpus.Case(id);
        ServingCorpus.SkipOrFail(row.Source);
        string path = ServingCorpus.Path(row.Source);
        byte[] file = File.ReadAllBytes(path);

        long budget = SmallestBudget(row, file);
        var request = new JsonObject
        {
            ["outputs"] = new JsonArray([.. row.Outputs.Select(o => o.DeepClone())]),
            ["budget"] = budget,
        };
        MemoryProbeResult result = MemoryProbeRunner.Run("serve", "--source", path, "--request", request.ToJsonString());

        Assert.Equal("ok", result.Outcome);
        Assert.Equal(budget, result.Budget);
        Assert.True(result.Peak <= budget, $"{id}: the peak of {result.Peak} bytes is above the budget of {budget} bytes");
    }

    // Halves the default 256 MiB until the serve is refused, then bisects between the refused and the accepted budget
    // to 1 MiB. The search serves in this process; only the budget it finds is measured.
    private static long SmallestBudget(ServingCase row, byte[] file)
    {
        long accepted = 256 * MiB;
        Assert.True(Accepts(row, file, accepted), $"{row.Id} is refused under the default budget");
        long refused = 0;
        while (accepted > MiB)
        {
            long half = accepted / 2;
            if (!Accepts(row, file, half))
            {
                refused = half;
                break;
            }
            accepted = half;
        }
        while (refused > 0 && accepted - refused > MiB)
        {
            long middle = refused + (((accepted - refused) / MiB / 2) * MiB);
            if (Accepts(row, file, middle))
                accepted = middle;
            else
                refused = middle;
        }
        return accepted;
    }

    private static bool Accepts(ServingCase row, byte[] file, long budget)
    {
        try
        {
            ImageServer.Serve(
                ByteSource.FromMemory(file),
                row.Request([.. row.Outputs.Select(_ => Stream.Null)], budget),
                CodecRegistry.CreateDefault(),
                TestContext.Current.CancellationToken
            );
            return true;
        }
        catch (ImageLimitExceededException)
        {
            return false;
        }
    }
}
