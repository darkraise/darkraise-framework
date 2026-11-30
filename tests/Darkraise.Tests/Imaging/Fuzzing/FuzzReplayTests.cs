using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// A process-fatal repro that regresses ends the test process instead of failing its row.
[Trait("Category", "Fuzz")]
public sealed class FuzzReplayTests
{
    private static readonly string[] Parts = ["corpus", "repros"];

    public static IEnumerable<TheoryDataRow<string>> CommittedInputs()
    {
        string storeRoot = VerificationAssets.Path("fuzz");
        foreach (FuzzTarget target in FuzzTargets.All.Where(t => !t.SelfTest))
        {
            var rows = new List<TheoryDataRow<string>>();
            foreach (string part in Parts)
            {
                string directory = Path.Combine(storeRoot, target.Id, part);
                if (!Directory.Exists(directory))
                    continue;
                foreach (
                    string name in Directory
                        .EnumerateFiles(directory)
                        .Select(Path.GetFileName)
                        .OfType<string>()
                        .Where(name => !name.StartsWith('.'))
                        .Order(StringComparer.Ordinal)
                )
                {
                    rows.Add(new TheoryDataRow<string>($"{target.Id}/{part}/{name}"));
                }
            }
            if (rows.Count == 0)
                rows.Add(new TheoryDataRow<string>(target.Id) { Skip = "no committed inputs" });
            foreach (TheoryDataRow<string> row in rows)
                yield return row;
        }
    }

    [Theory]
    [MemberData(nameof(CommittedInputs))]
    public void Committed_inputs_pass(string input)
    {
        string id = input.Split('/')[0];
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no target {id}");
        byte[] bytes = File.ReadAllBytes(VerificationAssets.Path(Path.Combine("fuzz", input)));

        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, bytes, FuzzOracle.TheoryDeadline);

        Assert.True(
            verdict.Kind == FuzzKind.Pass,
            $"{verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
        );
    }
}
