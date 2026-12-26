using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>Logs in with a password (RFC 4252 section 8).</summary>
/// <remarks>
/// The password goes to the server as it is, under the connection's encryption. So it is only as safe as the host key check
/// that comes before the login, and a server that asks for one-time codes as well wants
/// <see cref="SshKeyboardInteractiveAuthentication"/> instead. Some servers take the same password only through that method, so
/// a program that asks a person for it gives both.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPasswordAuthentication : SshAuthenticationMethod
{
    private readonly RemoteSecret? _given;
    private readonly Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>? _ask;

    /// <summary>Logs in with a password that is known.</summary>
    /// <param name="password">
    /// The password. It stays the caller's, who keeps it until the connect has ended, or with an
    /// <see cref="SshReconnectingConnection"/> until its <see cref="SshReconnectingConnection.Closed"/> has. It is offered once,
    /// and once more when the server has accepted another method in between and wants more.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="password"/> is null.</exception>
    public SshPasswordAuthentication(RemoteSecret password)
    {
        ArgumentNullException.ThrowIfNull(password);
        _given = password;
    }

    /// <summary>Logs in with a password that is asked for when the server wants one.</summary>
    /// <param name="password">
    /// <para>
    /// Gives the password, or null to give this method up; the login goes on with the next one. It is asked again after a
    /// refusal, up to <see cref="MaxAttempts"/> times in one login, so a callback that has only a stored password returns null
    /// when <see cref="SshPasswordRequest.Attempt"/> is above 1. The secret it returns becomes the module's, which disposes of
    /// it.
    /// </para>
    /// <para>
    /// It runs on the flow of the connect, on whatever thread that is, and <see cref="SshAuthenticationMethod"/> says what else
    /// holds for a callback.
    /// </para>
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="password"/> is null.</exception>
    public SshPasswordAuthentication(Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>> password)
    {
        ArgumentNullException.ThrowIfNull(password);
        _ask = password;
    }

    /// <inheritdoc/>
    public override string Name => "password";

    /// <summary>
    /// How often a callback is asked for the password in one login, and how often <see cref="ChangePassword"/> is asked for a
    /// new one. The default is 3, which is OpenSSH's <c>NumberOfPasswordPrompts</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int MaxAttempts
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, nameof(MaxAttempts));
            field = value;
        }
    } = 3;

    /// <summary>
    /// Gives a new password when the server says that the old one has expired, or null to give up. Null, returned or in place
    /// of the callback, ends the turn of this method: the server has neither accepted nor refused the password, nobody is asked
    /// for it again, and the attempt counts as <see cref="SshAuthenticationOutcome.NotTried"/> with the reason.
    /// </summary>
    /// <remarks>
    /// The module sends the password it has just used as the old one. When the server finds the new one not good enough, the
    /// callback is asked again. The secret it returns becomes the module's, which disposes of it. It runs like every callback
    /// of a method, as <see cref="SshAuthenticationMethod"/> says.
    /// </remarks>
    public Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>>? ChangePassword { get; init; }

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        new SshAuthenticatorPassword(walk, Name, _given, _ask, ChangePassword, MaxAttempts);
}
