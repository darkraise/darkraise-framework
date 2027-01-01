using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed partial class IccProfileTargetTests(ITestOutputHelper output)
{
    private const string Id = "icc-profile";
    private const string ColorFolder = "src/Darkraise/Imaging/Color";
    private const string IccFolder = ColorFolder + "/Icc";
    private static readonly TimeSpan WorstSeedLimit = TimeSpan.FromSeconds(2);

    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(LimitExceededException).FullName!,
    ];

    private static string Repo() => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));

    private static string Store(string part) => VerificationAssets.Path(Path.Combine("fuzz", Id, part));

    private static FuzzTarget Target => FuzzTargets.Find(Id) ?? throw new InvalidOperationException($"no {Id}");

    [Fact]
    public void The_target_is_registered_with_its_budgets()
    {
        FuzzTarget target = Assert.Single(FuzzTargets.All, t => t.Id == Id);
        Assert.Same(IccProfileTarget.Target, target);
        Assert.Equal($"{Id}.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(["Darkraise.Imaging.Color"], target.InstrumentPrefixes);

        Assert.Equal(1_048_576, IccProfileTarget.MaxProfileBytes);
        Assert.Equal((4L * IccProfileTarget.MaxProfileBytes) + IccProfileTarget.FixedTableBytes, target.Budgets.HeapCeiling);

        foreach (string part in new[] { "corpus", "repros", "seeds" })
            Assert.True(Directory.Exists(Store(part)), $"no {part}/");
        Assert.True(File.Exists(Store($"{Id}.dict")), "no dictionary");
        Assert.True(File.Exists(Store("campaigns.jsonl")), "no campaigns.jsonl");
        Assert.True(File.Exists(Store(Path.Combine("seeds", "fuzz-worst.icc"))), "no seeds/fuzz-worst.icc");

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById($"fuzz.{Id}");
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal($"fuzz/{Id}/**", asset.PathGlob);

        Assert.Contains(IccFolder, target.SourcePaths);
        Assert.DoesNotContain(target.SourcePaths, p => p.TrimEnd('/') == ColorFolder);
        string repo = Repo();
        foreach (string source in target.SourcePaths)
        {
            string path = Path.Combine(repo, source.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path) || Directory.Exists(path), $"{source} does not exist");
        }

        string[] reached = [.. ReachedFiles(repo)];
        Assert.Contains(reached, file => file.StartsWith(IccFolder + "/", StringComparison.Ordinal));
        string[] missing =
        [
            .. reached.Where(file =>
                !file.StartsWith(IccFolder + "/", StringComparison.Ordinal) && !target.SourcePaths.Contains(file)
            ),
        ];
        Assert.True(missing.Length == 0, $"reached but not in SourcePaths: {string.Join(", ", missing)}");
    }

    // A27's local half: every corpus profile and malformed file passes the oracle, and on this thread either reaches a
    // transform or ends in one of the three typed exceptions. A profile over the input ceiling returns before the
    // parser, as libFuzzer never hands the target one.
    [Fact]
    [Trait("Category", "Conformance")]
    public void Every_seed_reaches_a_transform_or_a_format_exception()
    {
        IccCorpus corpus = IccCorpus.Load();
        string[] files = [.. IccCorpus.ProfileFiles(), .. corpus.Malformed.Select(m => m.File)];
        Apply(corpus.Availability(files));

        int transformed = 0;
        bool everyIntent = false;
        using var oracle = new FuzzOracle();
        foreach (string file in files)
        {
            byte[] bytes = IccCorpus.ReadFile(file);
            FuzzVerdict verdict = oracle.Evaluate(Target, bytes, FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{file}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
            Assert.True(
                verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
                $"{file}: {verdict.ExceptionType}: {verdict.Message}"
            );
            output.WriteLine($"{file}: {verdict.Elapsed.TotalMilliseconds:F1} ms, heap {verdict.HeapBytes} bytes");

            var (intents, error) = RunHere(Target, bytes);
            if (bytes.Length > IccProfileTarget.MaxProfileBytes)
            {
                Assert.True(intents.Count == 0 && error is null, $"{file}: over the ceiling yet run");
                continue;
            }
            Assert.True(
                intents.Count > 0 || (error is not null && ExpectedFailures.Contains(error.GetType().FullName)),
                $"{file}: no transform and {error?.GetType().FullName ?? "no exception"}"
            );
            if (error is null)
                transformed++;
            everyIntent |= intents.Order().SequenceEqual([0, 1, 2, 3]);
        }
        Assert.True(transformed > 0, "no seed reached a transform");
        Assert.True(everyIntent, "no seed reached a transform at all four intents");

        byte[] worst = File.ReadAllBytes(Store(Path.Combine("seeds", "fuzz-worst.icc")));
        Assert.True(worst.Length <= IccProfileTarget.MaxProfileBytes, $"the worst seed holds {worst.Length} bytes");
        FuzzVerdict slowest = oracle.Evaluate(Target, worst, FuzzOracle.TheoryDeadline);
        Assert.True(slowest.Kind == FuzzKind.Pass && slowest.ExceptionType is null, $"{slowest.Kind}: {slowest.Message}");
        Assert.True(slowest.Elapsed < WorstSeedLimit, $"seeds/fuzz-worst.icc took {slowest.Elapsed.TotalMilliseconds} ms");
    }

    [Fact]
    public void An_unexpected_exception_is_a_finding()
    {
        FuzzTarget stub = IccProfileTarget.TargetFor((_, _, _) => throw new InvalidOperationException("stub"));
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(stub, new byte[128], FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Crash, verdict.Kind);
        Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);

        FuzzTarget refusing = IccProfileTarget.TargetFor((_, _, _) => throw new MalformedFileException("stub"));
        FuzzVerdict expected = oracle.Evaluate(refusing, new byte[128], FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, expected.Kind);
    }

    // The hook is per thread and the oracle runs its own, so the intents are read from a run on this thread.
    private static (List<int> Intents, Exception? Error) RunHere(FuzzTarget target, byte[] input)
    {
        var intents = new List<int>();
        IccProfileTarget.RunHook = (kind, intent) =>
        {
            Assert.Equal("transform", kind);
            intents.Add(intent);
        };
        try
        {
            target.Run(input, new FuzzContext(CancellationToken.None));
            return (intents, null);
        }
        catch (FileFormatException error)
        {
            return (intents, error);
        }
        finally
        {
            IccProfileTarget.RunHook = null;
        }
    }

    // The core files the target's IL reaches: its own methods and nested types, then every type of the colour
    // namespaces they name, transitively, and each core type those name. A compiler-generated or nested type counts as
    // its outermost type, whose file is the one under src/Darkraise/Imaging that declares it in its namespace.
    private static SortedSet<string> ReachedFiles(string repo)
    {
        var declarations = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string root = Path.Combine(repo, "src", "Darkraise");
        string[] folders = [Path.Combine(root, "Imaging"), Path.Combine(root, "IO")];
        foreach (string path in folders.SelectMany(f => Directory.EnumerateFiles(f, "*.cs", SearchOption.AllDirectories)))
        {
            string relative = Path.GetRelativePath(repo, path).Replace(Path.DirectorySeparatorChar, '/');
            string text = File.ReadAllText(path);
            if (Namespace().Match(text) is not { Success: true } space)
                continue;
            foreach (Match match in Declaration().Matches(text))
            {
                string key = $"{space.Groups["name"].Value}.{match.Groups["name"].Value}";
                if (!declarations.TryGetValue(key, out List<string>? list))
                    declarations[key] = list = [];
                if (!list.Contains(relative))
                    list.Add(relative);
            }
        }

        var seen = new HashSet<Type>();
        var queue = new Queue<Type>();
        void Visit(Type type)
        {
            if (!seen.Add(type))
                return;
            queue.Enqueue(type);
            foreach (Type nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                Visit(nested);
        }

        Visit(typeof(IccProfileTarget));
        var files = new SortedSet<string>(StringComparer.Ordinal);
        while (queue.TryDequeue(out Type? type))
        {
            foreach (Type reached in IlTypeReferences.Of(type))
            {
                if (reached.Assembly != typeof(ColorProfile).Assembly)
                    continue;
                Type outer = reached;
                while (outer.DeclaringType is not null)
                    outer = outer.DeclaringType;
                if (outer.Name.StartsWith('<'))
                    continue;
                string key = $"{outer.Namespace}.{outer.Name.Split('`')[0]}";
                Assert.True(declarations.TryGetValue(key, out List<string>? declared), $"no file declares {key}");
                files.UnionWith(declared!);
                if (outer.Namespace?.StartsWith("Darkraise.Imaging.Color", StringComparison.Ordinal) == true)
                    Visit(outer);
            }
        }
        return files;
    }

    [GeneratedRegex(@"\b(?:class|struct|record|enum|interface)\s+(?<name>[A-Z]\w*)")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^namespace\s+(?<name>[\w.]+);", RegexOptions.Multiline)]
    private static partial Regex Namespace();

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}
