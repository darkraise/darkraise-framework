using System.Net;
using System.Net.NetworkInformation;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;
using static Darkraise.Tests.Remote.Ssh.ResolverFace;

namespace Darkraise.Tests.Remote.Ssh;

// The times, the way to a host that is dialled directly, and what runs on it.
public sealed class SshHostResolverValuesTests
{
    // 4,294,967,294 milliseconds, the longest time that a timer of .NET takes.
    private const string Longest = "49.17:02:47.2940000";
    private const string Never = "-00:00:00.0010000";

    // Each value is one that OpenSSH takes, so none of them may make the connect throw.
    [Fact]
    public async Task A_time_or_a_size_that_the_options_do_not_take_is_moved_to_the_nearest_one()
    {
        var defaults = new SshConnectionOptions("web", "alice", new StubVerifier());
        (string Line, Func<SshConnectionOptions, object> Read, string Expected)[] rows =
        [
            ("ConnectTimeout 90", static one => one.ConnectTimeout, "00:01:30"),
            ("ConnectTimeout 1m30s", static one => one.ConnectTimeout, "00:01:30"),
            ("ConnectTimeout 0", static one => one.ConnectTimeout, Never),
            ("ConnectTimeout none", static one => one.ConnectTimeout, Never),
            ("ConnectTimeout 50d", static one => one.ConnectTimeout, Longest),
            ("ServerAliveInterval 15", static one => one.KeepAliveInterval, "00:00:15"),
            ("ServerAliveInterval 0", static one => one.KeepAliveInterval, "00:00:00"),
            ("ServerAliveInterval 8w", static one => one.KeepAliveInterval, Longest),
            ("ServerAliveCountMax 5", static one => one.KeepAliveMaxUnanswered, "5"),
            ("ServerAliveCountMax 0", static one => one.KeepAliveMaxUnanswered, "1"),
            ("RekeyLimit 512M", static one => one.RekeyAfterBytes, "536870912"),
            ("RekeyLimit 16", static one => one.RekeyAfterBytes, "1048576"),
            ("RekeyLimit 1K", static one => one.RekeyAfterBytes, "1048576"),
            ("RekeyLimit 65G", static one => one.RekeyAfterBytes, "68719476736"),
            ("RekeyLimit 0", static one => one.RekeyAfterBytes, $"{defaults.RekeyAfterBytes}"),
            ("RekeyLimit default", static one => one.RekeyAfterBytes, $"{defaults.RekeyAfterBytes}"),
            ("RekeyLimit default", static one => one.RekeyAfter, $"{defaults.RekeyAfter}"),
            ("RekeyLimit 512M 2h", static one => one.RekeyAfter, "02:00:00"),
            ("RekeyLimit 512M 60d", static one => one.RekeyAfter, Longest),
            ("RekeyLimit 512M 0", static one => one.RekeyAfter, Never),
            ("RekeyLimit default none", static one => one.RekeyAfter, Never),
        ];
        List<string> wrong = [];
        foreach ((string line, Func<SshConnectionOptions, object> read, string expected) in rows)
        {
            SshConnectionOptions options = (await new FakeMachine(line).ResolveAsync()).Options;
            Exception? error = Record.Exception(() => options.Validate());
            if (error is not null || $"{read(options)}" != expected)
            {
                wrong.Add($"{line}: {read(options)} {error?.Message}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("AddressFamily any", "direct")]
    [InlineData("AddressFamily inet", "InterNetwork from nowhere")]
    [InlineData("AddressFamily INET6", "InterNetworkV6 from nowhere")]
    [InlineData("BindAddress 10.1.2.3", "Unspecified from 10.1.2.3")]
    [InlineData("BindAddress 10.1.2.3|BindInterface eth9", "Unspecified from 10.1.2.3")]
    [InlineData("BindAddress 10.1.2.3|AddressFamily inet", "InterNetwork from 10.1.2.3")]
    [InlineData("BindAddress 2001:db8:1::7", "Unspecified from 2001:db8:1::7")]
    [InlineData("BindInterface eth0", "Unspecified from 10.1.2.3")]
    [InlineData("BindInterface eth0|AddressFamily inet6", "InterNetworkV6 from 2001:db8:1::7")]
    public async Task The_way_to_a_host_starts_where_the_lines_say(string lines, string expected)
    {
        SshResolvedHost host = await MakeInterfaces(lines).ResolveAsync();

        Assert.Equal(expected, Describe(host.Options.Route));
        Assert.Empty(host.NotApplied);
        host.Options.Validate();
    }

    // The interface `link` has an address of the link alone and one of the loopback.
    [Theory]
    [InlineData("BindInterface link|AddressFamily inet", "InterNetwork from 169.254.1.1")]
    [InlineData("BindInterface link|AddressFamily inet6", "InterNetworkV6 from fe80::1")]
    [InlineData("BindInterface link", "Unspecified from 169.254.1.1")]
    public async Task An_interface_without_a_better_address_gives_the_one_it_has(string lines, string expected) =>
        Assert.Equal(expected, Describe((await MakeInterfaces(lines).ResolveAsync()).Options.Route));

    // The connection would go out another way than the file wants.
    [Theory]
    [InlineData("BindAddress desk.example.net", "!web BindAddress desk.example.net")]
    [InlineData("BindInterface eth9", "!web BindInterface eth9")]
    [InlineData("BindInterface eth4|AddressFamily inet6", "!web BindInterface eth4")]
    public async Task An_address_that_is_not_there_stops_the_resolver(string lines, string expected)
    {
        FakeMachine machine = MakeInterfaces(lines);

        Assert.Equal([expected], ShowLines((await machine.StopAsync()).NotApplied));

        SshHostResolver resolver = machine.MakeResolver(allowsUnapplied: true);
        SshResolvedHost host = await resolver.ResolveAsync("web", TestContext.Current.CancellationToken);
        Assert.DoesNotContain("from 1", Describe(host.Options.Route), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_machine_that_does_not_tell_its_addresses_fails_with_the_line()
    {
        var failure = new NetworkInformationException(1);
        var machine = new FakeMachine("\nBindInterface eth0");
        machine.Machine = machine.Machine with { LocalAddresses = _ => throw failure };

        SshConfigurationException error = await machine.StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line 2: ", error.Message, StringComparison.Ordinal);
        Assert.Same(failure, error.InnerException);
    }

    [Fact]
    public async Task An_address_of_the_other_family_is_a_mistake_in_the_file()
    {
        var machine = new FakeMachine("AddressFamily inet6\nBindAddress 10.1.2.3\n");

        Assert.StartsWith($"{FakeMachine.UserFile} line 2: ", (await machine.StopAsync()).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("RemoteCommand top -d 5", null, "top -d 5")]
    [InlineData("RemoteCommand top -d 5|RequestTTY yes", "top -d 5", "top -d 5")]
    [InlineData("RemoteCommand top -d 5|RequestTTY FORCE", "top -d 5", "top -d 5")]
    [InlineData("RemoteCommand top -d 5|RequestTTY auto", null, "top -d 5")]
    [InlineData("RemoteCommand none|RequestTTY yes", null, null)]
    [InlineData("RequestTTY yes", null, null)]
    public async Task A_command_runs_in_the_shell_only_where_a_terminal_is_asked_for(
        string lines,
        string? inShell,
        string? command
    )
    {
        SshResolvedHost host = await new FakeMachine(lines.Replace('|', '\n')).ResolveAsync();

        Assert.Equal(inShell, host.ShellOptions.Command);
        Assert.Equal(command, host.RemoteCommand);
        Assert.Null(host.CommandOptions.Terminal);
        Assert.Empty(host.NotApplied);
    }

    // The two are for the application to change, and neither follows the other.
    [Fact]
    public async Task A_command_without_a_terminal_has_the_environment_and_the_agent_of_the_shell()
    {
        var machine = new FakeMachine("SendEnv LANG\nSetEnv EDITOR=vi TERM=vt100\nForwardAgent yes\nRemoteCommand top\n");
        machine.Variables["LANG"] = "C.UTF-8";
        machine.Variables["SSH_AUTH_SOCK"] = "/run/agent";
        string[] variables = ["EDITOR=vi", "LANG=C.UTF-8"];

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(variables, ShowVariables(host.ShellOptions.Environment));
        Assert.Equal(variables, ShowVariables(host.CommandOptions.Environment));
        Assert.NotNull(host.CommandOptions.ForwardAgent);
        Assert.Same(host.ShellOptions.ForwardAgent, host.CommandOptions.ForwardAgent);
        Assert.Null(host.CommandOptions.Terminal);

        Assert.IsType<Dictionary<string, string>>(host.ShellOptions.Environment)["EDITOR"] = "ed";
        host.ShellOptions.ForwardAgent = null;
        Assert.Equal(variables, ShowVariables(host.CommandOptions.Environment));
        Assert.NotNull(host.CommandOptions.ForwardAgent);

        Assert.IsType<Dictionary<string, string>>(host.CommandOptions.Environment).Clear();
        Assert.Equal(["EDITOR=ed", "LANG=C.UTF-8"], ShowVariables(host.ShellOptions.Environment));
    }

    // A shell of this module is on a terminal, so these two do ask for something that it does not do.
    [Fact]
    public async Task A_host_without_a_terminal_or_a_shell_is_reported()
    {
        SshResolvedHost host = await new FakeMachine("RequestTTY no\nSessionType none\nRemoteCommand top\n").ResolveAsync();

        Assert.Equal(["web SessionType none", "web RequestTTY no"], ShowLines(host.NotApplied));
        Assert.Null(host.ShellOptions.Command);
        Assert.Equal("top", host.RemoteCommand);
    }

    [Fact]
    public async Task The_variables_are_those_of_this_machine_and_those_that_are_set()
    {
        var machine = new FakeMachine("SendEnv LANG LC_*\nSendEnv EDITOR -LC_ALL lang\nSetEnv \"EDITOR=vi -e\" A= B=x=y A=2\n");
        machine.Variables["LANG"] = "C.UTF-8";
        machine.Variables["LC_TIME"] = "de_DE";
        machine.Variables["LC_ALL"] = "C";
        machine.Variables["EDITOR"] = "emacs";
        machine.Variables["SECRET"] = "hidden";

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(
            ["A=", "B=x=y", "EDITOR=vi -e", "LANG=C.UTF-8", "LC_ALL=C", "LC_TIME=de_DE"],
            ShowVariables(host.ShellOptions.Environment)
        );
        Assert.Equal(new SshTerminalOptions().TerminalType, host.ShellOptions.Terminal.TerminalType);
    }

    [Theory]
    [InlineData("SetEnv TERM=vt100", "vt100")]
    [InlineData("SetEnv A=1 TERM=vt100", "vt100")]
    [InlineData("SetEnv TERM=vt100|SendEnv TERM", "vt100")]
    [InlineData("SetEnv TERM=", "xterm-256color")]
    public async Task The_variable_of_the_terminal_goes_with_the_terminal(string lines, string expected)
    {
        var machine = new FakeMachine(lines.Replace('|', '\n'));
        machine.Variables["TERM"] = "dumb";

        SshShellOptions shell = (await machine.ResolveAsync()).ShellOptions;

        Assert.Equal(expected, shell.Terminal.TerminalType);
        Assert.DoesNotContain("TERM", shell.Environment.Keys);
    }

    // A message of SSH holds 32,768 bytes. ssh would fail at the same text, but only once the user is logged in. The numbers are
    // the longest texts that go.
    [Theory(Timeout = 60_000)]
    [InlineData("RemoteCommand ", 32_768 - 14 - 4, "The command")]
    [InlineData("SetEnv KEY=", 32_768 - 13 - 7 - 4, "The variable KEY")]
    public async Task A_text_that_no_message_holds_is_refused_with_its_line(string start, int longest, string what)
    {
        SshResolvedHost host = await new FakeMachine($"\n{start}{new string('x', longest)}\n").ResolveAsync();
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await connection.RunCommandAsync(host.RemoteCommand ?? "id", host.CommandOptions, TestContext.Current.CancellationToken);

        SshConfigurationException error = await new FakeMachine($"\n{start}{new string('x', longest + 1)}\n").StopAsync();

        Assert.StartsWith($"{FakeMachine.UserFile} line 2: {what} is longer", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("xxx", error.Message, StringComparison.Ordinal);
        error = await new FakeMachine($"\nSetEnv TERM={new string('x', 32_760)}\n").StopAsync();
        Assert.StartsWith($"{FakeMachine.UserFile} line 2: The variable TERM is longer", error.Message, StringComparison.Ordinal);
    }

    // What a variable of this machine holds is no fault of the file.
    [Fact]
    public async Task A_variable_of_this_machine_that_no_message_holds_is_left_out_and_reported()
    {
        var machine = new FakeMachine("SendEnv LANG\nSendEnv LS_* LC_*\n");
        machine.Variables["LANG"] = "C.UTF-8";
        machine.Variables["LS_COLORS"] = new string('x', 32_768);

        SshResolvedHost host = await machine.ResolveAsync();

        Assert.Equal(["LANG=C.UTF-8"], ShowVariables(host.ShellOptions.Environment));
        Assert.Equal(["web SendEnv LS_*|LC_*"], ShowLines(host.NotApplied));
        Assert.Contains("LS_COLORS", host.NotApplied[0].Reason, StringComparison.Ordinal);
    }

    private static string[] ShowVariables(IReadOnlyDictionary<string, string> environment) =>
        [.. environment.Select(static one => $"{one.Key}={one.Value}").Order(StringComparer.Ordinal)];

    // `|` parts the lines, for the name of a test shows them.
    private static FakeMachine MakeInterfaces(string lines)
    {
        var machine = new FakeMachine(lines.Replace('|', '\n'));
        machine.Machine = machine.Machine with
        {
            LocalAddresses = static name =>
                name switch
                {
                    "eth0" =>
                    [
                        IPAddress.Parse("fe80::1"),
                        IPAddress.Loopback,
                        IPAddress.Parse("10.1.2.3"),
                        IPAddress.Parse("2001:db8:1::7"),
                    ],
                    "eth4" => [IPAddress.Parse("10.1.2.4")],
                    "link" => [IPAddress.Parse("169.254.1.1"), IPAddress.Parse("fe80::1"), IPAddress.Loopback],
                    _ => [],
                },
        };
        return machine;
    }

    private static string Describe(ConnectionRoute route) =>
        ReferenceEquals(route, ConnectionRoute.Direct) ? "direct"
        : route is DirectRoute direct ? $"{direct.AddressFamily} from {direct.LocalAddress?.ToString() ?? "nowhere"}"
        : route.GetType().Name;
}
