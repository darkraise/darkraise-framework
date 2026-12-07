#pragma warning disable xUnit1031, xUnit2002, xUnit2013, CA1031, CA1859, CA2201
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Testing.Platform;
using Darkraise.Tests.Testing.Census;
using Microsoft.Testing.Platform.Extensions.Messages;
using FwCase = Darkraise.Testing.Running.TestCase;
using FwContext = Darkraise.Testing.TestContext;
using FwHost = Darkraise.Testing.Running.TestHost;
using FwOptions = Darkraise.Testing.Running.TestRunOptions;

namespace Darkraise.Tests.Acceptance;

// Acceptance tests of the testing-platform-tooling spec, written from its statements by the QA seat.
// QA_REPO_ROOT points the child processes and the file checks at another checkout (the mutation worktree).
internal static class QaTooling
{
    public const string Ns = "Darkraise.Testing.Fixture";
    public static readonly TimeSpan Short = TimeSpan.FromMinutes(5);

    public static readonly string Root = Environment.GetEnvironmentVariable("QA_REPO_ROOT") is { Length: > 0 } root
        ? root
        : CallSiteCensus.RepositoryRoot();

    public static readonly string Config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    public static readonly string[] FixtureIds =
    [
        $"{Ns}.Kind01Pass.First",
        $"{Ns}.Kind01Pass.Second",
        $"{Ns}.Kind01Pass.Third",
        $"{Ns}.Kind02Fail.Fails",
        $"{Ns}.Kind03Skip.ByAttribute",
        $"{Ns}.Kind03Skip.ByAssert",
        $"{Ns}.Kind04Cancel.AwaitsItsToken",
        $"{Ns}.Kind05Block.BlocksForEver",
        $"{Ns}.Kind06BlockForeground.BlocksWithAForegroundThread",
        $"{Ns}.Kind07FailFast.FailsFast",
        $"{Ns}.Kind08Slow.AwaitsItsTokenForAMinute",
        $"{Ns}.Kind09Readme.Adds_two_numbers",
        $"{Ns}.Kind09Readme.Counts_characters[0]",
        $"{Ns}.Kind09Readme.Counts_characters[1]",
        $"{Ns}.Kind09Readme.Adds[0]",
        $"{Ns}.Kind09Readme.Adds[1]",
        $"{Ns}.Kind09Readme.Parses_nested_tables",
        $"{Ns}.Kind09Readme.Reads_the_registry",
        $"{Ns}.Kind09ReadmeLifetime.Writes_to_its_output",
        $"{Ns}.Kind10After.First",
        $"{Ns}.Kind10After.Second",
        $"{Ns}.Kind10After.Third",
    ];

    // The tests of the kinds that finish by themselves, with the outcome each must end with.
    public static readonly (string Id, string Outcome)[] Finishing =
    [
        ($"{Ns}.Kind01Pass.First", "Passed"),
        ($"{Ns}.Kind01Pass.Second", "Passed"),
        ($"{Ns}.Kind01Pass.Third", "Passed"),
        ($"{Ns}.Kind02Fail.Fails", "Failed"),
        ($"{Ns}.Kind03Skip.ByAttribute", "Skipped"),
        ($"{Ns}.Kind03Skip.ByAssert", "Skipped"),
        ($"{Ns}.Kind04Cancel.AwaitsItsToken", "Failed"),
        ($"{Ns}.Kind10After.First", "Passed"),
        ($"{Ns}.Kind10After.Second", "Passed"),
        ($"{Ns}.Kind10After.Third", "Passed"),
    ];

    public static readonly string[] FinishingKinds = ["pass", "fail", "skip", "cancel", "after"];

    public static string FixtureExe =>
        Path.Combine(
            Root,
            "tests/Darkraise.Testing.Platform.Fixture/bin",
            Config,
            "net10.0",
            "darkraise-testing-platform-fixture"
        );

    public static string HostExe =>
        Path.Combine(
            Root,
            "tests/Darkraise.Testing.Platform.AcceptanceHost/bin",
            Config,
            "net10.0",
            "darkraise-testing-platform-acceptance-host"
        );

    public static string CoreDll =>
        Path.Combine(Root, "tests/Darkraise.Core.Tests/bin", Config, "net10.0", "darkraise-core-tests.dll");

    public static string CoreProject => Path.Combine(Root, "tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj");

    // The measured floor CI's framework-host steps pass as --minimum-expected-tests.
    public static int CiFrameworkFloor()
    {
        string workflow = File.ReadAllText(Path.Combine(Root, ".github/workflows/portable-tests.yml"));
        int[] floors =
        [
            .. Regex
                .Matches(workflow, @"(?i)darkraise[.-]core[.-]tests.*--minimum-expected-tests (\d+)")
                .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
                .Distinct(),
        ];
        Assert.True(floors.Length == 1, "portable-tests.yml framework floors: " + string.Join(", ", floors));
        return floors[0];
    }

    public sealed record Ran(int Exit, string Out, string Err, TimeSpan Elapsed)
    {
        public string All => Out + Err;
    }

    public sealed record Reported(Ran Run, string Trx, Dictionary<string, string> Outcomes, Dictionary<string, int> Counters);

    public sealed record Node(
        string Uid,
        string DisplayName,
        string Assembly,
        string Namespace,
        string TypeName,
        string Method,
        string ReturnType,
        string[] Parameters,
        string File,
        int Line
    );

    // Scratch deletes the folder it hands out, so the default lives in this test binary's own output: a folder shared
    // by the whole host would let a run in another checkout, or another pool job on the same host, delete this run's
    // files.
    public static string Scratch(string name)
    {
        string baseDirectory = Environment.GetEnvironmentVariable("QA_SCRATCH") is { Length: > 0 } given
            ? given
            : Path.Combine(AppContext.BaseDirectory, "qa-scratch");
        string path = Path.Combine(baseDirectory, "run", name);
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        Directory.CreateDirectory(path);
        return path;
    }

    private static ProcessStartInfo Start(string file, IEnumerable<string> args, string? workingDirectory)
    {
        ProcessStartInfo start = new(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Root,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return start;
    }

    public static Ran Run(string file, IEnumerable<string> args, TimeSpan timeout, string? workingDirectory = null)
    {
        string[] arguments = [.. args];
        Stopwatch clock = Stopwatch.StartNew();
        using Process process = Process.Start(Start(file, arguments, workingDirectory))!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException($"{file} {string.Join(' ', arguments)} did not exit within {timeout}.");
        }
        TimeSpan elapsed = clock.Elapsed;
        if (!Task.WaitAll([output, error], TimeSpan.FromSeconds(30)))
            throw new TimeoutException($"{file}: the output streams did not close after the process exited.");
        return new Ran(process.ExitCode, output.Result, error.Result, elapsed);
    }

