using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Testing.Platform;

public sealed class CoreTestsAdoptionTests
{
    private const string CoverageReference = "Microsoft.Testing.Extensions.CodeCoverage";

    [Fact]
    public async Task Core_tests_list_through_the_platform()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string dll = Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            $"tests/Darkraise.Core.Tests/bin/{configuration}/net11.0/darkraise-core-tests.dll"
        );
        Assert.True(File.Exists(dll), $"darkraise-core-tests is not built in {configuration}");
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        foreach (string arg in new[] { dll, "--list-tests", "json" })
            start.ArgumentList.Add(arg);

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(120)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("darkraise-core-tests --list-tests json did not exit within 120 s");
        }
        string text = await output;
        string problems = await error;

        Assert.True(process.ExitCode == 0, $"exit {process.ExitCode}: {text}{problems}");
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement[] tests = [.. document.RootElement.GetProperty("tests").EnumerateArray()];
        string[] uids = [.. tests.Select(test => test.GetProperty("uid").GetString()!)];
        Assert.True(uids.Length >= 959, $"{uids.Length} uids");
        Assert.Equal(uids.Length, uids.Distinct(StringComparer.Ordinal).Count());
        // The console's code page on Windows has no bullet; HtmlTokenizationTests names one.
        Assert.Contains(tests, test => test.GetProperty("displayName").GetString()!.Contains('•', StringComparison.Ordinal));
    }

    [Fact]
    public void The_xunit_suite_does_not_restore_coverage()
    {
        string assets = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests/Darkraise.Tests/obj/project.assets.json");

        Assert.DoesNotContain(CoverageReference, File.ReadAllText(assets), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_platform_packages_reach_the_native_build()
    {
        XDocument project = XDocument.Load(
            Path.Combine(CallSiteCensus.RepositoryRoot(), "tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj")
        );
        XElement[] references = [.. project.Descendants("PackageReference")];
        XElement Reference(string name) =>
            Assert.Single(references, reference => (string?)reference.Attribute("Include") == name);

        foreach (string name in new[] { "Microsoft.Testing.Platform.MSBuild", "Microsoft.Testing.Extensions.TrxReport" })
        {
            XElement reference = Reference(name);
            Assert.Null(reference.Attribute("PrivateAssets"));
            Assert.Null(reference.Element("PrivateAssets"));
        }
        Assert.Equal("all", (string?)Reference(CoverageReference).Attribute("PrivateAssets"));
    }

    [Fact]
    public void The_readme_opt_in_sample_is_the_core_tests_project()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src/Darkraise.Testing/README.md"));
        int heading = Array.IndexOf(readme, "### Opting in");
        Assert.True(heading >= 0, "the README has no ### Opting in section");
        int open = Array.IndexOf(readme, "```xml", heading);
        int close = Array.IndexOf(readme, "```", open + 1);
        Assert.True(open > heading && close > open, "the Opting in section has no xml block");
        XElement sample = XElement.Parse("<Project>" + string.Join("\n", readme[(open + 1)..close]) + "</Project>");
        XElement project = XDocument.Load(Path.Combine(root, "tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj")).Root!;

        Assert.NotEmpty(sample.Elements());
        foreach (XElement item in sample.Elements().SelectMany(group => group.Elements()))
            Assert.Contains(Siblings(project, item), candidate => XNode.DeepEquals(candidate, item));
        foreach (XElement item in project.Elements().SelectMany(group => group.Elements()).Where(OptsIn))
            Assert.Contains(Siblings(sample, item), candidate => XNode.DeepEquals(candidate, item));
    }

    private static IEnumerable<XElement> Siblings(XElement project, XElement item)
    {
        string? condition = (string?)item.Parent!.Attribute("Condition");
        return project.Elements(item.Parent.Name).Where(group => (string?)group.Attribute("Condition") == condition).Elements();
    }

    private static bool OptsIn(XElement item)
    {
        string include = (string?)item.Attribute("Include") ?? "";
        return item.Name.LocalName switch
        {
            "IsTestingPlatformApplication"
            or "GenerateTestingPlatformEntryPoint"
            or "GenerateSelfRegisteredExtensions"
            or "DynamicCodeSupport" => true,
            "ProjectReference" => include.EndsWith("/Darkraise.Testing.Platform.csproj", StringComparison.Ordinal),
            "PackageReference" => include.StartsWith("Microsoft.Testing.", StringComparison.Ordinal),
            _ => false,
        };
    }
}
