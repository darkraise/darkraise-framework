using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Authentication;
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
    internal SshConnectionInfo(SshTransportInfo transport, SshAuthenticationResult login)
    {
        KexAgreement agreement = transport.Agreement;
        ServerIdentification = transport.ServerIdentification;
        HostKey = transport.HostKey;
        HostCertificate = transport.HostCertificate;
        KeyExchange = agreement.KeyExchange;
        HostKeyAlgorithm = agreement.HostKey;
        CipherToServer = agreement.CipherToServer;
        CipherToClient = agreement.CipherToClient;
        MacToServer = agreement.MacToServer;
        MacToClient = agreement.MacToClient;
        UsesStrictKeyExchange = transport.StrictKeyExchange;
        IReadOnlyList<string> legacy = agreement.LegacyAlgorithms;
        string sha1 = SshAlgorithms.NameOf(SshSignatureAlgorithm.RsaSha1);
        LegacyAlgorithms = login.UsedSha1 && !legacy.Contains(sha1) ? [.. legacy, sha1] : legacy;
        UsesLegacy =
            LegacyAlgorithms.Count > 0
            || SshAlgorithms.IsLegacy(HostKey)
            || (HostCertificate is { } certificate && SshAlgorithms.IsLegacy(certificate.Authority))
            || login.UsedShortKey;
        AuthenticationMethod = login.Method;
        AuthenticationAttempts = [.. login.Attempts];
    }

    /// <summary>
    /// How the server introduced itself, such as <c>SSH-2.0-OpenSSH_10.0</c>. Nothing has proved what it says. This is untrusted
    /// text as it came: <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string ServerIdentification { get; }

    /// <summary>
    /// The key the host proved to hold and the verifier accepted. For a host with a certificate it is the key in the certificate.
    /// </summary>
    public SshPublicKey HostKey { get; }

    /// <summary>
    /// The certificate over <see cref="HostKey"/> whose authority vouched for the host, or null when the verifier accepted
    /// the key itself. A host may have shown a certificate also then, whose authority is not trusted for it.
    /// </summary>
    public SshCertificate? HostCertificate { get; }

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
    public bool UsesStrictKeyExchange { get; }

    /// <summary>
    /// The names of the algorithms in use that only <see cref="SshAlgorithms.Legacy"/> holds, such as <c>ssh-rsa</c>: the key
    /// exchange, what the host signed with, the message authentication codes, and what the user's key signed with when the server
    /// accepted it. Each stands there once. Empty when <see cref="SshAlgorithms.Modern"/> has all of them.
    /// </summary>
    /// <remarks>
    /// An application can show it with the connection, so that a person sees what a host still needs. An RSA key with fewer than
    /// 2,048 bits is not named here: <see cref="HostKey"/> has the size of the host's, <see cref="HostCertificate"/> that of the
    /// authority's, and a warning in the log that of the user's.
    /// What the server refused is not in use, so an algorithm that was only offered is not here either.
    /// </remarks>
    public IReadOnlyList<string> LegacyAlgorithms { get; }

    /// <summary>
    /// Whether something in use is there by <see cref="SshAlgorithms.Legacy"/> alone: one of <see cref="LegacyAlgorithms"/>, or an
    /// RSA key with fewer than 2,048 bits: the host's, that of the authority in <see cref="HostCertificate"/>, or the one that the
    /// user logged in with. An application shows a mark at the connection when it is true.
    /// </summary>
    /// <remarks>
    /// Like everything here it speaks of the first key exchange and the login. When a later exchange agrees on something old that
    /// the first had not, a warning in the log names it.
    /// </remarks>
    public bool UsesLegacy { get; }

    /// <summary>
    /// The method whose request the server accepted: <c>publickey</c> for a key file or an agent, <c>password</c>,
    /// <c>keyboard-interactive</c>, or <c>none</c>. Where the server wanted several, it is the last of them.
    /// </summary>
    /// <remarks>
    /// It is no proof that the server checked the user: with <c>none</c> it asked for nothing, and it can also accept a key
    /// without a signature, or keyboard-interactive without a question. A password or passphrase that something in the session
    /// asks for is always that program's own question, never this module's.
    /// </remarks>
    public string AuthenticationMethod { get; }

    /// <summary>
    /// The attempts of the login, in order. The last is the one that let the user in, and those before it say which key or
    /// password the server refused, which it accepted before it wanted more, and what was not tried. Empty when
    /// <see cref="AuthenticationMethod"/> is <c>none</c>.
    /// </summary>
    public IReadOnlyList<SshAuthenticationAttempt> AuthenticationAttempts { get; }
}
