using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Ssh.Agent;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method with the keys of an agent. Whatever goes wrong with the agent, the login goes on.
public sealed class SshAuthenticatorAgentTests
{
    private const int Limit = 60_000;

    private static readonly SshAlgorithms WithSmallKeys = new() { MinimumRsaKeySize = 1024 };

    [Theory(Timeout = Limit)]
    [InlineData("ed25519", "ssh-ed25519", SshSignatureAlgorithm.Ed25519)]
    [InlineData("p256", "ecdsa-sha2-nistp256", SshSignatureAlgorithm.EcdsaNistP256)]
    [InlineData("rsa1024", "rsa-sha2-512", SshSignatureAlgorithm.RsaSha512)]
    public async Task A_key_of_the_agent_logs_in(string name, string algorithm, SshSignatureAlgorithm kind)
    {
        SshPrivateKey key = name switch
        {
            "ed25519" => LoginKeys.Ed25519,
            "p256" => LoginKeys.P256,
            _ => LoginKeys.SmallRsa,
        };
        var agent = new SigningAgent(key);
        await using var login = new ScriptedLogin(WithSmallKeys);

        string method = await login.RunAsync([new SshAgentAuthentication(agent.Connector)], Take);

        Assert.Equal("publickey", method);
        Assert.Equal(["none", $"query {name} {algorithm}", $"sign {name} {algorithm}"], login.Heard);
        LoginMessage request = login.Messages[^1];
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
        Assert.True(key.PublicKey.Verify(kind, signed, request.Signature));
        await agent.Closed.WaitAsync(login.Token);
    }

    // What is wrong with the agent, and what the failure says of it.
    public static TheoryData<string, string> Faults =>
        new()
        {
            { "cannot be reached", "The SSH agent could not be reached: IOException." },
            { "gives up by itself", "The connection to the SSH agent gave up." },
            { "hangs up", "The connection to the SSH agent broke: it ended before the answer did." },
            { "refuses to list", "The SSH agent refused the request." },
            { "answers nonsense", "The SSH agent's answer is malformed: " },
            { "holds nothing", "The SSH agent holds no key that may be used." },
            { "holds nothing that can be used", "The SSH agent holds no key that may be used." },
            { "holds none of the keys that may be used", "The SSH agent holds no key that may be used." },
        };

