using System.Text;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.WindowsSample;
using Darkraise.Tests.Remote.Sample;

namespace Darkraise.Win32UI.Tests.Remote.Sample;

// connect --remember and forget of darkraise-remote-windows-sample, with a Credential Manager in memory.
public sealed class RememberedPasswordTests
{
    private const int Limit = 30_000;
    private const string Cue = "Password of user@127.0.0.1";

    [Fact(Timeout = Limit)]
    public async Task A_password_that_let_the_user_in_is_stored_and_used_the_next_time_and_forgotten()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];

        ScriptedTerminal first = new ScriptedTerminal().When(Cue, "password\r");
        Assert.True(await WindowsSample.RunAsync(first, line, token, vault) == 0, first.Shown);
        Assert.Equal("password", Kept(vault, server));
        Assert.Contains($"{server.Endpoint.Port}: \r\n", first.Shown);

        var second = new ScriptedTerminal();
        Assert.True(await WindowsSample.RunAsync(second, line, token, vault) == 0, second.Shown);
        Assert.Equal(0, second.Asked);
        Assert.Equal("password", Kept(vault, server));

        // `forget` finds it by the same name of the host.
        string[] forget = ["forget", "web", "--config", server.PathOf("config")];
        var third = new ScriptedTerminal();
        Assert.Equal(0, await WindowsSample.RunAsync(third, forget, token, vault));
        Assert.Contains("is forgotten", third.Shown);
        Assert.Null(Kept(vault, server));
        var fourth = new ScriptedTerminal();
        Assert.Equal(0, await WindowsSample.RunAsync(fourth, forget, token, vault));
        Assert.Contains("No password of ", fourth.Shown);
    }

    // An empty line gives the login up.
    [Theory(Timeout = Limit)]
    [InlineData("password\r", 0, "password")]
    [InlineData("\r", 255, null)]
    public async Task A_remembered_password_that_is_refused_goes_out_once_and_the_person_is_asked(
        string typed,
        int expected,
        string? kept
    )
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        ScriptedTerminal terminal = new ScriptedTerminal().When("That was refused. " + Cue, typed);

        int code = await WindowsSample.RunAsync(terminal, line, token, vault);

        Assert.True(code == expected, terminal.Shown);
        Assert.Equal(1, terminal.Asked);
        Assert.Equal(kept, Kept(vault, server));

        // One request that asks for the methods, the refused password, and the right one.
        Assert.Equal(expected == 0 ? 3 : 2, await server.LoginsAsync());
    }

    // A typed password that is wrong too is not kept, and with a redirected input nobody can type one.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_what_the_host_has_accepted_is_stored(bool isInteractive)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        ScriptedTerminal terminal = new ScriptedTerminal(isInteractive)
            .When(Cue, "wrong\r")
            .When(Cue, "wrong too\r")
            .When(Cue, "\r");

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Null(Kept(vault, server));
        Assert.DoesNotContain(vault.Calls, static call => call.StartsWith("write", StringComparison.Ordinal));
    }

    // The host asks no second question, so only the end of the login says that the password was refused.
    [Fact(Timeout = Limit)]
    public async Task A_remembered_password_whose_refusal_ends_the_login_is_forgotten()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var server = new SampleServer
        {
            Methods = ["password", "publickey"],
            KnowsUser = false,
            PasswordTries = 1,
        };
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        var terminal = new ScriptedTerminal();

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Equal(0, terminal.Asked);
        Assert.Contains("was refused, and is forgotten", terminal.Shown);
        Assert.Null(Kept(vault, server));
    }

    // Whoever gives up behind the refusal has the refused one out of the store all the same.
    [Fact(Timeout = Limit)]
    public async Task A_refused_password_is_forgotten_when_the_person_gives_up()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        ScriptedTerminal terminal = new ScriptedTerminal().When("That was refused. " + Cue, "\u0003");

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Contains("cancelled", terminal.Shown);
        Assert.Contains("was refused, and is forgotten", terminal.Shown);
        Assert.Null(Kept(vault, server));
    }

    // The password is asked for once, so nothing but the next method's question shows that the host has judged it. What it made of it
    // the cancel does not say.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_the_host_has_judged_is_forgotten_when_the_person_gives_up_at_another_question()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer(methods: ["password", "keyboard-interactive"]);
        var vault = new FakeCredentialVault();
        const string Once = "PreferredAuthentications password,keyboard-interactive\nNumberOfPasswordPrompts 1\n";
        string[] line = [.. await server.CommandLineAsync(Once), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        ScriptedTerminal terminal = new ScriptedTerminal().When(" Password: ", "\u0003");

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Equal(1, terminal.Asked);
        Assert.Contains("cancelled", terminal.Shown);
        Assert.Contains("may have been refused, and is forgotten", terminal.Shown);
        Assert.Null(Kept(vault, server));
    }

    // The host may wait for an approval on another device, and the password may be right.
    [Fact(Timeout = Limit)]
    public async Task A_password_without_an_answer_is_kept_when_the_person_gives_up()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int refusals = 0;
        await using var server = new SampleServer
        {
            Methods = ["password"],
            Outgoing = payload =>
            {
                if (payload.Span[0] != 51 || Interlocked.Increment(ref refusals) < 2)
                {
                    return [payload];
                }

                cancel.CancelAfter(TimeSpan.Zero);
                return [];
            },
        };
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        var terminal = new ScriptedTerminal();

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, cancel.Token, vault));

        Assert.Equal(2, refusals);
        Assert.Contains("cancelled", terminal.Shown);
        Assert.DoesNotContain("forgotten", terminal.Shown);
        Assert.Equal("wrong", Kept(vault, server));
    }

    // The refused one is replaced by then, and what ends the shell says nothing of the new one.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_took_the_place_of_a_refused_one_outlives_a_cancel_in_the_shell()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var server = new SampleServer
        {
            Methods = ["password"],
            Program = async session =>
            {
                cancel.CancelAfter(TimeSpan.Zero);
                await session.Input.CopyToAsync(Stream.Null);
                return true;
            },
        };
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        ScriptedTerminal terminal = new ScriptedTerminal().When("That was refused. " + Cue, "password\r");

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, cancel.Token, vault));

        Assert.Contains("is remembered", terminal.Shown);
        Assert.Contains("cancelled", terminal.Shown);
        Assert.Equal("password", Kept(vault, server));
    }

    [Fact(Timeout = Limit)]
    public async Task Forget_that_is_cancelled_says_so_and_removes_nothing()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault();
        await server.CommandLineAsync();
        vault.Put(TargetOf(server), "password"u8.ToArray());
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancel.CancelAsync();
        var terminal = new ScriptedTerminal();
        string[] forget = ["forget", "web", "--config", server.PathOf("config")];

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, forget, cancel.Token, vault));

        Assert.Equal("cancelled\n", terminal.Shown);
        Assert.Equal("password", Kept(vault, server));
    }

    // The password is refused and then the key, by a server that may know old signatures alone. That is a question of its own, and
    // its answer ends the connect without a login.
    [Fact(Timeout = Limit)]
    public async Task A_refused_password_is_forgotten_before_the_question_about_weak_algorithms()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var server = new SampleServer
        {
            Methods = ["password", "publickey"],
            User = Darkraise.Remote.Testing.PeerKeys.RsaUser,
            KeyFile = Darkraise.Remote.Testing.PeerKeys.RsaUserFile,
            LoginAlgorithms = ["ssh-rsa"],
            PasswordTries = 1,
        };
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync("PreferredAuthentications password,publickey\n"), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        ScriptedTerminal terminal = new ScriptedTerminal().When("Allow that for this one connect?", "no\r");

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Equal(1, terminal.Asked);
        Assert.Null(Kept(vault, server));
        Assert.Equal(2, terminal.Shown.Split("was refused, and is forgotten").Length);
    }

    // Some servers hang up on a wrong password without a word. Were it kept, it would go out at every connect.
    [Fact(Timeout = Limit)]
    public async Task A_remembered_password_that_the_host_hangs_up_on_is_forgotten()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        int refusals = 0;
        await using var server = new SampleServer
        {
            Methods = ["password"],
            Outgoing = payload =>
                payload.Span[0] == 51 && Interlocked.Increment(ref refusals) == 2
                    ? [new byte[] { 1, 0, 0, 0, 11, 0, 0, 0, 0, 0, 0, 0, 0 }]
                    : [payload],
        };
        var vault = new FakeCredentialVault();
        string[] line = [.. await server.CommandLineAsync(), "--remember"];
        vault.Put(TargetOf(server), "wrong"u8.ToArray());
        var terminal = new ScriptedTerminal();

        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, vault));

        Assert.Equal(0, terminal.Asked);
        Assert.Contains("was refused, and is forgotten", terminal.Shown);
        Assert.Null(Kept(vault, server));
    }

    // Three wrong passwords, and then the right answer to the server's own question, which is no password of this method.
    [Fact(Timeout = Limit)]
    public async Task A_refused_password_is_not_stored_when_another_method_lets_the_user_in()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer(methods: ["password", "keyboard-interactive"]);
        var vault = new FakeCredentialVault();
        string[] line =
        [
            .. await server.CommandLineAsync("PreferredAuthentications password,keyboard-interactive\n"),
            "--remember",
        ];
        ScriptedTerminal terminal = new ScriptedTerminal()
            .When(Cue, "wrong\r")
            .When(Cue, "wrong\r")
            .When(Cue, "wrong\r")
            .When(" Password: ", "password\r");

        Assert.True(await WindowsSample.RunAsync(terminal, line, token, vault) == 0, terminal.Shown);

        Assert.Contains("login by  keyboard-interactive", terminal.Shown);
        Assert.Equal([$"read {TargetOf(server)}"], vault.Calls);
    }

    // The store of these runs fails at every call, and a store that nobody asks cannot fail.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_the_option_nothing_is_read_or_stored_and_a_store_that_fails_ends_nothing(bool remembers)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer();
        var vault = new FakeCredentialVault { Error = 5 };
        string[] line = await server.CommandLineAsync();
        ScriptedTerminal terminal = new ScriptedTerminal().When(Cue, "password\r");

        int code = await WindowsSample.RunAsync(terminal, remembers ? [.. line, "--remember"] : line, token, vault);

        Assert.True(code == 0, terminal.Shown);
        string target = TargetOf(server);
        Assert.Equal(remembers ? [$"read {target}", $"write {target}"] : [], vault.Calls);
        Assert.Equal(remembers, terminal.Shown.Contains("could not be remembered", StringComparison.Ordinal));
        if (remembers)
        {
            var forgetting = new ScriptedTerminal();
            string[] forget = ["forget", "web", "--config", server.PathOf("config")];
            Assert.Equal(255, await WindowsSample.RunAsync(forgetting, forget, token, vault));
            Assert.Contains("could not be removed", forgetting.Shown);
        }
    }

    // The jump host is asked about each time: nobody would say whether what was typed for it was right.
    [Fact(Timeout = Limit)]
    public async Task The_password_of_a_jump_host_is_not_stored()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using SampleServer server = NewServer(static session => session.Start is null);
        var vault = new FakeCredentialVault();
        string[] line =
        [
            .. await server.CommandLineAsync("Host inner\n  HostName 127.0.0.1\n  Port 22\n  ProxyJump web\n", "inner"),
            "--remember",
        ];
        ScriptedTerminal terminal = new ScriptedTerminal()
            .When($"Password of user@127.0.0.1:{server.Endpoint.Port}", "password\r")
            .When("Password of user@127.0.0.1:22", "password\r");

        Assert.True(await WindowsSample.RunAsync(terminal, line, token, vault) == 0, terminal.Shown);

        string inner = $"Darkraise.Tests/user@127.0.0.1:22 via 127.0.0.1:{server.Endpoint.Port}";
        Assert.Equal([$"read {inner}", $"write {inner}"], vault.Calls);
    }

    // N53. The Credential Manager takes two cases of a name for one.
    [Fact(Timeout = Limit)]
    public async Task No_two_hosts_users_or_ports_share_a_password_and_a_name_in_capitals_finds_its_own()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string folder = Directory.CreateTempSubdirectory("darkraise-sample-names-").FullName;
        try
        {
            string config = Path.Combine(folder, "config");
            await File.WriteAllTextAsync(
                config,
                """
                Host behind-*
                  HostName 10.0.0.5
                Host behind-a
                  ProxyJump a.example
                Host behind-b
                  ProxyJump b.example
                Host same
                  HostName web.example
                Host *
                  User bob
                  IdentityAgent none
                  IdentityFile none
                """,
                token
            );
            var resolver = new SshHostResolver(new SshConfiguration(config));
            SshConfigurationQuery[] apart =
            [
                new("web.example"),
                new("web.example") { UserName = "Bob" },
                new("web.example") { UserName = "BOB" },
                new("web.example") { UserName = "%42ob" },
                new("web.example") { UserName = "b*b" },
                new("web.example") { Port = 2222 },
                new("web2.example"),
                new("10.0.0.5"),
                new("behind-a"),
                new("behind-b"),
            ];
            string[] names = await Task.WhenAll(apart.Select(EntryAsync));
            Assert.Equal(apart.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());

            // The same host by another name of it, and a user in capitals once more.
            Assert.Equal(names[0], await EntryAsync(new SshConfigurationQuery("WEB.Example")));
            Assert.Equal(names[0], await EntryAsync(new SshConfigurationQuery("same")));
            Assert.Equal(names[2], await EntryAsync(new SshConfigurationQuery("same") { UserName = "BOB" }));

            // Each finds its own in one store, whatever was written after it.
            var vault = new FakeCredentialVault();
            var store = new Darkraise.Win32UI.Remote.WindowsSecretStore("Darkraise.Tests", vault);
            foreach (string name in names)
            {
                using var secret = Darkraise.Remote.RemoteSecret.FromText(name);
                await store.SetAsync(name, secret, token);
            }

            Assert.All(names, name => Assert.Equal(name, Encoding.UTF8.GetString(vault.Find("Darkraise.Tests/" + name)!)));

            async Task<string> EntryAsync(SshConfigurationQuery host) =>
                RememberedPassword.EntryOf(await resolver.ResolveAsync(host, token));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A login by password alone, and a shell that ends at once.
    internal static SampleServer NewServer(
        Func<Darkraise.Remote.Testing.PeerSession, bool>? leaves = null,
        IReadOnlyList<string>? methods = null
    ) =>
        new()
        {
            Methods = methods ?? ["password"],
            Program = async session =>
            {
                if (leaves?.Invoke(session) == true)
                {
                    return false;
                }

                await session.ExitAsync(0);
                return true;
            },
        };

    private static string TargetOf(SampleServer server) => $"Darkraise.Tests/user@127.0.0.1:{server.Endpoint.Port}";

    private static string? Kept(FakeCredentialVault vault, SampleServer server) =>
        vault.Find(TargetOf(server)) is { } secret ? Encoding.UTF8.GetString(secret) : null;
}
