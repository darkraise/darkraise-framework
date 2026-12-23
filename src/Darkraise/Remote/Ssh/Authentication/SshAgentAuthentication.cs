using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>Logs in with the keys that an SSH agent holds, in the agent's order. The keys never leave the agent.</summary>
/// <remarks>
/// <para>
/// An agent never ends a login. Where none runs, or where it does not answer, the method is passed over and the login goes on
/// with the next one. A key that the agent does not sign with, because its user said no or because it is locked, is passed over
/// too. So this method can stand first in the list of every connect, as long as the agent holds only a few keys: a server
/// counts each one that it refuses, and <see cref="OnlyKeys"/> names those that may be used.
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
    /// The keys that may be used, or null for every key that the agent lists. An agent may hold many, and a server counts each
    /// one it refuses: OpenSSH closes the connection after six by default. The list is copied.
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

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        new SshAuthenticatorAgent(walk, Name, _connector, OnlyKeys);
}
