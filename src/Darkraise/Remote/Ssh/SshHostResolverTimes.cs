using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.Ssh;

// The time limits and the counts of a connection. OpenSSH takes values that the options of a connection do not: such a one is
// moved to the nearest that they take, or a file that ssh is content with would make the connect throw.
[Experimental("DRREMOTE001")]
internal static class SshHostResolverTimes
{
    // OpenSSH refuses a RekeyLimit below it.
    private const long LeastRekeyLimit = 16;

    private const long SmallestRekeyBytes = 1024 * 1024;
    private const long LargestRekeyBytes = 64L * 1024 * 1024 * 1024;

    private static readonly TimeSpan LongestTime = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public static void Apply(SshHostResolverLines lines, SshConnectionOptions options)
    {
        if (lines.ReadTime("ConnectTimeout") is { } connect)
        {
            options.ConnectTimeout = ToLimit(connect);
        }

        if (lines.ReadTime("ServerAliveInterval") is { } interval)
        {
            options.KeepAliveInterval = interval == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : Shorten(interval);
        }

        if (lines.ReadCount("ServerAliveCountMax") is { } count)
        {
            options.KeepAliveMaxUnanswered = Math.Max(count, 1);
        }

        if (lines.Find("RekeyLimit") is { } limit)
        {
            ApplyRekeyLimit(limit, options);
        }
    }

    // The size `default` reads as 0, and either leaves the module's own.
    private static void ApplyRekeyLimit(SshDirective directive, SshConnectionOptions options)
    {
        if (
            !ConfigurationValues.TryReadSize(directive.Arguments[0], out long size)
            || size is > 0 and < LeastRekeyLimit
            || !ConfigurationValues.TryReadTime(directive.Arguments.Count > 1 ? directive.Arguments[1] : "none", out TimeSpan age)
        )
        {
            throw SshHostResolverLines.Refuse(directive);
        }

        if (size > 0)
        {
            options.RekeyAfterBytes = Math.Clamp(size, SmallestRekeyBytes, LargestRekeyBytes);
        }

        if (directive.Arguments.Count > 1)
        {
            options.RekeyAfter = ToLimit(age);
        }
    }

    // A limit of 0 is none.
    private static TimeSpan ToLimit(TimeSpan time) => time == TimeSpan.Zero ? Timeout.InfiniteTimeSpan : Shorten(time);

    // An infinite one is negative and stays as it is.
    private static TimeSpan Shorten(TimeSpan time) => time > LongestTime ? LongestTime : time;
}
