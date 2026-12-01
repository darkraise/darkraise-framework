using System.Xml.Linq;
using Darkraise.AotTests;

namespace Darkraise.Tests.Aot;

public sealed class AotProjectTests
{
    private static readonly string[] SwitchSettings =
    [
        "SuppressTrimAnalysisWarnings",
        "EnableTrimAnalyzer",
        "EnableAotAnalyzer",
        "IlcTreatWarningsAsErrors",
        "ILLinkTreatWarningsAsErrors",
    ];

    [Fact]
    public void The_app_is_a_plain_native_aot_host()
    {
        XDocument project = XDocument.Load(AppProjectPath());

        Assert.Empty(Elements(project, "PackageReference"));
        Assert.Empty(Elements(project, "IlcInstructionSet"));
        foreach (string setting in new[] { "PublishAot", "IsAotCompatible", "TreatWarningsAsErrors" })
        {
            XElement element = Assert.Single(Elements(project, setting));
            Assert.Equal("true", element.Value.Trim());
        }

        Assert.Equal(
            ["Darkraise.csproj", "Darkraise.Testing.csproj"],
            Elements(project, "ProjectReference")
                .Select(e => Path.GetFileName(e.Attribute("Include")!.Value.Replace('\\', '/')))
                .ToArray()
        );
        Assert.Contains(Elements(project, "TrimmerRootAssembly"), e => e.Attribute("Include")?.Value == "Darkraise");

        Assert.DoesNotContain(
            typeof(Darkraise.AotTests.Program).Assembly.GetReferencedAssemblies(),
            name => name.Name!.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
        );

        XDocument solution = XDocument.Load(Path.Combine(RepositoryRoot(), "Darkraise Framework.slnx"));
        Assert.Contains(
            Elements(solution, "Project"),
            e => e.Attribute("Path")?.Value == "tests/Darkraise.AotTests/Darkraise.AotTests.csproj"
        );
    }

    [Fact]
    public void A_setting_that_switches_trim_or_aot_warnings_off_is_reported()
    {
        Assert.Equal(
            ["x: NoWarn names IL2026"],
            AotProjectGuard.SettingProblems("x", Project("<NoWarn>$(NoWarn);IL2026</NoWarn>"))
        );
        Assert.Equal(
            ["x: WarningsNotAsErrors names IL3050"],
            AotProjectGuard.SettingProblems("x", Project("<WarningsNotAsErrors>IL3050</WarningsNotAsErrors>"))
        );
        foreach (string setting in SwitchSettings)
        {
            Assert.Equal([$"x: sets {setting}"], AotProjectGuard.SettingProblems("x", Project($"<{setting}>false</{setting}>")));
        }

        Assert.Empty(AotProjectGuard.SettingProblems("x", Project("<NoWarn>$(NoWarn);CA1707;xUnit1051</NoWarn>")));
    }

    [Fact]
    public void An_assembly_wide_suppression_is_reported()
    {
        const string problem = "x.cs: suppresses a warning for the whole assembly or module";

        Assert.Equal(
            [problem],
            AotProjectGuard.SourceProblems("x.cs", """[assembly: UnconditionalSuppressMessage("Trimming", "IL2026")]""")
        );
        Assert.Equal(
            [problem],
            AotProjectGuard.SourceProblems(
                "x.cs",
                """[module: System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050")]"""
            )
        );
        Assert.Equal(
            [problem],
            AotProjectGuard.SourceProblems(
                "x.cs",
                """[assembly: CLSCompliant(false), UnconditionalSuppressMessage("Trimming", "IL2026")]"""
            )
        );

        Assert.Empty(
            AotProjectGuard.SourceProblems(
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
        Assert.Empty(AotProjectGuard.SourceProblems("x.cs", """[assembly: InternalsVisibleTo("Darkraise.Tests")]"""));
    }

    [Fact]
    public void Neither_assembly_switches_trim_or_aot_warnings_off()
    {
        string root = RepositoryRoot();
        string[] projects =
        [
            AppProjectPath(),
            Path.Combine(root, "src", "Darkraise", "Darkraise.csproj"),
            Path.Combine(root, "src", "Darkraise.Testing", "Darkraise.Testing.csproj"),
            Path.Combine(root, "src", "Darkraise.Testing.Platform", "Darkraise.Testing.Platform.csproj"),
            Path.Combine(root, "tests", "Darkraise.Core.Tests", "Darkraise.Core.Tests.csproj"),
            Path.Combine(root, "tests", "Directory.Build.props"),
            Path.Combine(root, "Directory.Build.props"),
        ];
        foreach (string path in projects)
            Assert.Empty(AotProjectGuard.SettingProblems(path, XDocument.Load(path)));

        foreach (
            string directory in new[]
            {
                Path.Combine(root, "tests", "Darkraise.AotTests"),
                Path.Combine(root, "src", "Darkraise"),
                Path.Combine(root, "src", "Darkraise.Testing"),
                Path.Combine(root, "src", "Darkraise.Testing.Platform"),
                Path.Combine(root, "tests", "Darkraise.Core.Tests"),
            }
        )
        {
            int read = 0;
            foreach (string file in SourceFiles(directory))
            {
                Assert.Empty(AotProjectGuard.SourceProblems(file, File.ReadAllText(file)));
                read++;
            }

            Assert.True(read > 0, $"no source file was read under {directory}");
        }
    }

    [Fact]
    public void The_platform_line_names_the_widths_and_the_isa_flags()
    {
        Assert.Equal(
            "darkraise-aot: linux-x64, Vector128+ Vector256-, Ssse3+ Sse41+ Avx2-, 3 checks",
            new Platform("linux-x64", true, false, [new("Ssse3", true), new("Sse41", true), new("Avx2", false)]).Describe(3)
        );
        Assert.Equal(
            "darkraise-aot: osx-arm64, Vector128+ Vector256-, AdvSimd+ AdvSimd.Arm64+, 0 checks",
            new Platform("osx-arm64", true, false, [new("AdvSimd", true), new("AdvSimd.Arm64", true)]).Describe(0)
        );
        Assert.Equal("darkraise-aot: x, Vector128- Vector256-, 1 checks", new Platform("x", false, false, []).Describe(1));
    }

    private static XDocument Project(string properties) =>
        XDocument.Parse($"<Project><PropertyGroup>{properties}</PropertyGroup></Project>");

    private static IEnumerable<XElement> Elements(XDocument document, string localName) =>
        document.Descendants().Where(e => e.Name.LocalName == localName);

    private static IEnumerable<string> SourceFiles(string directory)
    {
        char separator = Path.DirectorySeparatorChar;
        return Directory
            .EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(f =>
            {
                string relative = Path.GetRelativePath(directory, f);
                string first = relative.Split(separator)[0];
                return first is not ("bin" or "obj");
            });
    }

    private static string AppProjectPath() =>
        Path.Combine(RepositoryRoot(), "tests", "Darkraise.AotTests", "Darkraise.AotTests.csproj");

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
