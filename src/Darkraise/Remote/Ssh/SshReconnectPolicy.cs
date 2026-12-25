using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>When an <see cref="SshReconnectingConnection"/> connects again, and how often it tries.</summary>
/// <remarks>
/// <para>
/// The wait before an attempt begins at <see cref="FirstDelay"/> and doubles with each attempt, up to
/// <see cref="LongestDelay"/>. Of that a random part is waited, between a half and the whole, so that the many clients of a
/// server that was away do not all come back in the same moment.
/// </para>
/// <para>
/// The attempts are counted from 1. The count begins again only after a connection that has lasted <see cref="LongestDelay"/>.
/// One that ended sooner was no more than another failed attempt, so a server that lets the user in and drops the connection is
/// not asked again and again without a pause.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshReconnectPolicy
{
    // The most a timer takes.
    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <summary>
    /// The longest wait before the first attempt. The default is one second. It is above zero and at most 4,294,967,294
    /// milliseconds (about 49 days).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside these bounds.</exception>
    public TimeSpan FirstDelay
    {
        get;
        init => field = Checked(value, nameof(FirstDelay));
    } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest wait before any attempt, and how long a connection has to last for the count of the attempts to begin again.
    /// The default is 60 seconds. It is above zero and at most 4,294,967,294 milliseconds (about 49 days).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside these bounds.</exception>
    public TimeSpan LongestDelay
    {
        get;
        init => field = Checked(value, nameof(LongestDelay));
    } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// After how many attempts it stops, with the last failure. Null, the default, is for no limit. A connection that ended
    /// before it had lasted <see cref="LongestDelay"/> leaves its attempt counted.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int? MaxAttempts
    {
        get;
        init
        {
            if (value is { } most)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(most, 1, nameof(MaxAttempts));
            }

            field = value;
        }
    }

    // How long before an attempt, from 1. It is a whole number of milliseconds, because a timer counts no less, so the wait is as
    // long as what is said about it. The doubling may leave what a double holds, and infinity is longer than any longest delay.
    internal TimeSpan DelayOf(int attempt)
    {
        double most = Math.Min(FirstDelay.TotalMilliseconds * Math.Pow(2, attempt - 1), LongestDelay.TotalMilliseconds);
        double part = 0.5 + (Random.Shared.NextDouble() / 2);
        return TimeSpan.FromMilliseconds(Math.Ceiling(most * part));
    }

    private static TimeSpan Checked(TimeSpan value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, LongestTime, name);
        return value;
    }
}
