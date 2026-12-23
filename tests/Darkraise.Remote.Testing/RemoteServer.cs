using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

/// <summary>One SSH server of a servers file that <c>tools/remote/servers.py up</c> writes.</summary>
/// <param name="Id">The compose service id, such as <c>openssh-10.6</c>.</param>
/// <param name="Software"><c>openssh</c> or <c>dropbear</c>.</param>
/// <param name="Version">The release the server was built from, such as <c>10.6p2</c>.</param>
/// <param name="Endpoint">Where the server listens.</param>
/// <param name="User">The account a test logs in as.</param>
/// <param name="Password">The account's throwaway password.</param>
/// <param name="KeyFile">The path of the client's Ed25519 private key, which the server accepts for the account.</param>
/// <param name="HostKeys">The server's host keys, each as <c>&lt;type&gt; &lt;base64&gt;</c>.</param>
[Experimental("DRREMOTE001")]
public sealed record RemoteServer(
    string Id,
    string Software,
    string Version,
    RemoteEndpoint Endpoint,
    string User,
    string Password,
    string KeyFile,
    IReadOnlyList<string> HostKeys
)
{
    /// <summary>
    /// Options that log in to the server with the key file and accept one of the announced host keys, and no other key.
    /// </summary>
    /// <returns>Options of the caller's own on every call, which a test changes as it needs.</returns>
    public SshConnectionOptions ConnectOptions() =>
        new(Endpoint.Host, User)
        {
            Port = Endpoint.Port,
            HostKeyVerifier = new AnnouncedHostKeys(HostKeys),
            Authentication = [new SshPublicKeyAuthentication(keyFiles: [KeyFile])],
        };

    // Nobody is asked and nothing is written down: a key that was not announced is somebody else's.
    private sealed class AnnouncedHostKeys(IReadOnlyList<string> announced) : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
        {
            bool isAnnounced = announced.Any(line => SshPublicKey.Parse(line).Equals(context.Key));
            return ValueTask.FromResult(isAnnounced ? HostKeyDecision.Accept : HostKeyDecision.Reject);
        }
    }
}
