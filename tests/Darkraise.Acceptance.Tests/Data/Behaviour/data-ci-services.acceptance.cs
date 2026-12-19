using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

// Acceptance tests A6 to A9 and A15 of the data-ci-services spec, written from its text. The expected outcomes are
// literals here. A6 and A7 also run this assembly's own host as a child process, because the spec talks about what the
// Category=Database tests report, and a test cannot set the two variables for its own process without racing the rest.
public sealed class DataCiServicesAcceptanceTests
{
    private const string Servers = "DARKRAISE_DATA_SERVERS";
    private const string Require = "DARKRAISE_DATA_REQUIRE";

    // What each bound excludes is a wait that never ends, so it only has to outlast a loaded host.
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(20);

    // The limit of a probe that has to end by itself.
    private static readonly TimeSpan Unreached = TimeSpan.FromSeconds(30);

    private static DatabaseServer Server(string id, string provider, int port = 1) =>
        new(id, provider, "1", "127.0.0.1", port, "darkraise", "Darkraise_test_1", "darkraise_test");

    private static string Entry(string id, string provider, int port = 5432) =>
        $$"""{"id":"{{id}}","provider":"{{provider}}","version":"1","host":"127.0.0.1","port":{{port}},"user":"u","password":"p","database":"d"}""";

    private static string Unreadable(string path) => throw new UnauthorizedAccessException($"denied: {path}");

