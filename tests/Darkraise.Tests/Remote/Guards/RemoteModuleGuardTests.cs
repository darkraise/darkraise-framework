using System.Reflection;
using System.Runtime.Loader;
using Darkraise.DependencyInjection;
using Darkraise.Tests.Data.Guards;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

public sealed class RemoteModuleGuardTests
{
    private static readonly Assembly Core = typeof(ServiceContainer).Assembly;

    [Fact]
    public void RemoteModule_HasNoViolation()
    {
        IReadOnlyList<GuardViolation> found = GuardScanner.Scan(Core, RemoteGuardRules.Production);

        Assert.True(found.Count == 0, string.Join("\n", found));
        Assert.Contains("Darkraise.Remote.RemoteException", GuardScanner.Scanned(Core, RemoteGuardRules.Production));
    }

    [Fact]
    public void AllowLists_StartEmpty()
    {
        GuardRules production = RemoteGuardRules.Production;

        Assert.Empty(production.CompileAllowed);
        Assert.Empty(production.InvokeAllowed);
        Assert.Empty(production.SuppressAllowed);
        Assert.Equal(
            ["Darkraise.Remote.Ssh.Keys.Parsers.TraditionalPemKey -> System.Security.Cryptography.MD5"],
            production.FrameworkAllowed.Keys
        );
        Assert.Equal("", production.ExperimentalId);
        Assert.Equal(["Cryptography"], production.NoPublicTypeNamespaces);
    }

    // RemoteModule_HasNoViolation would be green for a scanner that passes over one of these places.
    [Theory]
    [InlineData("[Experimental(Id)] public sealed class Marked;", "Darkraise.Remote.Marked", "")]
    [InlineData("public sealed class Open { [Experimental(Id)] public static void Call() { } }", "Darkraise.Remote.Open", "Call")]
    [InlineData("public enum Kind { None, [Experimental(Id)] Other }", "Darkraise.Remote.Kind", "Other")]
    [InlineData("[assembly: Experimental(Id)]", "", "")]
    [InlineData("[module: Experimental(Id)]", "", "")]
    public void A_mark_that_comes_back_is_reported(string marked, string type, string member)
    {
        string code = marked.Replace("Id", "\"DRREMOTE001\"", StringComparison.Ordinal);
        bool isGlobal =
            marked.StartsWith("[assembly", StringComparison.Ordinal) || marked.StartsWith("[module", StringComparison.Ordinal);
        string source =
            "using System.Diagnostics.CodeAnalysis;\n"
            + (
                isGlobal
                    ? code + "\nnamespace Darkraise.Remote;\npublic sealed class Plain;"
                    : "namespace Darkraise.Remote;\n" + code
            );
        var compilation = CSharpCompilation.Create(
            "marked",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
        using var image = new MemoryStream();
        Assert.Empty(compilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Diagnostics);
        image.Position = 0;
        var context = new AssemblyLoadContext("marked", isCollectible: true);
        try
        {
            IReadOnlyList<GuardViolation> found = GuardScanner.Scan(context.LoadFromStream(image), RemoteGuardRules.Production);

            Assert.Equal([new GuardViolation("RG5", type, member, "attribute", "DRREMOTE001")], found);
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void No_project_silences_the_mark()
    {
        string root = CallSiteCensus.RepositoryRoot();
        (string Path, string Text)[] files =
        [
            .. Directory
                .EnumerateFiles(root)
                .Concat(
                    new[] { "src", "tests", "samples" }.SelectMany(folder =>
                        Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories)
                    )
                )
                .Where(file => Settings.Contains(Path.GetExtension(file)))
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(file => !file.Split('/').Any(part => part is "bin" or "obj"))
                .Select(file => (file, File.ReadAllText(Path.Combine(root, file)))),
        ];

        Assert.Equal([], Silencing(files));
        Assert.Contains(files, file => file.Path == "samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj");
        Assert.Contains(files, file => file.Path == "Directory.Build.props");
        Assert.Contains(files, file => file.Path == "src/Darkraise/Remote/.editorconfig");
        Assert.Equal(
            ["a.csproj", ".editorconfig"],
            Silencing([
                ("a.csproj", "<NoWarn>$(NoWarn);CA1707;DRREMOTE001</NoWarn>"),
                ("b.csproj", "<NoWarn>$(NoWarn);DRDATA001</NoWarn>"),
                (".editorconfig", "dotnet_diagnostic.DRREMOTE001.severity = none"),
            ])
        );
    }

    // The files in which a warning can be switched off for a whole project.
    private static readonly HashSet<string> Settings = [".csproj", ".props", ".targets", ".editorconfig", ".globalconfig"];

    private static string[] Silencing(IEnumerable<(string Path, string Text)> files) =>
        [.. files.Where(file => file.Text.Contains("DRREMOTE001", StringComparison.Ordinal)).Select(file => file.Path)];

    [Fact]
    public void EveryFixtureRoot_IsCoveredByATest()
    {
        const string prefix = RemoteGuardRules.FixtureRoot + ".";

        IEnumerable<string> roots = typeof(RemoteGuardRules)
            .Assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(name => name[prefix.Length..].Split('.')[0]);

        Assert.Equal(
            ["Allowed", "Core", "Framework", "Layers", "Members", "Positions", "Surface"],
            roots.Distinct().Order(StringComparer.Ordinal)
        );
    }
}
