using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class FuzzStoreTests
{
    private const long CorpusCap = 8 * 1024 * 1024;

    private static readonly string[] Requirements = ["R3", "R11"];

    // The data drivers' targets cover the data programme's R4 (untrusted server input), not the codecs' requirements.
    private static readonly string[] DataRequirements = ["R4"];

    // The game format targets cover the framework improvement programme's R68.
    private static readonly string[] GamesRequirements = ["R68"];

    // The Remote module's targets cover the Remote programme's R4 (what a server, a proxy, an agent or a file may send).
    private static readonly string[] RemoteRequirements = ["R4"];

    private static string[] RequirementsOf(FuzzTarget target) =>
        target.Id.StartsWith("data-", StringComparison.Ordinal) ? DataRequirements
        : target.Id.StartsWith("games-", StringComparison.Ordinal) ? GamesRequirements
        : target.Id.StartsWith("remote-", StringComparison.Ordinal) ? RemoteRequirements
        : Requirements;

    /// <summary>One problem per broken part of a target's store, or none when the store is complete.</summary>
    internal static IReadOnlyList<string> CheckStore(
        string storeRoot,
        string repositoryRoot,
        IReadOnlyCollection<string> registeredAssetIds,
        FuzzTarget target
    )
    {
        var problems = new List<string>();
        string store = Path.Combine(storeRoot, target.Id);
        if (!Directory.Exists(store))
        {
            problems.Add($"{target.Id}: no store directory at {store}");
        }
        else
        {
            string corpus = Path.Combine(store, "corpus");
            if (!Directory.Exists(corpus))
            {
                problems.Add($"{target.Id}: no corpus/ under the store");
            }
            else
            {
                long total = Directory.EnumerateFiles(corpus, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
                if (total > CorpusCap)
                    problems.Add($"{target.Id}: the corpus holds {total} bytes, over 8 MiB");
            }
            if (!Directory.Exists(Path.Combine(store, "repros")))
                problems.Add($"{target.Id}: no repros/ under the store");
            if (target.Dictionary is { } dictionary && !File.Exists(Path.Combine(store, dictionary)))
                problems.Add($"{target.Id}: no dictionary {dictionary}");
        }
        if (!registeredAssetIds.Contains($"fuzz.{target.Id}"))
            problems.Add($"{target.Id}: no register asset fuzz.{target.Id}");
        foreach (string source in target.SourcePaths)
        {
            string full = Path.Combine(repositoryRoot, source);
            if (!File.Exists(full) && !Directory.Exists(full))
                problems.Add($"{target.Id}: source path {source} does not exist");
        }
        return problems;
    }

    [Fact]
    public void Every_target_has_its_store()
    {
        VerificationAssets assets = VerificationAssets.Locate();
        string repository = Path.GetFullPath(Path.Combine(assets.Root, "..", "..", ".."));
        string storeRoot = VerificationAssets.Path("fuzz");
        string[] ids = [.. assets.Register.Assets.Select(a => a.Id)];

        foreach (FuzzTarget target in FuzzTargets.All.Where(t => !t.SelfTest))
        {
            Assert.Empty(CheckStore(storeRoot, repository, ids, target));
            Assert.True(File.Exists(Path.Combine(storeRoot, target.Id, "campaigns.jsonl")), $"{target.Id}: campaigns.jsonl");

            RegisteredAsset asset = assets.Register.ById($"fuzz.{target.Id}");
            Assert.Equal(AssetKind.Corpus, asset.Kind);
            Assert.Equal(RequirementsOf(target), asset.RequirementIds);
            Assert.Equal("fuzz/README.md", asset.OwningDoc);
            Assert.Equal($"fuzz/{target.Id}/**", asset.PathGlob);
            Assert.Equal(AssetStorage.Git, asset.Storage);
            Assert.Equal(AssetGate.Commit, asset.Gate);
        }
    }

    [Theory]
    [InlineData("complete", null)]
    [InlineData("no directory", "directory")]
    [InlineData("no corpus", "corpus/")]
    [InlineData("no repros", "repros/")]
    [InlineData("no dictionary", "dictionary")]
    [InlineData("not registered", "register asset")]
    [InlineData("missing source", "source path")]
    [InlineData("corpus over the cap", "8 MiB")]
    public void Store_guard_rejects_a_missing_part(string row, string? fragment)
    {
        string root = Path.Combine(Path.GetTempPath(), $"fuzz-store-{Guid.NewGuid():N}");
        try
        {
            string repository = Path.Combine(root, "repo");
            string storeRoot = Path.Combine(root, "fuzz");
            string store = Path.Combine(storeRoot, "t");
            Directory.CreateDirectory(Path.Combine(repository, "src", "dir"));
            File.WriteAllText(Path.Combine(repository, "src", "a.cs"), "");
            Directory.CreateDirectory(Path.Combine(store, "corpus"));
            Directory.CreateDirectory(Path.Combine(store, "repros"));
            File.WriteAllBytes(Path.Combine(store, "corpus", "seed"), [1, 2, 3]);
            File.WriteAllText(Path.Combine(store, "t.dict"), "\"IHDR\"\n");
            File.WriteAllText(Path.Combine(store, "campaigns.jsonl"), "");
            string[] registered = ["fuzz.t"];
            string[] sources = ["src/a.cs", "src/dir"];

            switch (row)
            {
                case "no directory":
                    Directory.Delete(store, recursive: true);
                    break;
                case "no corpus":
                    Directory.Delete(Path.Combine(store, "corpus"), recursive: true);
                    break;
                case "no repros":
                    Directory.Delete(Path.Combine(store, "repros"));
                    break;
                case "no dictionary":
                    File.Delete(Path.Combine(store, "t.dict"));
                    break;
                case "not registered":
                    registered = ["fuzz.other"];
                    break;
                case "missing source":
                    sources = ["src/a.cs", "src/gone"];
                    break;
                case "corpus over the cap":
                    File.WriteAllBytes(Path.Combine(store, "corpus", "seed"), new byte[CorpusCap + 1]);
                    break;
            }
            var target = new FuzzTarget("t", [], sources, new FuzzBudgets(1, 1, 1, 1), "t.dict", false, (_, _) => { });

            IReadOnlyList<string> problems = CheckStore(storeRoot, repository, registered, target);

            if (fragment is null)
            {
                Assert.Empty(problems);
                return;
            }
            string problem = Assert.Single(problems);
            Assert.Contains(fragment, problem, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