    private static int ClosedPort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static (int Exit, string Output) RunHost(string[] arguments, Dictionary<string, string?> environment)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll"));
        start.ArgumentList.Add("--no-ansi");
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment.Remove(Servers);
        start.Environment.Remove(Require);
        foreach ((string name, string? value) in environment)
        {
            if (value is null)
                start.Environment.Remove(name);
            else
                start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(180)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("the child test host did not finish within 180 s");
        }
        process.WaitForExit();
        return (process.ExitCode, output.Result + errors.Result);
    }

    private static (int Exit, string Output) RunDatabaseTests(Dictionary<string, string?> environment) =>
        RunHost(["--filter-trait", "Category=Database"], environment);

    // A6

    [Fact]
    public void A6_with_no_variable_set_the_rows_are_one_skip_naming_the_variable()
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read(null, null, _ => throw new InvalidOperationException());
        BehaviourRow row = Assert.Single(BehaviourRows.For(announcement, BehaviourSuite.All));

        Assert.False(announcement.Announced);
        Assert.Empty(announcement.Problems);
        Assert.NotNull(row.Skip);
        Assert.Contains("DARKRAISE_DATA_SERVERS", row.Skip);
        Assert.Null(row.Fail);
    }

    [Fact]
    public void A6_with_no_variable_set_the_database_tests_are_reported_skipped_and_none_fails()
    {
        (int exit, string output) = RunDatabaseTests([]);

        Assert.Contains("skipped Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Runs", output);
        Assert.Contains("skipped Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Announcement_is_usable", output);
        Assert.Equal(2, output.Split('\n').Count(line => line.Trim() == "no database server announced (DARKRAISE_DATA_SERVERS)"));
        Assert.Contains("failed: 0", output);
        Assert.Contains("skipped: 2", output);
        Assert.Equal(0, exit);
    }

    // A7

    public static TheoryData<string, string> UnusableAnnouncements =>
        new()
        {
            { "an unreadable file", "unreadable" },
            { "a missing file", "missing" },
            { "a directory", "directory" },
            { "text that is not json", "garbage" },
            { "a json object", "object" },
            { "an entry without a port", "no-port" },
            { "no server", "empty" },
        };

    [Theory]
    [MemberData(nameof(UnusableAnnouncements))]
    public void A7_an_unreadable_or_malformed_file_fails_naming_the_path_and_skips_nothing(string name, string kind)
    {
        string directory = Directory.CreateTempSubdirectory("acceptance-a7-").FullName;
        try
        {
            string path = Path.Combine(directory, "servers.json");
            Func<string, string> reader = File.ReadAllText;
            switch (kind)
            {
                case "unreadable":
                    reader = Unreadable;
                    break;
                case "directory":
                    path = directory;
                    break;
                case "garbage":
                    File.WriteAllText(path, "{not json");
                    break;
                case "object":
                    File.WriteAllText(path, "{}");
                    break;
                case "no-port":
                    File.WriteAllText(path, """[{"id":"postgres-18","provider":"postgres"}]""");
                    break;
                case "empty":
                    File.WriteAllText(path, "[]");
                    break;
            }

            DatabaseAnnouncement announcement = DatabaseServers.Read(path, null, reader);

            Assert.True(announcement.Announced, name);
            Assert.Contains(announcement.Problems, problem => problem.Contains(path, StringComparison.Ordinal));
            Assert.Empty(announcement.Servers);
            BehaviourRow row = Assert.Single(BehaviourRows.For(announcement, BehaviourSuite.All));
            Assert.Null(row.Skip);
            Assert.NotNull(row.Fail);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A7_an_id_listed_twice_fails_naming_it_and_the_listed_servers_still_run()
    {
        string json =
            $"[{Entry("postgres-18", "postgres")},{Entry("postgres-18", "postgres")},{Entry("mysql-8.4", "mysql", 3306)}]";

        DatabaseAnnouncement announcement = DatabaseServers.Read("/x/servers.json", null, _ => json);

        Assert.True(announcement.Announced);
        Assert.Contains(announcement.Problems, problem => problem.Contains("postgres-18", StringComparison.Ordinal));
        IReadOnlyList<BehaviourRow> rows = BehaviourRows.For(announcement, BehaviourSuite.All);
        Assert.All(rows, row => Assert.Null(row.Skip));
        Assert.All(rows, row => Assert.Null(row.Fail));
        Assert.Equal(["mysql-8.4", "postgres-18"], rows.Select(row => row.Server).Distinct().Order());
    }

    [Fact]
    public void A7_an_unknown_provider_fails_naming_it_and_the_other_servers_still_run()
    {
        string json = $"[{Entry("oracle-23", "oracle", 1521)},{Entry("mysql-8.4", "mysql", 3306)}]";

        DatabaseAnnouncement announcement = DatabaseServers.Read("/x/servers.json", null, _ => json);

        Assert.True(announcement.Announced);
        Assert.Contains(announcement.Problems, problem => problem.Contains("oracle", StringComparison.Ordinal));
        IReadOnlyList<BehaviourRow> rows = BehaviourRows.For(announcement, BehaviourSuite.All);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal("mysql-8.4", row.Server));
        Assert.All(rows, row => Assert.Null(row.Skip));
    }

    [Fact]
    public void A7_a_required_id_the_file_does_not_list_fails_naming_it_and_the_listed_servers_still_run()
    {
        string json = $"[{Entry("postgres-18", "postgres")}]";

        DatabaseAnnouncement announcement = DatabaseServers.Read("/x/servers.json", "postgres-18,sqlserver-2022", _ => json);

        Assert.True(announcement.Announced);
        string problem = Assert.Single(announcement.Problems);
        Assert.Contains("sqlserver-2022", problem);
        Assert.DoesNotContain("postgres-18,", problem);
        IReadOnlyList<BehaviourRow> rows = BehaviourRows.For(announcement, BehaviourSuite.All);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal("postgres-18", row.Server));
        Assert.All(rows, row => Assert.Null(row.Skip));
    }

    [Fact]
    public void A7_a_required_id_with_no_file_announced_fails_naming_it_and_is_not_a_skip()
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read(null, "postgres-18", _ => throw new InvalidOperationException());

        Assert.True(announcement.Announced);
        Assert.Contains(announcement.Problems, problem => problem.Contains("postgres-18", StringComparison.Ordinal));
        BehaviourRow row = Assert.Single(BehaviourRows.For(announcement, BehaviourSuite.All));
        Assert.Null(row.Skip);
        Assert.NotNull(row.Fail);
    }

    [Fact]
    public void A7_the_host_fails_and_skips_nothing_for_a_missing_file()
    {
        string path = Path.Combine(Path.GetTempPath(), "acceptance-a7-no-such-file", "servers.json");

        (int exit, string output) = RunDatabaseTests(new() { [Servers] = path });

        Assert.Contains("failed Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Announcement_is_usable", output);
        Assert.Contains(path, output);
        Assert.Contains("skipped: 0", output);
        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void A7_the_host_fails_for_a_required_id_when_no_file_is_announced()
    {
        (int exit, string output) = RunDatabaseTests(new() { [Require] = "postgres-18" });

        Assert.Contains("failed Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Announcement_is_usable", output);
        Assert.Contains("postgres-18", output);
        Assert.Contains("skipped: 0", output);
        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void A7_the_host_still_runs_the_behaviour_tests_against_the_servers_a_flawed_file_lists()
    {
        string directory = Directory.CreateTempSubdirectory("acceptance-a7-host-").FullName;
        try
        {
            // Peers that close each connection at once: on Windows a closed loopback port refuses only after SYN retries.
            using Peer first = new(Behaviour("closes at once"));
            using Peer second = new(Behaviour("closes at once"));
            string path = Path.Combine(directory, "servers.json");
            File.WriteAllText(
                path,
                $"[{Entry("closed-pg", "postgres", first.Port)},{Entry("closed-pg", "postgres", second.Port)}]"
            );

            (int exit, string output) = RunDatabaseTests(new() { [Servers] = path });

            Assert.Contains("failed Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Announcement_is_usable", output);
            Assert.Contains("closed-pg", output);
            Assert.Contains("failed Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests.Runs(server: \"closed-pg\"", output);
            Assert.Contains("skipped: 0", output);
            Assert.NotEqual(0, exit);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A7_with_no_server_listed_the_theory_reports_one_failing_row()
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read("/x/servers.json", null, _ => "[]");

        BehaviourRow row = Assert.Single(BehaviourRows.For(announcement, BehaviourSuite.All));

        Assert.Null(row.Skip);
        Assert.NotNull(row.Fail);
    }

    // A8

    private sealed class Peer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public Peer(Func<Socket, CancellationToken, Task> handler)
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    Socket socket;
                    try
                    {
                        socket = await _listener.AcceptSocketAsync(_stop.Token);
                    }
                    catch (Exception)
                    {
                        return;
                    }
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await handler(socket, _stop.Token);
                        }
                        catch (Exception) { }
                        finally
                        {
                            socket.Dispose();
                        }
                    });
                }
            });
        }

        public int Port { get; }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }
    }

    private static readonly byte[] NotAProtocol = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04];
    private static readonly byte[] MySqlErr = [0x18, 0x00, 0x00, 0x00, 0xFF, 0x10, 0x04, .. "Too many connections"u8];

    private static Func<Socket, CancellationToken, Task> Behaviour(string kind) =>
        kind switch
        {
            "closes at once" => (_, _) => Task.CompletedTask,
            "sends nothing" => (_, token) => Task.Delay(Timeout.Infinite, token),
            "sends bytes that are not its protocol" => async (socket, token) =>
            {
                await socket.SendAsync(NotAProtocol, token);
                await Task.Delay(Timeout.Infinite, token);
            },
            "sends a MySQL ERR packet" => async (socket, token) =>
            {
                await socket.SendAsync(MySqlErr, token);
                await Task.Delay(Timeout.Infinite, token);
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    [Fact]
    public void A8_the_default_limit_is_five_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), ServerProbe.DefaultLimit);
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    public async Task A8_a_peer_that_refuses_the_connection_fails_the_probe_naming_the_server(string provider)
    {
        DatabaseServer server = Server($"{provider}-refused", provider, ClosedPort());

        BehaviourFailedException failure = await ProbeFailure(server, Unreached);

        Assert.Equal(typeof(BehaviourFailedException), failure.GetType());
        Assert.Contains($"{provider}-refused", failure.Message);
        Assert.DoesNotContain("no answer within", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("postgres", "closes at once")]
    [InlineData("mysql", "closes at once")]
    [InlineData("sqlserver", "closes at once")]
    [InlineData("postgres", "sends nothing")]
    [InlineData("mysql", "sends nothing")]
    [InlineData("sqlserver", "sends nothing")]
    [InlineData("postgres", "sends bytes that are not its protocol")]
    [InlineData("mysql", "sends bytes that are not its protocol")]
    [InlineData("sqlserver", "sends bytes that are not its protocol")]
    [InlineData("mysql", "sends a MySQL ERR packet")]
    public async Task A8_a_misbehaving_peer_fails_the_probe_within_its_limit_naming_the_server_and_what_arrived(
        string provider,
        string behaviour
    )
    {
        using Peer peer = new(Behaviour(behaviour));
        DatabaseServer server = Server($"{provider}-peer", provider, peer.Port);
        bool silent = behaviour == "sends nothing";

        BehaviourFailedException failure = await ProbeFailure(server, silent ? TimeSpan.FromMilliseconds(600) : Unreached);

        Assert.Equal(typeof(BehaviourFailedException), failure.GetType());
        Assert.Contains($"{provider}-peer", failure.Message);
        Assert.Equal(silent, failure.Message.Contains("no answer within", StringComparison.Ordinal));
        switch (behaviour)
        {
            case "sends bytes that are not its protocol":
                Assert.Contains("DEADBEEF", failure.Message, StringComparison.OrdinalIgnoreCase);
                break;
            case "sends a MySQL ERR packet":
                Assert.True(
                    failure.Message.Contains("FF1004", StringComparison.OrdinalIgnoreCase)
                        || failure.Message.Contains("Too many connections", StringComparison.Ordinal),
                    failure.Message
                );
                break;
            default:
                // Nothing arrived, so there is no received content to name: the id above is the whole requirement.
                Assert.False(string.IsNullOrWhiteSpace(failure.Message));
                break;
        }
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    public async Task A8_a_cancelled_token_ends_the_probe_with_an_operation_cancelled_exception(string provider)
    {
        using Peer peer = new(Behaviour("sends nothing"));
        DatabaseServer server = Server($"{provider}-cancel", provider, peer.Port);
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(200));

        Stopwatch clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServerProbe.OpenAsync(server, 2 * Slack, cancel.Token));

        Assert.True(clock.Elapsed < Slack, $"took {clock.Elapsed}");
    }

    private static async Task<BehaviourFailedException> ProbeFailure(DatabaseServer server, TimeSpan limit)
    {
        Task<string?> probe = ServerProbe.OpenAsync(server, limit, CancellationToken.None);
        Exception? thrown = null;
        try
        {
            await probe.WaitAsync(limit + Slack);
        }
        catch (TimeoutException exception) when (!probe.IsCompleted)
        {
            Assert.Fail($"the probe of {server.Id} hung past {limit + Slack}: {exception.Message}");
        }
        catch (Exception exception)
        {
            thrown = exception;
        }
        return Assert.IsType<BehaviourFailedException>(thrown, exactMatch: true);
    }

    // A9

    private static class First
    {
        public static Task Shared(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;

        public static Task Alone(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;
    }

    private static class Second
    {
        public static Task Shared(DatabaseServer server, CancellationToken cancellation) => Task.CompletedTask;
    }

    private static MethodInfo Method(Func<DatabaseServer, CancellationToken, Task> method) => method.Method;

    [Fact]
    public void A9_a_test_missing_from_the_suite_is_reported_by_name()
    {
        IReadOnlyList<string> problems = BehaviourRegistration.Problems([Method(First.Alone)], []);

        string problem = Assert.Single(problems);
        Assert.Contains("Alone", problem);
    }

    [Fact]
    public void A9_a_test_listed_twice_is_reported_by_name()
    {
        IReadOnlyList<string> problems = BehaviourRegistration.Problems(
            [Method(First.Alone)],
            [BehaviourSuite.Test(First.Alone), BehaviourSuite.Test(First.Alone)]
        );

        string problem = Assert.Single(problems);
        Assert.Contains("Alone", problem);
    }

    [Fact]
    public void A9_two_tests_with_the_same_name_are_reported_by_that_name()
    {
        IReadOnlyList<string> problems = BehaviourRegistration.Problems(
            [Method(First.Shared), Method(Second.Shared)],
            [BehaviourSuite.Test(First.Shared), BehaviourSuite.Test(Second.Shared)]
        );

        string problem = Assert.Single(problems);
        Assert.Contains("Shared", problem);
    }

    [Fact]
    public void A9_a_correctly_listed_set_has_no_problem_and_the_real_suite_has_none()
    {
        Assert.Empty(BehaviourRegistration.Problems([Method(First.Alone)], [BehaviourSuite.Test(First.Alone)]));
        Assert.Empty(
            BehaviourRegistration.Problems(
                BehaviourRegistration.BehaviourMethods(typeof(BehaviourSuite).Assembly),
                BehaviourSuite.All
            )
        );
    }

    [Fact]
    public void A9_the_library_has_no_package_reference_no_xunit_reference_and_is_aot_compatible_with_warnings_as_errors()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        XDocument project = XDocument.Load(
            Path.Combine(root, "tests", "Darkraise.Data.Testing", "Darkraise.Data.Testing.csproj")
        );

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Equal("true", Assert.Single(project.Descendants("IsAotCompatible")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("TreatWarningsAsErrors")).Value);
        Assert.DoesNotContain(
            typeof(BehaviourSuite).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name!.Contains("xunit", StringComparison.OrdinalIgnoreCase)
        );
    }

    // A15

    private static BehaviourTest Never(string name, bool observesToken) =>
        new(
            name,
            async (_, token) =>
            {
                if (observesToken)
                    await Task.Delay(Timeout.Infinite, token);
                else
                    await new TaskCompletionSource().Task;
            },
            []
        );

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A15_a_test_that_outlives_its_limit_fails_naming_the_server_and_the_test(bool observesToken)
    {
        BehaviourTest test = Never("Takes_forever", observesToken);
        DatabaseServer server = Server("sqlserver-2022", "sqlserver");
        TimeSpan limit = TimeSpan.FromMilliseconds(300);

        Stopwatch clock = Stopwatch.StartNew();
        Task run = BehaviourRunner.RunAsync(test, server, limit, CancellationToken.None);
        BehaviourFailedException failure = await Assert.ThrowsAsync<BehaviourFailedException>(() => run.WaitAsync(limit + Slack));
        clock.Stop();

        Assert.Contains("Takes_forever", failure.Message);
        Assert.Contains("sqlserver-2022", failure.Message);
        Assert.True(clock.Elapsed < limit + Slack, $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A15_a_test_that_finishes_within_its_limit_passes_and_its_own_failure_is_kept()
    {
        DatabaseServer server = Server("postgres-18", "postgres");
        TimeSpan limit = TimeSpan.FromSeconds(5);

        await BehaviourRunner.RunAsync(
            new BehaviourTest("Quick", (_, _) => Task.CompletedTask, []),
            server,
            limit,
            CancellationToken.None
        );

        BehaviourFailedException own = await Assert.ThrowsAsync<BehaviourFailedException>(() =>
            BehaviourRunner.RunAsync(
                new BehaviourTest("Wrong", (_, _) => throw new BehaviourFailedException("its own message"), []),
                server,
                limit,
                CancellationToken.None
            )
        );
        Assert.Contains("its own message", own.Message);
    }
}
