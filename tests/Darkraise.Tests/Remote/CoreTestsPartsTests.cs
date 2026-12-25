using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Tests.Remote;

// darkraise-core-tests is compiled whole but in CI's native jobs, each of which takes a part of its files, named in the project.
// These tests see at once what would otherwise show only after a native build of minutes, or not at all.
public sealed partial class CoreTestsPartsTests
{
    private const string ServerTests = "'$(RemoteServerTestsOnly)' == 'true'";

    private static readonly string Folder = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Core.Tests");

    private static readonly XElement Project = XElement.Load(Path.Combine(Folder, "Darkraise.Core.Tests.csproj"));

    private static readonly string[] Sources =
    [
        .. Directory
            .EnumerateFiles(Folder, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Folder, file).Replace('\\', '/'))
            .Where(file =>
                !file.StartsWith("bin/", StringComparison.Ordinal) && !file.StartsWith("obj/", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal),
    ];

    [Fact]
    public void The_two_parts_hold_every_file_and_share_no_test()
    {
        string[] remote = Listed(Part("remote"), "Include");
        string[] others = [.. Sources.Except(Listed(Part("others"), "Remove"))];

        Assert.Equal(Sources, remote.Union(others).Order(StringComparer.Ordinal));
        string[] shared = [.. remote.Intersect(others)];
        Assert.NotEmpty(shared);
        Assert.DoesNotContain(shared, HoldsATest);
    }

    [Fact]
    public void The_server_tests_are_listed_and_nothing_else_is_a_test()
    {
        string[] listed = Listed(ServerTests, "Include");
        string[] behaviour =
        [
            .. Sources.Where(file =>
                Text(file).Contains("namespace Darkraise.Tests.Remote.Behaviour;", StringComparison.Ordinal)
            ),
        ];

        Assert.Contains(behaviour, HoldsATest);
        Assert.Empty(behaviour.Except(listed));
        Assert.DoesNotContain(listed.Except(behaviour), HoldsATest);
    }

    [Fact]
    public void The_server_tests_compile_without_the_other_files()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string host = Path.Combine(Folder, "bin", configuration, "net10.0");
        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        IEnumerable<string> libraries = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(file => Path.GetDirectoryName(file) == runtime)
            .Concat(
                Directory
                    .EnumerateFiles(host, "Darkraise.*dll")
                    .Where(file =>
                        Path.GetFileName(file) is not ("darkraise-core-tests.dll" or "Darkraise.Tests.AskpassHost.dll")
                    )
            );
        const string Usings = """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Net.Http;
            global using System.Threading;
            global using System.Threading.Tasks;
            global using Darkraise.Testing;
            """;
        var compilation = CSharpCompilation.Create(
            "darkraise-core-tests",
            [
                CSharpSyntaxTree.ParseText(Usings, cancellationToken: TestContext.Current.CancellationToken),
                .. Listed(ServerTests, "Include")
                    .Select(file =>
                        CSharpSyntaxTree.ParseText(
                            Text(file),
                            path: file,
                            cancellationToken: TestContext.Current.CancellationToken
                        )
                    ),
            ],
            libraries.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                nullableContextOptions: NullableContextOptions.Enable,
                specificDiagnosticOptions: [new("DRREMOTE001", ReportDiagnostic.Suppress)]
            )
        );

        string[] errors =
        [
            .. compilation
                .GetDiagnostics(TestContext.Current.CancellationToken)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()),
        ];
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }

    private static string Part(string name) => $"'$(FrameworkTestsPart)' == '{name}'";

    // The files that the group of items with the condition includes or removes. A pattern that finds none is a mistake.
    private static string[] Listed(string condition, string attribute)
    {
        XElement group = Assert.Single(
            Project.Elements("ItemGroup"),
            group => (string?)group.Attribute("Condition") == condition
        );
        string[] patterns =
        [
            .. group
                .Elements("Compile")
                .Select(item => (string?)item.Attribute(attribute))
                .OfType<string>()
                .SelectMany(item => item.Split(';')),
        ];
        return [.. patterns.SelectMany(Matching).Distinct().Order(StringComparer.Ordinal)];
    }

    private static string[] Matching(string pattern)
    {
        const string Below = "**/*.cs";
        string[] found = pattern.EndsWith(Below, StringComparison.Ordinal)
            ? [.. Sources.Where(file => file.StartsWith(pattern[..^Below.Length], StringComparison.Ordinal))]
            : [.. Sources.Where(file => file == pattern)];
        Assert.True(found.Length > 0, $"{pattern} is in the project file and finds no source.");
        return found;
    }

    private static string Text(string file) => File.ReadAllText(Path.Combine(Folder, file));

    private static bool HoldsATest(string file) => TestAttribute().IsMatch(Text(file));

    [GeneratedRegex(@"^\s*\[\w*(Fact|Theory)\b", RegexOptions.Multiline)]
    private static partial Regex TestAttribute();
}
