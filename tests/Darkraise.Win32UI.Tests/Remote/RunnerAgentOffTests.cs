using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Testing;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// Windows as it ships, with the service of its SSH agent off: a step of the job runs these before the service is started.
[Trait("Agent", "off")]
[Collection(RunningPageant.Collection)]
public sealed class RunnerAgentOffTests
{
    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Without_Windows_agent_a_login_goes_on_with_its_next_method()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        Assert.DoesNotContain(@"\\.\pipe\openssh-ssh-agent", Directory.EnumerateFiles(@"\\.\pipe\"));
        using RemoteSecret password = RemoteSecret.FromText("password");

        IReadOnlyList<SshAuthenticationAttempt> attempts = await RunnerLogin.RunAsync(
            PeerKeys.Ed25519User.PublicKey,
            TestContext.Current.CancellationToken,
            new SshAgentAuthentication(),
            new SshPasswordAuthentication(password)
        );

        Assert.Equal(2, attempts.Count);
        Assert.Equal(SshAuthenticationOutcome.NotTried, attempts[0].Outcome);

        // The limit of the connect is in the sentence, so the login has not waited longer for the agent.
        Assert.Contains("openssh-ssh-agent within 250 ms", attempts[0].WhyNotTried, StringComparison.Ordinal);
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempts[1].Outcome);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Without_Windows_agent_a_login_goes_on_with_Pageant()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Assert.DoesNotContain(@"\\.\pipe\openssh-ssh-agent", Directory.EnumerateFiles(@"\\.\pipe\"));
        SshAuthenticationMethod[] methods = [new SshAgentAuthentication(), new SshAgentAuthentication(new PageantConnector())];
        await using (RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken))
        {
            IReadOnlyList<SshAuthenticationAttempt> attempts = await RunnerLogin.RunAsync(
                pageant.Key,
                cancellationToken,
                methods
            );

            Assert.Equal(2, attempts.Count);
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempts[0].Outcome);
            Assert.Equal(SshAuthenticationOutcome.Accepted, attempts[1].Outcome);
            Assert.Equal(pageant.Key.Fingerprint, attempts[1].KeyFingerprint);
        }

        // The same two methods without Pageant let nobody in.
        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            RunnerLogin.RunAsync(PeerKeys.Ed25519User.PublicKey, cancellationToken, methods)
        );
    }
}