    // One attempt that was not made stands for the agent, whatever is wrong with it.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(Faults))]
    public async Task An_agent_that_is_of_no_use_ends_no_login(string fault, string why)
    {
        byte[] certificate = [.. Field("ssh-ed25519-cert-v01@openssh.com"), .. Field("whatever")];
        SshAgentConnector connector = fault switch
        {
            "cannot be reached" => new StubConnector(_ => throw new IOException("no such pipe")),
            "gives up by itself" => new StubConnector(_ => Task.FromCanceled<Stream>(new CancellationToken(canceled: true))),
            "hangs up" => new StubConnector(Ended()),
            "refuses to list" => new StubConnector(new AgentStream(_ => [5])),
            "answers nonsense" => new StubConnector(new AgentStream(_ => [12, 0, 0])),
            "holds nothing" => new SigningAgent().Connector,
            "holds nothing that can be used" => new StubConnector(
                new AgentStream(_ => SigningAgent.ListOf([certificate, LoginKeys.SmallRsa.PublicKey.Blob.ToArray()]))
            ),
            _ => new SigningAgent(LoginKeys.P256).Connector,
        };
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshAgentAuthentication(connector) { OnlyKeys = OnlyKeys(fault) }, application.Password("p", null)],
                _ => [Failure("publickey", "password")]
            )
        );

        Assert.Equal(["none", "password p"], login.Heard);
        Assert.Equal(["publickey  NotTried", "password  Refused"], Describe(error));
        Assert.StartsWith(why, error.Attempts[0].WhyNotTried, StringComparison.Ordinal);
        Assert.EndsWith(error.Attempts[0].WhyNotTried, error.Message, StringComparison.Ordinal);
        Assert.Null(error.Attempts[1].WhyNotTried);

        static AgentStream Ended()
        {
            var stream = new AgentStream();
            stream.End();
            return stream;
        }

        static IReadOnlyList<SshPublicKey>? OnlyKeys(string fault) =>
            fault == "holds none of the keys that may be used" ? [LoginKeys.Ed25519.PublicKey] : null;
    }

    // An agent that takes the connection and says nothing, and one that does not even take it. Both have as long as the server
    // has for an answer.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_agent_that_does_not_answer_in_time_is_passed_over(bool isReached)
    {
        var clock = new ManualClock();
        var stream = new AgentStream();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var connector = new StubConnector(token =>
        {
            asked.SetResult();
            return isReached ? Task.FromResult<Stream>(stream) : Never(token);
        });
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = TimeSpan.FromSeconds(10) };
        Task<string> running = login.Start([
            new SshAgentAuthentication(connector),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519),
        ]);
        await login.GreetAsync("publickey");
        await (isReached ? stream.ReceiveAsync(login.Token) : asked.Task).WaitAsync(login.Token);

        clock.Advance(TimeSpan.FromSeconds(10));

        LoginMessage query = await login.ReceiveAsync();
        Assert.Equal("query ed25519 ssh-ed25519", query.ToString());
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
        Assert.Equal(["publickey  NotTried", "publickey ed25519 Accepted"], Describe(login.Attempts!));
        Assert.Equal("The SSH agent did not answer in time.", login.Attempts![0].WhyNotTried);
        if (isReached)
        {
            await stream.Closed.WaitAsync(login.Token);
        }

        static async Task<Stream> Never(CancellationToken token)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Stream.Null;
        }
    }

    // Opening a pipe may block the thread that does it, and no token ends that. It is the login that keeps the time. What the
    // connector brings when nobody waits for it any more is closed.
    [Fact(Timeout = Limit)]
    public async Task A_connector_that_blocks_its_thread_is_passed_over_too()
    {
        var clock = new ManualClock();
        var stream = new AgentStream();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource();
        var connector = new StubConnector(_ =>
        {
            asked.SetResult();
            opened.Task.Wait(TestContext.Current.CancellationToken);
            return Task.FromResult<Stream>(stream);
        });
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = TimeSpan.FromSeconds(10) };
        Task<string> running = login.Start([
            new SshAgentAuthentication(connector),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519),
        ]);
        await login.GreetAsync("publickey");
        await asked.Task.WaitAsync(login.Token);

        clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal("query ed25519 ssh-ed25519", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
        Assert.False(stream.Closed.IsCompleted);
        opened.SetResult();
        await stream.Closed.WaitAsync(login.Token);
    }

    // The agent says no, or signs with SHA-256 where SHA-512 was asked for, or sends something else, and the walk goes on with
    // its next key. When it hangs up, its other keys are of no use either. Only a no is its user's, and the attempt says so.
    [Theory(Timeout = Limit)]
    [InlineData("no", true, SshAuthenticationOutcome.NotSigned, "The SSH agent refused the request.")]
    [InlineData("another algorithm", true, SshAuthenticationOutcome.NotTried, "The SSH agent signed with 'rsa-sha2-256'")]
    [InlineData("nonsense", true, SshAuthenticationOutcome.NotTried, "The SSH agent's answer is malformed: ")]
    [InlineData("too much for a message", true, SshAuthenticationOutcome.NotTried, "The SSH agent's signature is too long.")]
    [InlineData("hangs up", false, SshAuthenticationOutcome.NotTried, "The connection to the SSH agent broke: ")]
    public async Task A_key_that_the_agent_does_not_sign_with_is_passed_over(
        string answer,
        bool goesOn,
        SshAuthenticationOutcome outcome,
        string why
    )
    {
        var agent = new SigningAgent(LoginKeys.SmallRsa, LoginKeys.P256)
        {
            InsteadOfSigning = name =>
                name != "rsa1024"
                    ? null
                    : answer switch
                    {
                        "no" => [5],
                        "another algorithm" => [14, .. Field([.. Field("rsa-sha2-256"), .. Field(new byte[128])])],
                        "nonsense" => [14, 1],
                        "too much for a message" => [14, .. Field([.. Field("rsa-sha2-512"), .. Field(new byte[32_768])])],
                        _ => throw new IOException("The agent is gone."),
                    },
        };
        await using var login = new ScriptedLogin(WithSmallKeys);

        string method = await login.RunAsync(
            [
                new SshAgentAuthentication(agent.Connector),
                // The server has not refused the key, so the next method offers it again.
                new SshPublicKeyAuthentication(LoginKeys.SmallRsa),
            ],
            message => message.Algorithm == "ecdsa-sha2-nistp256" ? [Failure("publickey")] : Take(message)
        );

        Assert.Equal("publickey", method);
        List<string> expected = ["none", "query rsa1024 rsa-sha2-512"];
        if (goesOn)
        {
            expected.Add("query p256 ecdsa-sha2-nistp256");
        }

        expected.AddRange(["query rsa1024 rsa-sha2-512", "sign rsa1024 rsa-sha2-512"]);
        Assert.Equal(expected, login.Heard);
        Assert.Equal(1, agent.Connections);
        string[] next = goesOn ? ["publickey p256 Refused"] : [];
        Assert.Equal([$"publickey rsa1024 {outcome}", .. next, "publickey rsa1024 Accepted"], Describe(login.Attempts!));
        Assert.StartsWith(why, login.Attempts![0].WhyNotTried, StringComparison.Ordinal);
    }

    // The user said no to the agent. The server would have taken the key and has judged nothing, and the failure tells that from
    // a key that the server refused and from an agent that is of no use.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_the_agent_refuses_to_use_is_one_that_was_not_signed_for()
    {
        var agent = new SigningAgent(LoginKeys.Ed25519) { InsteadOfSigning = _ => [5] };
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshAgentAuthentication(agent.Connector)], Take)
        );

        Assert.Equal(["none", "query ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(["publickey ed25519 NotSigned"], Describe(error));
        Assert.Equal("The SSH agent refused the request.", error.Attempts[0].WhyNotTried);
    }

    // An agent may hold more keys than a server lets a client try, and some that this module has no algorithm for.
    [Fact(Timeout = Limit)]
    public async Task Only_the_keys_that_may_be_used_are_offered_in_the_agents_order()
    {
        var agent = new SigningAgent(LoginKeys.P256, LoginKeys.Other, LoginKeys.SmallRsa, LoginKeys.Ed25519);
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshAgentAuthentication(agent.Connector)
                    {
                        OnlyKeys = [LoginKeys.Ed25519.PublicKey, LoginKeys.SmallRsa.PublicKey, LoginKeys.P256.PublicKey],
                    },
                ],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["none", "query p256 ecdsa-sha2-nistp256", "query ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(["publickey p256 Refused", "publickey rsa1024 NotTried", "publickey ed25519 Refused"], Describe(error));
    }

    // A person may take their time with a hardware key. Only the server's answers have a limit.
    [Fact(Timeout = Limit)]
    public async Task The_agent_may_take_its_time_to_sign_and_banners_are_shown_meanwhile()
    {
        var clock = new ManualClock();
        var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new AgentStream();
        var agent = new SigningAgent(LoginKeys.Ed25519);
        await using var login = new ScriptedLogin(time: clock) { Banner = shown.SetResult };
        Task<string> running = login.Start([new SshAgentAuthentication(new StubConnector(stream))]);
        await login.GreetAsync("publickey");
        stream.Send(RecordedAgent.Message(agent.Answer(await stream.ReceiveAsync(login.Token))));
        login.Send(PublicKeyOk(await login.ReceiveAsync()));

        byte[] request = await stream.ReceiveAsync(login.Token);
        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromDays(1));
        login.Send(Banner("touch your key"));
        Assert.Equal("touch your key", await shown.Task.WaitAsync(login.Token));
        stream.Send(RecordedAgent.Message(agent.Answer(request)));

        Assert.True((await login.ReceiveAsync()).IsFlagged);
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
    }

    // The agent asks its user in vain.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_end_of_the_login_leaves_an_agent_that_signs(bool isCancelled)
    {
        using var cancel = new CancellationTokenSource();
        var stream = new AgentStream { IgnoresToken = true };
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshAgentAuthentication(new StubConnector(stream))], cancel.Token);
        await login.GreetAsync("publickey");
        await stream.ReceiveAsync(login.Token);
        stream.Send(RecordedAgent.Message(SigningAgent.ListOf([LoginKeys.Ed25519.PublicKey.Blob.ToArray()])));
        login.Send(PublicKeyOk(await login.ReceiveAsync()));
        await stream.ReceiveAsync(login.Token);

        if (isCancelled)
        {
            await cancel.CancelAsync();
            OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                login.EndAsync(running)
            );
            Assert.Equal(cancel.Token, error.CancellationToken);
        }
        else
        {
            login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));
            await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));
        }

        await stream.Closed.WaitAsync(login.Token);
        Assert.Equal(["none", "query ed25519 ssh-ed25519"], login.Heard);
    }

    // Each walk connects anew, and a key that was accepted is not used again.
    [Fact(Timeout = Limit)]
    public async Task After_a_partial_success_the_agents_other_keys_have_their_turn()
    {
        var agent = new SigningAgent(LoginKeys.Ed25519, LoginKeys.P256);
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [new SshAgentAuthentication(agent.Connector)],
            message => message is { IsFlagged: true, Algorithm: "ssh-ed25519" } ? [Partial("publickey")] : Take(message)
        );

        Assert.Equal("publickey", method);
        Assert.Equal(
            [
                "none",
                "query ed25519 ssh-ed25519",
                "sign ed25519 ssh-ed25519",
                "query p256 ecdsa-sha2-nistp256",
                "sign p256 ecdsa-sha2-nistp256",
            ],
            login.Heard
        );
        Assert.Equal(2, agent.Connections);
        await agent.Closed.WaitAsync(login.Token);
    }

    // An agent that has another key at each look, and a server that takes each of them and wants one more: the login would ask
    // both for ever, and an agent may ask its user each time.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_the_agent_lists_only_later_is_not_offered()
    {
        SshPrivateKey[] keys = [LoginKeys.Ed25519, LoginKeys.P256, LoginKeys.Other];
        int connections = 0;
        var connector = new StubConnector(_ =>
            Task.FromResult<Stream>(new AgentStream(new SigningAgent(keys[connections++ % keys.Length]).Answer))
        );
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshAgentAuthentication(connector)],
                message => message.IsFlagged ? [Partial("publickey")] : Take(message)
            )
        );

        Assert.Equal(["none", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(["publickey ed25519 PartiallyAccepted", "publickey  NotTried"], Describe(error));
        Assert.Equal("The SSH agent holds no key that may be used.", error.Attempts[1].WhyNotTried);
        Assert.Equal(2, connections);
    }

    private static byte[][] Take(LoginMessage message) =>
        message.Method != "publickey" ? [Failure("publickey")]
        : message.IsFlagged ? [Success]
        : [PublicKeyOk(message)];

    private static IEnumerable<string> Describe(SshAuthenticationException error) => Describe(error.Attempts);

    private static IEnumerable<string> Describe(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{attempt.Method} {LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.Outcome}");
}
