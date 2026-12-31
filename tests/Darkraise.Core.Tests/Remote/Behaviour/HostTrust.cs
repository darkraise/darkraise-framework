using System.Collections.Concurrent;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Verifiers over a known_hosts file of the test's alone, and the authority that an announced OpenSSH server has.
internal static class HostTrust
{
    // Everybody who is asked says yes, for once.
    public static KnownHostsVerifier Asking(KnownHostsFile file, ConcurrentQueue<HostKeyPrompt> asked) =>
        new(
            file,
            (prompt, _) =>
            {
                asked.Enqueue(prompt);
                return ValueTask.FromResult(HostKeyAnswer.AcceptOnce);
            }
        )
        {
            ReadOnlyFiles = [],
        };

    // There is nobody to ask.
    public static KnownHostsVerifier Silent(KnownHostsFile file) => new(file) { ReadOnlyFiles = [] };

    // The server's start script has made it. The host key is one of the announced ones here, so the answer is the host's own.
    public static async Task<SshPublicKey> ReadAuthorityAsync(RemoteServer announced)
    {
        await using SshConnection own = await SshConnection.ConnectAsync(
            announced.ConnectOptions(),
            TestContext.Current.CancellationToken
        );
        return SshPublicKey.Parse(await own.AskAsync("cat /opt/openssh/etc/host_ca.pub"));
    }
}
