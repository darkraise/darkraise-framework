using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Scenes;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class DiagnosticsDocumentationTests
{
    private const string FrameTimingsId = "T:Darkraise.Win32UI.Diagnostics.FrameTimings";

    [Theory]
    [InlineData(FrameTimingsId)]
    [InlineData("E:Darkraise.Win32UI.Controls.Window.FrameTimed")]
    [InlineData("P:Darkraise.Win32UI.Theming.MotionSettings.Override")]
    public void NewPublicApi_IsDocumented(string id)
    {
        var path = Path.ChangeExtension(typeof(Window).Assembly.Location, ".xml");
        var member = XDocument
            .Load(path)
            .Descendants("member")
            .SingleOrDefault(candidate => (string?)candidate.Attribute("name") == id);

        Assert.NotNull(member);
        Assert.False(string.IsNullOrWhiteSpace(member.Element("summary")?.Value));
        if (id == FrameTimingsId)
        {
            string[] expected = ["FrameNumber", "Layout", "LayoutPasses", "Record", "Paint", "Present", "IsPartial"];
            var documented = member
                .Elements("param")
                .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Value))
                .Select(parameter => (string?)parameter.Attribute("name"));
            Assert.Equal(expected, documented);
        }
    }

    [Fact]
    public void DiagnosticsFolder_MakesCS1591AnError()
    {
        string root = ScenesProjectTests.RepositoryRoot();

        var folder = File.ReadAllLines(Path.Combine(root, "src/Darkraise.Win32UI/Diagnostics/.editorconfig"))
            .Select(line => line.Trim())
            .ToList();
        int section = folder.IndexOf("[*.cs]");
        Assert.True(section >= 0, "the folder's .editorconfig has no [*.cs] section");
        Assert.Contains("dotnet_diagnostic.CS1591.severity = error", folder.Skip(section + 1));

        var project = XDocument.Load(Path.Combine(root, "src/Darkraise.Win32UI/Darkraise.Win32UI.csproj"));
        Assert.DoesNotContain(
            project.Descendants("NoWarn"),
            element => element.Value.Contains("CS1591", StringComparison.Ordinal)
        );

        var rootConfig = File.ReadAllLines(Path.Combine(root, ".editorconfig")).Select(line => line.Trim()).ToList();
        int win32ui = rootConfig.IndexOf("[src/Darkraise.Win32UI/**.cs]");
        Assert.True(win32ui >= 0, "the root .editorconfig has no [src/Darkraise.Win32UI/**.cs] section");
        var sectionLines = rootConfig.Skip(win32ui + 1).TakeWhile(line => !line.StartsWith('['));
        Assert.Contains("dotnet_diagnostic.CS1591.severity = none", sectionLines);
    }

    [Fact]
    public void EveryPublicDeclarationOfTheFolder_IsDocumented()
    {
        var assembly = typeof(Window).Assembly;
        var summaries = XDocument
            .Load(Path.ChangeExtension(assembly.Location, ".xml"))
            .Descendants("member")
            .Where(member => !string.IsNullOrWhiteSpace(member.Element("summary")?.Value))
            .Select(member => (string)member.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        var types = assembly.GetExportedTypes().Where(type => type.Namespace == "Darkraise.Win32UI.Diagnostics").ToList();

        Assert.Contains(types, type => type.Name == "CrashDump");
        Assert.Contains(types, type => type.Name == "DumpKind");
        Assert.Contains(types, type => type.Name == "FrameTimings");

        const BindingFlags Declared =
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var missing = new List<string>();
        foreach (var type in types)
        {
            string name = type.FullName!.Replace('+', '.');
            Require($"T:{name}");
            foreach (var field in type.GetFields(Declared).Where(field => !field.IsSpecialName))
                Require($"F:{name}.{field.Name}");

            var positional = type.GetMethod("Deconstruct", Declared)?.GetParameters().Select(p => p.Name).ToHashSet() ?? [];
            foreach (var property in type.GetProperties(Declared).Where(property => !positional.Contains(property.Name)))
                Require($"P:{name}.{property.Name}");

            var methods = type.GetMethods(Declared)
                .Where(method => !method.IsSpecialName && !method.IsDefined(typeof(CompilerGeneratedAttribute)));
            foreach (var overloads in methods.GroupBy(method => method.Name))
            {
                string prefix = $"M:{name}.{overloads.Key}";
                int documented = summaries.Count(id => id == prefix || id.StartsWith(prefix + "(", StringComparison.Ordinal));
                if (documented != overloads.Count())
                    missing.Add($"{prefix}: {documented} of {overloads.Count()} overloads");
            }
        }

        Assert.Empty(missing);

        void Require(string id)
        {
            if (!summaries.Contains(id))
                missing.Add(id);
        }
    }
}
