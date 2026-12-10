using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Testing.Platform;

public sealed class MigrationBaselineTests
{
    [Fact]
    public async Task Every_baseline_test_runs_on_exactly_one_host()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] baseline = ReadLines(Path.Combine(root, "tests/Darkraise.Core.Tests/migration-baseline.txt"));
        Dictionary<string, string> kept = ReadKept(Path.Combine(root, "tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt"));
        HashSet<string> framework = await FrameworkUids();
        HashSet<string> xunit = XunitNames();

        List<string> violations = [];
        foreach (string id in baseline)
        {
            bool onFramework = framework.Contains(id);
            bool onXunit =
                xunit.Contains(MethodPart(id))
                || (kept.TryGetValue(id, out string? rename) && xunit.Contains(MethodPart(rename)));
            if (onFramework && onXunit)
                violations.Add($"{id}: on both hosts");
            else if (!onFramework && !onXunit)
                violations.Add(
                    $"{id}: on neither host (a renamed or deleted test updates tests/Darkraise.Core.Tests/migration-baseline.txt)"
                );
        }
        foreach (string id in kept.Keys)
        {
            if (framework.Contains(id))
                violations.Add($"{id}: kept on xUnit but listed by the framework");
        }

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    [Fact]
    public void No_moved_test_remains_on_xunit()
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] baseline = ReadLines(Path.Combine(root, "tests/Darkraise.Core.Tests/migration-baseline.txt"));
        Dictionary<string, string> kept = ReadKept(Path.Combine(root, "tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt"));
        HashSet<string> xunit = XunitNames();

        List<string> violations = [];
        foreach (string id in baseline)
        {
            if (!kept.ContainsKey(id) && xunit.Contains(MethodPart(id)))
                violations.Add($"{id}: moved, but still on xUnit");
        }
        foreach ((string id, string final) in kept)
        {
            if (!xunit.Contains(MethodPart(final)))
                violations.Add($"{id}: kept on xUnit, but {final} is not an xUnit test");
        }

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    [Fact]
    public void The_moved_folders_hold_no_xunit_file()
    {
        string project = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests/Darkraise.Tests");
        List<string> violations = [];
        foreach (string folder in MovedFolders)
        {
            foreach (string file in SourceFiles(project, folder, SearchOption.AllDirectories))
            {
                if (!KeptInMovedFolders.Contains(file))
                    violations.Add($"{file}: in a moved folder");
            }
        }
        foreach (string file in SourceFiles(project, "Documents", SearchOption.AllDirectories))
        {
            if (file != "Documents/Epub/EpubNamespaceTests.cs")
                violations.Add($"{file}: in a moved folder");
        }
        violations.AddRange(Unexpected(SourceFiles(project, "Portability", SearchOption.AllDirectories), PortabilityFiles));
        violations.AddRange(Unexpected(SourceFiles(project, ".", SearchOption.TopDirectoryOnly), RootFiles));

        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    private static readonly string[] MovedFolders =
    [
        "Games/SpaceRanger",
        "Git",
        "Jobs",
        "Net",
        "Settings",
        "DependencyInjection",
        "Mailing",
        "Crawling",
        "Mvvm",
        "Telegram",
        "Configurations",
        "Extensions",
        "Logging",
        "Business",
        "Serialization",
    ];

    // QuestModelCopyTests stays on xUnit: its reflection over the quest model cannot be made trim-safe.
    private static readonly HashSet<string> KeptInMovedFolders = ["Games/SpaceRanger/Quests/QuestModelCopyTests.cs"];

    private static readonly string[] PortabilityFiles =
    [
        "Portability/CoreAotGuardTests.cs",
        "Portability/CorePortabilityTests.cs",
        "Portability/JobRecordSurfaceTests.cs",
        "Portability/NativeReferenceBaseline.cs",
        "Portability/NativeReferenceBaselineTests.cs",
        "Portability/ReflectionFallbackTests.cs",
        "Portability/TimingTraitTests.cs",
        "Portability/Win32UINativeReferenceCounterTests.cs",
        "Portability/Win32UINativeReferenceTests.cs",
        "Portability/Win32UINativeReferences.cs",
    ];

    private static readonly string[] RootFiles =
    [
        "ManualClockGuardTests.cs",
        "register-sweep-2.acceptance.cs",
        "testing-framework.acceptance.cs",
        "testing-platform-tooling.acceptance.cs",
    ];

    private static IEnumerable<string> Unexpected(IReadOnlyCollection<string> actual, string[] expected) =>
        actual
            .Except(expected, StringComparer.Ordinal)
            .Select(file => $"{file}: not expected here")
            .Concat(expected.Except(actual, StringComparer.Ordinal).Select(file => $"{file}: missing"));

    private static string[] SourceFiles(string project, string folder, SearchOption option)
    {
        string directory = Path.GetFullPath(Path.Combine(project, folder));
        if (!Directory.Exists(directory))
            return [];
        return
        [
            .. Directory
                .EnumerateFiles(directory, "*.cs", option)
                .Select(file => Path.GetRelativePath(project, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string[] ReadLines(string path)
    {
        Assert.True(File.Exists(path), $"{path} not found");
        return [.. File.ReadAllLines(path).Where(line => line.Length > 0)];
    }

    private static Dictionary<string, string> ReadKept(string path)
    {
        Dictionary<string, string> kept = new(StringComparer.Ordinal);
        foreach (string line in ReadLines(path))
        {
            int arrow = line.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow < 0)
                kept.Add(line, line);
            else
                kept.Add(line[..arrow], line[(arrow + 4)..]);
        }
        return kept;
    }

    private static string MethodPart(string id)
    {
        if (!id.EndsWith(']'))
            return id;
        int open = id.LastIndexOf('[');
        return open < 0 ? id : id[..open];
    }

    private static HashSet<string> XunitNames()
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (Type type in typeof(MigrationBaselineTests).Assembly.GetTypes())
        {
            const BindingFlags flags =
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Instance
                | BindingFlags.Static
                | BindingFlags.DeclaredOnly;
            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (method.GetCustomAttributes<FactAttribute>(inherit: true).Any())
                    names.Add(type.FullName!.Replace('+', '.') + "." + method.Name);
            }
        }
        return names;
    }

    private static async Task<HashSet<string>> FrameworkUids()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string dll = Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            $"tests/Darkraise.Core.Tests/bin/{configuration}/net10.0/darkraise-core-tests.dll"
        );
        Assert.True(File.Exists(dll), $"darkraise-core-tests is not built in {configuration}");
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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
        return
        [
            .. document.RootElement.GetProperty("tests").EnumerateArray().Select(test => test.GetProperty("uid").GetString()!),
        ];
    }
}
