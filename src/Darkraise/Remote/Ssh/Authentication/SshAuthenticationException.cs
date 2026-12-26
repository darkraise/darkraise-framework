using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// The server did not let the user in: nothing is left to try, or the server had enough and closed the connection. It is never
/// transient.
/// </summary>
/// <remarks>
/// <para>
/// A connection that ends during the login is this failure when the server had refused an attempt before, when it ended in place
/// of the answer to a password or to what the user had typed, or when the end is not transient. A server that had refused an
/// attempt and then does not answer in time is this failure too. The <see cref="Exception.InnerException"/> is the lost
/// connection or the time that ran out. OpenSSH hangs up after a number of refusals, which an agent with many keys soon reaches:
/// <see cref="SshAgentAuthentication.OnlyKeys"/> is the way out. Any other
/// connection that is lost, while a person is still typing the first password, say, comes out of the connect as the
/// <see cref="RemoteConnectionException"/> that it is.
/// </para>
/// <para>
/// The message can be shown to the user. It ends with <see cref="SshAuthenticationAttempt.WhyNotTried"/> of the first three
/// attempts that have one.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshAuthenticationException : RemoteAuthenticationException
{
    internal SshAuthenticationException(
        string message,
        IReadOnlyList<SshAuthenticationAttempt> attempts,
        IReadOnlyList<string> acceptedMethods,
        RemoteEndpoint endpoint,
        Exception? innerException = null
    )
        : base(message, endpoint, innerException)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentNullException.ThrowIfNull(acceptedMethods);
        Attempts = [.. attempts];
        AcceptedMethods = [.. acceptedMethods];
    }

    /// <summary>
    /// What was tried, in order. The server's first answer, which only says what it accepts, is none of them. A method of the
    /// options that never had a turn, because the server did not accept it, stands at the end as
    /// <see cref="SshAuthenticationOutcome.NotTried"/>.
    /// </summary>
    public IReadOnlyList<SshAuthenticationAttempt> Attempts { get; }

    /// <summary>
    /// The names of the methods that the server accepts, as it last listed them. Empty when it named none, which means that any
    /// may be tried, or closed the connection before it did. A name is 1 to 64 printable US-ASCII characters and can be shown
    /// as it is.
    /// </summary>
    public IReadOnlyList<string> AcceptedMethods { get; }

    /// <summary>
    /// Whether the server may be an old one that takes an RSA key only with <see cref="SshSignatureAlgorithm.RsaSha1"/>. True
    /// when it refused an RSA key, <see cref="SshAlgorithms.UserKeys"/> of the connect does not have that algorithm, and the
    /// server names RSA with SHA-2 neither for its host key nor among the algorithms that it takes from users. False when the
    /// server took the key and refused only the signature, and on a system whose policy refuses signatures with SHA-1.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It is a guess: a server that knows the algorithms and not the key can look the same. A program may tell its user that
    /// <see cref="SshAlgorithms.Legacy"/> could be the way in, and connect with it when the user says so. It never does that by
    /// itself, because SHA-1 is broken and an attacker in the server's place can bring this answer about.
    /// </para>
    /// <para>
    /// It can be false where the profile would help. A server that has RSA with SHA-2 for its host key and takes it from no user
    /// looks like an OpenSSH 7.4, which takes it without saying so, and there the hint would nearly always be wrong.
    /// </para>
    /// </remarks>
    public bool LegacyMightHelp { get; internal init; }
}
