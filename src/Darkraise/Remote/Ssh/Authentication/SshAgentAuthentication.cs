using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>Logs in with the keys and certificates that an SSH agent holds. The keys never leave the agent.</summary>
/// <remarks>
/// <para>
/// Certificates are offered before keys, and otherwise the agent's order holds. Security keys come last, with their certificates
/// first, so that nobody has to touch one while another key would do. Set <see cref="SecurityKeyWait"/> to tell the user when the
/// agent waits for a touch.
/// </para>
/// <para>
/// An agent never ends a login. Where none runs, or where it does not answer, the method is passed over and the login goes on
/// with the next one. A key that the agent does not sign with, because its user said no or because it is locked, is passed over
/// too. So this method can stand first in the list of every connect, as long as the agent holds only a few keys: a server
/// counts each one that it refuses, and <see cref="OnlyKeys"/> names those that may be used.
/// </para>
/// <para>
/// The agent is told first which host the login goes to, with a signature of that host. An agent that knows OpenSSH's
/// extension for it signs only for the hosts that a key was added for, and lists only the keys that may be used there.
/// </para>
/// <para>
/// The agent has as long to list its keys as the server has for one answer. It has as long as it needs to sign, because it may
/// be asking its user.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshAgentAuthentication : SshAuthenticationMethod
{
    private readonly SshAgentConnector? _connector;

    /// <summary>Creates the method.</summary>
    /// <param name="connector">
    /// How the agent is reached, or null for <see cref="SshAgentConnector.Default"/>, the one that OpenSSH's programs would
    /// ask. It stays the caller's.
    /// </param>
    public SshAgentAuthentication(SshAgentConnector? connector = null) => _connector = connector;

    /// <inheritdoc/>
    public override string Name => "publickey";

    /// <summary>
    /// The keys that may be used, or null for every key that the agent lists. With an empty list no key is used and the method is
    /// passed over. An agent may hold many, and a server counts each one it refuses: OpenSSH closes the connection after six by
    /// default. A key that is named here may be used with every certificate over it. The list is copied.
    /// </summary>
    /// <exception cref="ArgumentNullException">One of the keys is null.</exception>
    public IReadOnlyList<SshPublicKey>? OnlyKeys
    {
        get;
        init
        {
            if (value is null)
            {
                field = null;
                return;
            }

            SshPublicKey[] copy = [.. value];
            foreach (SshPublicKey key in copy)
            {
                ArgumentNullException.ThrowIfNull(key, nameof(OnlyKeys));
            }

            field = Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// Certificates, from files as a rule, for keys that the agent holds without them. Each is offered behind the agent's own
    /// certificates when the agent lists the key it certifies, and is passed over otherwise. The list is copied, and is empty by
    /// default.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list or one of the certificates is null.</exception>
    /// <exception cref="ArgumentException">One of the certificates is a host's.</exception>
    public IReadOnlyList<SshCertificate> Certificates
    {
        get;
        init => field = SshAuthenticatorOffer.Copy(value, nameof(Certificates));
    } = [];

    /// <summary>
    /// Called when the agent is asked to sign with a security key, or null. The server has said by then that it takes the key.
    /// Show the user that the key wants to be touched, return at once, and take the message away when
    /// <see cref="SshSecurityKeyWait.Completion"/> is done.
    /// </summary>
    /// <remarks>
    /// It runs on the flow of the connect, on whatever thread that is, and <see cref="SshAuthenticationMethod"/> says what else
    /// holds for a callback. The agent is asked when it has returned. What it throws closes the connection and comes out of the
    /// connect unchanged, and the agent is asked for nothing then.
    /// </remarks>
    public Action<SshSecurityKeyWait>? SecurityKeyWait { get; init; }

    // Reads the files of the host once in a login, at the method's first turn. What it returns takes the place of Certificates
    // and, where OnlyKeys is set, of that list too. Null: the lists are fixed. It throws for no file that is of no use.
    internal Func<CancellationToken, Task<SshLoginFiles>>? ReadFiles { get; init; }

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        new SshAuthenticatorAgent(walk, Name, _connector, OnlyKeys, Certificates, ReadFiles, SecurityKeyWait);
}
