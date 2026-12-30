namespace Darkraise.Win32UI.Tests.Scenes;

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Scenes;

public class ScenesProjectTests
{
    private const string RunnerProject = "tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj";
    private const string TestAssembly = "Darkraise.Win32UI.Tests";

    [Fact]
    public void Project_ReferencesTheFrameworkOnly()
    {
        var project = XDocument.Load(Path.Combine(RepositoryRoot(), RunnerProject));

        var references = project
            .Descendants("ProjectReference")
            .Select(reference => Path.GetFileName(((string?)reference.Attribute("Include") ?? "").Replace('\\', '/')))
            .Order(StringComparer.Ordinal);
        Assert.Equal(["Darkraise.Win32UI.csproj", "Darkraise.csproj"], references);
        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal("true", Assert.Single(project.Descendants("PublishAot")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("IsAotCompatible")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("TreatWarningsAsErrors")).Value);
        Assert.Equal("win32ui-scenes", Assert.Single(project.Descendants("AssemblyName")).Value);
        Assert.Equal(TestAssembly, (string?)Assert.Single(project.Descendants("InternalsVisibleTo")).Attribute("Include"));

        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var runner = typeof(SceneCatalog).Assembly;
        Assert.Equal("win32ui-scenes", runner.GetName().Name);
        foreach (var reference in runner.GetReferencedAssemblies())
        {
            if (reference.Name is "Darkraise" or "Darkraise.Win32UI")
                continue;
            Assert.True(
                File.Exists(Path.Combine(runtime, reference.Name + ".dll")),
                $"'{reference.Name}' is neither the framework nor a file of the runtime directory"
            );
        }
    }

    [Fact]
    public void Win32UI_GrantsTheRunnerNoInternals()
    {
        var granted = typeof(Window)
            .Assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(grant => grant.AssemblyName);
        Assert.DoesNotContain(
            granted,
            name =>
                name.StartsWith("win32ui-scenes", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Darkraise.Win32UI.Scenes", StringComparison.OrdinalIgnoreCase)
        );

        var project = XDocument.Load(Path.Combine(RepositoryRoot(), "src/Darkraise.Win32UI/Darkraise.Win32UI.csproj"));
        // Test assemblies alone: this suite, and Darkminal's, whose pixel tests draw through the Direct2D harness.
        Assert.Equal(
            [TestAssembly, "Darkminal.App.Tests"],
            project.Descendants("InternalsVisibleTo").Select(grant => (string?)grant.Attribute("Include"))
        );
    }

    [Fact]
    public void Solution_ListsTheRunner()
    {
        var solution = XDocument.Load(Path.Combine(RepositoryRoot(), "Darkraise Framework.slnx"));

        Assert.Contains(solution.Descendants("Project"), project => (string?)project.Attribute("Path") == RunnerProject);
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Darkraise Framework.slnx")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new InvalidOperationException($"No repository root above '{AppContext.BaseDirectory}'.");
    }
}
