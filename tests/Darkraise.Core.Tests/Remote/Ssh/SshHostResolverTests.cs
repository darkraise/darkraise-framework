using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.Configuration.FakeMachine;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// What comes of a host as a whole, and when nothing does because a line cannot be applied.
public sealed class SshHostResolverTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_that_no_line_is_about_has_the_defaults_of_the_module()
    {
        SshResolvedHost host = await new FakeMachine().ResolveAsync();

        SshConnectionOptions options = host.Options;
        var defaults = new SshConnectionOptions("web", "alice", new StubVerifier());
        Assert.Equal(new RemoteEndpoint("web", 22), options.Validate());
        Assert.Equal("alice", options.UserName);
        Assert.Same(ConnectionRoute.Direct, options.Route);
        Assert.Equal(defaults.ConnectTimeout, options.ConnectTimeout);
        Assert.Equal(defaults.KeepAliveInterval, options.KeepAliveInterval);
        Assert.Equal(defaults.KeepAliveMaxUnanswered, options.KeepAliveMaxUnanswered);
        Assert.Equal(defaults.RekeyAfter, options.RekeyAfter);
        Assert.Equal(defaults.RekeyAfterBytes, options.RekeyAfterBytes);
        Assert.Equal<SshCipherAlgorithm>(SshAlgorithms.Modern.Ciphers, options.Algorithms.Ciphers);
        Assert.Equal<SshSignatureAlgorithm>(SshAlgorithms.Modern.HostKeys, options.Algorithms.HostKeys);
        Assert.Equal<SshSignatureAlgorithm>(SshAlgorithms.Modern.UserKeys, options.Algorithms.UserKeys);
        Assert.Equal(SshAlgorithms.Modern.MinimumRsaKeySize, options.Algorithms.MinimumRsaKeySize);
        Assert.Empty(host.JumpHosts);
        Assert.Empty(host.Forwards);
        Assert.Empty(host.NotApplied);
        Assert.Null(host.RemoteCommand);
        Assert.Null(host.ShellOptions.Command);
        Assert.Null(host.ShellOptions.ForwardAgent);
        Assert.Empty(host.ShellOptions.Environment);
        Assert.Equal(new SshTerminalOptions().TerminalType, host.ShellOptions.Terminal.TerminalType);
        Assert.Empty(host.CommandOptions.Environment);
        Assert.Null(host.CommandOptions.ForwardAgent);
        Assert.Null(host.CommandOptions.Terminal);
        Assert.Equal(new SshCommandOptions().MaxOutputLength, host.CommandOptions.MaxOutputLength);
    }

    [Fact]
    public async Task The_host_the_port_and_the_user_are_those_of_the_files_unless_the_query_has_them()
    {
        var machine = new FakeMachine("Host web\n Hostname %h.example.org\n Port 2222\n User bob\n");

        SshConnectionOptions read = (await machine.ResolveAsync()).Options;
        Assert.Equal("web.example.org 2222 bob", $"{read.Host} {read.Port} {read.UserName}");

        var query = new SshConfigurationQuery("web") { Port = 2200, UserName = "carol" };
        SshConnectionOptions asked = (await machine.MakeResolver().ResolveAsync(query, Token)).Options;
        Assert.Equal("web.example.org 2200 carol", $"{asked.Host} {asked.Port} {asked.UserName}");
    }

    [Fact]
    public async Task Each_call_reads_the_files_again_and_gives_objects_of_its_own()
    {
        var machine = new FakeMachine("Port 2200");
        SshHostResolver resolver = machine.MakeResolver();
        SshResolvedHost first = await resolver.ResolveAsync("web", Token);
        machine.Write(UserFile, "Port 2201");
        SshResolvedHost second = await resolver.ResolveAsync("web", Token);

        Assert.Equal(2200, first.Options.Port);
        Assert.Equal(2201, second.Options.Port);
        Assert.NotSame(first.ShellOptions, second.ShellOptions);
        Assert.NotSame(first.CommandOptions, second.CommandOptions);
    }

    [Fact]
    public async Task The_logger_and_the_limits_go_to_every_host()
    {
        var limits = new RemoteLimits { MaxKeyFileLength = 4_096 };
        var machine = new FakeMachine("Host web\n ProxyJump gate\n") { Limits = limits };

        SshResolvedHost host = await machine.ResolveAsync();

        SshConnectionOptions gate = Assert.Single(host.JumpHosts);
        foreach (SshConnectionOptions options in new[] { gate, host.Options })
        {
            Assert.Same(limits, options.Limits);
            Assert.Same(machine.Logger, options.Logger);
        }
    }

    [Fact]
    public async Task Lines_that_must_not_be_passed_over_stop_the_resolver_all_at_once()
    {
        FakeMachine machine = MakeUnapplied();

        SshConfigurationException error = await machine.StopAsync();

        Assert.Equal(["!gate ProxyCommand nc %h", "!web RevokedHostKeys /etc/revoked"], ShowLines(error.NotApplied));
        Assert.StartsWith($"{UserFile} line 6: ProxyCommand is not applied to gate. ", error.Message, StringComparison.Ordinal);
        Assert.EndsWith(" More such lines: 1.", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.Empty(Warnings(machine));
    }

    [Fact]
    public async Task The_application_may_go_on_without_them_and_each_is_logged()
    {
        FakeMachine machine = MakeUnapplied();

        SshResolvedHost host = await machine.MakeResolver(allowsUnapplied: true).ResolveAsync("web", Token);

        // The module's own default stands in for the ProxyCommand.
        Assert.Same(ConnectionRoute.Direct, Assert.Single(host.JumpHosts).Route);
        Assert.Equal(
            ["!gate ProxyCommand nc %h", "!web RevokedHostKeys /etc/revoked", "web Compression yes"],
            ShowLines(host.NotApplied)
        );
        string[] warnings = Warnings(machine);
        Assert.Equal(2, warnings.Length);
        Assert.Contains($"{UserFile} line 6: ProxyCommand is not applied to gate.", warnings[0], StringComparison.Ordinal);
        Assert.Contains($"{UserFile} line 3: RevokedHostKeys is not applied to web.", warnings[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_only_costs_a_convenience_stops_nothing()
    {
        var machine = new FakeMachine("ForwardX11 yes\nCompression yes\nControlMaster no\nTunnel none\nUseKeychain yes\n");

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(["web ForwardX11 yes", "web Compression yes", "web UseKeychain yes"], ShowLines(host.NotApplied));
        Assert.Empty(Warnings(machine));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_that_a_file_refuses_is_refused_whatever_the_application_allows(bool allowsUnapplied)
    {
        var machine = new FakeMachine("KnownHostsCommand /bin/keys\nRefuseConnection \"Ask \e[2Jthe new host.\"\n");

        SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() =>
            machine.MakeResolver(allowsUnapplied).ResolveAsync("web", Token)
        );

        // The text for the person comes first.
        Assert.StartsWith($"{UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        Assert.Contains(@"Ask \u001B[2Jthe new host.", error.Message, StringComparison.Ordinal);
        string[] expected = allowsUnapplied ? ["RefuseConnection"] : ["KnownHostsCommand", "RefuseConnection"];
        Assert.Equal(expected, error.NotApplied.Select(static one => one.Directive.Keyword).ToArray());
    }

    // A connect that failed over a value of a file would name neither the file nor the line.
    [Fact]
    public async Task A_value_that_is_none_is_refused_with_its_line_as_the_host_is_resolved()
    {
        string[] lines =
        [
            "ConnectTimeout soon",
            "ConnectTimeout -1",
            "ServerAliveInterval 1x",
            "ServerAliveCountMax -1",
            "ServerAliveCountMax 99999999999",
            "RekeyLimit 5X",
            "RekeyLimit 15",
            "RekeyLimit 1G soon",
            "AddressFamily inet4",
            "HashKnownHosts maybe",
            "StrictHostKeyChecking sometimes",
            "BatchMode maybe",
            "PubkeyAuthentication maybe",
            "PasswordAuthentication maybe",
            "KbdInteractiveAuthentication maybe",
            "IdentitiesOnly maybe",
            "NumberOfPasswordPrompts many",
            "RequiredRSASize large",
            "GatewayPorts clientspecified",
            "StreamLocalBindUnlink maybe",
            "ClearAllForwardings maybe",
            "RequestTTY maybe",
            "LocalForward http localhost:80",
            "LocalForward 0 localhost:80",
            "LocalForward 65536 localhost:80",
            "LocalForward 8080 80",
            "LocalForward 8080 localhost:0",
            "LocalForward 8080 *:80",
            "LocalForward 8080 :80",
            "LocalForward 8080 a@b:80",
            "LocalForward a@b:8080 localhost:80",
            "LocalForward ::1:8080 localhost:80",
            "RemoteForward http localhost:80",
            "RemoteForward 0 localhost:http",
            "DynamicForward 0",
            "DynamicForward a@b:1080",
            // A path that no address of a socket holds.
            $"LocalForward /{new string('x', 4_096)} localhost:80",
            $"LocalForward 8080 /{new string('x', 4_096)}",
            $"RemoteForward /{new string('x', 4_096)} localhost:80",
            $"DynamicForward /{new string('x', 4_096)}",
            $"IdentityAgent /{new string('x', 1_000)}",
        ];
        List<string> wrong = [];
        foreach (string line in lines)
        {
            // In the second line of a file, for the host itself and for the one before it.
            foreach (string file in new[] { $"Host web\n{line}\n", $"Host gate\n{line}\nHost web\nProxyJump gate\n" })
            {
                Exception? error = await Record.ExceptionAsync(() => new FakeMachine(file).ResolveAsync());
                if (
                    error is not SshConfigurationException { NotApplied.Count: 0 }
                    || !error.Message.StartsWith($"{UserFile} line 2: ", StringComparison.Ordinal)
                )
                {
                    wrong.Add($"{line}: {error}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_name_that_cannot_be_a_host_is_refused_unless_the_files_have_one_for_it()
    {
        var machine = new FakeMachine("Host we?b?x\n Hostname web.example.org\n");
        Assert.Equal("web.example.org", (await machine.ResolveAsync("we*b*x")).Options.Host);

        SshConfigurationException error = await machine.StopAsync("we*b");

        Assert.Contains("we*b", error.Message, StringComparison.Ordinal);
        Assert.IsType<ArgumentException>(error.InnerException);
        Assert.Empty(error.NotApplied);
    }

    [Fact]
    public async Task A_local_user_without_a_name_needs_one_in_the_files()
    {
        var machine = new FakeMachine("Host db\n User bob\n");
        machine.Machine = machine.Machine with { LocalUser = "" };

        Assert.Equal("bob", (await machine.ResolveAsync("db")).Options.UserName);
        Assert.Contains("no user for web", (await machine.StopAsync()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_query_and_a_name_are_checked_before_anything_is_read()
    {
        var machine = new FakeMachine();
        SshHostResolver resolver = machine.MakeResolver();

        Assert.Throws<ArgumentNullException>(() => resolver.ResolveAsync((string)null!, Token));
        Assert.Throws<ArgumentNullException>(() => resolver.ResolveAsync((SshConfigurationQuery)null!, Token));
        Assert.Throws<ArgumentException>(() => resolver.ResolveAsync("-oProxyCommand=x", Token));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync("web", cancelled.Token));
        Assert.Empty(machine.Opened);
    }

    // Whoever opens a named pipe that nobody writes to waits for ever, and a file on a server that has gone holds up as long.
    [Fact(Timeout = 60_000)]
    public async Task A_cancelled_call_ends_although_a_key_file_does_not_open()
    {
        CancellationToken token = Token;
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var machine = new FakeMachine();
        Func<string, bool, Stream?> open = machine.Machine.OpenFile;
        machine.Machine = machine.Machine with
        {
            OpenFile = (path, isGuarded) =>
            {
                if (isGuarded)
                {
                    return open(path, isGuarded);
                }

                opening.TrySetResult();
                opened.Task.Wait(token);
                return null;
            },
        };
        using var source = new CancellationTokenSource();
        Task<SshResolvedHost> call = machine.MakeResolver().ResolveAsync("web", source.Token);
        try
        {
            await opening.Task.WaitAsync(token);

            await source.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        }
        finally
        {
            opened.TrySetResult();
        }
    }

    private static FakeMachine MakeUnapplied() =>
        new(
            """
            Host web
              ProxyJump gate
              RevokedHostKeys /etc/revoked
              Compression yes
            Host gate
              ProxyCommand nc %h
            """
        );
}

// What the tests of the resolver share.
internal static class ResolverFace
{
    // The first line of a file whose hosts a test logs in to. Without it the login would ask the agent of whoever runs the tests.
    public const string NoAgent = "IdentityAgent none\n";

    public static SshHostResolver MakeResolver(this FakeMachine machine, bool allowsUnapplied = false) =>
        new(
            new SshConfiguration
            {
                Machine = machine.Machine,
                Limits = machine.Limits,
                Logger = machine.Logger,
            }
        )
        {
            Logger = machine.Logger,
            AllowUnapplied = allowsUnapplied,
        };

    public static Task<SshResolvedHost> ResolveAsync(this FakeMachine machine, string host = "web") =>
        machine.MakeResolver().ResolveAsync(host, TestContext.Current.CancellationToken);

    // The exception that names the lines that stop the resolver, or the one that it cannot read.
    public static Task<SshConfigurationException> StopAsync(this FakeMachine machine, string host = "web") =>
        Assert.ThrowsAsync<SshConfigurationException>(() => machine.ResolveAsync(host));

    // Each line as `host Keyword argument|argument`, with a `!` in front where it must not be passed over.
    public static string[] ShowLines(IEnumerable<SshUnappliedDirective> lines) =>
        [
            .. lines.Select(static one =>
                (one.IsSecurityRelevant ? "!" : "")
                + $"{one.Host} {one.Directive.Keyword} {string.Join('|', one.Directive.Arguments)}"
            ),
        ];

    public static string[] Warnings(FakeMachine machine) =>
        [.. machine.Logger.Lines.Where(static line => line.StartsWith("Warning: ", StringComparison.Ordinal))];

    // A resolver over the files of a folder, for a test that connects.
    public static SshHostResolver MakeResolver(
        this ConfigurationFolder folder,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? confirm = null,
        Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>? password = null,
        Func<string, string?>? variable = null
    ) =>
        new(new SshConfiguration { Machine = folder.Machine with { Variable = variable ?? (static _ => null) } })
        {
            ConfirmHostKey = confirm,
            AskPassword = password,
        };

    // The scripted server's password, for a login that disposes of it.
    public static ValueTask<RemoteSecret?> PasswordAsync(SshPasswordRequest request, CancellationToken cancellationToken) =>
        ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("password"));

    public static ValueTask<HostKeyAnswer> AcceptOnceAsync(HostKeyPrompt prompt, CancellationToken cancellationToken) =>
        ValueTask.FromResult(HostKeyAnswer.AcceptOnce);
}
