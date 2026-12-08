using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Darkraise.Tests.Data.Aot;

public sealed partial class DataAotProjectTests
{
    private const string AppProject = "tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj";

    [Fact]
    public void The_app_is_a_plain_native_aot_host()
    {
        string root = RepositoryRoot();
        XDocument project = XDocument.Load(Path.Combine(root, AppProject));

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal("true", Assert.Single(project.Descendants("PublishAot")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("IsAotCompatible")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("TreatWarningsAsErrors")).Value);

        string[] references =
        [
            .. project
                .Descendants("ProjectReference")
                .Select(reference => Path.GetFileName(reference.Attribute("Include")!.Value.Replace('\\', '/'))),
        ];
        Assert.Contains("Darkraise.Data.Testing.csproj", references);
        Assert.All(
            references,
            reference => Assert.Contains(reference, new[] { "Darkraise.Data.Testing.csproj", "Darkraise.csproj" })
        );

        Assert.DoesNotContain(
            typeof(Darkraise.Data.AotTests.Program).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name!.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
        );

        XDocument solution = XDocument.Load(Path.Combine(root, "Darkraise Framework.slnx"));
        Assert.Contains(solution.Descendants("Project"), element => (string?)element.Attribute("Path") == AppProject);
    }

    [Fact]
    public void A_setting_that_switches_trim_or_aot_warnings_off_is_reported()
    {
        Assert.Equal(["x: NoWarn names IL2026"], ProjectGuard.SettingProblems("x", Project("<NoWarn>$(NoWarn);IL2026</NoWarn>")));
        Assert.Equal(
            ["x: WarningsNotAsErrors names IL3050"],
            ProjectGuard.SettingProblems("x", Project("<WarningsNotAsErrors>IL3050</WarningsNotAsErrors>"))
        );
        foreach (
            string name in new[]
            {
                "SuppressTrimAnalysisWarnings",
                "EnableTrimAnalyzer",
                "EnableAotAnalyzer",
                "IlcTreatWarningsAsErrors",
                "ILLinkTreatWarningsAsErrors",
            }
        )
        {
            Assert.Equal([$"x: sets {name}"], ProjectGuard.SettingProblems("x", Project($"<{name}>false</{name}>")));
        }
        Assert.Empty(ProjectGuard.SettingProblems("x", Project("<NoWarn>$(NoWarn);CA1707;xUnit1051</NoWarn>")));
    }

    [Fact]
    public void An_assembly_wide_suppression_is_reported()
    {
        const string problem = "x.cs: suppresses a warning for the whole assembly or module";

        Assert.Equal(
            [problem],
            ProjectGuard.SourceProblems("x.cs", "[assembly: UnconditionalSuppressMessage(\"Trimming\", \"IL2026\")]")
        );
        Assert.Equal(
            [problem],
            ProjectGuard.SourceProblems(
                "x.cs",
                "[module: System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(\"AOT\", \"IL3050\")]"
            )
        );
        Assert.Equal(
            [problem],
            ProjectGuard.SourceProblems(
                "x.cs",
                "[assembly: CLSCompliant(false), UnconditionalSuppressMessage(\"Trimming\", \"IL2026\")]"
            )
        );
        Assert.Empty(
            ProjectGuard.SourceProblems(
                "x.cs",
                """
                internal static class C
                {
                    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "j")]
                    public static void M() { }
                }
                """
            )
        );
        Assert.Empty(ProjectGuard.SourceProblems("x.cs", "[assembly: InternalsVisibleTo(\"Darkraise.Tests\")]"));
    }

    [Fact]
    public void Neither_project_switches_trim_or_aot_warnings_off()
    {
        string root = RepositoryRoot();
        foreach (
            string project in new[]
            {
                AppProject,
                "tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj",
                "tests/Directory.Build.props",
                "Directory.Build.props",
            }
        )
        {
            Assert.Empty(ProjectGuard.SettingProblems(project, XDocument.Load(Path.Combine(root, project))));
        }

        foreach (string directory in new[] { "tests/Darkraise.Data.AotTests", "tests/Darkraise.Data.Testing" })
        {
            string full = Path.Combine(root, directory);
            string[] sources =
            [
                .. Directory
                    .EnumerateFiles(full, "*.cs", SearchOption.AllDirectories)
                    .Where(file =>
                    {
                        string first = Path.GetRelativePath(full, file).Split(Path.DirectorySeparatorChar)[0];
                        return first is not "bin" and not "obj";
                    }),
            ];
            Assert.NotEmpty(sources);
            foreach (string source in sources)
                Assert.Empty(ProjectGuard.SourceProblems(Path.GetRelativePath(root, source), File.ReadAllText(source)));
        }
    }

    [Fact]
    public void Query_projection_suppressions()
    {
        string root = RepositoryRoot();
        string full = Path.Combine(root, "tests/Darkraise.Data.Testing");
        List<string> found = [];
        foreach (string source in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
        {
            string first = Path.GetRelativePath(full, source).Split(Path.DirectorySeparatorChar)[0];
            if (first is "bin" or "obj")
                continue;
            string text = File.ReadAllText(source);
            foreach (Match suppression in Suppression().Matches(text))
                found.Add(
                    $"{Path.GetFileName(source)}: {suppression.Groups["code"].Value} on {suppression.Groups["method"].Value}"
                );
        }

        // The model epic's anonymous HasKey case keeps its own suppression; queries add one per projection form, and the
        // relationship rows one for the anonymous composite join key and GroupJoin carrier.
        Assert.Equal(
            [
                "ModelChecks.cs: IL2026 on Anonymous_key",
                "QueryingProjections.cs: IL2026 on Anonymous_projections_match_linq",
                "QueryingProjections.cs: IL2026 on Initializer_projections_match_linq",
                "RelationshipQueries.cs: IL2026 on Query_graph_JoinForms",
            ],
            found.Order(StringComparer.Ordinal)
        );
    }

    // An attribute, then the declaration it applies to: a method's name before its parameter list.
    [GeneratedRegex(
        @"\[\s*(?:System\.Diagnostics\.CodeAnalysis\.)?UnconditionalSuppressMessage\s*\(\s*""[^""]*""\s*,\s*""(?<code>[^""]*)""[^\]]*\]\s*(?:\[[^\]]*\]\s*)*(?:\w+\s+)*?(?<method>\w+)\s*\("
    )]
    private static partial Regex Suppression();

    private static XDocument Project(string property) =>
        XDocument.Parse($"<Project><PropertyGroup>{property}</PropertyGroup></Project>");

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