    public static Ran Fixture(TimeSpan timeout, params string[] args) => Run(FixtureExe, args, timeout);

    public static Ran Dotnet(TimeSpan timeout, params string[] args) => Run("dotnet", args, timeout);

    public static Node[] ParseList(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..]);
        List<Node> nodes = [];
        foreach (JsonElement test in document.RootElement.GetProperty("tests").EnumerateArray())
        {
            // A case built by hand has no source, so its node carries no type and no location.
            bool typed = test.TryGetProperty("type", out JsonElement type);
            bool located = test.TryGetProperty("location", out JsonElement location);
            nodes.Add(
                new Node(
                    test.GetProperty("uid").GetString()!,
                    test.GetProperty("displayName").GetString()!,
                    typed ? type.GetProperty("assemblyFullName").GetString()! : "",
                    typed ? type.GetProperty("namespace").GetString()! : "",
                    typed ? type.GetProperty("typeName").GetString()! : "",
                    typed ? type.GetProperty("methodName").GetString()! : "",
                    typed ? type.GetProperty("returnTypeFullName").GetString()! : "",
                    typed ? [.. type.GetProperty("parameterTypeFullNames").EnumerateArray().Select(p => p.GetString()!)] : [],
                    located ? location.GetProperty("file").GetString()! : "",
                    located ? location.GetProperty("lineStart").GetInt32() : 0
                )
            );
        }
        return [.. nodes];
    }

    public static Node[] ListOf(string file, params string[] args)
    {
        Ran ran = file.EndsWith(".dll", StringComparison.Ordinal)
            ? Dotnet(Short, [file, "--list-tests", "json", .. args])
            : Run(file, ["--list-tests", "json", .. args], Short);
        // A shard that selects no test is the platform's "zero tests ran", exit 8, with an empty listing.
        Node[] nodes = ran.Out.Contains('{', StringComparison.Ordinal) ? ParseList(ran.Out) : [];
        Assert.True(
            ran.Exit == 0 || (ran.Exit == 8 && nodes.Length == 0 && args.Contains("--shard")),
            $"--list-tests json exited {ran.Exit}: {ran.All}"
        );
        return nodes;
    }

    private static readonly XNamespace TrxNs = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static string FromTrxOutcome(string outcome) =>
        outcome switch
        {
            "Passed" => "Passed",
            "Failed" or "Error" or "Timeout" => "Failed",
            "NotExecuted" => "Skipped",
            _ => outcome,
        };

    // A repeated test name gets a "#n" suffix, so a duplicate is kept rather than thrown away.
    public static Dictionary<string, string> TrxOutcomes(string file)
    {
        Dictionary<string, string> outcomes = new(StringComparer.Ordinal);
        foreach (XElement result in XDocument.Load(file).Descendants(TrxNs + "UnitTestResult"))
        {
            string name = (string)result.Attribute("testName")!;
            for (int n = 2; outcomes.ContainsKey(name); n++)
                name = (string)result.Attribute("testName")! + "#" + n;
            outcomes[name] = FromTrxOutcome((string)result.Attribute("outcome")!);
        }
        return outcomes;
    }

    public static Dictionary<string, int> TrxCounters(string file)
    {
        XElement? counters = XDocument.Load(file).Descendants(TrxNs + "Counters").FirstOrDefault();
        return counters is null
            ? []
            : counters.Attributes().ToDictionary(a => a.Name.LocalName, a => int.Parse(a.Value, CultureInfo.InvariantCulture));
    }

    public static Dictionary<string, string> JunitOutcomes(string file) =>
        XDocument
            .Load(file)
            .Descendants("testcase")
            .ToDictionary(
                test => (string)test.Attribute("name")!,
                test =>
                    test.Element("failure") is not null || test.Element("error") is not null ? "Failed"
                    : test.Element("skipped") is not null ? "Skipped"
                    : "Passed",
                StringComparer.Ordinal
            );

    public static Dictionary<string, string> JournalOutcomes(string file)
    {
        Dictionary<string, string> outcomes = new(StringComparer.Ordinal);
        foreach (string line in File.ReadAllLines(file))
        {
            string[] fields = line.Split('\t');
            if (fields[0] == "end")
                outcomes[fields[1]] = fields[2] == "NotRun" ? "Skipped" : fields[2];
        }
        return outcomes;
    }

    public static Reported Report(Ran run, string trx) => new(run, trx, TrxOutcomes(trx), TrxCounters(trx));

    public static bool JournalHasStart(string journal, string id)
    {
        if (!File.Exists(journal))
            return false;
        using FileStream stream = new(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n').Any(line => line == "start\t" + id);
    }

    public static int ExpectedShard(string key, int count)
    {
        uint hash = 2166136261;
        foreach (byte value in Encoding.UTF8.GetBytes(key))
            hash = unchecked((hash ^ value) * 16777619);
        return (int)(hash % (uint)count) + 1;
    }

    // The JIT run of Darkraise.Core.Tests under dotnet test, as the CI line of the spec runs it; shared by A1, A7, A10 and A14.
    public static readonly Lazy<Reported> Jit = new(() =>
    {
        string dir = Scratch("jit");
        string trx = Path.Combine(dir, "core-tests.trx");
        Ran run = Dotnet(
            TimeSpan.FromMinutes(15),
            "test",
            "--project",
            CoreProject,
            "-c",
            Config,
            "--no-build",
            "--not-trait",
            "Category=Timing",
            "--results-directory",
            dir,
            "--report-trx",
            "--report-trx-filename",
            "core-tests.trx",
            "--journal",
            Path.Combine(dir, "core-tests.journal")
        );
        return File.Exists(trx) ? Report(run, trx) : new Reported(run, trx, [], []);
    });

    public sealed record Published(Ran Publish, string Binary, Reported? Run);

    // The NativeAOT publish of Darkraise.Core.Tests for this machine's runtime and its run; shared by A7 and A14.
    public static readonly Lazy<Published> Aot = new(() =>
    {
        string dir = Scratch("aot");
        string output = Path.Combine(dir, "publish");
        Ran publish = Run(
            "dotnet",
            [
                "publish",
                CoreProject,
                "-c",
                "Release",
                "-r",
                RuntimeInformation.RuntimeIdentifier,
                "-o",
                output,
                "-m:2",
                "--disable-build-servers",
            ],
            TimeSpan.FromMinutes(25)
        );
        string binary = Path.Combine(output, OperatingSystem.IsWindows() ? "darkraise-core-tests.exe" : "darkraise-core-tests");
        if (publish.Exit != 0 || !File.Exists(binary))
            return new Published(publish, binary, null);
        string trx = Path.Combine(dir, "core-tests-aot.trx");
        Ran run = Run(
            binary,
            [
                "--not-trait",
                "Category=Timing",
                "--results-directory",
                dir,
                "--report-trx",
                "--report-trx-filename",
                "core-tests-aot.trx",
                "--journal",
                Path.Combine(dir, "core-tests-aot.journal"),
            ],
            TimeSpan.FromMinutes(15)
        );
        return new Published(publish, binary, File.Exists(trx) ? Report(run, trx) : new Reported(run, trx, [], []));
    });
}

