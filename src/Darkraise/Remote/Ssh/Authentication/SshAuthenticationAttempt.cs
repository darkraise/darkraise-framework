using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>One attempt of a login: a key, a certificate, a password, or one run of keyboard-interactive.</summary>
/// <param name="Method">The method's name in the protocol. It is neither null nor empty.</param>
/// <param name="KeyFingerprint">The fingerprint of the key, or null where no key is known.</param>
/// <param name="Outcome">What became of it.</param>
/// <exception cref="ArgumentNullException"><paramref name="Method"/> is null.</exception>
/// <exception cref="ArgumentException"><paramref name="Method"/> is empty.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Outcome"/> is not defined.</exception>
[Experimental("DRREMOTE001")]
public sealed record SshAuthenticationAttempt(string Method, string? KeyFingerprint, SshAuthenticationOutcome Outcome)
{
    /// <summary>
    /// The method's name in the protocol, such as <c>publickey</c> for a key, whether a file or an agent holds it.
    /// </summary>
    public string Method
    {
        get;
        init => field = RequireMethod(value);
    } = RequireMethod(Method);

    /// <summary>
    /// The fingerprint of the key, as <see cref="SshPublicKey.Fingerprint"/> gives it. For a certificate it is that of the key it
    /// certifies, so a key and the certificates over it are attempts with the same fingerprint. Null for the other methods, for a
    /// key file whose public half is not known, and for an agent that gave no key.
    /// </summary>
    public string? KeyFingerprint { get; init; } = KeyFingerprint;

    /// <summary>What became of it.</summary>
    public SshAuthenticationOutcome Outcome
    {
        get;
        init => field = RequireOutcome(value, nameof(Outcome));
    } = RequireOutcome(Outcome, nameof(Outcome));

    /// <summary>
    /// The key id of the certificate that was offered, the name that its authority gave it. It is escaped and shortened by
    /// <see cref="RemoteText.Escape(string, int, bool)"/>, so it can be shown and logged as it is;
    /// <see cref="SshCertificate.KeyId"/> has the text as it came. Null when no certificate was offered.
    /// </summary>
    public string? CertificateId { get; init; }

    /// <summary>
    /// Why the server has not judged it, in a sentence that can be shown to the user: which key file did not open, that no agent
    /// answered or that it did not sign, that the server does not accept the method, that the password has expired. What it
    /// quotes of a file or an agent is escaped. Null for an attempt that the server has judged.
    /// </summary>
    public string? WhyNotTried { get; init; }

    private static string RequireMethod(string method)
    {
        ArgumentException.ThrowIfNullOrEmpty(method, nameof(Method));
        return method;
    }

    private static SshAuthenticationOutcome RequireOutcome(SshAuthenticationOutcome outcome, string name) =>
        Enum.IsDefined(outcome)
            ? outcome
            : throw new ArgumentOutOfRangeException(name, outcome, "The value is no outcome of an attempt.");
}
