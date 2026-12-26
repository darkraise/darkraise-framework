using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

/// <summary>One SSH server of a servers file that <c>tools/remote/servers.py up</c> writes.</summary>
/// <param name="Id">The compose service id, such as <c>openssh-10.6</c>.</param>
/// <param name="Software"><c>openssh</c> or <c>dropbear</c>.</param>
/// <param name="Version">The release the server was built from, such as <c>10.6p2</c>.</param>
/// <param name="Endpoint">Where the server listens.</param>
/// <param name="User">The account a test logs in as.</param>
/// <param name="Password">The account's throwaway password.</param>
/// <param name="KeyFile">
/// The path of the client's private key, which the server accepts for the account: an Ed25519 key, or an RSA key where the server
/// is too old for one.
/// </param>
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
    /// Whether the server is an old release that only <see cref="SshAlgorithms.Legacy"/> reaches; the <c>profile</c> of the
    /// servers file says so.
    /// </summary>
    public bool IsLegacy { get; init; }

    /// <summary>
    /// Options that log in to the server with the key file and accept one of the announced host keys, and no other key. They use
    /// <see cref="SshAlgorithms.Legacy"/> for an old server alone.
    /// </summary>
    /// <returns>Options of the caller's own on every call, which a test changes as it needs.</returns>
    public SshConnectionOptions ConnectOptions() =>
        new(Endpoint.Host, User, new AnnouncedHostKeys(HostKeys))
        {
            Port = Endpoint.Port,
            Algorithms = IsLegacy ? SshAlgorithms.Legacy : SshAlgorithms.Modern,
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

        // None, so that a test sees what the server shows by itself: naming the types would change the order of the offer.
        public ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
            RemoteEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<IReadOnlyList<string>>([]);
    }
}
