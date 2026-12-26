using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Sample;
using Darkraise.Win32UI.Remote;
using Darkraise.Win32UI.Tests.Remote.Sample;

namespace Darkraise.Win32UI.Tests.Remote;

// The real Pageant, on GitHub's runner alone.
[Collection(RunningPageant.Collection)]
public sealed class RunnerPageantTests
{
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(3);

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_lists_its_key_through_its_pipe()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        await ListsItsKeyWhileItRunsAsync(RunningPageant.Pipe, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_lists_its_key_through_its_window_alone()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        await ListsItsKeyWhileItRunsAsync(RunningPageant.Window, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_writes_the_name_of_its_pipe_for_ssh_config()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using RunningPageant pageant = await RunningPageant.StartAsync(
            RunningPageant.PlainKey,
            cancellationToken,
            "--openssh-config",
            @"{0}\pageant.conf"
        );

        string written = await File.ReadAllTextAsync(pageant.PathOf("pageant.conf"), cancellationToken);
        string name = Assert.Single(PageantPipes.Find());
        Assert.StartsWith("IdentityAgent", written, StringComparison.Ordinal);
        Assert.Contains(name, written, StringComparison.Ordinal);

        // Core's connector takes the path of that line.
        SshAgentConnector connector = SshAgentConnector.NamedPipe(@"\\.\pipe\" + name);
        SshAgentIdentity key = Assert.Single(await RunningPageant.ListAsync(connector, cancellationToken));
        Assert.Equal(pageant.Key.Fingerprint, key.Key.Fingerprint);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task A_question_left_open_holds_up_the_window_and_not_the_pipe()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.EncryptedKey, cancellationToken, "--encrypted");
        Task? login = null;
        Task<IReadOnlyList<SshAgentIdentity>>? waiting = null;
        await using (pageant)
        {
            // Before the question the window answers.
            Assert.Single(await RunningPageant.ListAsync(RunningPageant.Window, cancellationToken));

            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var connector = new PageantConnector(
                static () => [],
                static () => PageantWindow.Find("Pageant", "Pageant"),
                (window, mapping) =>
                {
                    if (ScriptedPageant.KindOf(mapping) == ScriptedPageant.Sign)
                    {
                        asked.SetResult();
                    }

                    return PageantWindow.Send(window, mapping);
                }
            );
            login = RunnerLogin.RunAsync(pageant.Key, cancellationToken, new SshAgentAuthentication(connector));
            await asked.Task.WaitAsync(cancellationToken);

            // With a turn of its own, or it would wait for the login's and prove nothing about the window. The message may still
            // be on its way, so the window is asked until it is silent, or the test's limit is over.
            var beside = new PageantConnector(
                static () => [],
                static () => PageantWindow.Find("Pageant", "Pageant"),
                PageantWindow.Send
            )
            {
                Turn = new PageantTurn(),
            };
            do
            {
                waiting = RunningPageant.ListAsync(beside, cancellationToken);
            } while (await Task.WhenAny(waiting, Task.Delay(Silence, cancellationToken)) == waiting);

            Assert.Single(await RunningPageant.ListAsync(RunningPageant.Pipe, cancellationToken).WaitAsync(cancellationToken));
            Assert.False(login.IsCompleted);
            Assert.False(waiting.IsCompleted);
        }

        // Both end with Pageant, whose question nobody has answered.
        await Assert.ThrowsAsync<SshAuthenticationException>(() => login);
        await Assert.ThrowsAsync<SshAgentException>(() => waiting);
    }

    [Theory(Timeout = RunnerMachine.Limit)]
    [InlineData("pipe")]
    [InlineData("window")]
    public async Task A_key_of_Pageant_logs_in(string way)
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken);
        var method = new SshAgentAuthentication(way == "pipe" ? RunningPageant.Pipe : RunningPageant.Window);

        SshAuthenticationAttempt attempt = Assert.Single(await RunnerLogin.RunAsync(pageant.Key, cancellationToken, method));

        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal(pageant.Key.Fingerprint, attempt.KeyFingerprint);

