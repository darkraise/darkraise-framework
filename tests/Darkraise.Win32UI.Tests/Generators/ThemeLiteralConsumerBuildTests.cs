using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace Darkraise.Win32UI.Tests.Generators;

// Builds a throwaway consumer project with `dotnet build`, so the MSBuild wiring is proved, not just the analyzer:
// Darkraise.ThemeLiteralAnalysis.props must make the property visible and reference the analyzer. The consumer
// declares its own ThemeExemptAttribute (the analyzer matches it by full name) so the build need not compile
// Darkraise.Win32UI.
public sealed class ThemeLiteralConsumerBuildTests : IDisposable
{
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(4);

    private const string Source = """
        namespace Darkraise.Win32UI.Theming
        {
            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class ThemeExemptAttribute(string reason) : System.Attribute
            {
                public string Reason { get; } = reason;
            }
        }

        namespace Consumer
        {
            public static class Motion
            {
                public static int CloseGraceMs => 300;
            }

            [Darkraise.Win32UI.Theming.ThemeExempt("the palette is where literals live")]
            public static class Palette
            {
                public static int OpenGraceMs => 300;
            }
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-theme-consumer", Guid.NewGuid().ToString("N"));

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Darkraise Framework.slnx")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The framework root (Darkraise Framework.slnx) was not found above the test output.");
    }

    private string WriteConsumer(string name, bool optIn)
    {
        var directory = Path.Combine(_root, name);
        Directory.CreateDirectory(directory);
        var props = Path.Combine(RepositoryRoot(), "src", "Darkraise.Win32UI.Generators", "Darkraise.ThemeLiteralAnalysis.props");
        // Empty Directory.Build files stop MSBuild from importing any found above the temp folder.
        File.WriteAllText(Path.Combine(directory, "Directory.Build.props"), "<Project />");
        File.WriteAllText(Path.Combine(directory, "Directory.Build.targets"), "<Project />");
        File.WriteAllText(
            Path.Combine(directory, "Consumer.csproj"),
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <DarkraiseThemeLiteralAnalysis>{(optIn ? "true" : "false")}</DarkraiseThemeLiteralAnalysis>
              </PropertyGroup>
              <Import Project="{props}" />
            </Project>
            """
        );
        File.WriteAllText(Path.Combine(directory, "Consumer.cs"), Source);
        return directory;
    }

    // `dotnet build` started from inside a test host inherits the host's MSBuild variables, which point the child at
    // the wrong MSBuild; they are removed. Node reuse and the compiler server are off, so nothing outlives the build.
    // The referenced Generators project is neither restored nor built (RestoreRecursive, BuildProjectReferences): the
    // build uses the analyzer this test run already built and writes nothing outside the temp folder, so it cannot
    // collide with another build of the framework.
    // The consumer builds in this test run's configuration, since that is the one whose analyzer is built.
    private static readonly string Configuration = typeof(ThemeLiteralConsumerBuildTests)
        .Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!
        .Configuration;

    private static async Task<(int ExitCode, string Output)> BuildAsync(string directory)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (
            var argument in new[]
            {
                "build",
                "Consumer.csproj",
                "-c",
                Configuration,
                "-nologo",
                "-v:q",
                "-nodeReuse:false",
                "-p:UseSharedCompilation=false",
                "-p:RestoreRecursive=false",
                "-p:BuildProjectReferences=false",
                "-clp:NoSummary",
            }
        )
            start.ArgumentList.Add(argument);
        foreach (
            var name in start
                .Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase))
                .ToArray()
        )
            start.Environment.Remove(name);
        start.Environment.Remove("DOTNET_HOST_PATH");

        using var process = Process.Start(start)!;
        var output = new StringBuilder();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(BuildTimeout);
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        output.Append(await stdout).Append(await stderr);
        return (process.ExitCode, output.ToString());
    }

    private static string[] Drui020Lines(string output) =>
        output.Split('\n').Select(line => line.Trim()).Where(line => line.Contains("DRUI020")).Distinct().ToArray();

    [Fact]
    public async Task An_opted_in_consumer_build_reports_DRUI020_and_honours_ThemeExempt()
    {
        var directory = WriteConsumer("opted-in", optIn: true);

        var (exitCode, output) = await BuildAsync(directory);

        Assert.True(exitCode == 0, output);
        var line = Assert.Single(Drui020Lines(output));
        Assert.Contains("Consumer.cs(14,", line);
        Assert.Contains("warning DRUI020", line);
    }

    [Fact]
    public async Task A_consumer_that_has_not_opted_in_builds_without_DRUI020()
    {
        var directory = WriteConsumer("not-opted-in", optIn: false);

        var (exitCode, output) = await BuildAsync(directory);

        Assert.True(exitCode == 0, output);
        Assert.Empty(Drui020Lines(output));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
