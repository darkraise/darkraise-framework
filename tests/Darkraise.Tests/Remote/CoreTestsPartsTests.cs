using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Testing.Generators;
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

    // The files of the Remote module's sample app that the project links in, for the part `remote` and the whole suite.
    private const string SampleApp = "../../samples/Darkraise.Remote.Sample/";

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
    public void The_three_parts_hold_every_file_and_share_no_test()
    {
        string[] ssh = Listed(Part("ssh"), "Include");
        string[] remote = Listed(Part("remote"), "Include");
        string[] others = [.. Sources.Except(Listed(Part("others"), "Remove"))];

        Assert.Equal(Sources, ssh.Union(remote).Union(others).Order(StringComparer.Ordinal));
        string[] shared = [.. ssh.Intersect(remote), .. ssh.Intersect(others), .. remote.Intersect(others)];
        Assert.NotEmpty(shared);
        Assert.DoesNotContain(shared, HoldsATest);
    }

    // Each native job looks for that line in its journal and fails without it, after a build of minutes.
    [Fact]
    public void Each_part_has_a_test_that_reports_the_platform()
    {
        (string Part, string[] Files)[] parts =
        [
            ("ssh", Listed(Part("ssh"), "Include")),
            ("remote", Listed(Part("remote"), "Include")),
            ("others", [.. Sources.Except(Listed(Part("others"), "Remove"))]),
        ];

        Assert.Empty(
            parts
                .Where(part =>
                    !part.Files.Any(file =>
                        HoldsATest(file) && Text(file).Contains("PlatformReport.WriteTo(", StringComparison.Ordinal)
                    )
                )
                .Select(part => part.Part)
        );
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
    public void The_server_tests_compile_without_the_other_files() => AssertCompiles(Listed(ServerTests, "Include"));

    // `others` is all but what it removes and takes nothing from that, so only these two list what they need.
    [Fact]
    public void The_part_ssh_compiles_without_the_other_files() => AssertCompiles(Listed(Part("ssh"), "Include"));

    // With the sample app, which stands outside the folder and in no list of a part.
    [Fact]
    public void The_part_remote_compiles_without_the_other_files()
    {
        XElement[] items = [.. Project.Descendants("Compile").Where(item => IsOfSample((string?)item.Attribute("Include")))];
        XElement linked = Assert.Single(items);
        Assert.Equal(SampleApp + "*.cs", (string?)linked.Attribute("Include"));
        Assert.Equal(SampleApp + "Program.cs", (string?)linked.Attribute("Exclude"));
        Assert.Equal(
            "'$(RemoteServerTestsOnly)' != 'true' and ('$(FrameworkTestsPart)' == '' or '$(FrameworkTestsPart)' == 'remote')",
            (string?)linked.Parent!.Attribute("Condition")
        );
        string[] sample =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(Folder, SampleApp), "*.cs")
                .Select(file => SampleApp + Path.GetFileName(file))
                .Where(file => file != SampleApp + "Program.cs")
                .Order(StringComparer.Ordinal),
        ];
        Assert.NotEmpty(sample);

        AssertCompiles([.. Listed(Part("remote"), "Include"), .. sample]);

        static bool IsOfSample(string? include) => include?.StartsWith(SampleApp, StringComparison.Ordinal) == true;
    }

    // A test names its collection by a text, and what the collection is stands wherever its definition does. Without that it is an
    // ordinary one, which runs beside the others: nothing fails to compile, and a test that has to be alone is not.
    [Fact]
    public void Each_part_defines_the_collections_that_its_tests_name()
    {
        (string Part, string[] Files)[] parts =
        [
            ("ssh", Listed(Part("ssh"), "Include")),
            ("remote", Listed(Part("remote"), "Include")),
            ("others", [.. Sources.Except(Listed(Part("others"), "Remove"))]),
            ("the server tests", Listed(ServerTests, "Include")),
        ];
        List<string> missing = [];
        foreach ((string part, string[] files) in parts)
        {
            string[] named = NamesBehind(CollectionAttribute(), files);

            // No test that is left in `others` names one. Should one come, its definition is looked for as in the other parts.
            if (part != "others")
            {
                Assert.NotEmpty(named);
            }

            missing.AddRange(named.Except(NamesBehind(DefinitionAttribute(), files)).Select(name => $"{part}: {name}"));
        }

        Assert.Empty(missing);
    }

    private static void AssertCompiles(string[] files)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string host = Path.Combine(Folder, "bin", configuration, "net11.0");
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
                .. files.Select(file =>
                    CSharpSyntaxTree.ParseText(Text(file), path: file, cancellationToken: TestContext.Current.CancellationToken)
                ),
            ],
            libraries.Select(file => MetadataReference.CreateFromFile(file)),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        // Some tests read the registry, which the generator writes for the files of the part, as in the build.
        CSharpGeneratorDriver
            .Create(new TestRegistryGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out Compilation whole, out _, TestContext.Current.CancellationToken);

        string[] errors =
        [
            .. whole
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
        const string In = "*.cs";
        Func<string, bool> matches =
            pattern.EndsWith(Below, StringComparison.Ordinal)
                ? file => file.StartsWith(pattern[..^Below.Length], StringComparison.Ordinal)
            : pattern.EndsWith("/" + In, StringComparison.Ordinal)
                ? file => file[..(file.LastIndexOf('/') + 1)] == pattern[..^In.Length]
            : file => file == pattern;
        string[] found = [.. Sources.Where(matches)];
        Assert.True(found.Length > 0, $"{pattern} is in the project file and finds no source.");
        return found;
    }

    private static string Text(string file) => File.ReadAllText(Path.Combine(Folder, file));

    private static bool HoldsATest(string file) => TestAttribute().IsMatch(Text(file));

    // As the source writes them: a text, a constant or a nameof.
    private static string[] NamesBehind(Regex attribute, string[] files) =>
        [.. files.SelectMany(file => attribute.Matches(Text(file))).Select(match => match.Groups[1].Value).Distinct()];

    [GeneratedRegex(@"^\s*\[Collection\((""[^""]+""|nameof\(\w+\)|[\w.]+)", RegexOptions.Multiline)]
    private static partial Regex CollectionAttribute();

    [GeneratedRegex(@"^\s*\[CollectionDefinition\((""[^""]+""|nameof\(\w+\)|[\w.]+)", RegexOptions.Multiline)]
    private static partial Regex DefinitionAttribute();

    [GeneratedRegex(@"^\s*\[\w*(Fact|Theory)\b", RegexOptions.Multiline)]
    private static partial Regex TestAttribute();
}
