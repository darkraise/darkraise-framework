using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.KnownHosts.KnownHostsKeys;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// Which files the keys of a host are looked up in, and what becomes of a key that they do not have.
public sealed class SshHostResolverTrustTests : IDisposable
{
    private readonly ConfigurationFolder _folder = new();
    private readonly List<HostKeyPrompt> _prompts = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_first_file_is_written_and_the_others_are_read()
    {
        _folder.Write("UserKnownHostsFile ~/.ssh/one ~/.ssh/two\nGlobalKnownHostsFile ~/.ssh/three\n", ".ssh", "config");
        string two = _folder.Write($"web {Old}\n", ".ssh", "two");
        string three = _folder.Write($"db {Old}\n", ".ssh", "three");
        IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.AcceptAndRemember);

        await verifier.VerifyAsync(Context("web", Old), Token);
        await verifier.VerifyAsync(Context("db", Old), Token);
        Assert.Empty(_prompts);

        await verifier.VerifyAsync(Context("app", New), Token);
        Assert.Equal(HostKeyStatus.Unknown, Assert.Single(_prompts).Status);
        Assert.Equal($"app {New}\n", await File.ReadAllTextAsync(_folder.PathOf(".ssh", "one"), Token));
        Assert.Equal($"web {Old}\n", await File.ReadAllTextAsync(two, Token));
        Assert.Equal($"db {Old}\n", await File.ReadAllTextAsync(three, Token));
    }

    [Fact]
    public async Task Without_a_line_about_them_the_files_are_those_of_OpenSSH()
    {
        _folder.Write($"web {Old}\n", ".ssh", "known_hosts");
        _folder.Write($"db {Old}\n", ".ssh", "known_hosts2");
        IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.AcceptAndRemember);

        await verifier.VerifyAsync(Context("web", Old), Token);
        await verifier.VerifyAsync(Context("db", Old), Token);
        Assert.Empty(_prompts);

        await verifier.VerifyAsync(Context("app", Old), Token);
        Assert.Equal($"web {Old}\napp {Old}\n", await File.ReadAllTextAsync(_folder.PathOf(".ssh", "known_hosts"), Token));
    }

    // By the files that are only read, for a verifier opens no other one but the first.
    [Fact]
    public async Task No_file_is_read_that_the_lines_and_the_machine_do_not_name()
    {
        const string Second = "/home/alice/.ssh/known_hosts2";
        const string Global = "/etc/ssh/ssh_known_hosts";
        const string Global2 = "/etc/ssh/ssh_known_hosts2";
        (string Lines, string[] Read)[] rows =
        [
            ("", [Second, Global, Global2]),
            ("GlobalKnownHostsFile none", [Second]),
            ("GlobalKnownHostsFile /a ~/b", [Second, "/a", "/home/alice/b"]),
            ("UserKnownHostsFile none", [Global, Global2]),
            ("UserKnownHostsFile /a", [Global, Global2]),
            ("UserKnownHostsFile /a /b", ["/b", Global, Global2]),
            ("UserKnownHostsFile /dev/null /b", ["/b", Global, Global2]),
            ("UserKnownHostsFile none\nGlobalKnownHostsFile none", []),
            ("UserKnownHostsFile /dev/null\nGlobalKnownHostsFile /dev/null", []),
            ("UserKnownHostsFile nul\nGlobalKnownHostsFile NUL", []),
        ];
        foreach ((string lines, string[] read) in rows)
        {
            Assert.Equal(read.Select(Path.GetFullPath).ToArray(), ReadOnlyPaths(await new FakeMachine(lines).ResolveAsync()));
        }
    }

    // Other systems take the path here, and say so when the file is opened.
    [Fact]
    public async Task A_path_that_Windows_does_not_take_is_refused_with_its_line()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a path before the file is opened.");

        SshConfigurationException error = await new FakeMachine($"\nUserKnownHostsFile /{new string('x', 40_000)}").StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        Assert.IsType<PathTooLongException>(error.InnerException);
    }

    // Where OpenSSH is not installed, any user of a Windows machine could make the directory of the system's files.
    [Theory]
    [InlineData("", @"C:\Users\me\.ssh\known_hosts2")]
    [InlineData("GlobalKnownHostsFile none", @"C:\Users\me\.ssh\known_hosts2")]
    [InlineData("GlobalKnownHostsFile C:/keys", @"C:\Users\me\.ssh\known_hosts2 C:/keys")]
    [InlineData("UserKnownHostsFile none", "")]
    public async Task On_Windows_no_file_of_the_system_is_read_that_no_line_names(string line, string expected)
    {
        var machine = new FakeMachine();
        machine.Machine = machine.Machine with
        {
            IsWindows = true,
            Home = @"C:\Users\me",
            SystemDirectory = @"C:\ProgramData\ssh",
        };
        machine.Write(@"C:\Users\me\.ssh\config", line);

        string[] paths = expected.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(paths.Select(Path.GetFullPath).ToArray(), ReadOnlyPaths(await machine.ResolveAsync()));
    }

    [Theory]
    [InlineData("UserKnownHostsFile /dev/null")]
    [InlineData("UserKnownHostsFile NUL")]
    [InlineData("UserKnownHostsFile none")]
    [InlineData("UserKnownHostsFile /dev/null ~/.ssh/two")]
    public async Task Without_a_file_to_write_a_key_that_was_accepted_is_asked_about_again(string line)
    {
        _folder.Write($"{line}\nGlobalKnownHostsFile none\n", ".ssh", "config");
        IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.AcceptAndRemember);

        await verifier.VerifyAsync(Context("web", New), Token);
        await verifier.VerifyAsync(Context("web", New), Token);

        Assert.Equal(2, _prompts.Count);
        Assert.Equal([_folder.PathOf(".ssh", "config")], Directory.GetFiles(_folder.PathOf(".ssh")));
    }

    // The limit is one that the new entry passes, so the write fails on every system and for every user. The hosts have a
    // verifier each, and all of them tell the one that the resolver has.
    [Fact]
    public async Task The_application_is_told_of_a_key_that_could_not_be_stored()
    {
        List<KnownHostsWriteFailure> failures = [];
        _folder.Write("GlobalKnownHostsFile none\nHost hashed\n HashKnownHosts yes\n", ".ssh", "config");
        var configuration = new SshConfiguration
        {
            Machine = _folder.Machine with { Variable = static _ => null },
            Limits = new RemoteLimits { MaxKnownHostsLineLength = 40 },
        };
        var resolver = new SshHostResolver(configuration)
        {
            ConfirmHostKey = static (_, _) => ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember),
            WriteFailed = failures.Add,
        };

        foreach (string name in new[] { "web", "hashed" })
        {
            SshResolvedHost host = await resolver.ResolveAsync(name, Token);
            HostKeyContext context = Context(name, New);

            Assert.Equal(HostKeyDecision.Accept, await host.Options.HostKeyVerifier!.VerifyAsync(context, Token));

            Assert.Same(context, failures[^1].Context);
            Assert.StartsWith("MaxKnownHostsLineLength is 40;", failures[^1].Exception.Message, StringComparison.Ordinal);
        }

        Assert.Equal(2, failures.Count);
    }

    [Fact]
    public async Task What_becomes_of_a_key_that_is_not_trusted()
    {
        // Whether the application was asked and whether the key was accepted: one of a new host, one that has changed, and
        // whether the first was stored.
        (string Lines, string Expected)[] rows =
        [
            ("", "new asked accepted, changed asked accepted, stored False"),
            ("StrictHostKeyChecking ask", "new asked accepted, changed rejected, stored False"),
            ("StrictHostKeyChecking yes", "new rejected, changed rejected, stored False"),
            ("StrictHostKeyChecking true", "new rejected, changed rejected, stored False"),
            ("StrictHostKeyChecking accept-new", "new accepted, changed rejected, stored True"),
            ("StrictHostKeyChecking no", "new accepted, changed rejected, stored True"),
            ("StrictHostKeyChecking OFF", "new accepted, changed rejected, stored True"),
            ("BatchMode yes", "new rejected, changed rejected, stored False"),
            ("BatchMode yes\nStrictHostKeyChecking ask", "new rejected, changed rejected, stored False"),
            ("BatchMode yes\nStrictHostKeyChecking accept-new", "new accepted, changed rejected, stored True"),
        ];
        List<string> wrong = [];
        foreach ((string lines, string expected) in rows)
        {
            _folder.Write($"GlobalKnownHostsFile none\n{lines}\n", ".ssh", "config");
            string file = _folder.Write($"old {Old}\n", ".ssh", "known_hosts");
            IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.AcceptOnce);

            string isNew = await ShowAsync(verifier, "new");
            string hasChanged = await ShowAsync(verifier, "old");
            bool isStored = (await File.ReadAllTextAsync(file, Token)).Contains($"new {New}", StringComparison.Ordinal);
            string found = $"new {isNew}, changed {hasChanged}, stored {isStored}";
            if (found != expected)
            {
                wrong.Add($"{lines}: {found}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task An_application_that_answers_nothing_connects_to_known_hosts_alone()
    {
        _folder.Write($"web {Old}\n", ".ssh", "known_hosts");
        SshResolvedHost host = await _folder.MakeResolver().ResolveAsync("web", Token);
        IHostKeyVerifier verifier = host.Options.HostKeyVerifier!;

        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(Context("web", Old), Token));
        Assert.Equal("rejected", await ShowAsync(verifier, "db"));
    }

    [Theory]
    [InlineData("no", "web StrictHostKeyChecking no")]
    [InlineData("off", "web StrictHostKeyChecking off")]
    [InlineData("accept-new", "")]
    [InlineData("yes", "")]
    public async Task A_check_that_the_file_wants_looser_is_reported_and_stops_nothing(string value, string expected)
    {
        SshResolvedHost host = await new FakeMachine($"StrictHostKeyChecking {value}").ResolveAsync();

        Assert.Equal(expected, string.Join('\n', ShowLines(host.NotApplied)));
    }

    [Fact]
    public async Task Names_are_stored_hashed_when_the_file_says_so()
    {
        _folder.Write("HashKnownHosts yes\nStrictHostKeyChecking accept-new\n", ".ssh", "config");
        IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.Reject);

        await verifier.VerifyAsync(Context("web", New), Token);

        string stored = await File.ReadAllTextAsync(_folder.PathOf(".ssh", "known_hosts"), Token);
        Assert.StartsWith("|1|", stored, StringComparison.Ordinal);
        Assert.Empty(_prompts);
    }

    // The connects that share a verifier share the question about a key as well.
    [Fact]
    public async Task Hosts_with_the_same_rules_share_a_verifier()
    {
        var machine = new FakeMachine(
            """
            Host alias
              HostKeyAlias cluster
            Host hashed
              HashKnownHosts yes
            Host asked
              StrictHostKeyChecking ask
            Host batch strict
              StrictHostKeyChecking yes
            Host other
              UserKnownHostsFile /other
            Host less
              GlobalKnownHostsFile none
            """
        );
        SshHostResolver resolver = machine.MakeResolver();
        KnownHostsVerifier web = await VerifierOfAsync(resolver, "web");
        Assert.Same(machine.Logger, web.Logger);

        Assert.Same(web, await VerifierOfAsync(resolver, "db"));
        Assert.Same(web, await VerifierOfAsync(resolver, "alias"));
        Assert.Same(await VerifierOfAsync(resolver, "batch"), await VerifierOfAsync(resolver, "strict"));
        foreach (string host in new[] { "hashed", "asked", "strict", "other", "less" })
        {
            Assert.NotSame(web, await VerifierOfAsync(resolver, host));
        }

        Assert.NotSame(web, await VerifierOfAsync(machine.MakeResolver(), "web"));
    }

    [Fact]
    public async Task An_alias_stands_for_the_host_and_its_port()
    {
        _folder.Write("Host web\n Port 2222\n HostKeyAlias cluster\n", ".ssh", "config");
        _folder.Write($"cluster {Old}\n", ".ssh", "known_hosts");
        IHostKeyVerifier verifier = await ResolveAsync(HostKeyAnswer.Reject);

        Assert.Equal(new RemoteEndpoint("cluster", 22), Assert.IsType<ConfiguredHostKeyVerifier>(verifier).Alias);
        var shown = new RemoteEndpoint("web", 2222);
        Assert.Equal(HostKeyDecision.Accept, await verifier.VerifyAsync(new HostKeyContext(shown, Key(Old)), Token));
    }

    private static HostKeyContext Context(string host, string key) => new(new RemoteEndpoint(host, 22), Key(key));

    private static string[] ReadOnlyPaths(SshResolvedHost host) =>
        [.. Assert.IsType<KnownHostsVerifier>(host.Options.HostKeyVerifier).ReadOnlyFiles.Select(static file => file.Path)];

    private static async Task<KnownHostsVerifier> VerifierOfAsync(SshHostResolver resolver, string host)
    {
        IHostKeyVerifier? verifier = (await resolver.ResolveAsync(host, Token)).Options.HostKeyVerifier;
        return verifier is ConfiguredHostKeyVerifier alias ? alias.Files : Assert.IsType<KnownHostsVerifier>(verifier);
    }

    // The verifier of the host "web", for an application that gives this answer whenever it is asked.
    private async Task<IHostKeyVerifier> ResolveAsync(HostKeyAnswer answer)
    {
        SshHostResolver resolver = _folder.MakeResolver(
            (prompt, _) =>
            {
                _prompts.Add(prompt);
                return ValueTask.FromResult(answer);
            }
        );
        return (await resolver.ResolveAsync("web", Token)).Options.HostKeyVerifier!;
    }

    // What becomes of a key that no file has for the host.
    private async Task<string> ShowAsync(IHostKeyVerifier verifier, string host)
    {
        int asked = _prompts.Count;
        Exception? error = await Record.ExceptionAsync(() => verifier.VerifyAsync(Context(host, New), Token).AsTask());
        Assert.True(error is null or SshHostKeyException, $"{error}");
        return (_prompts.Count > asked ? "asked " : "") + (error is null ? "accepted" : "rejected");
    }
}
