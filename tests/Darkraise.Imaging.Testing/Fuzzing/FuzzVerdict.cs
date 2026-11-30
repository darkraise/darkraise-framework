namespace Darkraise.Imaging.Testing.Fuzzing;

public enum FuzzKind
{
    Pass,
    Crash,
    Hang,
    Overcap,
    Contract,
}

/// <summary>The outcome of one evaluation, with what the run requested and allocated.</summary>
/// <param name="ExceptionType">The full type name of what the run threw, or null when it threw nothing or hung.</param>
/// <param name="StackTrace">The stack trace of what the run threw, or null when it threw nothing or hung.</param>
public sealed record FuzzVerdict(
    FuzzKind Kind,
    string? Message,
    string? ExceptionType,
    string? StackTrace,
    long MaxRequestBytes,
    long IdentifyBytes,
    long BufferBytes,
    long HeapBytes,
    TimeSpan Elapsed
);

/// <summary>Thrown under a campaign for a verdict other than pass, so the child exits non-zero.</summary>
public sealed class FuzzFindingException(FuzzVerdict verdict)
    : Exception($"{FuzzKindText.Of(verdict?.Kind ?? FuzzKind.Pass)}: {verdict?.Message}")
{
    public FuzzVerdict Verdict { get; } = verdict ?? throw new ArgumentNullException(nameof(verdict));
}

internal static class FuzzKindText
{
    /// <summary>The kind as the report and the verdict line write it.</summary>
    public static string Of(FuzzKind kind) =>
        kind switch
        {
            FuzzKind.Pass => "pass",
            FuzzKind.Crash => "crash",
            FuzzKind.Hang => "hang",
            FuzzKind.Overcap => "overcap",
            FuzzKind.Contract => "contract",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
}
