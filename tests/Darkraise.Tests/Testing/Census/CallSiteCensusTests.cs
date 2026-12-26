using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Tests.Testing.Census;

public sealed class CallSiteCensusTests
{
    private const string Probe = """
        namespace Probe
        {
            static class Assert
            {
                public static void Equal<T>(T a, T b) {}
                public static void Equal(string a, string b) {}
            }
            static class Record
            {
                public static System.Exception? Exception(System.Action a) => null;
            }
        }
        """;

    private static string Caller(string body) =>
        $$"""
            namespace Caller
            {
                static class C
                {
                    static void M()
                    {
                        {{body}}
                    }
                }
            }
            """;

    [Fact]
    public void A_call_is_counted_under_its_original_definition()
    {
        CSharpCompilation compilation = CallSiteCensus.Compile(
            "Probe",
            [
                ("probe.cs", Probe),
                ("a.cs", Caller("""Probe.Assert.Equal(1, 2); Probe.Assert.Equal(3L, 4L); Probe.Assert.Equal("a", "b");""")),
            ],
            []
        );

        Assert.Equal(
            [("Assert.Equal(string, string)", 1), ("Assert.Equal<T>(T, T)", 2)],
            CallSiteCensus.Count(compilation, "Probe")
        );
    }

    [Fact]
    public void Record_calls_are_counted()
    {
        CSharpCompilation compilation = CallSiteCensus.Compile(
            "Probe",
            [("probe.cs", Probe), ("a.cs", Caller("Probe.Record.Exception(() => { });"))],
            []
        );

        Assert.Equal([("Record.Exception(System.Action)", 1)], CallSiteCensus.Count(compilation, "Probe"));
    }

    [Fact]
    public void Sites_are_in_path_then_syntax_order_with_ordinals_per_file()
    {
        CSharpCompilation compilation = CallSiteCensus.Compile(
            "Probe",
            [
                ("probe.cs", Probe),
                (
                    "b.cs",
                    Caller("Probe.Assert.Equal(1, 2); Probe.Assert.Equal(3, 4);")
                        .Replace("class C", "class B", StringComparison.Ordinal)
                ),
                ("a.cs", Caller("Probe.Assert.Equal(5, 6);")),
            ],
            []
        );

        IReadOnlyList<CallSite> sites = CallSiteCensus.Sites(compilation, "Probe");

        Assert.Equal(["a.cs", "b.cs", "b.cs"], sites.Select(s => s.Path));
        Assert.Equal([0, 0, 1], sites.Select(s => s.Ordinal));
        Assert.All(sites, s => Assert.Equal("Assert.Equal<T>(T, T)", s.Signature));
    }

    [Fact]
    public void A_call_outside_the_namespace_is_not_a_site()
    {
        const string other = "namespace Other { static class Assert { public static void Equal(int a, int b) {} } }";
        CSharpCompilation compilation = CallSiteCensus.Compile(
            "Probe",
            [("probe.cs", Probe), ("other.cs", other), ("a.cs", Caller("Other.Assert.Equal(1, 2);"))],
            []
        );

        Assert.Empty(CallSiteCensus.Sites(compilation, "Probe"));
    }

    [Fact]
    public void A_compilation_with_an_error_is_refused()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            CallSiteCensus.Compile("Probe", [("a.cs", Caller("undeclared = 1;"))], [])
        );

        Assert.Contains("CS0103", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_package_parses_the_builds_language_version() =>
        Assert.True(LanguageVersionFacts.MapSpecifiedToEffectiveVersion(LanguageVersion.Default) >= LanguageVersion.CSharp14);

    [Fact]
    public void The_references_hold_xunit_and_core()
    {
        CSharpCompilation compilation = CallSiteCensus.Compile(
            "x",
            [("a.cs", "class C { void M() { Xunit.Assert.True(true); _ = typeof(Darkraise.IO.ByteSource); } }")],
            []
        );

        Assert.NotNull(compilation);
    }

    [Fact]
    public void Write_the_core_suite_census()
    {
        string? output = Environment.GetEnvironmentVariable("DARKRAISE_TESTING_CENSUS");
        Assert.SkipUnless(!string.IsNullOrEmpty(output), "DARKRAISE_TESTING_CENSUS names no file");

        string suite = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Tests");
        char separator = Path.DirectorySeparatorChar;
        List<(string Path, string Text)> sources = Directory
            .EnumerateFiles(suite, "*.cs", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(suite, path).Split(separator)[0] is not ("bin" or "obj"))
            .Select(path => (path, File.ReadAllText(path)))
            .ToList();
        // Include linked sources from the test project as well as the historical migration slice.
        foreach (
            string file in new[] { "ManualClock.cs", "Games/SpaceRanger/Quests/QuestFixtures.cs", "Remote/LimitedProgram.cs" }
        )
        {
            string linked = Path.Combine(suite, "..", "Darkraise.Core.Tests", file);
            sources.Add((linked, File.ReadAllText(linked)));
        }
        sources.AddRange(SliceSources.Read());

        CSharpCompilation compilation = CallSiteCensus.Compile("Darkraise.Tests", sources, ["Xunit"], withSdkGenerators: true);

        Dictionary<string, int> sliceUses = CallSiteCensus
            .Sites(compilation, "Xunit")
            .Where(site => SliceSources.Directories.Any(folder => site.Path.StartsWith(folder + "/", StringComparison.Ordinal)))
            .GroupBy(site => site.Signature, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        string[] lines = CallSiteCensus
            .Count(compilation, "Xunit")
            .Select(entry =>
                FormattableString.Invariant($"{entry.Signature}\t{entry.Uses}\t{sliceUses.GetValueOrDefault(entry.Signature)}")
            )
            .ToArray();
        File.WriteAllText(output!, string.Join('\n', lines) + "\n");

        Assert.True(lines.Length >= 19, $"the census has {lines.Length} lines");
    }
}
