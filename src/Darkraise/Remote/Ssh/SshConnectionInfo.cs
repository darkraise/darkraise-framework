using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// What a connection was made with: the host's key, the algorithms and how the user was logged in. It holds what the first key
/// exchange agreed on and does not change when the keys are replaced. <see cref="SshAlgorithms"/> has the names of the
/// algorithms, <see cref="SshAlgorithms.NameOf(SshCipherAlgorithm)"/> and its siblings.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshConnectionInfo
{
    internal SshConnectionInfo(SshTransportInfo transport, string authenticationMethod)
    {
        KexAgreement agreement = transport.Agreement;
        ServerIdentification = transport.ServerIdentification;
        HostKey = transport.HostKey;
        KeyExchange = agreement.KeyExchange;
        HostKeyAlgorithm = agreement.HostKey;
        CipherToServer = agreement.CipherToServer;
        CipherToClient = agreement.CipherToClient;
        MacToServer = agreement.MacToServer;
        MacToClient = agreement.MacToClient;
        StrictKeyExchange = transport.StrictKeyExchange;
        AuthenticationMethod = authenticationMethod;
    }

    /// <summary>
    /// How the server introduced itself, such as <c>SSH-2.0-OpenSSH_10.0</c>. Nothing has proved what it says. This is untrusted
    /// text as it came: <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string ServerIdentification { get; }

    /// <summary>The key the host proved to hold and the verifier accepted.</summary>
    public SshPublicKey HostKey { get; }

    /// <summary>The key exchange method.</summary>
    public SshKeyExchangeAlgorithm KeyExchange { get; }

    /// <summary>The algorithm the host signed with, to prove that it holds <see cref="HostKey"/>.</summary>
    public SshSignatureAlgorithm HostKeyAlgorithm { get; }

    /// <summary>The cipher of what this side sends.</summary>
    public SshCipherAlgorithm CipherToServer { get; }

    /// <summary>The cipher of what the server sends.</summary>
    public SshCipherAlgorithm CipherToClient { get; }

    /// <summary>
    /// The message authentication code of what this side sends, or null when <see cref="CipherToServer"/> authenticates the
    /// packets itself.
    /// </summary>
    public SshMacAlgorithm? MacToServer { get; }

    /// <summary>
    /// The message authentication code of what the server sends, or null when <see cref="CipherToClient"/> authenticates the
    /// packets itself.
    /// </summary>
    public SshMacAlgorithm? MacToClient { get; }

    /// <summary>
    /// Whether both sides had strict key exchange, with which nobody on the path can remove packets from the beginning of the
    /// connection unnoticed (CVE-2023-48795).
    /// </summary>
    public bool StrictKeyExchange { get; }

    /// <summary>
    /// The method that logged the user in: <c>publickey</c> for a key file or an agent, <c>password</c>,
    /// <c>keyboard-interactive</c>, or <c>none</c>. The last means that the server let the user in without asking for anything.
    /// It has not checked who the user is, and a password that something in the session asks for is that program's own question.
    /// </summary>
    public string AuthenticationMethod { get; }
}