        // The same login at a server that lets in a key that Pageant does not hold.
        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            RunnerLogin.RunAsync(PeerKeys.Ed25519User.PublicKey, cancellationToken, method)
        );
    }

    // connect --agent pageant of darkraise-remote-windows-sample, by the connector that the program itself makes.
    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task The_sample_logs_in_with_a_key_of_Pageant()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        await using RunningPageant pageant = await RunningPageant.StartAsync(
            RunningPageant.PlainKey,
            TestContext.Current.CancellationToken
        );
        await using var server = new SampleServer
        {
            Methods = ["publickey"],
            UserKeys = [pageant.Key],
            Program = static async session =>
            {
                await session.ExitAsync(7);
                return true;
            },
        };
        var terminal = new ScriptedTerminal();

        string[] line = [.. await server.CommandLineAsync(), "--agent", "pageant"];
        int code = await WindowsSample.RunAsync(terminal, line, token, pageant: new PageantConnector());

        Assert.True(code == 7, terminal.Shown);
        Assert.Contains("login by  publickey", terminal.Shown);
    }

    // SSH_AGENT_FAILURE is what Pageant says to an extension that it does not know.
    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_refuses_the_binding_and_signs_all_the_same()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken);
        List<(byte Request, byte Answer)> exchanges = [];
        PageantConnector connector = OverWindow(
            (window, mapping) =>
            {
                byte request = ScriptedPageant.KindOf(mapping);
                int result = PageantWindow.Send(window, mapping);
                exchanges.Add((request, ScriptedPageant.KindOf(mapping)));
                return result;
            }
        );

        IReadOnlyList<SshAuthenticationAttempt> attempts = await RunnerLogin.RunAsync(
            pageant.Key,
            cancellationToken,
            new SshAgentAuthentication(connector)
        );

        Assert.Equal(SshAuthenticationOutcome.Accepted, Assert.Single(attempts).Outcome);
        Assert.Equal([(ScriptedPageant.Bind, 5), (ScriptedPageant.List, 12), (ScriptedPageant.Sign, 14)], exchanges);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task A_Pageant_that_ends_before_it_signs_costs_its_method_and_the_next_one_logs_in()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        RunningPageant? running = null;
        int signatures = 0;
        PageantConnector connector = OverWindow(
            (window, mapping) =>
            {
                if (ScriptedPageant.KindOf(mapping) == ScriptedPageant.Sign && ++signatures == 1)
                {
                    running!.End();
                }

                return PageantWindow.Send(window, mapping);
            }
        );
        using RemoteSecret password = RemoteSecret.FromText("password");
        SshAuthenticationMethod[] methods = [new SshAgentAuthentication(connector), new SshPasswordAuthentication(password)];

        await using (running = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken))
        {
            IReadOnlyList<SshAuthenticationAttempt> attempts = await RunnerLogin.RunAsync(
                running.Key,
                cancellationToken,
                methods
            );

            Assert.Equal(1, signatures);
            Assert.Equal(2, attempts.Count);
            Assert.NotEqual(SshAuthenticationOutcome.Accepted, attempts[0].Outcome);
            Assert.Contains("Pageant", attempts[0].WhyNotTried, StringComparison.Ordinal);
            Assert.Equal(("password", SshAuthenticationOutcome.Accepted), (attempts[1].Method, attempts[1].Outcome));
        }

        // Started again, it is found by the same connector and signs.
        await using (running = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken))
        {
            SshAuthenticationAttempt attempt = Assert.Single(await RunnerLogin.RunAsync(running.Key, cancellationToken, methods));
            Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
            Assert.Equal(running.Key.Fingerprint, attempt.KeyFingerprint);
        }
    }

    // Over the turn that all connectors of the process share, as an application has it.
    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task A_login_behind_a_question_of_Pageant_goes_on_with_its_next_method()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = new PageantConnector(
            static () => [],
            static () => PageantWindow.Find("Pageant", "Pageant"),
            (window, mapping) =>
            {
                if (ScriptedPageant.KindOf(mapping) == ScriptedPageant.Sign)
                {
                    asked.TrySetResult();
                }

                return PageantWindow.Send(window, mapping);
            }
        );
        using RemoteSecret password = RemoteSecret.FromText("password");
        await using (
            RunningPageant pageant = await RunningPageant.StartAsync(
                RunningPageant.EncryptedKey,
                cancellationToken,
                "--encrypted"
            )
        )
        {
            using var leaving = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task givenUp = RunnerLogin.RunAsync(pageant.Key, leaving.Token, new SshAgentAuthentication(asking));
            await asked.Task.WaitAsync(cancellationToken);
            Assert.False(givenUp.IsCompleted);
            await leaving.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givenUp);

            IReadOnlyList<SshAuthenticationAttempt> attempts = await RunnerLogin
                .RunAsync(
                    pageant.Key,
                    cancellationToken,
                    new SshAgentAuthentication(RunningPageant.Window),
                    new SshPasswordAuthentication(password)
                )
                .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

            Assert.Equal(2, attempts.Count);
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempts[0].Outcome);
            Assert.Contains("Pageant still waits for its user.", attempts[0].WhyNotTried, StringComparison.Ordinal);
            Assert.Equal(SshAuthenticationOutcome.Accepted, attempts[1].Outcome);
        }

        // With Pageant its question is gone, and the turn is free for the next test.
        await using RunningPageant next = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken);
        while (true)
        {
            try
            {
                Assert.Single(await RunningPageant.ListAsync(RunningPageant.Window, cancellationToken));
                return;
            }
            catch (SshAgentException error)
                when (error.ToString().Contains("Pageant still waits for its user.", StringComparison.Ordinal))
            {
                await Task.Delay(20, cancellationToken);
            }
        }
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task The_file_that_Pageant_writes_logs_in_a_host_of_ssh_config()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using RunningPageant pageant = await RunningPageant.StartAsync(
            RunningPageant.PlainKey,
            cancellationToken,
            "--openssh-config",
            @"{0}\pageant.conf"
        );
        string file = pageant.PathOf("config");
        string included = pageant.PathOf("pageant.conf").Replace('\\', '/');
        const string Others =
            "User user\nIdentityFile none\nStrictHostKeyChecking no\nUserKnownHostsFile none\nGlobalKnownHostsFile none\n";

        await File.WriteAllTextAsync(file, $"Include \"{included}\"\n{Others}", cancellationToken);
        SshAuthenticationAttempt attempt = Assert.Single(await LogInAsync());
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
        Assert.Equal(pageant.Key.Fingerprint, attempt.KeyFingerprint);

        // The same host with the line of a Pageant that does not run.
        await File.WriteAllTextAsync(
            file,
            $"IdentityAgent \"//./pipe/{FakePageant.NewPipeName()}\"\n{Others}",
            cancellationToken
        );
        await Assert.ThrowsAsync<SshAuthenticationException>(LogInAsync);

        async Task<IReadOnlyList<SshAuthenticationAttempt>> LogInAsync()
        {
            SshResolvedHost host = await new SshHostResolver(new SshConfiguration(file)).ResolveAsync("web", cancellationToken);
            await using var peer = new SshServerPeer(new SshServerPeerOptions { UserKeys = [pageant.Key] });
            host.Options.Route = peer.Route;
            await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, cancellationToken);
            return connection.Info.AuthenticationAttempts;
        }
    }

    // Pageant's window alone, with a turn of its own.
    private static PageantConnector OverWindow(Func<nint, string, int> send) =>
        new(static () => [], static () => PageantWindow.Find("Pageant", "Pageant"), send) { Turn = new PageantTurn() };

    // The same connector finds nothing before Pageant runs and after it has ended.
    private static async Task ListsItsKeyWhileItRunsAsync(PageantConnector connector, CancellationToken cancellationToken)
    {
        await Assert.ThrowsAsync<SshAgentException>(() => RunningPageant.ListAsync(NoPageant(connector), cancellationToken));
        await using (RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken))
        {
            SshAgentIdentity key = Assert.Single(await RunningPageant.ListAsync(connector, cancellationToken));
            Assert.Equal(pageant.Key.Fingerprint, key.Key.Fingerprint);
        }

        await Assert.ThrowsAsync<SshAgentException>(() => RunningPageant.ListAsync(NoPageant(connector), cancellationToken));
    }

    // Without a pipe the connector for the pipe goes on to the window, which it must not here.
    private static PageantConnector NoPageant(PageantConnector connector) =>
        connector == RunningPageant.Pipe
            ? new PageantConnector(PageantPipes.Find, static () => 0, PageantWindow.Send)
            : connector;
}
