using System.Security.AccessControl;
using System.Security.Principal;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Testing;

namespace Darkraise.Win32UI.Tests.Remote;

// Windows' own SSH agent, on GitHub's runner alone, where a step of the job has started its service.
public sealed class RunnerAgentTests
{
    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Windows_own_agent_lists_a_key_and_logs_in_with_it()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Assert.Empty(await RunningPageant.ListAsync(SshAgentConnector.Default, cancellationToken));

        // The same login while the agent does not hold the key.
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LoginAsync(cancellationToken));

        // By its full path, because Git has one too, which knows nothing of the service.
        string sshAdd = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh-add.exe");
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-ssh-add-");
        try
        {
            string file = Path.Combine(folder.FullName, "key");
            await File.WriteAllTextAsync(file, PeerKeys.Ed25519UserFile.ReplaceLineEndings("\n"), cancellationToken);
            OpenToItsUserAlone(file);
            await RunnerMachine.RunAsync(sshAdd, [file], cancellationToken);
            try
            {
                SshAgentIdentity key = Assert.Single(
                    await RunningPageant.ListAsync(SshAgentConnector.Default, cancellationToken)
                );
                Assert.Equal(PeerKeys.Ed25519User.PublicKey.Fingerprint, key.Key.Fingerprint);

                SshAuthenticationAttempt attempt = Assert.Single(await LoginAsync(cancellationToken));
                Assert.Equal(SshAuthenticationOutcome.Accepted, attempt.Outcome);
                Assert.Equal(PeerKeys.Ed25519User.PublicKey.Fingerprint, attempt.KeyFingerprint);
            }
            finally
            {
                // This key alone: the service keeps what it holds.
                await RunnerMachine.RunAsync(sshAdd, ["-d", file], CancellationToken.None);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        Assert.Empty(await RunningPageant.ListAsync(SshAgentConnector.Default, cancellationToken));
    }

    private static Task<IReadOnlyList<SshAuthenticationAttempt>> LoginAsync(CancellationToken cancellationToken) =>
        RunnerLogin.RunAsync(PeerKeys.Ed25519User.PublicKey, cancellationToken, new SshAgentAuthentication());

    // ssh-add takes no key file that others may read.
    private static void OpenToItsUserAlone(string path)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }
}
