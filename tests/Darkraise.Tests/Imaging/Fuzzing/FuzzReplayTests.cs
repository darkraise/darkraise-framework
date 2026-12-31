using System.Reflection;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// A process-fatal repro that regresses ends the test process instead of failing its row. xUnit runs the rows of one class one
// after the other, so the inputs are dealt out to PartCount classes, which run side by side.
[Trait("Category", "Fuzz")]
public sealed class FuzzReplayTests
{
    internal const int PartCount = 4;

    private static readonly string[] Parts = ["corpus", "repros"];

    public static IEnumerable<TheoryDataRow<string>> CommittedInputs() =>
        CommittedInputs(VerificationAssets.Path("fuzz"), FuzzTargets.All.Where(t => !t.SelfTest));

    internal static IEnumerable<TheoryDataRow<string>> CommittedInputs(string storeRoot, IEnumerable<FuzzTarget> targets)
    {
        foreach (FuzzTarget target in targets)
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

    public static IEnumerable<TheoryDataRow<string>> InputsOfPart(int part) =>
        CommittedInputs().Where((_, index) => index % PartCount == part);

    [Theory]
    [MemberData(nameof(InputsOfPart), 0)]
    public void Committed_inputs_pass(string input) => Replay(VerificationAssets.Path("fuzz"), input);

    // A class without a part, or two with the same one, would leave committed inputs out without a failure.
    [Fact]
    public void Every_committed_input_is_in_one_part_and_every_part_has_one_class()
    {
        string[] dealt = [.. Enumerable.Range(0, PartCount).SelectMany(InputsOfPart).Select(row => row.Data)];
        Assert.Equal(
            CommittedInputs().Select(row => row.Data).Order(StringComparer.Ordinal),
            dealt.Order(StringComparer.Ordinal)
        );

        Type[] classes =
        [
            typeof(FuzzReplayTests),
            typeof(FuzzReplayPart1Tests),
            typeof(FuzzReplayPart2Tests),
            typeof(FuzzReplayPart3Tests),
        ];
        int[] parts =
        [
            .. classes.Select(type =>
            {
                MethodInfo theory = type.GetMethod(nameof(Committed_inputs_pass))!;
                Assert.NotNull(theory.GetCustomAttribute<TheoryAttribute>());
                MemberDataAttribute data = theory.GetCustomAttribute<MemberDataAttribute>()!;
                Assert.Equal(nameof(InputsOfPart), data.MemberName);
                return Assert.IsType<int>(Assert.Single(data.Arguments));
            }),
        ];
        Assert.Equal(Enumerable.Range(0, PartCount), parts);
    }

    internal static void Replay(string storeRoot, string input)
    {
        string id = input.Split('/')[0];
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no target {id}");
        byte[] bytes = File.ReadAllBytes(Path.Combine(storeRoot, input));

        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, bytes, FuzzOracle.TheoryDeadline);

        Assert.True(
            verdict.Kind == FuzzKind.Pass,
            $"{verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
        );
    }
}

[Trait("Category", "Fuzz")]
public sealed class FuzzReplayPart1Tests
{
    [Theory]
    [MemberData(nameof(FuzzReplayTests.InputsOfPart), 1, MemberType = typeof(FuzzReplayTests))]
    public void Committed_inputs_pass(string input) => FuzzReplayTests.Replay(VerificationAssets.Path("fuzz"), input);
}

[Trait("Category", "Fuzz")]
public sealed class FuzzReplayPart2Tests
{
    [Theory]
    [MemberData(nameof(FuzzReplayTests.InputsOfPart), 2, MemberType = typeof(FuzzReplayTests))]
    public void Committed_inputs_pass(string input) => FuzzReplayTests.Replay(VerificationAssets.Path("fuzz"), input);
}

[Trait("Category", "Fuzz")]
public sealed class FuzzReplayPart3Tests
{
    [Theory]
    [MemberData(nameof(FuzzReplayTests.InputsOfPart), 3, MemberType = typeof(FuzzReplayTests))]
    public void Committed_inputs_pass(string input) => FuzzReplayTests.Replay(VerificationAssets.Path("fuzz"), input);
}
