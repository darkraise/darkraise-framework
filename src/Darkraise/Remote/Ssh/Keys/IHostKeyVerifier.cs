using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// Decides whether the key a host shows is that host's. The module's own verifier goes by <c>known_hosts</c> files; an
/// application that keeps its keys elsewhere implements this interface.
/// </summary>
/// <remarks>
/// <para>
/// The methods run on the flow of the connect that asks, one after the other, on whatever thread that is and never on one of
/// the connection's loops: an application with a user interface moves to its own thread before it shows anything. A verifier
/// that several connects share is asked by all of them at the same time.
/// </para>
/// <para>
/// The connect's deadline stands still while a method runs, so a person may take the time to compare a fingerprint. The server
/// has a limit of its own, two minutes for the whole login with OpenSSH, and closes the connection then. The token is cancelled
/// when the caller cancels the connect or the connection ends. The connect then fails at once and does not wait for a method
/// that ignores its token: what that one returns or throws later changes nothing.
/// </para>
/// <para>
/// What a method throws in time ends the connect and comes out of it unchanged, an <see cref="OperationCanceledException"/>
/// included.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public interface IHostKeyVerifier
{
    /// <summary>
    /// Judges the key a host has shown, and the certificate it showed for it, if any. This is asked once for each connection,
    /// after the host has proved that it holds the private half and before anything is sent to it under the new keys. When the
    /// keys are exchanged again later, the host has to show the same key or the same certificate and nobody is asked, not even
    /// when the certificate has run out meanwhile.
    /// </summary>
    /// <param name="context">
    /// The host and its key. <see cref="HostKeyContext.CheckCertificate"/> says whether an authority vouches for the key.
    /// </param>
    /// <param name="cancellationToken">Cancelled when the connect ends before there is an answer.</param>
    /// <returns>
    /// <see cref="HostKeyDecision.Accept"/> to go on because the key is the host's, and
    /// <see cref="HostKeyDecision.AcceptCertificate"/> to go on because a trusted authority vouches for it, which the connection
    /// checks as far as it can. Any other value ends the connect with an <see cref="SshHostKeyException"/>, and so does
    /// <see cref="HostKeyDecision.Accept"/> where the connection takes a certificate alone.
    /// </returns>
    ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Names the types of the keys that are known for a host. This is asked once for each connection, before the key exchange,
    /// and the host is asked for a key of these types first: a host with several keys then shows the one that is known. A host
    /// that has a key as well shows its certificate only when a type of certificate is named here. The answer decides nothing
    /// about trust. A verifier that knows no types gives an empty list. One that wraps another passes the question on: without
    /// the types a host with several keys may show one that is not known, and looks changed.
    /// </summary>
    /// <param name="endpoint">The host and port the connect is about.</param>
    /// <param name="cancellationToken">Cancelled when the connect ends before there is an answer.</param>
    /// <returns>
    /// The values of <see cref="SshPublicKey.KeyType"/>, so <c>ssh-rsa</c> for an RSA key and not the name of a signature
    /// algorithm such as <c>rsa-sha2-512</c>, and in front of them, for a host that a trusted authority covers,
    /// <see cref="SshCertificate.KeyTypes"/>. Types the connection does not allow are ignored.
    /// </returns>
    ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken);
}
