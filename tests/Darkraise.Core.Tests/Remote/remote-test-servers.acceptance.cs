using Darkraise.Remote.Testing;
using Darkraise.Testing.Running;
using Darkraise.Tests.Remote.Behaviour;
using Darkraise.Tests.Remote.Servers;

namespace Darkraise.Tests.Remote;

// Acceptance tests A14 and A15 of docs/dforge/specs/2026-12-09-remote-test-servers-design.md, written from its text. What A15
// asked of the probe went with it, once the module's own client could connect to the servers.
public class RemoteTestServersAcceptanceTests
{
    private const string ServersVariable = "DARKRAISE_REMOTE_SERVERS";
    private const string RequireVariable = "DARKRAISE_REMOTE_REQUIRE";
    private const string BehaviourNamespace = "Darkraise.Tests.Remote.Behaviour.";
    private const string Path = "/qa/remote-servers.json";
    private const string KeyFile = "/qa/remote-servers.json.keys/client_ed25519";

    // The announcement test, and the one row that each of the seventy-eight theories has when no server is announced.
    private const int BehaviourTests = 79;

    // ---- A14 ----

    [Fact(
        DisplayName = "A14: with neither variable set the announcement test and the one row of every theory are reported skipped naming DARKRAISE_REMOTE_SERVERS"
    )]
    public async Task a14_nothing_announced_skips_every_test_with_the_reason()
    {
        // It reads the host's own announcement, which a run against the servers sets; the variables cannot be unset per test.
        Assert.SkipUnless(
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ServersVariable))
                && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(RequireVariable)),
            "this host runs with a remote server announcement; the nothing-announced state needs neither variable set"
        );
        TestCase[] behaviour =
        [
            .. DarkraiseTestRegistry.Build().Where(c => c.Id.StartsWith(BehaviourNamespace, StringComparison.Ordinal)),
        ];
        Assert.Equal(BehaviourTests, behaviour.Length);
        Assert.Contains(behaviour, c => c.Id.Contains("Announcement_is_usable", StringComparison.Ordinal));

        using StringWriter output = new();
        using StringWriter error = new();
        TestRunSummary summary = await TestRunner.RunAsync(
            behaviour,
            new TestRunOptions { Workers = 1 },
            output,
            error,
            TimeProvider.System,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(BehaviourTests, summary.Skipped);
        Assert.Equal(0, summary.Failed);
        foreach (TestResult result in summary.Results)
        {
            Assert.Equal(TestOutcome.Skipped, result.Outcome);
            Assert.Contains(ServersVariable, result.Message ?? "", StringComparison.Ordinal);
        }
    }

    public static TheoryData<string> BrokenFiles =>
        ["missing", "unreadable (IOException)", "unreadable (access denied)", "not JSON", "not an array", "lists no server"];

    [Theory(
        DisplayName = "A14: a servers file that cannot be used fails naming the path, gives the one row, and that row fails pointing at the announcement test"
    )]
    [MemberData(nameof(BrokenFiles))]
    public void a14_an_unusable_file_fails_and_never_skips(string broken)
    {
        RemoteAnnouncement announcement = broken switch
        {
            "missing" => RemoteServers.Read(Path, null, _ => throw new FileNotFoundException(Path), _ => false),
            "unreadable (IOException)" => RemoteServers.Read(Path, null, _ => throw new IOException("locked"), _ => true),
            "unreadable (access denied)" => RemoteServers.Read(
                Path,
                null,
                _ => throw new UnauthorizedAccessException("denied"),
                _ => true
            ),
            "not JSON" => Read("{ this is not json"),
            "not an array" => Read("{\"id\": \"openssh-10.6\"}"),
            _ => Read("[]"),
        };

        AssertFailsNaming(announcement, Path);
        Assert.Equal([AnnouncedServers.Placeholder], AnnouncedServers.Rows(announcement));
        Exception? row = Outcome(() => AnnouncedServers.Get(AnnouncedServers.Placeholder, announcement));
        Assert.NotNull(row);
        Assert.IsNotType<SkipException>(row);
        Assert.Contains("Announcement_is_usable", row!.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string> BrokenEntries =>
        ["an id twice", "unknown software", "port 0", "port 65536", "a key file that does not exist"];

    [Theory(
        DisplayName = "A14: a broken entry fails the announcement naming the path, and the behaviour rows still hold each listed server once"
    )]
    [MemberData(nameof(BrokenEntries))]
    public void a14_a_broken_entry_fails_and_the_other_servers_still_run(string broken)
    {
        string good = Entry("openssh-10.6", "openssh", 49180, KeyFile);
        string entries = broken switch
        {
            "an id twice" => good + "," + Entry("openssh-10.6", "openssh", 49181, KeyFile),
            "unknown software" => good + "," + Entry("putty-0.83", "putty", 49181, KeyFile),
            "port 0" => good + "," + Entry("openssh-8.9", "openssh", 0, KeyFile),
            "port 65536" => good + "," + Entry("openssh-8.9", "openssh", 65536, KeyFile),
            _ => good + "," + Entry("dropbear-2026.94", "dropbear", 49182, "/qa/missing/client_ed25519"),
        };

        RemoteAnnouncement announcement = Read("[" + entries + "]");

        AssertFailsNaming(announcement, Path);
        if (broken == "an id twice")
            Assert.Contains("openssh-10.6", string.Join("\n", announcement.Problems), StringComparison.Ordinal);
        Assert.Equal(["openssh-10.6"], AnnouncedServers.Rows(announcement));
        RemoteServer server = AnnouncedServers.Get("openssh-10.6", announcement);
        Assert.Equal(49180, server.Endpoint.Port);
        Assert.Equal("127.0.0.1", server.Endpoint.Host);
    }

    [Fact(DisplayName = "A14: DARKRAISE_REMOTE_REQUIRE naming an id the file does not list fails naming that id")]
    public void a14_a_required_id_missing_from_the_file_fails_naming_it()
    {
        RemoteAnnouncement announcement = RemoteServers.Read(
            Path,
            "openssh-10.6, ghost-1.0",
            _ => "[" + Entry("openssh-10.6", "openssh", 49180, KeyFile) + "]",
            _ => true
        );

        Assert.True(announcement.Announced);
        Assert.Contains("ghost-1.0", string.Join("\n", announcement.Problems), StringComparison.Ordinal);
        Assert.DoesNotContain(announcement.Problems, p => p.Contains("openssh-10.6", StringComparison.Ordinal));
        Assert.Equal(["openssh-10.6"], AnnouncedServers.Rows(announcement));
    }

    [Fact(
        DisplayName = "A14: DARKRAISE_REMOTE_REQUIRE set while no file is announced fails naming the id, and the row fails instead of skipping"
    )]
    public void a14_require_without_a_file_fails_naming_the_id()
    {
        foreach (string? servers in new string?[] { null, "" })
        {
            RemoteAnnouncement announcement = RemoteServers.Read(
                servers,
                "dropbear-2026.94",
                _ => throw new InvalidOperationException("no file may be read"),
                _ => false
            );

            Assert.True(announcement.Announced, "the announcement test must not skip");
            Assert.Contains("dropbear-2026.94", string.Join("\n", announcement.Problems), StringComparison.Ordinal);
            Exception? row = Outcome(() => AnnouncedServers.Get(AnnouncedServers.Placeholder, announcement));
            Assert.NotNull(row);
            Assert.IsNotType<SkipException>(row);
            Assert.Contains("Announcement_is_usable", row!.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "A14: the row source holds each listed id once, in the file's order")]
    public void a14_rows_follow_the_file_order_once_each()
    {
        RemoteAnnouncement announcement = Read(
            "["
                + Entry("openssh-8.9", "openssh", 49181, KeyFile)
                + ","
                + Entry("dropbear-2026.94", "dropbear", 49182, KeyFile)
                + ","
                + Entry("openssh-8.9", "openssh", 49183, KeyFile)
                + ","
                + Entry("openssh-10.6", "openssh", 49180, KeyFile)
                + "]"
        );

        Assert.Equal(["openssh-8.9", "dropbear-2026.94", "openssh-10.6"], AnnouncedServers.Rows(announcement));
        foreach (string id in AnnouncedServers.Rows(announcement))
            Assert.Equal(id, AnnouncedServers.Get(id, announcement).Id);
    }

    [Fact(DisplayName = "A14: a usable file with nothing required has no problem and one row per server")]
    public void a14_a_usable_file_announces_its_servers()
    {
        RemoteAnnouncement announcement = RemoteServers.Read(
            Path,
            "openssh-10.6,dropbear-2026.94",
            _ =>
                "["
                + Entry("openssh-10.6", "openssh", 1, KeyFile)
                + ","
                + Entry("dropbear-2026.94", "dropbear", 65535, KeyFile)
                + "]",
            _ => true
        );

        Assert.True(announcement.Announced);
        Assert.Empty(announcement.Problems);
        Assert.Equal(["openssh-10.6", "dropbear-2026.94"], AnnouncedServers.Rows(announcement));
    }

    // ---- A15 ----

    [Fact(
        DisplayName = "A15: the trait guard reports a trait outside Behaviour, and a Behaviour test without the trait, the collection or a limit of at most 60 s"
    )]
    public void a15_the_trait_guard_reports_each_misplaced_test()
    {
        (string Id, bool Trait, bool Collection, TimeSpan? Limit, bool Reported)[] cases =
        [
            ("Darkraise.Tests.Remote.Servers.Qa.TaggedOutside", true, true, TimeSpan.FromSeconds(30), true),
            ("Darkraise.Tests.Remote.Qa.TaggedOutsideToo", true, false, null, true),
            (BehaviourNamespace + "Qa.NoTrait", false, true, TimeSpan.FromSeconds(60), true),
            (BehaviourNamespace + "Qa.NoCollection", true, false, TimeSpan.FromSeconds(60), true),
            (BehaviourNamespace + "Qa.NoLimit", true, true, null, true),
            (BehaviourNamespace + "Qa.SixtyOneSeconds", true, true, TimeSpan.FromSeconds(61), true),
            (BehaviourNamespace + "Qa.SixtySeconds", true, true, TimeSpan.FromSeconds(60), false),
            (BehaviourNamespace + "Qa.TenSeconds", true, true, TimeSpan.FromSeconds(10), false),
            ("Darkraise.Tests.Remote.Servers.Qa.Untagged", false, false, null, false),
        ];

        IReadOnlyList<string> violations = RemoteServerTraitTests.Violations([
            .. cases.Select(c => new TestCase
            {
                Id = c.Id,
                Traits = c.Trait ? [new("Category", "RemoteServer")] : [],
                Resources = c.Collection ? ["RemoteServers"] : [],
                Timeout = c.Limit,
                Body = _ => ValueTask.CompletedTask,
            }),
        ]);

        foreach (var c in cases)
            Assert.True(
                violations.Any(v => v.Contains(c.Id, StringComparison.Ordinal)) == c.Reported,
                $"{c.Id}: reported {!c.Reported}, expected {c.Reported}; violations:\n{string.Join("\n", violations)}"
            );
        Assert.Empty(RemoteServerTraitTests.Violations(DarkraiseTestRegistry.Build()));
    }

    private static RemoteAnnouncement Read(string text) =>
        RemoteServers.Read(Path, null, _ => text, p => p == Path || p == KeyFile);

    private static void AssertFailsNaming(RemoteAnnouncement announcement, string name)
    {
        Assert.True(announcement.Announced, "an announced but unusable file must not skip");
        Assert.NotEmpty(announcement.Problems);
        Assert.Contains(name, string.Join("\n", announcement.Problems), StringComparison.Ordinal);
    }

    private static Exception? Outcome(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static string Entry(string id, string software, int port, string keyFile) =>
        $$"""{"id": "{{id}}", "software": "{{software}}", "version": "1.0", "host": "127.0.0.1", "port": {{port}}, "user": "darkraise", "password": "throwaway", "keyFile": "{{keyFile}}", "hostKeys": ["ssh-ed25519 AAAAqa"]}""";
}
