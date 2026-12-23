using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// Logs in by answering the questions that the server asks (RFC 4256): a password, a one-time code, a new password, or whatever
/// else the server was set up to ask for.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshKeyboardInteractiveAuthentication : SshAuthenticationMethod
{
    private readonly Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>> _answer;

    /// <summary>Creates the method.</summary>
    /// <param name="answer">
    /// <para>
    /// Gives one answer for each prompt of the request, in their order, or null to give the method up. The answers become the
    /// module's, which disposes of them. An empty answer is an empty secret. Another number of answers than there are prompts
    /// is an <see cref="InvalidOperationException"/> that ends the connect.
    /// </para>
    /// <para>
    /// A request without prompts is shown to it only when the server has something to say, and what it returns then is not
    /// used: an empty list will do.
    /// </para>
    /// <para>
    /// It runs on the flow of the connect, on whatever thread that is, and <see cref="SshAuthenticationMethod"/> says what else
    /// holds for a callback.
    /// </para>
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="answer"/> is null.</exception>
    public SshKeyboardInteractiveAuthentication(
        Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>> answer
    )
    {
        ArgumentNullException.ThrowIfNull(answer);
        _answer = answer;
    }

    /// <inheritdoc/>
    public override string Name => "keyboard-interactive";

    /// <summary>
    /// How often the method is started in one login: once, and again after each refusal of the answers. A server that refuses
    /// without a question is not asked again. The default is 3, which is OpenSSH's <c>NumberOfPasswordPrompts</c>.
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

    internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk) =>
        new SshAuthenticatorInteractive(walk, Name, _answer, MaxAttempts);
}
