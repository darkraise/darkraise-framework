using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// What <see cref="SshReconnectingConnection.StateChanged"/> tells: which state was entered, and why.
/// </summary>
/// <remarks>An application can make the arguments itself, to test its own handler.</remarks>
[Experimental("DRREMOTE001")]
public sealed class SshReconnectEventArgs : EventArgs
{
    /// <summary>Creates the arguments.</summary>
    /// <param name="state">The state that was entered.</param>
    /// <param name="attempt">
    /// The attempt it belongs to, from 1, or 0 for <see cref="SshReconnectState.Stopped"/>.
    /// </param>
    /// <param name="delay">
    /// How long <see cref="SshReconnectState.Waiting"/> lasts, or <see cref="TimeSpan.Zero"/> for the other states.
    /// </param>
    /// <param name="failure">Why the last connection or attempt ended, or null.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="state"/> is not defined, or <paramref name="attempt"/> or <paramref name="delay"/> is negative.
    /// </exception>
    public SshReconnectEventArgs(SshReconnectState state, int attempt, TimeSpan delay, Exception? failure)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "The value is no state of a reconnecting connection.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        State = state;
        Attempt = attempt;
        Delay = delay;
        Failure = failure;
    }

    /// <summary>
    /// The state that was entered. By the time a handler hears of it the object may be further on:
    /// <see cref="SshReconnectingConnection.State"/> is what it is doing now.
    /// </summary>
    public SshReconnectState State { get; }

    /// <summary>
    /// Which attempt it is, from 1: the one that is waited for, the one that is under way or the one that has succeeded. It is
    /// 0 for <see cref="SshReconnectState.Stopped"/>. <see cref="SshReconnectPolicy"/> says when the count begins again.
    /// </summary>
    public int Attempt { get; }

    /// <summary>
    /// How long <see cref="SshReconnectState.Waiting"/> lasts, counted from when it was entered. It is zero for the other states.
    /// </summary>
    public TimeSpan Delay { get; }

    /// <summary>
    /// Why the last connection or attempt ended, which for <see cref="SshReconnectState.Stopped"/> is why there is no other
    /// one. It is null for <see cref="SshReconnectState.Connected"/>, and for <see cref="SshReconnectState.Stopped"/> when the
    /// application itself ended the connection.
    /// </summary>
    /// <remarks>
    /// It is a <see cref="RemoteException"/>, whose message can be shown to a user, or what a callback of the application, or
    /// something else that the options hold, has thrown.
    /// </remarks>
    public Exception? Failure { get; }
}
