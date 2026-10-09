using Darkraise.Win32UI.Diagnostics;
using Xunit;

namespace Darkraise.Win32UI.Tests.Diagnostics;

/// <summary>
/// <c>MiniDumpWriteDump</c> reports <c>ERROR_PARTIAL_COPY</c> when it could not read the whole
/// target, which for a live, busy process is a transient read window rather than a failure to dump.
/// These pin the retry policy itself, away from the native call it wraps.
/// </summary>
public class CrashDumpRetryTests
{
    private const int ErrorPartialCopy = 299;
    private const int ErrorAccessDenied = 5;

    /// <summary>An attempt sequence that reports each error in turn, then succeeds forever.</summary>
    private static Func<int> Attempts(List<int> calls, params int[] errors) =>
        () =>
        {
            var i = calls.Count;
            calls.Add(i);
            return i < errors.Length ? errors[i] : 0;
        };

    [Fact]
    public void ASucceedingAttemptIsNotRepeated()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls), out var lastError);

        Assert.True(ok);
        Assert.Equal(0, lastError);
        Assert.Single(calls);
    }

    [Fact]
    public void APartialCopyIsRetriedUntilAnAttemptSucceeds()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls, ErrorPartialCopy, ErrorPartialCopy), out var lastError);

        Assert.True(ok);
        Assert.Equal(0, lastError);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public void AnUnendingPartialCopyGivesUpAndReportsIt()
    {
        var calls = new List<int>();
        var alwaysPartial = () =>
        {
            calls.Add(calls.Count);
            return ErrorPartialCopy;
        };

        var ok = CrashDump.RetryOnPartialCopy(alwaysPartial, out var lastError);

        Assert.False(ok);
        Assert.Equal(ErrorPartialCopy, lastError);
        Assert.Equal(CrashDump.PartialCopyAttempts, calls.Count);
    }

    /// <summary>
    /// The narrowness is the point: retrying a permission or handle failure would only turn one
    /// honest error into five identical ones and delay the report of a dump that cannot be written.
    /// </summary>
    [Fact]
    public void AnyOtherErrorIsFinalOnTheFirstAttempt()
    {
        var calls = new List<int>();

        var ok = CrashDump.RetryOnPartialCopy(Attempts(calls, ErrorAccessDenied), out var lastError);

        Assert.False(ok);
        Assert.Equal(ErrorAccessDenied, lastError);
        Assert.Single(calls);
    }
}
