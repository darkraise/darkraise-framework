using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Inference;

public sealed class InferenceFuzzTargetTests
{
    private const string Files = "inference-files";
    private const string Texts = "inference-text";

    public static TheoryData<string, string> Seeds
    {
        get
        {
            TheoryData<string, string> seeds = [];
            foreach (string id in new[] { Files, Texts })
            {
                foreach (string path in Directory.GetFiles(Store(id)).Order(StringComparer.Ordinal))
                    seeds.Add(id, Path.GetFileName(path));
            }

            return seeds;
        }
    }

    [Theory]
    [InlineData(Files, "src/Darkraise/Inference/Files")]
    [InlineData(Texts, "src/Darkraise/Inference/Templates")]
    public void The_target_is_registered_with_its_sources_and_dictionary(string id, string source)
    {
        FuzzTarget? target = FuzzTargets.Find(id);

        Assert.NotNull(target);
        Assert.Equal("Darkraise.Inference", target.InstrumentPrefixes[0]);
        Assert.Equal(id + ".dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains(source, target.SourcePaths);
        Assert.NotNull(target.Expected);
        Assert.False(target.Expected(new InvalidDataException("No reader of the engine throws this.")));
    }

    [Fact]
    public void The_seeds_are_those_of_the_targets()
    {
        foreach (
            (string id, Dictionary<string, byte[]> seeds) in new[]
            {
                (Files, InferenceFilesTarget.Seeds()),
                (Texts, InferenceTextTarget.Seeds()),
            }
        )
        {
            Assert.Equal(
                seeds.Keys.Order(StringComparer.Ordinal),
                Directory.GetFiles(Store(id)).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)
            );
            Assert.All(seeds, seed => Assert.Equal(seed.Value, File.ReadAllBytes(Path.Combine(Store(id), seed.Key))));
        }
    }

    [Fact]
    public void Each_later_form_takes_one_selector_and_the_others_keep_theirs()
    {
        for (int selector = 0; selector <= byte.MaxValue; selector++)
        {
            Assert.Equal(selector == 12 ? 12 : selector % 12, (int)InferenceFilesTarget.FormOf((byte)selector));
            Assert.Equal(selector is > 8 and < 14 ? selector : selector % 9, (int)InferenceTextTarget.FormOf((byte)selector));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_is_read_and_passes_damaged(string id, string name)
    {
        byte[] seed = File.ReadAllBytes(Path.Combine(Store(id), name));
        // One that is refused shows nothing of what comes after the reader.
        Assert.Null(AssertPasses(id, seed, name).Message);
        var random = new Random(2027);
        for (int i = 0; i < 40; i++)
        {
            byte[] damaged = [.. seed];
            int at = random.Next(1, seed.Length);
            damaged[at] = damaged[random.Next(1, seed.Length)];
            AssertPasses(id, damaged, $"{name}, change {i}, byte {at} set to {damaged[at]}");
        }

        AssertPasses(id, seed[..(seed.Length / 2)], $"{name}, its first half");
    }

    private static FuzzVerdict AssertPasses(string id, byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find(id)!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}\n{verdict.StackTrace}");
        return verdict;
    }

    private static string Store(string id) => VerificationAssets.Path($"fuzz/{id}/seeds");
}
