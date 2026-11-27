using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// Targets that each produce one kind of finding on any non-empty input, so a campaign can prove the harness reports
/// it. On an empty input they return, so libFuzzer's first, empty unit passes.
/// </summary>
public static class SelfTestTargets
{
    private const long MiB = 1024 * 1024;

    // Each hang run takes a ticket and spins until a release covers it, so a release never leaves an earlier,
    // abandoned spin running and every later run spins again.
    private static long _tickets;
    private static long _releasedThrough;

    public static IReadOnlyList<FuzzTarget> All { get; } =
    [
        Create("self-test-crash", (_, _) => throw new InvalidOperationException("self-test-crash")),
        Create("self-test-hang", (_, _) => Spin()),
        Create("self-test-overcap", (_, _) => CodecBuffers.Return(CodecBuffers.Rent((int)(2 * MiB)))),
        Create("self-test-contract", (_, context) => context.UseSink(false).WriteRows(0, 0, 1, new byte[4], 4)),
        Create("self-test-abort", (_, _) => Environment.FailFast("self-test-abort")),
    ];

    /// <summary>Ends every hang run started so far.</summary>
    internal static void ReleaseForTests() => Volatile.Write(ref _releasedThrough, Interlocked.Read(ref _tickets));

    private static FuzzTarget Create(string id, Action<ReadOnlyMemory<byte>, FuzzContext> run) =>
        new(
            id,
            PngDecodeTarget.Prefixes,
            ["tests/Darkraise.Imaging.Testing/Fuzzing"],
            new FuzzBudgets(MiB, MiB, MiB, 16 * MiB),
            null,
            true,
            (input, context) =>
            {
                if (!input.IsEmpty)
                    run(input, context);
            }
        );

    private static void Spin()
    {
        long ticket = Interlocked.Increment(ref _tickets);
        while (Volatile.Read(ref _releasedThrough) < ticket)
            Thread.SpinWait(100);
    }
}
