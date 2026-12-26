using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// One way to log in: with a password, with keys, with the keys of an agent, or by answering the questions that the server
/// asks.
/// </summary>
/// <remarks>
/// <para>
/// A login first asks the server which methods it accepts. Then it goes through the methods it was given, in their order, and
/// tries each one that the server accepts. A server may want more than one: after each method that it has accepted without
/// letting the user in, the login starts again at the first, so the order that the server wants them in needs no care.
/// </para>
/// <para>
/// What an application passes to a method stays its own. Whoever made a key, a secret or a connector disposes of it, and a
/// connect that has returned or failed touches none of them again. An <see cref="SshReconnectingConnection"/> uses them at every
/// attempt, so there they are kept until its <see cref="SshReconnectingConnection.Closed"/> has ended. What a callback returns is
/// the module's, which disposes it as soon as it is used or not needed. A method keeps nothing of a login, so one object serves any number of connects at once.
/// </para>
/// <para>
/// The callbacks of a method run on the flow of the connect, one at a time and on whatever thread that is: an application with
/// a user interface moves to its own thread first. The time they take counts against no timeout of this side. The server has a
/// limit of its own, two minutes for the whole login with OpenSSH, and closes the connection then. Their token is cancelled when
/// the caller cancels the connect or the server closes the connection. The connect then fails at once and does not wait for
/// them, and what they return later is disposed. What a callback throws closes the connection and comes out of the connect
/// unchanged.
/// </para>
/// <para>
/// A callback that returns null gives its method up, and the login goes on with the next one. When the user wants no login at
/// all, the application cancels the token of the connect, or the callback throws an <see cref="OperationCanceledException"/>.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public abstract class SshAuthenticationMethod
{
    private protected SshAuthenticationMethod() { }

    /// <summary>
    /// The method's name in the protocol: <c>password</c>, <c>publickey</c>, which stands for key files and for an agent too,
    /// or <c>keyboard-interactive</c>.
    /// </summary>
    public abstract string Name { get; }

    // What the method does and remembers in one login.
    internal abstract SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk);
}
