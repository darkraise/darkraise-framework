using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// The two sides found no algorithm that both may use: of one kind they have nothing in common, or ChaCha20-Poly1305 alone with a
/// server that has no strict key exchange, or the server's RSA host key is shorter than
/// <see cref="SshAlgorithms.MinimumRsaKeySize"/>. It is never transient.
/// </summary>
/// <remarks>
/// <para>
/// A connect ends with it before the host key is judged, and so before anybody has vouched for the server.
/// <see cref="RemoteException.Endpoint"/> is the host that it is about: with a jump host in between that may be the jump host.
/// </para>
/// <para>
/// The message ends in what a person can do: what the server needs that <see cref="SshAlgorithms.Legacy"/> alone allows, by the
/// names that an <c>ssh_config</c> takes too, or that no profile reaches it, and why.
/// </para>
/// <para>
/// When <see cref="LegacyWouldHelp"/> is true the server may be an old device, or somebody on the path who hopes that the user
/// accepts weaker algorithms: nothing here tells the two apart. <see cref="SshAlgorithms.Legacy"/> says what an application does
/// then.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshAlgorithmException : RemoteProtocolException
{
    // SSH_DISCONNECT_KEY_EXCHANGE_FAILED (RFC 4253 section 11.1).
    private const int KeyExchangeFailed = 3;

    internal SshAlgorithmException(
        string message,
        SshAlgorithmKind kind,
        IReadOnlyList<string> clientAlgorithms,
        IReadOnlyList<string> serverAlgorithms,
        bool legacyWouldHelp,
        RemoteEndpoint? endpoint
    )
        : base(message, endpoint)
    {
        Kind = kind;
        ClientAlgorithms = AlgorithmsIn(clientAlgorithms);
        ServerAlgorithms = AlgorithmsIn(serverAlgorithms);
        LegacyWouldHelp = legacyWouldHelp;
        CodeToSend = KeyExchangeFailed;
    }

    /// <summary>
    /// The first kind of algorithm that failed. It is <see cref="SshAlgorithmKind.HostKey"/> too when the server's key is too
    /// short, and <see cref="SshAlgorithmKind.Cipher"/> when only ChaCha20-Poly1305 was left and was not safe to use.
    /// </summary>
    public SshAlgorithmKind Kind { get; }

    /// <summary>
    /// The names of this side's algorithms of that kind, in its order of preference. Where the two directions have lists of their
    /// own it is the list of the direction that failed, or of the one to the server when both did.
    /// </summary>
    public IReadOnlyList<string> ClientAlgorithms { get; }

    /// <summary>
    /// The names that the server gave for the same kind and direction, in its order; empty when it gave none. They are printable
    /// US-ASCII, but untrusted text all the same: nobody has vouched for the server yet.
    /// </summary>
    public IReadOnlyList<string> ServerAlgorithms { get; }

    /// <summary>
    /// Whether <see cref="SshAlgorithms.Legacy"/> has an algorithm of every kind in common with what the server has offered, and
    /// <see cref="SshAlgorithms.Modern"/> has not. When the connect failed for the size of the host's RSA key, it says whether
    /// the key has 1,024 to 2,047 bits, which <see cref="SshAlgorithms.Legacy"/> alone takes. For a policy of the
    /// application's own that is narrower than <see cref="SshAlgorithms.Modern"/> it is false where that one would do:
    /// <see cref="Kind"/> and the two lists say what is missing then.
    /// </summary>
    /// <remarks>
    /// <para>
    /// True is no advice to take that profile. Nobody has vouched for the server yet, and whoever sits on the path makes this
    /// true by sending the lists of an old server. Ask a person, once for each host, and never connect again with that profile
    /// by yourself.
    /// </para>
    /// <para>
    /// It is false when the server can sign with <c>ssh-rsa</c> alone and the cryptographic policy of this system, as on RHEL 9,
    /// allows no such signature: that profile would not help there. It can be true although the profile would use nothing old: a
    /// server with ChaCha20-Poly1305 and a cipher in counter mode, but neither AES-GCM nor strict key exchange, is reached by the
    /// order of the ciphers alone.
    /// </para>
    /// <para>
    /// It speaks of the algorithms alone. With that profile too the host key may be refused, for its size also, and so may the
    /// login. For a connection that had the profile it is false, except in one rare case: the server was so slow with its offer
    /// that ChaCha20-Poly1305 was not offered to it in the place that would have fitted.
    /// </para>
    /// </remarks>
    public bool LegacyWouldHelp { get; }

    // A copy, without the names in a list of key exchanges that are none.
    private static ReadOnlyCollection<string> AlgorithmsIn(IReadOnlyList<string> names) =>
        Array.AsReadOnly(names.Where(static name => !KexLists.IsMarker(name)).ToArray());
}