public sealed class TestingPlatformToolingAcceptance
{
    private static string Describe(QaTooling.Ran ran) => $"exit {ran.Exit}\n{ran.Out}\n{ran.Err}";

    // ---------------------------------------------------------------- A1
    [Fact]
    public void a1_dotnet_test_runs_every_core_test_and_exits_0()
    {
        QaTooling.Reported jit = QaTooling.Jit.Value;
        Assert.True(jit.Run.Exit == 0, "dotnet test: " + Describe(jit.Run));

        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.CoreDll);
        int total = jit.Counters["total"];
        int floor = QaTooling.CiFrameworkFloor();
        Assert.True(total >= floor, $"{total} tests ran; CI expects at least {floor}");
        Assert.Equal(0, jit.Counters["failed"]);
        Assert.Equal(0, jit.Counters["timeout"]);
        Assert.Equal(total, jit.Outcomes.Count);
        Assert.True(listed.Length >= total, $"{listed.Length} listed, {total} ran");
        HashSet<string> displayNames = [.. listed.Select(node => node.DisplayName)];
        string[] unlisted = [.. jit.Outcomes.Keys.Where(name => !displayNames.Contains(name))];
        Assert.True(unlisted.Length == 0, "not listed: " + string.Join(", ", unlisted));
        Assert.DoesNotContain("Failed", jit.Outcomes.Values);
    }

    // ---------------------------------------------------------------- A2
    [Fact]
    public void a2_the_fixture_uid_array_is_the_registry_ids_in_registry_order()
    {
        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.FixtureExe);

        Assert.Equal(QaTooling.FixtureIds, listed.Select(node => node.Uid));
    }

    [Fact]
    public void a2_the_core_tests_listing_keeps_the_uids_captured_at_2c92ba388_in_order()
    {
        string[] captured = File.ReadAllLines(
            Path.Combine(QaTooling.Root, "tests/Darkraise.Tests/testing-platform-tooling.core-tests-baseline.txt")
        );
        Assert.Equal(956, captured.Length);

        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.CoreDll);

        int next = 0;
        foreach (QaTooling.Node node in listed)
        {
            if (next < captured.Length && node.Uid == captured[next])
                next++;
        }
        Assert.True(next == captured.Length, next < captured.Length ? $"{captured[next]} missing or out of order" : "");
    }

    // ---------------------------------------------------------------- A3
    [Fact]
    public void a3_each_fixture_node_carries_its_file_line_namespace_type_and_method()
    {
        string fixtures = Path.Combine(QaTooling.Root, "tests/Darkraise.Testing.Fixture");
        string tests = Path.Combine(fixtures, "FixtureTests.cs");
        string samples = Path.Combine(fixtures, "ReadmeSamples.cs");
        string[] none = [];
        Dictionary<string, (string File, int Line, string ReturnType, string[] Parameters)> expected = [];
        string? type = null;
        string[] lines = File.ReadAllLines(tests);
        for (int i = 0; i < lines.Length; i++)
        {
            Match declaration = Regex.Match(lines[i], @"^public class (\w+)");
            if (declaration.Success)
                type = declaration.Groups[1].Value;
            Match method = Regex.Match(lines[i], @"^\s+public (void|async Task) (\w+)\(\)");
            if (method.Success)
            {
                expected[$"{QaTooling.Ns}.{type}.{method.Groups[2].Value}"] = (
                    tests,
                    i + 1,
                    method.Groups[1].Value == "void" ? "System.Void" : "System.Threading.Tasks.Task",
                    none
                );
            }
        }
        string[] text = ["System.String", "System.Int32"];
        string[] three = ["System.Int32", "System.Int32", "System.Int32"];
        // The sample file's methods, read off its lines (a theory row shares its method's line).
        expected[$"{QaTooling.Ns}.Kind09Readme.Adds_two_numbers"] = (samples, 9, "System.Void", none);
        expected[$"{QaTooling.Ns}.Kind09Readme.Counts_characters[0]"] = (samples, 17, "System.Void", text);
        expected[$"{QaTooling.Ns}.Kind09Readme.Counts_characters[1]"] = (samples, 17, "System.Void", text);
        expected[$"{QaTooling.Ns}.Kind09Readme.Adds[0]"] = (samples, 26, "System.Void", three);
        expected[$"{QaTooling.Ns}.Kind09Readme.Adds[1]"] = (samples, 26, "System.Void", three);
        expected[$"{QaTooling.Ns}.Kind09Readme.Parses_nested_tables"] = (samples, 32, "System.Void", none);
        expected[$"{QaTooling.Ns}.Kind09Readme.Reads_the_registry"] = (samples, 35, "System.Void", none);
        expected[$"{QaTooling.Ns}.Kind09ReadmeLifetime.Writes_to_its_output"] = (samples, 66, "System.Void", none);
        Assert.Equal(QaTooling.FixtureIds.Length, expected.Count);

        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.FixtureExe);

        Assert.Equal(expected.Count, listed.Length);
        foreach (QaTooling.Node node in listed)
        {
            (string file, int line, string returnType, string[] parameters) = expected[node.Uid];
            Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(node.File));
            Assert.Equal(line, node.Line);
            Assert.Equal(QaTooling.Ns, node.Namespace);
            Assert.StartsWith($"{node.Namespace}.{node.TypeName}.{node.Method}", node.Uid, StringComparison.Ordinal);
            Assert.Equal(returnType, node.ReturnType);
            Assert.Equal(parameters, node.Parameters);
            Assert.Contains(" " + node.Method + "(", File.ReadAllLines(file)[node.Line - 1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void a3_every_core_tests_node_names_a_real_source_line_of_its_method()
    {
        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.CoreDll);
        string sources =
            Path.GetFullPath(Path.Combine(QaTooling.Root, "tests/Darkraise.Core.Tests")) + Path.DirectorySeparatorChar;
        Dictionary<string, string[]> files = [];

        foreach (QaTooling.Node node in listed)
        {
            string file = Path.GetFullPath(node.File);
            Assert.True(file.StartsWith(sources, StringComparison.Ordinal), $"{node.Uid}: {file} is not under {sources}");
            if (!files.TryGetValue(file, out string[]? text))
                files[file] = text = File.ReadAllLines(file);
            Assert.True(node.Line >= 1 && node.Line <= text.Length, $"{node.Uid}: line {node.Line} of {text.Length}");
            Assert.Contains(node.Method, text[node.Line - 1], StringComparison.Ordinal);
            Assert.False(string.IsNullOrEmpty(node.Namespace), node.Uid);
            Assert.StartsWith(
                $"{node.Namespace}.{node.TypeName.Replace('+', '.')}.{node.Method}",
                node.Uid,
                StringComparison.Ordinal
            );
            Assert.Equal("darkraise-core-tests", node.Assembly);
        }
    }

    // ---------------------------------------------------------------- A4
    [Fact]
    public void a4_filter_uid_runs_only_that_test()
    {
        foreach (string id in new[] { $"{QaTooling.Ns}.Kind01Pass.Second", $"{QaTooling.Ns}.Kind10After.Third" })
        {
            string dir = QaTooling.Scratch("a4-uid");
            QaTooling.Ran run = QaTooling.Fixture(
                QaTooling.Short,
                "--filter-uid",
                id,
                "--results-directory",
                dir,
                "--report-trx",
                "--report-trx-filename",
                "a4.trx"
            );

            Assert.True(run.Exit == 0, Describe(run));
            Assert.Equal([id], QaTooling.TrxOutcomes(Path.Combine(dir, "a4.trx")).Keys);
        }
    }

    [Fact]
    public void a4_filter_uid_runs_only_that_test_of_core_tests()
    {
        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.CoreDll);
        QaTooling.Node chosenNode = listed.First(node => node.Uid.Contains('[', StringComparison.Ordinal));
        string id = chosenNode.Uid;
        string dir = QaTooling.Scratch("a4-core");

        QaTooling.Ran run = QaTooling.Dotnet(
            QaTooling.Short,
            QaTooling.CoreDll,
            "--filter-uid",
            id,
            "--results-directory",
            dir,
            "--report-trx",
            "--report-trx-filename",
            "a4.trx"
        );

        Assert.True(run.Exit == 0, Describe(run));
        Assert.Equal([chosenNode.DisplayName], QaTooling.TrxOutcomes(Path.Combine(dir, "a4.trx")).Keys);
    }

    [Fact]
    public void a4_treenode_filter_runs_only_that_class()
    {
        (string Class, string[] Ids)[] classes =
        [
            ("Kind01Pass", [.. QaTooling.FixtureIds.Where(id => id.Contains(".Kind01Pass.", StringComparison.Ordinal))]),
            ("Kind10After", [.. QaTooling.FixtureIds.Where(id => id.Contains(".Kind10After.", StringComparison.Ordinal))]),
            ("Kind03Skip", [.. QaTooling.FixtureIds.Where(id => id.Contains(".Kind03Skip.", StringComparison.Ordinal))]),
        ];
        foreach ((string name, string[] ids) in classes)
        {
            string dir = QaTooling.Scratch("a4-tree");
            QaTooling.Ran run = QaTooling.Fixture(
                QaTooling.Short,
                "--treenode-filter",
                $"/*/{QaTooling.Ns}/{name}/*",
                "--results-directory",
                dir,
                "--report-trx",
                "--report-trx-filename",
                "a4.trx"
            );

            Assert.True(run.Exit == 0, Describe(run));
            Assert.Equal(
                ids.Order(StringComparer.Ordinal),
                QaTooling.TrxOutcomes(Path.Combine(dir, "a4.trx")).Keys.Order(StringComparer.Ordinal)
            );
        }
    }

    [Fact]
    public void a4_treenode_filter_runs_only_one_class_of_core_tests()
    {
        QaTooling.Node[] listed = QaTooling.ListOf(QaTooling.CoreDll);
        var chosen = listed
            .Where(node => Regex.IsMatch(node.TypeName, @"^\w+$") && Regex.IsMatch(node.Namespace, @"^[\w.]+$"))
            .GroupBy(node => (node.Namespace, node.TypeName))
            .Where(group => group.Count() >= 2)
            .OrderBy(group => group.Count())
            .ThenBy(group => group.Key.TypeName, StringComparer.Ordinal)
            .First();
        string dir = QaTooling.Scratch("a4-core-tree");

        QaTooling.Ran run = QaTooling.Dotnet(
            QaTooling.Short,
            QaTooling.CoreDll,
            "--treenode-filter",
            $"/*/{chosen.Key.Namespace}/{chosen.Key.TypeName}/*",
            "--results-directory",
            dir,
            "--report-trx",
            "--report-trx-filename",
            "a4.trx"
        );

        Assert.True(run.Exit == 0, Describe(run));
        Assert.Equal(
            chosen.Select(node => node.DisplayName).Order(StringComparer.Ordinal),
            QaTooling.TrxOutcomes(Path.Combine(dir, "a4.trx")).Keys.Order(StringComparer.Ordinal)
        );
    }

    // ---------------------------------------------------------------- A5
    [Fact]
    public async Task a5_trx_junit_and_journal_agree_with_each_other_and_with_the_framework_host()
    {
        string dir = QaTooling.Scratch("a5");
        string[] selection = [.. QaTooling.FinishingKinds.SelectMany(kind => new[] { "--trait", "Kind=" + kind })];
        QaTooling.Ran platform = QaTooling.Fixture(
            QaTooling.Short,
            [
                .. selection,
                "--results-directory",
                dir,
                "--report-trx",
                "--report-trx-filename",
                "p.trx",
                "--junit",
                Path.Combine(dir, "p.xml"),
                "--journal",
                Path.Combine(dir, "p.journal"),
            ]
        );
        Assert.Equal(2, platform.Exit);

        FwCase[] cases =
        [
            .. QaTooling.Finishing.Select(item => new FwCase
            {
                Id = item.Id,
                Skip = item.Id.Contains(".Kind03Skip.", StringComparison.Ordinal) ? "skipped" : null,
                Timeout = item.Id.Contains(".Kind04Cancel.", StringComparison.Ordinal) ? TimeSpan.FromMilliseconds(300) : null,
                Body =
                    item.Id.Contains(".Kind02Fail.", StringComparison.Ordinal) ? _ => throw new InvalidOperationException("fails")
                    : item.Id.Contains(".Kind04Cancel.", StringComparison.Ordinal)
                        ? async context => await Task.Delay(Timeout.Infinite, context.CancellationToken)
                    : _ => default,
            }),
        ];
        StringWriter output = new();
        StringWriter error = new();
        int code = await FwHost.RunAsync(
            [
                "--results",
                Path.Combine(dir, "f.trx"),
                "--junit",
                Path.Combine(dir, "f.xml"),
                "--journal",
                Path.Combine(dir, "f.journal"),
            ],
            cases,
            output,
            error,
            TimeProvider.System,
            CancellationToken.None
        );
        Assert.Equal(1, code);

        Dictionary<string, string> expected = QaTooling.Finishing.ToDictionary(item => item.Id, item => item.Outcome);
        (string Source, Dictionary<string, string> Outcomes)[] sources =
        [
            ("platform trx", QaTooling.TrxOutcomes(Path.Combine(dir, "p.trx"))),
            ("platform junit", QaTooling.JunitOutcomes(Path.Combine(dir, "p.xml"))),
            ("platform journal", QaTooling.JournalOutcomes(Path.Combine(dir, "p.journal"))),
            ("framework trx", QaTooling.TrxOutcomes(Path.Combine(dir, "f.trx"))),
            ("framework junit", QaTooling.JunitOutcomes(Path.Combine(dir, "f.xml"))),
            ("framework journal", QaTooling.JournalOutcomes(Path.Combine(dir, "f.journal"))),
        ];
        foreach ((string source, Dictionary<string, string> outcomes) in sources)
        {
            Assert.True(
                expected
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .SequenceEqual(outcomes.OrderBy(pair => pair.Key, StringComparer.Ordinal)),
                $"{source}: {string.Join("; ", outcomes.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value))}"
            );
            Assert.Equal(6, outcomes.Values.Count(value => value == "Passed"));
            Assert.Equal(2, outcomes.Values.Count(value => value == "Failed"));
            Assert.Equal(2, outcomes.Values.Count(value => value == "Skipped"));
        }

        foreach (string junit in new[] { "p.xml", "f.xml" })
        {
            XElement suite = XDocument.Load(Path.Combine(dir, junit)).Root!;
            Assert.Equal("10", (string?)suite.Attribute("tests"));
            Assert.Equal("2", (string?)suite.Attribute("failures"));
            Assert.Equal("2", (string?)suite.Attribute("skipped"));
        }
        Dictionary<string, int> counters = QaTooling.TrxCounters(Path.Combine(dir, "p.trx"));
        Assert.Equal(10, counters["total"]);
        Assert.Equal(6, counters["passed"]);
        Assert.Equal(2, counters["notExecuted"]);
        Assert.Equal(2, counters["failed"] + counters["timeout"]);
    }

    // ---------------------------------------------------------------- A6
    [Fact]
    public void a6_fewer_tests_run_than_the_minimum_exits_9_even_when_every_test_passed()
    {
        QaTooling.Ran fewer = QaTooling.Fixture(QaTooling.Short, "--trait", "Kind=pass", "--minimum-expected-tests", "4");
        QaTooling.Ran enough = QaTooling.Fixture(QaTooling.Short, "--trait", "Kind=pass", "--minimum-expected-tests", "3");

        Assert.True(enough.Exit == 0, "three passing tests, minimum 3: " + Describe(enough));
        Assert.Contains("succeeded: 3", enough.Out, StringComparison.Ordinal);
        Assert.True(fewer.Exit == 9, "three passing tests, minimum 4: " + Describe(fewer));
        Assert.Contains("succeeded: 3", fewer.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("failed: 1", fewer.Out, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- A7
    [Fact]
    public void a7_the_native_aot_publish_has_no_warning_and_runs_with_the_jit_counts()
    {
        QaTooling.Reported jit = QaTooling.Jit.Value;
        QaTooling.Published aot = QaTooling.Aot.Value;

        Assert.True(aot.Publish.Exit == 0, "publish: " + Describe(aot.Publish));
        Assert.DoesNotMatch(new Regex(@"\bIL\d{4}\b"), aot.Publish.All);
        // On macOS dsymutil reports the clang module caches the runtime pack's static libraries were built with, which
        // exist on no other machine: the native toolchain's message about the pack, not a trim or AOT warning.
        string publish = Regex.Replace(
            aot.Publish.All,
            @"^EXEC : warning : .+/clang/ModuleCache/.+\.pcm: No such file or directory.*$",
            "",
            RegexOptions.Multiline
        );
        Assert.DoesNotMatch(new Regex(@"warning", RegexOptions.IgnoreCase), publish);
        Assert.NotNull(aot.Run);
        Assert.True(aot.Run.Run.Exit == 0, "native run: " + Describe(aot.Run.Run));
        foreach (string counter in new[] { "total", "passed", "failed", "timeout", "notExecuted", "error" })
            Assert.Equal(jit.Counters[counter], aot.Run.Counters[counter]);
        Assert.Equal(
            jit.Outcomes.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            aot.Run.Outcomes.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        );
    }

    // ---------------------------------------------------------------- A8
    [Theory]
    [InlineData("Kind02Fail", "failed", "timeout", "notExecuted")]
    [InlineData("Kind04Cancel", "timeout", "failed", "notExecuted")]
    [InlineData("Kind03Skip", "notExecuted", "failed", "timeout")]
    public void a8_a_throwing_timed_out_or_skipped_test_never_reaches_the_platform_as_passed(
        string kind,
        string counted,
        string other,
        string another
    )
    {
        string dir = QaTooling.Scratch("a8-" + kind);
        QaTooling.Ran run = QaTooling.Fixture(
            QaTooling.Short,
            "--filter",
            "." + kind + ".",
            "--results-directory",
            dir,
            "--report-trx",
            "--report-trx-filename",
            "a8.trx"
        );

        string trx = Path.Combine(dir, "a8.trx");
        Assert.True(File.Exists(trx), Describe(run));
        Dictionary<string, int> counters = QaTooling.TrxCounters(trx);
        Dictionary<string, string> outcomes = QaTooling.TrxOutcomes(trx);
        int total = kind == "Kind03Skip" ? 2 : 1;
        Assert.Equal(total, counters["total"]);
        Assert.Equal(0, counters["passed"]);
        Assert.Equal(total, counters[counted]);
        Assert.Equal(0, counters[other]);
        Assert.Equal(0, counters[another]);
        Assert.DoesNotContain("Passed", outcomes.Values);
        Assert.Contains("succeeded: 0", run.Out, StringComparison.Ordinal);
        if (kind != "Kind03Skip")
            Assert.Equal(2, run.Exit);
    }

    // ---------------------------------------------------------------- A9
    private static readonly string[] HostIds =
    [
        .. Enumerable
            .Range(0, 12)
            .SelectMany(group => Enumerable.Range(0, 4).Select(test => $"Shards.Group{group:00}.Test{test}")),
    ];

    private static string HostGroup(string id) => id[..id.LastIndexOf('.')];

    private static string HostKey(string id)
    {
        int group = int.Parse(HostGroup(id)["Shards.Group".Length..], CultureInfo.InvariantCulture);
        return group < 6 ? "collection-one"
            : group < 9 ? "collection-two"
            : HostGroup(id);
    }

    private static FwCase[] HostCases() =>
        [
            .. HostIds.Select(id => new FwCase
            {
                Id = id,
                Group = HostGroup(id),
                Resources = HostKey(id) == HostGroup(id) ? [] : [HostKey(id)],
                Body = _ => default,
            }),
        ];

    private static void BuildHost()
    {
        QaTooling.Ran build = QaTooling.Dotnet(
            TimeSpan.FromMinutes(10),
            "build",
            Path.Combine(
                QaTooling.Root,
                "tests/Darkraise.Testing.Platform.AcceptanceHost/Darkraise.Testing.Platform.AcceptanceHost.csproj"
            ),
            "-c",
            QaTooling.Config,
            "-m:2",
            "--disable-build-servers",
            "-nologo",
            "-v",
            "q"
        );
        Assert.True(build.Exit == 0, "building the acceptance host: " + Describe(build));
    }

    [Fact]
    public void a9_core_tests_shards_are_disjoint_cover_every_test_and_keep_a_class_together()
    {
        QaTooling.Node[] all = QaTooling.ListOf(QaTooling.CoreDll);
        for (int count = 1; count <= 8; count++)
        {
            Dictionary<string, int> shardOf = new(StringComparer.Ordinal);
            for (int index = 1; index <= count; index++)
            {
                QaTooling.Node[] part = QaTooling.ListOf(QaTooling.CoreDll, "--shard", $"{index}/{count}");
                foreach (QaTooling.Node node in part)
                    Assert.True(
                        shardOf.TryAdd(node.Uid, index),
                        $"{count}: {node.Uid} is in shard {shardOf[node.Uid]} and {index}"
                    );
            }

            Assert.Equal(all.Length, shardOf.Count);
            Assert.Equal(all.Select(node => node.Uid).Order(StringComparer.Ordinal), shardOf.Keys.Order(StringComparer.Ordinal));
            foreach (var group in all.GroupBy(node => node.Namespace + "." + node.TypeName))
                Assert.True(
                    group.Select(node => shardOf[node.Uid]).Distinct().Count() == 1,
                    $"{count}: class {group.Key} is split over shards"
                );
            if (count == 8)
                Assert.True(shardOf.Values.Distinct().Count() >= 4, "eight shards leave most shards empty");
        }
    }

    [Fact]
    public async Task a9_collections_stay_together_and_the_framework_and_platform_options_select_the_same_tests()
    {
        BuildHost();
        for (int count = 1; count <= 8; count++)
        {
            Dictionary<string, int> shardOf = new(StringComparer.Ordinal);
            for (int index = 1; index <= count; index++)
            {
                string[] platform =
                [
                    .. QaTooling.ListOf(QaTooling.HostExe, "--shard", $"{index}/{count}").Select(node => node.Uid),
                ];

                StringWriter output = new();
                int code = await FwHost.RunAsync(
                    ["--list", "--shard", $"{index}/{count}"],
                    HostCases(),
                    output,
                    new StringWriter(),
                    TimeProvider.System,
                    CancellationToken.None
                );
                string[] framework =
                [
                    .. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')),
                ];

                Assert.True(code == 0 || (code == 3 && framework.Length == 0), $"framework --shard {index}/{count}: exit {code}");
                Assert.Equal(framework, platform);
                string[] expected = [.. HostIds.Where(id => QaTooling.ExpectedShard(HostKey(id), count) == index)];
                Assert.Equal(expected, platform);
                foreach (string id in platform)
                    Assert.True(shardOf.TryAdd(id, index), $"{count}: {id} is in two shards");
            }

            Assert.Equal(HostIds.Order(StringComparer.Ordinal), shardOf.Keys.Order(StringComparer.Ordinal));
            foreach (string collection in new[] { "collection-one", "collection-two" })
                Assert.Single(HostIds.Where(id => HostKey(id) == collection).Select(id => shardOf[id]).Distinct());
            foreach (var group in HostIds.GroupBy(HostGroup))
                Assert.Single(group.Select(id => shardOf[id]).Distinct());
        }
    }

    // ---------------------------------------------------------------- A10
    [Fact]
    public void a10_the_coverage_report_names_a_source_file_under_src_darkraise()
    {
        Assert.SkipWhen(
            OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64,
            "the host's testconfig.json keeps only dynamic instrumentation, which does not run on macOS arm64."
        );
        QaTooling.Reported jit = QaTooling.Jit.Value;
        Assert.True(jit.Run.Exit == 0, "dotnet test: " + Describe(jit.Run));
        int expected = jit.Counters["total"] - jit.Counters["notExecuted"];
        string dir = QaTooling.Scratch("a10");
        // Coverage runs on a copy: with static instrumentation on (the host's testconfig.json turns it off), it
        // rewrites the assemblies in place, and a killed run would leave the shared output folder instrumented.
        string host = Path.Combine(dir, "host");
        string output = Path.GetDirectoryName(QaTooling.CoreDll)!;
        foreach (string file in Directory.GetFiles(output, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(host, Path.GetRelativePath(output, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        QaTooling.Ran run = QaTooling.Dotnet(
            TimeSpan.FromMinutes(20),
            "test",
            "--test-modules",
            Path.GetFileName(QaTooling.CoreDll),
            "--root-directory",
            host,
            "--not-trait",
            "Category=Timing",
            "--minimum-expected-tests",
            expected.ToString(CultureInfo.InvariantCulture),
            "--results-directory",
            dir,
            "--coverage",
            "--coverage-output-format",
            "cobertura",
            "--coverage-output",
            "core-tests.cobertura.xml"
        );
        Assert.True(run.Exit == 0, Describe(run));

        string[] reports = Directory.GetFiles(dir, "core-tests.cobertura.xml", SearchOption.AllDirectories);
        string report = Assert.Single(reports);
        XDocument document = XDocument.Load(report);
        string[] sources = [.. document.Descendants("source").Select(source => source.Value)];
        string prefix = Path.GetFullPath(Path.Combine(QaTooling.Root, "src/Darkraise")).Replace('\\', '/') + "/";
        string[] named =
        [
            .. document
                .Descendants("class")
                .Select(@class => ((string?)@class.Attribute("filename") ?? "").Replace('\\', '/'))
                .SelectMany(file =>
                    Path.IsPathRooted(file)
                        ? new[] { file }
                        : sources.Select(source => Path.Combine(source, file).Replace('\\', '/'))
                ),
        ];

        Assert.Contains(named, file => file.StartsWith(prefix, StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- A11
    private static XElement[] Elements(XDocument project, string name) => [.. project.Descendants(name)];

    // The evaluated PackageReference items, so a package added by a props or targets file counts too.
    private static string[] PackageReferences(string project)
    {
        QaTooling.Ran evaluated = QaTooling.Dotnet(
            QaTooling.Short,
            "msbuild",
            project,
            "-getItem:PackageReference",
            "-p:Configuration=" + QaTooling.Config,
            "-nologo"
        );
        Assert.True(evaluated.Exit == 0, Describe(evaluated));
        using JsonDocument document = JsonDocument.Parse(evaluated.Out);
        return
        [
            .. document
                .RootElement.GetProperty("Items")
                .GetProperty("PackageReference")
                .EnumerateArray()
                .Select(item => item.GetProperty("Identity").GetString()!),
        ];
    }

    [Fact]
    public void a11_darkraise_testing_references_no_package()
    {
        XDocument project = XDocument.Load(Path.Combine(QaTooling.Root, "src/Darkraise.Testing/Darkraise.Testing.csproj"));

        Assert.Empty(Elements(project, "PackageReference"));
        Assert.Empty(PackageReferences(Path.Combine(QaTooling.Root, "src/Darkraise.Testing/Darkraise.Testing.csproj")));
    }

    [Fact]
    public void a11_darkraise_aot_keeps_no_package_two_project_references_and_runs_every_check()
    {
        string path = Path.Combine(QaTooling.Root, "tests/Darkraise.AotTests/Darkraise.AotTests.csproj");
        XDocument project = XDocument.Load(path);

        Assert.Empty(Elements(project, "PackageReference"));
        Assert.Equal(
            ["Darkraise.Testing.csproj", "Darkraise.csproj"],
            Elements(project, "ProjectReference")
                .Select(reference => Path.GetFileName(reference.Attribute("Include")!.Value.Replace('\\', '/')))
                .Order(StringComparer.Ordinal)
                .ToArray()
        );
        Assert.Empty(PackageReferences(path));

        QaTooling.Ran checks = QaTooling.Dotnet(
            QaTooling.Short,
            Path.Combine(QaTooling.Root, "tests/Darkraise.AotTests/bin", QaTooling.Config, "net10.0/darkraise-aot.dll"),
            "--minimum-expected-checks",
            Darkraise.AotTests.CheckRegistry.All.Count.ToString(CultureInfo.InvariantCulture)
        );
        Assert.True(checks.Exit == 0, Describe(checks));
        Match counted = Regex.Match(checks.All, @"\b(\d+) checks\b");
        Assert.True(counted.Success, Describe(checks));
        Assert.Equal(Darkraise.AotTests.CheckRegistry.All.Count.ToString(CultureInfo.InvariantCulture), counted.Groups[1].Value);
    }

    [Fact]
    public void a11_the_existing_aot_project_guard_passes()
    {
        string tests = Path.Combine(
            AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "Darkraise.Tests.exe" : "Darkraise.Tests"
        );
        Assert.True(File.Exists(tests), tests);

        QaTooling.Ran run = QaTooling.Run(
            tests,
            [
                "--no-ansi",
                "--filter",
                "FullyQualifiedName~Darkraise.Tests.Aot.AotProjectTests.The_app_is_a_plain_native_aot_host",
            ],
            QaTooling.Short
        );

        Assert.True(run.Exit == 0, Describe(run));
        Assert.Contains("succeeded: 1", run.Out, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- A12
    [Fact]
    public void a12_a_killed_run_leaves_a_journal_the_ci_rebuild_command_turns_into_a_trx()
    {
        string dir = QaTooling.Scratch("a12");
        string journal = Path.Combine(dir, "killed.journal");
        string report = Path.Combine(dir, "killed.trx");
        string slow = $"{QaTooling.Ns}.Kind08Slow.AwaitsItsTokenForAMinute";
        ProcessStartInfo start = new(QaTooling.FixtureExe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = QaTooling.Root,
        };
        foreach (
            string arg in new[]
            {
                "--filter",
                "Kind08Slow",
                "--filter",
                "Kind10After",
                "--workers",
                "1",
                "--results-directory",
                dir,
                "--report-trx",
                "--report-trx-filename",
                "killed.trx",
                "--journal",
                journal,
            }
        )
            start.ArgumentList.Add(arg);
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        try
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!QaTooling.JournalHasStart(journal, slow))
            {
                Assert.False(process.HasExited, "the fixture ended before the slow test started");
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "the slow test did not start within 60 s");
                Thread.Sleep(50);
            }
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        Assert.False(File.Exists(report), "a TRX exists at the report path after the kill");

        string rebuilt = Path.Combine(dir, "rebuilt.trx");
        QaTooling.Ran rebuild = QaTooling.Dotnet(
            QaTooling.Short,
            QaTooling.CoreDll,
            "--report-from",
            journal,
            "--results",
            rebuilt
        );

        Assert.True(File.Exists(rebuilt), Describe(rebuild));
        Dictionary<string, string> outcomes = QaTooling.TrxOutcomes(rebuilt);
        Assert.Equal("Failed", outcomes[slow]);
        foreach (string after in new[] { "First", "Second", "Third" })
            Assert.Equal("Skipped", outcomes[$"{QaTooling.Ns}.Kind10After.{after}"]);
        Assert.Equal(4, outcomes.Count);
        XElement[] results =
        [
            .. XDocument.Load(rebuilt).Descendants("{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}UnitTestResult"),
        ];
        Assert.All(
            results.Where(result => ((string)result.Attribute("testName")!).Contains("Kind10After", StringComparison.Ordinal)),
            result => Assert.Equal("NotExecuted", (string?)result.Attribute("outcome"))
        );
    }

    // ---------------------------------------------------------------- A14
    private static string StepScript(string workflow, string step)
    {
        string[] lines = File.ReadAllLines(workflow);
        int start = Array.FindIndex(lines, line => line.Trim() == "- name: " + step);
        Assert.True(start >= 0, $"{workflow} has no step {step}");
        int run = Array.FindIndex(lines, start, line => line.Trim() == "run: |");
        Assert.True(run > start, $"step {step} has no run block");
        int indent = lines[run + 1].Length - lines[run + 1].TrimStart().Length;
        List<string> script = [];
        for (int i = run + 1; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length > 0 && lines[i].Length - lines[i].TrimStart().Length < indent)
                break;
            script.Add(lines[i].Length >= indent ? lines[i][indent..] : "");
        }
        return string.Join('\n', script);
    }

    [Fact]
    public void a14_the_framework_runs_agree_step_passes_over_both_hosts_on_the_platform()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the Framework runs agree step runs only in the Linux job.");
        QaTooling.Reported jit = QaTooling.Jit.Value;
        QaTooling.Published aot = QaTooling.Aot.Value;
        Assert.True(jit.Run.Exit == 0, Describe(jit.Run));
        Assert.NotNull(aot.Run);
        Assert.True(aot.Run.Run.Exit == 0, Describe(aot.Run.Run));

        string workflow = Path.Combine(QaTooling.Root, ".github/workflows/portable-tests.yml");
        string jitStep = StepScript(workflow, "Framework tests (JIT)");
        string nativeStep = StepScript(workflow, "Framework tests (linux-x64)");
        Assert.Contains(
            "dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj",
            jitStep,
            StringComparison.Ordinal
        );
        Assert.Contains("--report-trx", jitStep, StringComparison.Ordinal);
        Assert.Contains("--report-trx", nativeStep, StringComparison.Ordinal);
        Assert.Contains("darkraise-core-tests", nativeStep, StringComparison.Ordinal);

        string dir = QaTooling.Scratch("a14");
        string runner = Path.Combine(dir, "runner");
        Directory.CreateDirectory(Path.Combine(dir, "test-results/core-tests"));
        Directory.CreateDirectory(Path.Combine(dir, "test-results/core-tests-aot"));
        Directory.CreateDirectory(runner);
        File.Copy(jit.Trx, Path.Combine(dir, "test-results/core-tests/core-tests.trx"));
        File.Copy(aot.Run.Trx, Path.Combine(dir, "test-results/core-tests-aot/core-tests-aot.trx"));
        QaTooling.Ran jitList = QaTooling.Dotnet(QaTooling.Short, QaTooling.CoreDll, "--list-tests", "json");
        QaTooling.Ran aotList = QaTooling.Run(aot.Binary, ["--list-tests", "json"], QaTooling.Short);
        Assert.Equal(0, jitList.Exit);
        Assert.Equal(0, aotList.Exit);
        File.WriteAllText(Path.Combine(runner, "core-tests.list.json"), jitList.Out);
        File.WriteAllText(Path.Combine(runner, "core-tests-aot.list.json"), aotList.Out);

        string script = StepScript(workflow, "Framework runs agree")
            .Replace("python3 tools/", $"python3 {QaTooling.Root}/tools/", StringComparison.Ordinal);
        ProcessStartInfo start = new("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = dir,
        };
        start.ArgumentList.Add("-euo");
        start.ArgumentList.Add("pipefail");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        start.Environment["RUNNER_TEMP"] = runner;
        start.Environment["GITHUB_WORKSPACE"] = dir;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(2)), "the step script did not finish");
        Assert.True(process.ExitCode == 0, $"the step script exited {process.ExitCode}\n{output.Result}\n{error.Result}");
    }

    // ---------------------------------------------------------------- A15
    [Fact]
    public void a15_a_test_that_ignores_its_timeout_ends_the_process_with_exit_10_and_is_published_as_timeout()
    {
        string dir = QaTooling.Scratch("a15");
        string id = $"{QaTooling.Ns}.Kind05Block.BlocksForEver";

        QaTooling.Ran run = QaTooling.Fixture(
            TimeSpan.FromMinutes(3),
            "--filter",
            "Kind05Block",
            "--results-directory",
            dir,
            "--report-trx",
            "--report-trx-filename",
            "a15.trx"
        );

        Assert.True(run.Exit == 10, Describe(run));
        Assert.True(
            run.Elapsed < TimeSpan.FromSeconds(1 + 30),
            $"the process took {run.Elapsed.TotalSeconds:F1} s for a 1 s limit"
        );
        Assert.Contains(id, run.All, StringComparison.Ordinal);
        Assert.Contains("did not stop", run.All, StringComparison.Ordinal);
        string trx = Path.Combine(dir, "a15.trx");
        Assert.True(File.Exists(trx), Describe(run));
        Dictionary<string, int> counters = QaTooling.TrxCounters(trx);
        Assert.Equal(1, counters["timeout"]);
        Assert.Equal(0, counters["passed"]);
    }

    // ---------------------------------------------------------------- A16
    [Fact]
    public void a16_a_journal_path_that_cannot_be_opened_exits_10_naming_the_path_never_8()
    {
        string dir = QaTooling.Scratch("a16");
        string aFile = Path.Combine(dir, "plain-file");
        File.WriteAllText(aFile, "not a directory");
        string[] paths = [Path.Combine(aFile, "run.journal"), dir];
        foreach (string path in paths)
        {
            QaTooling.Ran run = QaTooling.Fixture(QaTooling.Short, "--trait", "Kind=pass", "--journal", path);

            Assert.True(run.Exit == 10, $"--journal {path}: {Describe(run)}");
            Assert.NotEqual(8, run.Exit);
            Assert.Contains(path, run.All, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task a16_a_runner_fault_gives_every_case_without_a_final_state_an_error_and_closes_the_session_unsuccessfully()
    {
        FwCase[] cases = [.. new[] { "a", "b", "c" }.Select(id => new FwCase { Id = id, Body = _ => default })];
        List<TestNode> published = [];
        NodePublisher publisher = new(node =>
        {
            lock (published)
                published.Add(node);
            return Task.CompletedTask;
        });
        RunSession session = new(
            (selected, options, _, _, _, _) =>
            {
                options.Observer!.OnStarted(selected[0]);
                throw new InvalidOperationException("injected fault");
            }
        );

        SessionOutcome outcome = await session.RunAsync(
            cases,
            new FwOptions(),
            publisher,
            TextWriter.Null,
            CancellationToken.None
        );

        Assert.False(outcome.IsSuccess);
        Assert.Contains("injected fault", outcome.ErrorMessage, StringComparison.Ordinal);
        TestNode[] finals =
        [
            .. published.Where(node => node.Properties.Single<TestNodeStateProperty>() is not InProgressTestNodeStateProperty),
        ];
        Assert.Equal(["a", "b", "c"], finals.Select(node => node.Uid.Value).Order(StringComparer.Ordinal));
        Assert.All(finals, node => Assert.IsType<ErrorTestNodeStateProperty>(node.Properties.Single<TestNodeStateProperty>()));
    }
}
